using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam
{
    /// <summary>The capability map's optional layers, drawn over the tree without moving it.</summary>
    [Flags]
    public enum MapLayers
    {
        None = 0,

        /// <summary>Domain → domain dependencies: an arc from the domain built on to the one building on it.</summary>
        Relations = 1,

        /// <summary>Pairs of problems that list the same questions: a dashed chord with the count.</summary>
        Shared = 2,

        /// <summary>The principles problems rest on: a list that highlights a principle's problems.</summary>
        Principles = 4,
    }

    public enum MapLinkKind
    {
        Relation,
        Shared,
    }

    /// <summary>One link of a layer: a cubic curve between two boxes of the map, its arrowhead and its label.</summary>
    public readonly struct MapLink
    {
        public MapLink(string from, string to, MapLinkKind kind, FlowPoint start, FlowPoint control1,
            FlowPoint control2, FlowPoint end, FlowPoint arrowLeft, FlowPoint arrowRight, FlowPoint labelAt,
            string label)
        {
            From = from;
            To = to;
            Kind = kind;
            Start = start;
            Control1 = control1;
            Control2 = control2;
            End = end;
            ArrowLeft = arrowLeft;
            ArrowRight = arrowRight;
            LabelAt = labelAt;
            Label = label ?? string.Empty;
        }

        /// <summary>The layout ids of the boxes it joins (<see cref="RadialMapLayout.DomainId"/>, <c>ProblemId</c>).</summary>
        public string From { get; }

        public string To { get; }
        public MapLinkKind Kind { get; }
        public FlowPoint Start { get; }
        public FlowPoint Control1 { get; }
        public FlowPoint Control2 { get; }

        /// <summary>Where the curve meets the target box's edge: the arrow's tip for a relation.</summary>
        public FlowPoint End { get; }

        /// <summary>The arrowhead's back corners (a relation's; a shared link has none and draws none).</summary>
        public FlowPoint ArrowLeft { get; }

        public FlowPoint ArrowRight { get; }

        /// <summary>The curve's midpoint, where its label is centred.</summary>
        public FlowPoint LabelAt { get; }

        /// <summary>Empty when the label can't be shown (a relation's label names a fix while play is unsettled).</summary>
        public string Label { get; }

        public bool HasArrow => Kind == MapLinkKind.Relation;
    }

    /// <summary>A principle and the problems on the map that rest on it, in map order.</summary>
    public sealed class MapPrinciple
    {
        public MapPrinciple(string title, IReadOnlyList<string> problemKeys)
        {
            Title = title;
            ProblemKeys = problemKeys;
        }

        public string Title { get; }
        public IReadOnlyList<string> ProblemKeys { get; }
    }

    /// <summary>
    /// The geometry and data of the map's layers (<see cref="MapLayers"/>), computed from a finished
    /// <see cref="RadialMapLayout"/> without changing it.
    /// <para>
    /// The answer-key rule reaches the layers too. A principle names the fix of its problems ("Prompts suggest,
    /// mechanisms enforce"), and so can a relation's label ("strict tools give schema-valid input"). So while
    /// capabilities are hidden (<see cref="CapabilityMapVisibility"/>), the principles layer is unavailable
    /// (<see cref="Allows"/>) and relations are drawn without labels. Shared links and bare arcs name nothing.
    /// </para>
    /// </summary>
    public static class CapabilityMapLayers
    {
        public const float ArrowLength = 12f;
        public const float ArrowHalfWidth = 6f;

        /// <summary>How far the curve's control points are pulled from each end towards the centre of the map.</summary>
        const float RelationPull = 0.35f;

        const float SharedPull = 0.3f;

        /// <summary>The gap between a box's edge and the end of a link.</summary>
        const float EdgeMargin = 4f;

        /// <summary>Whether <paramref name="layer"/> may show: the principles only with capabilities shown.</summary>
        public static bool Allows(MapLayers layer, bool showCapabilities) =>
            showCapabilities || (layer & MapLayers.Principles) == 0;

        /// <summary>The layers of <paramref name="wanted"/> that may show.</summary>
        public static MapLayers Shown(MapLayers wanted, bool showCapabilities) =>
            showCapabilities ? wanted : wanted & ~MapLayers.Principles;

        /// <summary>
        /// An arc per relation between two domains placed in <paramref name="layout"/>, from the source (built on) to
        /// the target (building on it), with an arrowhead at the target. Labels only with <paramref name="showLabels"/>.
        /// </summary>
        public static IReadOnlyList<MapLink> Relations(CapabilityMap map, RadialMapLayoutResult layout, bool showLabels)
        {
            if (map == null || layout == null)
                return Array.Empty<MapLink>();
            var links = new List<MapLink>();
            var seen = new HashSet<(string, string)>();
            foreach (var relation in map.Relations)
            {
                if (!seen.Add((relation.Source, relation.Target)))
                    continue;
                var from = RadialMapLayout.DomainId(relation.Source);
                var to = RadialMapLayout.DomainId(relation.Target);
                if (Link(layout, from, to, MapLinkKind.Relation, RelationPull, showLabels ? relation.Label : null)
                    is { } link)
                    links.Add(link);
            }
            return links;
        }

        /// <summary>A dashed chord per pair of problems placed in <paramref name="layout"/> that share questions.</summary>
        public static IReadOnlyList<MapLink> Shared(CapabilityMap map, RadialMapLayoutResult layout)
        {
            if (map == null || layout == null)
                return Array.Empty<MapLink>();
            var links = new List<MapLink>();
            foreach (var shared in map.Shared)
            {
                var label = shared.Count == 1 ? "1 shared" : shared.Count + " shared";
                if (Link(layout, RadialMapLayout.ProblemId(shared.Source), RadialMapLayout.ProblemId(shared.Target),
                        MapLinkKind.Shared, SharedPull, label) is { } link)
                    links.Add(link);
            }
            return links;
        }

        /// <summary>
        /// The principles of the map's problems, the most shared first (then by title), each with its problems in map
        /// order. Only for when capabilities show (<see cref="Allows"/>): a principle names the fix.
        /// </summary>
        public static IReadOnlyList<MapPrinciple> Principles(CapabilityMap map)
        {
            if (map == null)
                return Array.Empty<MapPrinciple>();
            var byTitle = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var problem in map.Problems)
            {
                foreach (var principle in problem.Principles.Distinct())
                {
                    if (!byTitle.TryGetValue(principle, out var keys))
                        byTitle[principle] = keys = new List<string>();
                    keys.Add(problem.Key);
                }
            }
            return byTitle
                .OrderByDescending(entry => entry.Value.Count)
                .ThenBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
                .Select(entry => new MapPrinciple(entry.Key, entry.Value))
                .ToArray();
        }

        static MapLink? Link(RadialMapLayoutResult layout, string from, string to, MapLinkKind kind, float pull,
            string label)
        {
            if (from == to || !layout.Nodes.TryGetValue(from, out var a) || !layout.Nodes.TryGetValue(to, out var b))
                return null;
            var centre = layout.Center;
            var ac = Centre(a);
            var bc = Centre(b);
            var c1 = Lerp(ac, centre, pull);
            var c2 = Lerp(bc, centre, pull);
            var start = Exit(a, Direction(ac, c1, bc));
            var end = Exit(b, Direction(bc, c2, ac));

            // The arrow points along the curve's last stretch, into the target box.
            var along = Normalize(end.X - c2.X, end.Y - c2.Y, end.X - ac.X, end.Y - ac.Y);
            var back = new FlowPoint(end.X - along.X * ArrowLength, end.Y - along.Y * ArrowLength);
            var left = new FlowPoint(back.X - along.Y * ArrowHalfWidth, back.Y + along.X * ArrowHalfWidth);
            var right = new FlowPoint(back.X + along.Y * ArrowHalfWidth, back.Y - along.X * ArrowHalfWidth);

            var mid = new FlowPoint(
                0.125f * start.X + 0.375f * c1.X + 0.375f * c2.X + 0.125f * end.X,
                0.125f * start.Y + 0.375f * c1.Y + 0.375f * c2.Y + 0.125f * end.Y);
            return new MapLink(from, to, kind, start, c1, c2, end, left, right, mid, label);
        }

        static FlowPoint Centre(FlowRect rect) => new(rect.CenterX, rect.Y + rect.Height / 2f);

        static FlowPoint Lerp(FlowPoint a, FlowPoint b, float t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

        /// <summary>From <paramref name="from"/> towards <paramref name="towards"/>, or the other end when they meet.</summary>
        static FlowPoint Direction(FlowPoint from, FlowPoint towards, FlowPoint otherEnd) =>
            Normalize(towards.X - from.X, towards.Y - from.Y, otherEnd.X - from.X, otherEnd.Y - from.Y);

        /// <summary>The unit vector of (x, y), or of the fallback when (x, y) is too short, or straight down.</summary>
        static FlowPoint Normalize(float x, float y, float fallbackX, float fallbackY)
        {
            var length = MathF.Sqrt(x * x + y * y);
            if (length < 0.001f)
            {
                x = fallbackX;
                y = fallbackY;
                length = MathF.Sqrt(x * x + y * y);
                if (length < 0.001f)
                    return new FlowPoint(0f, 1f);
            }
            return new FlowPoint(x / length, y / length);
        }

        /// <summary>Where a ray from the box's centre along <paramref name="direction"/> leaves it, plus a margin.</summary>
        static FlowPoint Exit(FlowRect rect, FlowPoint direction)
        {
            var halfWidth = rect.Width / 2f;
            var halfHeight = rect.Height / 2f;
            var tx = MathF.Abs(direction.X) > 0.0001f ? halfWidth / MathF.Abs(direction.X) : float.MaxValue;
            var ty = MathF.Abs(direction.Y) > 0.0001f ? halfHeight / MathF.Abs(direction.Y) : float.MaxValue;
            var t = MathF.Min(tx, ty) + EdgeMargin;
            var centre = Centre(rect);
            return new FlowPoint(centre.X + direction.X * t, centre.Y + direction.Y * t);
        }
    }
}
