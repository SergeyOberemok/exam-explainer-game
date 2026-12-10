using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam
{
    public enum RadialEdgeKind
    {
        /// <summary>From the root to a domain.</summary>
        Domain,

        /// <summary>From a domain to one of its capabilities.</summary>
        Capability,

        /// <summary>From a capability to one of its problems.</summary>
        Problem,
    }

    /// <summary>A link of the radial map as one cubic Bezier: start, two control points, end.</summary>
    public readonly struct RadialMapEdge
    {
        public RadialMapEdge(string from, string to, RadialEdgeKind kind, FlowPoint start, FlowPoint control1,
            FlowPoint control2, FlowPoint end)
        {
            From = from;
            To = to;
            Kind = kind;
            Start = start;
            Control1 = control1;
            Control2 = control2;
            End = end;
        }

        public string From { get; }
        public string To { get; }
        public RadialEdgeKind Kind { get; }
        public FlowPoint Start { get; }
        public FlowPoint Control1 { get; }
        public FlowPoint Control2 { get; }
        public FlowPoint End { get; }
    }

    public sealed class RadialMapLayoutResult
    {
        internal RadialMapLayoutResult(IReadOnlyDictionary<string, FlowRect> nodes, IReadOnlyList<RadialMapEdge> edges,
            float width, float height, FlowPoint center, int growSteps)
        {
            Nodes = nodes;
            Edges = edges;
            Width = width;
            Height = height;
            Center = center;
            GrowSteps = growSteps;
        }

        /// <summary>Where each node goes, by id (<see cref="RadialMapLayout.RootId"/>, <see cref="RadialMapLayout.DomainId"/>â€¦).</summary>
        public IReadOnlyDictionary<string, FlowRect> Nodes { get; }

        public IReadOnlyList<RadialMapEdge> Edges { get; }
        public float Width { get; }
        public float Height { get; }

        /// <summary>Where the root sits.</summary>
        public FlowPoint Center { get; }

        /// <summary>How many times the rings had to grow to clear every overlap.</summary>
        public int GrowSteps { get; }
    }


    /// <summary>
    /// Lays out a <see cref="CapabilityMap"/> as a radial tree shaped to the screen: the root in the centre, the
    /// problems spread evenly along an outer ring that is a rounded rectangle (a superellipse) of the view's aspect, and
    /// their capabilities and domains on the rings inside it, along the same rays. Boxes stay horizontal: on the sides
    /// of the ring a box hangs outwards from its point; on the top and bottom it is centred above or below it. Each
    /// problem gets the length of ring its box needs there (along the sides boxes stack, so their height; along the
    /// top and bottom they sit side by side, so their width), with a gap between domains. A capability sits at the
    /// mean angle of its problems and a domain at the mean of its capabilities'. The rings then grow until no two boxes
    /// overlap, and the ring's aspect is corrected until the whole map has the aspect asked for. Plain C#, like
    /// <see cref="FlowLayout"/>.
    /// </summary>
    public static class RadialMapLayout
    {
        public const string RootId = "root";

        public static string DomainId(string domainKey) => "d:" + domainKey;
        public static string CapabilityId(string domainKey, int index) => "c:" + domainKey + ":" + index;
        public static string ProblemId(string problemKey) => "p:" + problemKey;

        /// <summary>The space between neighbouring boxes.</summary>
        public const float Gap = 10f;

        /// <summary>The extra space between two domains' problems, as length on the outer ring.</summary>
        public const float DomainGap = 40f;

        /// <summary>Space between a ring's boxes and the next ring, along the ray.</summary>
        public const float RingGap = 60f;

        /// <summary>How square the rings' corners are: 2 is an ellipse, higher is closer to a rectangle.</summary>
        const float Squareness = 4f;

        /// <summary>How sharply the links from the root bend, in radians.</summary>
        const float RootSwirl = 0.45f;

        const float GrowFactor = 1.06f;
        const int MaxGrowSteps = 60;
        const int AspectPasses = 5;
        const float Padding = 40f;

        /// <param name="size">The size of each node's box, by id.</param>
        /// <param name="showCapabilities">
        /// Whether the capabilities have labels; without, a capability is a small branch point.
        /// </param>
        /// <param name="aspect">The width / height the whole map should have: the view's, so a fit fills it.</param>
        public static RadialMapLayoutResult Compute(CapabilityMap map, Func<string, FlowSize> size,
            bool showCapabilities = true, float aspect = 1f)
        {
            if (map == null)
                throw new ArgumentNullException(nameof(map));
            if (size == null)
                throw new ArgumentNullException(nameof(size));
            if (!(aspect > 0.2f) || float.IsInfinity(aspect))
                aspect = 1f;

            var tree = new Tree(map, size);
            var rootSize = size(RootId);
            if (tree.Leaves.Count == 0)
            {
                var only = new FlowRect(Padding, Padding, rootSize.Width, rootSize.Height);
                return new RadialMapLayoutResult(new Dictionary<string, FlowRect> { [RootId] = only },
                    Array.Empty<RadialMapEdge>(), rootSize.Width + 2 * Padding, rootSize.Height + 2 * Padding,
                    new FlowPoint(only.CenterX, only.Y + only.Height / 2f), 0);
            }

            // The ring's own aspect starts as the one asked for; boxes hang past it sideways, so it is corrected.
            var ringAspect = aspect;
            RadialMapLayoutResult result = null;
            for (var pass = 0; pass < AspectPasses; pass++)
            {
                result = Place(tree, rootSize, showCapabilities, new Ring(ringAspect));
                var actual = result.Width / result.Height;
                if (Math.Abs(actual / aspect - 1f) < 0.03f)
                    break;
                ringAspect = Math.Max(0.25f, Math.Min(6f, ringAspect * aspect / actual));
            }
            return result;
        }

        static RadialMapLayoutResult Place(Tree tree, FlowSize rootSize, bool showCapabilities, Ring ring)
        {
            var leaves = tree.Leaves;
            var domains = tree.Domains;
            var capabilities = tree.Capabilities;
            AssignLeafAngles(leaves, domains.Count, ring, out var totalLength);
            foreach (var capability in capabilities)
                capability.Angle = capability.Leaves.Select(l => l.Angle).Average();
            foreach (var domain in domains)
                domain.Angle = domain.Children.Select(c => c.Angle).Average();

            // How far in from the problems' ring each capability sits: past its own box where it hangs (its width on
            // the sides, its height on the top and bottom), or just the gap for a branch point.
            // That reach is measured along the ray, which doesn't keep two boxes apart where the ring's side and its ray
            // disagree (a wide ring's corners: a box hangs below while its ray is shallow). A capability on the same ray
            // as a problem stays the same distance from it however far the rings grow, so its inset must also clear
            // the problem's box itself.
            foreach (var capability in capabilities)
            {
                var box = Relative(ring, capability.Angle, capability.Size, showCapabilities);
                var clear = capability.Leaves.Max(leaf =>
                    Clearance(capability.Angle, box, Relative(ring, leaf.Angle, leaf.Size, true)));
                capability.Inset = Math.Max(
                    (showCapabilities ? Extent(ring, capability.Angle, capability.Size) : 0f) + RingGap, clear);
            }
            // And each domain, centred, half its box in from its capabilities' innermost point, and clear of their boxes.
            foreach (var domain in domains)
            {
                var box = Relative(ring, domain.Angle, domain.Size, false);
                var clear = domain.Children.Max(child => child.Inset
                    + Clearance(domain.Angle, box, Relative(ring, child.Angle, child.Size, showCapabilities)));
                domain.Inset = Math.Max(
                    domain.Children.Max(c => c.Inset) + HalfAcross(domain.Angle, domain.Size) + RingGap, clear);
            }

            // Big enough for the problems' lengths, and for every domain to clear the root along its ray.
            var scale = totalLength / ring.Perimeter;
            foreach (var domain in domains)
            {
                var needed = domain.Inset + HalfAcross(domain.Angle, domain.Size) + RingGap
                    + HalfAcross(domain.Angle, rootSize);
                scale = Math.Max(scale, needed / ring.Radius(domain.Angle));
            }

            var nodes = new Dictionary<string, FlowRect>();
            var steps = 0;
            while (true)
            {
                nodes.Clear();
                nodes[RootId] = Centered(new FlowPoint(0, 0), rootSize);
                foreach (var leaf in leaves)
                {
                    leaf.Radius = scale * ring.Radius(leaf.Angle);
                    nodes[leaf.Id] = Hanging(ring, leaf.Angle, leaf.Radius, leaf.Size);
                }
                foreach (var capability in capabilities)
                {
                    capability.Radius = scale * ring.Radius(capability.Angle) - capability.Inset;
                    nodes[capability.Id] = showCapabilities
                        ? Hanging(ring, capability.Angle, capability.Radius, capability.Size)
                        : Centered(Polar(capability.Angle, capability.Radius), capability.Size);
                }
                foreach (var domain in domains)
                {
                    domain.Radius = scale * ring.Radius(domain.Angle) - domain.Inset;
                    nodes[domain.Id] = Centered(Polar(domain.Angle, domain.Radius), domain.Size);
                }
                if (!AnyOverlap(nodes) || steps >= MaxGrowSteps)
                    break;
                scale *= GrowFactor;
                steps++;
            }

            // Edges, from each parent's outer side to its child's inner side, leaving and arriving along the ray.
            var edges = new List<RadialMapEdge>();
            foreach (var domain in domains)
                edges.Add(RootEdge(domain, nodes));
            foreach (var capability in capabilities)
            {
                var parent = domains.First(d => d.Id == capability.Parent);
                edges.Add(Edge(ring, parent.Id, capability.Id, RadialEdgeKind.Capability, nodes, parent.Angle,
                    capability.Angle, false, showCapabilities));
            }
            foreach (var leaf in leaves)
            {
                var parent = capabilities.First(c => c.Id == leaf.Parent);
                edges.Add(Edge(ring, parent.Id, leaf.Id, RadialEdgeKind.Problem, nodes, parent.Angle, leaf.Angle,
                    showCapabilities, true));
            }

            // Move everything so the top-left box starts at the padding.
            var minX = nodes.Values.Min(r => r.X) - Padding;
            var minY = nodes.Values.Min(r => r.Y) - Padding;
            var width = nodes.Values.Max(r => r.Right) - minX + Padding;
            var height = nodes.Values.Max(r => r.Bottom) - minY + Padding;
            var placed = nodes.ToDictionary(n => n.Key,
                n => new FlowRect(n.Value.X - minX, n.Value.Y - minY, n.Value.Width, n.Value.Height));
            var moved = edges.Select(e => new RadialMapEdge(e.From, e.To, e.Kind, Shift(e.Start, minX, minY),
                Shift(e.Control1, minX, minY), Shift(e.Control2, minX, minY), Shift(e.End, minX, minY))).ToList();
            return new RadialMapLayoutResult(placed, moved, width, height, new FlowPoint(-minX, -minY), steps);
        }

        /// <summary>
        /// Spreads the problems along the ring, each taking the length its box needs where it lands, plus a gap before
        /// each domain. The need depends on where it lands, so it is worked out a few times, each from the places
        /// before. <paramref name="totalLength"/> is the length of ring they need in all, in pixels.
        /// </summary>
        static void AssignLeafAngles(List<Leaf> leaves, int domainCount, Ring ring, out float totalLength)
        {
            var gaps = domainCount > 1 ? domainCount : 0;
            for (var i = 0; i < leaves.Count; i++)
                leaves[i].Angle = ring.AngleAt((i + 0.5f) / leaves.Count);
            totalLength = 0f;
            for (var pass = 0; pass < 6; pass++)
            {
                foreach (var leaf in leaves)
                    leaf.Demand = Demand(ring, leaf.Angle, leaf.Size);
                totalLength = leaves.Sum(l => l.Demand) + gaps * DomainGap;
                var at = 0f;
                for (var i = 0; i < leaves.Count; i++)
                {
                    if (gaps > 0 && (i == 0 || leaves[i].Domain != leaves[i - 1].Domain))
                        at += DomainGap / 2f;
                    leaves[i].Angle = ring.AngleAt((at + leaves[i].Demand / 2f) / totalLength);
                    at += leaves[i].Demand;
                    if (gaps > 0 && (i == leaves.Count - 1 || leaves[i].Domain != leaves[i + 1].Domain))
                        at += DomainGap / 2f;
                }
            }
        }

        /// <summary>
        /// The length of ring a box needs so its neighbours clear it: along the sides boxes stack, so its height over
        /// how much the ring rises there; along the top and bottom they sit side by side, so its width over how much
        /// it runs across.
        /// </summary>
        static float Demand(Ring ring, float angle, FlowSize box)
        {
            var tangent = ring.Tangent(angle);
            return ring.SideOf(angle) is Side.Right or Side.Left
                ? (box.Height + Gap) / Math.Max(Math.Abs(tangent.Y), 0.3f)
                : (box.Width + Gap) / Math.Max(Math.Abs(tangent.X), 0.3f);
        }

        /// <summary>How far a box hanging from its ring point reaches outwards: its width on the sides, its height on the top and bottom.</summary>
        static float Extent(Ring ring, float angle, FlowSize box)
        {
            // The farthest corner of the hanging box, measured along the ray.
            var cos = (float)Math.Abs(Math.Cos(angle));
            var sin = (float)Math.Abs(Math.Sin(angle));
            return ring.SideOf(angle) is Side.Right or Side.Left
                ? box.Width * cos + box.Height / 2f * sin
                : box.Width / 2f * cos + box.Height * sin;
        }

        /// <summary>From a centred box's centre to its edge, along the ray at <paramref name="angle"/>.</summary>
        static float HalfAcross(float angle, FlowSize box)
        {
            var cos = Math.Abs(Math.Cos(angle));
            var sin = Math.Abs(Math.Sin(angle));
            var acrossX = cos < 1e-4 ? double.MaxValue : box.Width / 2.0 / cos;
            var acrossY = sin < 1e-4 ? double.MaxValue : box.Height / 2.0 / sin;
            return (float)Math.Min(acrossX, acrossY);
        }

        /// <summary>A box relative to its point: hanging outwards from it, or centred on it.</summary>
        static FlowRect Relative(Ring ring, float angle, FlowSize box, bool hanging) =>
            hanging ? Hanging(ring, angle, 0f, box) : Centered(new FlowPoint(0, 0), box);

        /// <summary>
        /// How far in along the ray at <paramref name="angle"/> the point of <paramref name="inner"/> must sit from the
        /// point of <paramref name="outer"/> (both boxes relative to their points) for the two to be
        /// <see cref="Gap"/> apart, across or along: whichever needs less.
        /// </summary>
        static float Clearance(float angle, FlowRect inner, FlowRect outer)
        {
            var cos = Math.Cos(angle);
            var sin = Math.Sin(angle);
            return Math.Min(Need(inner.X, inner.Right, outer.X, outer.Right, cos),
                Need(inner.Y, inner.Bottom, outer.Y, outer.Bottom, sin));

            // The inner box moves by -d × component on this axis.
            static float Need(float innerLow, float innerHigh, float outerLow, float outerHigh, double component)
            {
                if (Math.Abs(component) < 1e-4)
                    return innerHigh + Gap <= outerLow || innerLow >= outerHigh + Gap ? 0f : float.MaxValue;
                return component > 0
                    ? Math.Max(0f, (float)((innerHigh + Gap - outerLow) / component))
                    : Math.Max(0f, (float)((outerHigh + Gap - innerLow) / -component));
            }
        }

        static FlowPoint Polar(float angle, float radius) =>
            new FlowPoint(radius * (float)Math.Cos(angle), radius * (float)Math.Sin(angle));

        static FlowRect Centered(FlowPoint at, FlowSize box) =>
            new FlowRect(at.X - box.Width / 2f, at.Y - box.Height / 2f, box.Width, box.Height);

        /// <summary>A box hanging outwards from its point on a ring.</summary>
        static FlowRect Hanging(Ring ring, float angle, float radius, FlowSize box)
        {
            var at = Polar(angle, radius);
            switch (ring.SideOf(angle))
            {
                case Side.Right: return new FlowRect(at.X, at.Y - box.Height / 2f, box.Width, box.Height);
                case Side.Left: return new FlowRect(at.X - box.Width, at.Y - box.Height / 2f, box.Width, box.Height);
                case Side.Top: return new FlowRect(at.X - box.Width / 2f, at.Y - box.Height, box.Width, box.Height);
                default: return new FlowRect(at.X - box.Width / 2f, at.Y, box.Width, box.Height);
            }
        }

        enum Side { Right, Left, Top, Bottom }

        /// <summary>Where a hanging box meets its ring (inner) and where its children's edges leave it (outer).</summary>
        static FlowPoint Anchor(Ring ring, FlowRect box, float angle, bool hanging, bool inner)
        {
            if (!hanging)
                return new FlowPoint(box.CenterX, box.Y + box.Height / 2f);
            var midY = box.Y + box.Height / 2f;
            switch (ring.SideOf(angle))
            {
                case Side.Right: return new FlowPoint(inner ? box.X : box.Right, midY);
                case Side.Left: return new FlowPoint(inner ? box.Right : box.X, midY);
                case Side.Top: return new FlowPoint(box.CenterX, inner ? box.Bottom : box.Y);
                default: return new FlowPoint(box.CenterX, inner ? box.Y : box.Bottom);
            }
        }

        static RadialMapEdge Edge(Ring ring, string from, string to, RadialEdgeKind kind,
            Dictionary<string, FlowRect> nodes, float fromAngle, float toAngle, bool fromHanging, bool toHanging)
        {
            var start = Anchor(ring, nodes[from], fromAngle, fromHanging, inner: false);
            var end = Anchor(ring, nodes[to], toAngle, toHanging, inner: true);
            // A radial link: both control points halfway out between the ends, one at each end's angle, so the curve
            // leaves and arrives along the ray and never doubles back (the centre is at 0, 0 here).
            var middle = (Length(start) + Length(end)) / 2f;
            return new RadialMapEdge(from, to, kind, start, Polar(fromAngle, middle), Polar(toAngle, middle), end);
        }

        /// <summary>
        /// From the root to a domain: it leaves the root turned a little against the clockwise order and arrives along
        /// the domain's ray, so every one bends the same way, like the branches further out.
        /// </summary>
        static RadialMapEdge RootEdge(Branch domain, Dictionary<string, FlowRect> nodes)
        {
            var end = Anchor(null, nodes[domain.Id], domain.Angle, false, inner: true);
            var reach = Length(end);
            return new RadialMapEdge(RootId, domain.Id, RadialEdgeKind.Domain, new FlowPoint(0, 0),
                Polar(domain.Angle - RootSwirl, reach * 0.45f), Polar(domain.Angle, reach * 0.6f), end);
        }

        static float Length(FlowPoint p) => (float)Math.Sqrt(p.X * p.X + p.Y * p.Y);

        static bool AnyOverlap(Dictionary<string, FlowRect> nodes)
        {
            var rects = nodes.Values.ToArray();
            for (var i = 0; i < rects.Length; i++)
            for (var j = i + 1; j < rects.Length; j++)
                if (Inflate(rects[i]).Overlaps(rects[j]))
                    return true;
            return false;
        }

        /// <summary>A box with half the gap around it, so boxes that touch count as overlapping.</summary>
        static FlowRect Inflate(FlowRect r) =>
            new FlowRect(r.X - Gap / 2f, r.Y - Gap / 2f, r.Width + Gap, r.Height + Gap);

        static FlowPoint Shift(FlowPoint p, float minX, float minY) => new FlowPoint(p.X - minX, p.Y - minY);

        /// <summary>
        /// The outer ring's shape at scale 1: a superellipse |x / a|^n + |y|^n = 1 of aspect a, sampled along its length,
        /// so a share of its length gives an angle. Angles go clockwise from the top (screen y points down).
        /// </summary>
        sealed class Ring
        {
            const int Samples = 1440;
            const float Start = -(float)Math.PI / 2f;

            readonly float _aspect;
            readonly float[] _angles = new float[Samples + 1];
            readonly float[] _lengths = new float[Samples + 1];

            public Ring(float aspect)
            {
                _aspect = aspect;
                var previous = Point(Start);
                for (var i = 0; i <= Samples; i++)
                {
                    var angle = Start + 2f * (float)Math.PI * i / Samples;
                    var point = Point(angle);
                    _angles[i] = angle;
                    _lengths[i] = i == 0 ? 0f : _lengths[i - 1] + Distance(previous, point);
                    previous = point;
                }
                MinRadius = Math.Min(1f, aspect);
            }

            /// <summary>The ring's length at scale 1.</summary>
            public float Perimeter => _lengths[Samples];

            /// <summary>Its distance from the centre at its closest: the short half-axis.</summary>
            public float MinRadius { get; }

            /// <summary>The distance from the centre to the ring along the ray at <paramref name="angle"/>.</summary>
            public float Radius(float angle)
            {
                var c = Math.Abs(Math.Cos(angle)) / _aspect;
                var s = Math.Abs(Math.Sin(angle));
                return (float)(1.0 / Math.Pow(Math.Pow(c, Squareness) + Math.Pow(s, Squareness), 1.0 / Squareness));
            }

            FlowPoint Point(float angle) => Polar(angle, Radius(angle));

            /// <summary>The angle a share (0 to 1) of the way round the ring from the top.</summary>
            public float AngleAt(float share)
            {
                var target = Math.Max(0f, Math.Min(1f, share)) * Perimeter;
                var index = Array.BinarySearch(_lengths, target);
                if (index >= 0)
                    return _angles[index];
                index = ~index;
                if (index <= 0)
                    return _angles[0];
                if (index > Samples)
                    return _angles[Samples];
                var t = (target - _lengths[index - 1]) / Math.Max(1e-6f, _lengths[index] - _lengths[index - 1]);
                return _angles[index - 1] + t * (_angles[index] - _angles[index - 1]);
            }

            /// <summary>The ring's direction at <paramref name="angle"/>, as a unit vector.</summary>
            public FlowPoint Tangent(float angle)
            {
                var a = Point(angle - 0.002f);
                var b = Point(angle + 0.002f);
                var length = Math.Max(1e-6f, Distance(a, b));
                return new FlowPoint((b.X - a.X) / length, (b.Y - a.Y) / length);
            }

            /// <summary>Which way the ring faces at <paramref name="angle"/>: its outward normal's main direction.</summary>
            public Side SideOf(float angle)
            {
                var p = Point(angle);
                var nx = Math.Pow(Math.Abs(p.X) / _aspect, Squareness - 1) / _aspect;
                var ny = Math.Pow(Math.Abs(p.Y), Squareness - 1);
                if (nx >= ny)
                    return p.X >= 0 ? Side.Right : Side.Left;
                return p.Y < 0 ? Side.Top : Side.Bottom;
            }

            static float Distance(FlowPoint a, FlowPoint b) =>
                (float)Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        }

        /// <summary>The map as leaves (problems) and branches (capabilities, domains), in map order.</summary>
        sealed class Tree
        {
            public Tree(CapabilityMap map, Func<string, FlowSize> size)
            {
                foreach (var domain in map.Domains)
                {
                    var domainBranch = new Branch(DomainId(domain.Key), RootId, size(DomainId(domain.Key)));
                    for (var c = 0; c < domain.Capabilities.Count; c++)
                    {
                        var id = CapabilityId(domain.Key, c);
                        var capabilityBranch = new Branch(id, domainBranch.Id, size(id));
                        foreach (var problem in domain.Capabilities[c].Problems)
                        {
                            var leaf = new Leaf(ProblemId(problem.Key), id, Domains.Count, size(ProblemId(problem.Key)));
                            Leaves.Add(leaf);
                            capabilityBranch.Leaves.Add(leaf);
                            domainBranch.Leaves.Add(leaf);
                        }
                        Capabilities.Add(capabilityBranch);
                        domainBranch.Children.Add(capabilityBranch);
                    }
                    Domains.Add(domainBranch);
                }
            }

            public List<Leaf> Leaves { get; } = new List<Leaf>();
            public List<Branch> Capabilities { get; } = new List<Branch>();
            public List<Branch> Domains { get; } = new List<Branch>();
        }

        sealed class Leaf
        {
            public Leaf(string id, string parent, int domain, FlowSize size)
            {
                Id = id;
                Parent = parent;
                Domain = domain;
                Size = size;
            }

            public string Id { get; }
            public string Parent { get; }
            public int Domain { get; }
            public FlowSize Size { get; }
            public float Angle;
            public float Demand;
            public float Radius;
        }

        sealed class Branch
        {
            public Branch(string id, string parent, FlowSize size)
            {
                Id = id;
                Parent = parent;
                Size = size;
            }

            public string Id { get; }
            public string Parent { get; }
            public FlowSize Size { get; }
            public List<Leaf> Leaves { get; } = new List<Leaf>();

            /// <summary>A domain's capabilities; empty for a capability.</summary>
            public List<Branch> Children { get; } = new List<Branch>();

            public float Angle;
            public float Radius;

            /// <summary>How far inside the problems' ring it sits, along its ray.</summary>
            public float Inset;
        }
    }
}
