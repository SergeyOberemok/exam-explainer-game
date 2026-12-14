using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    public class RadialMapLayoutTests
    {
        /// <summary>
        /// A map the size of the real one: 13 domains of 1 to 11 problems (70 in all) under 56 capabilities,
        /// in the real map's order.
        /// </summary>
        static CapabilityMap FullSizeMap()
        {
            int[][] shape =
            {
                new[] { 1, 1, 1, 1, 3, 1, 2, 1 }, new[] { 1, 1, 1, 1 }, new[] { 1, 2, 1, 1, 2 },
                new[] { 1, 1, 1, 1, 1 }, new[] { 1, 1, 2 }, new[] { 1 }, new[] { 1, 2, 2, 1 },
                new[] { 1, 1, 1, 1, 1 }, new[] { 1, 1, 1 }, new[] { 1, 1, 1 }, new[] { 1, 2, 2, 2 },
                new[] { 1, 2, 2, 2, 1 }, new[] { 1, 1, 1, 1, 1, 1 },
            };
            var problem = 0;
            var domains = new List<CapabilityDomain>();
            for (var d = 0; d < shape.Length; d++)
            {
                var capabilities = shape[d].Select((count, c) => new MapCapability($"Capability {d}.{c} with a long name",
                    Enumerable.Range(0, count).Select(_ =>
                    {
                        problem++;
                        return new MapProblem($"problem-{problem}", $"Problem {problem} built the wrong way", problem,
                            problem, 5);
                    }).ToArray())).ToArray();
                domains.Add(new CapabilityDomain($"domain-{d}", $"Domain {d}", d,
                    capabilities.Sum(c => c.Problems.Count), 30, capabilities));
            }
            return new CapabilityMap("Claude", domains);
        }

        /// <summary>
        /// Sizes measured on the page at the Extra large font: fixed widths, capability titles wrapped to 1 to 4 lines and
        /// problem titles to 2 to 4.
        /// </summary>
        static FlowSize SizeOf(string id)
        {
            if (id == RadialMapLayout.RootId)
                return new FlowSize(141, 56);
            if (id.StartsWith("d:"))
                return new FlowSize(190, 86);
            if (id.StartsWith("c:"))
            {
                // "c:domain-3:2": the domain's and the capability's numbers vary the lines.
                var parts = id.Substring("c:domain-".Length).Split(':');
                return new FlowSize(170, 21 + 16 * ((int.Parse(parts[0]) + int.Parse(parts[1])) % 4));
            }
            var n = int.Parse(id.Substring("p:problem-".Length));
            return new FlowSize(210, 51 + 18 * (n % 3));
        }

        static FlowSize DotSize(string id) => id.StartsWith("c:") ? new FlowSize(10, 10) : SizeOf(id);

        [TestCase(true)]
        [TestCase(false)]
        public void FullSizeMap_HasNoOverlappingBoxes(bool showCapabilities)
        {
            var map = FullSizeMap();
            var result = RadialMapLayout.Compute(map, showCapabilities ? (Func<string, FlowSize>)SizeOf : DotSize,
                showCapabilities);

            Assert.AreEqual(1 + 13 + 56 + 70, result.Nodes.Count);
            var rects = result.Nodes.ToList();
            for (var i = 0; i < rects.Count; i++)
            for (var j = i + 1; j < rects.Count; j++)
                Assert.IsFalse(rects[i].Value.Overlaps(rects[j].Value), $"{rects[i].Key} overlaps {rects[j].Key}");
            Assert.Less(result.GrowSteps, 40, "the rings grew until nothing overlapped");
            Assert.IsTrue(result.Nodes.Values.All(r => r.X >= 0 && r.Y >= 0 && r.Right <= result.Width
                                                       && r.Bottom <= result.Height));
        }

        /// <summary>
        /// Any view shape: a capability on the same ray as its only problem keeps the same distance from it however far
        /// the rings grow, so its inset alone must clear the problem's box, also near a wide ring's corners, where a box
        /// hangs below or above while its ray is shallow.
        /// </summary>
        [Test]
        public void AnyViewShape_SettlesWithoutOverlaps([Values(true, false)] bool showCapabilities)
        {
            var map = FullSizeMap();
            Func<string, FlowSize> size = showCapabilities ? (Func<string, FlowSize>)SizeOf : DotSize;
            for (var aspect = 0.8f; aspect <= 3.2f; aspect += 0.04f)
            {
                var result = RadialMapLayout.Compute(map, size, showCapabilities, aspect);
                Assert.Less(result.GrowSteps, 40, $"aspect {aspect}: the rings grew until nothing overlapped");
                var rects = result.Nodes.ToList();
                for (var i = 0; i < rects.Count; i++)
                for (var j = i + 1; j < rects.Count; j++)
                    Assert.IsFalse(rects[i].Value.Overlaps(rects[j].Value),
                        $"aspect {aspect}: {rects[i].Key} overlaps {rects[j].Key}");
            }
        }

        /// <summary>The real map's shape that grew without end at a 2.32 view: wide boxes on a shallow ray.</summary>
        [Test]
        public void SingleProblemCapability_NearAWideRingsCorner_StaysClear()
        {
            var problems = Enumerable.Range(0, 40).Select(i => new MapProblem($"p{i}", $"Problem {i}", i, i, 3)).ToArray();
            var domains = Enumerable.Range(0, 10).Select(d => new CapabilityDomain($"d{d}", $"Domain {d}", d, 4, 12,
                Enumerable.Range(0, 4).Select(c => new MapCapability($"Capability {d}.{c}",
                    new[] { problems[d * 4 + c] })).ToArray())).ToArray();
            var map = new CapabilityMap("Claude", domains);
            FlowSize Size(string id) => id == RadialMapLayout.RootId ? new FlowSize(141, 56)
                : id.StartsWith("d:") ? new FlowSize(190, 74)
                : id.StartsWith("c:") ? new FlowSize(170, 54) : new FlowSize(210, 70);
            for (var aspect = 2.0f; aspect <= 2.7f; aspect += 0.02f)
                Assert.Less(RadialMapLayout.Compute(map, Size, true, aspect).GrowSteps, 40, $"aspect {aspect}");
        }

        [TestCase(2.1f)]
        [TestCase(1.3f)]
        public void WideView_MapTakesItsShape_WithoutOverlaps(float aspect)
        {
            var result = RadialMapLayout.Compute(FullSizeMap(), SizeOf, true, aspect);

            Assert.That(result.Width / result.Height, Is.EqualTo(aspect).Within(aspect * 0.1f));
            var rects = result.Nodes.Values.ToList();
            for (var i = 0; i < rects.Count; i++)
            for (var j = i + 1; j < rects.Count; j++)
                Assert.IsFalse(rects[i].Overlaps(rects[j]));
        }

        [Test]
        public void RootLinks_Bend()
        {
            var result = RadialMapLayout.Compute(FullSizeMap(), SizeOf, true, 2f);

            foreach (var edge in result.Edges.Where(e => e.Kind == RadialEdgeKind.Domain))
            {
                // The first control point is off the straight line from the root to the domain.
                var dx = edge.End.X - edge.Start.X;
                var dy = edge.End.Y - edge.Start.Y;
                var cross = dx * (edge.Control1.Y - edge.Start.Y) - dy * (edge.Control1.X - edge.Start.X);
                var distance = Math.Abs(cross) / Math.Sqrt(dx * dx + dy * dy);
                Assert.Greater(distance, 10.0, edge.To);
            }
        }

        [Test]
        public void Domain_SitsAtTheMeanAngleOfItsCapabilities()
        {
            var map = FullSizeMap();
            // Hidden capabilities are dots centred on their ray, so their centres give their angles.
            var result = RadialMapLayout.Compute(map, DotSize, false, 1.6f);

            double AngleOf(string id)
            {
                var r = result.Nodes[id];
                var angle = Math.Atan2(r.Y + r.Height / 2 - result.Center.Y, r.CenterX - result.Center.X);
                // Clockwise from the top, as the layout goes round.
                return angle < -Math.PI / 2 ? angle + 2 * Math.PI : angle;
            }

            foreach (var domain in map.Domains)
            {
                var mean = Enumerable.Range(0, domain.Capabilities.Count)
                    .Select(c => AngleOf(RadialMapLayout.CapabilityId(domain.Key, c))).Average();
                Assert.AreEqual(mean, AngleOf(RadialMapLayout.DomainId(domain.Key)), 0.01, domain.Key);
            }
        }

        [Test]
        public void FullSizeMap_IsReasonablySized()
        {
            var result = RadialMapLayout.Compute(FullSizeMap(), SizeOf);

            // Big enough to need zoom, small enough that a fit to a 1280 px screen is still legible.
            Assert.Less(result.Width, 4200f);
            Assert.Less(result.Height, 4200f);
        }

        [Test]
        public void Problems_GoRoundInMapOrder_FromTheTop()
        {
            var map = FullSizeMap();
            var result = RadialMapLayout.Compute(map, SizeOf);

            var angles = map.Problems.Select(p =>
            {
                var r = result.Nodes[RadialMapLayout.ProblemId(p.Key)];
                var x = r.CenterX - result.Center.X;
                var y = r.Y + r.Height / 2f - result.Center.Y;
                // Clockwise from the top, 0 to 2π.
                var angle = Math.Atan2(y, x) + Math.PI / 2;
                return angle < 0 ? angle + 2 * Math.PI : angle;
            }).ToList();
            for (var i = 1; i < angles.Count; i++)
                Assert.Greater(angles[i], angles[i - 1], $"problem {i} comes after problem {i - 1}");
        }

        [Test]
        public void Edges_LinkEveryNodeToItsParent()
        {
            var map = FullSizeMap();
            var result = RadialMapLayout.Compute(map, SizeOf);

            Assert.AreEqual(13 + 56 + 70, result.Edges.Count);
            Assert.AreEqual(13, result.Edges.Count(e => e.Kind == RadialEdgeKind.Domain && e.From == RadialMapLayout.RootId));
            foreach (var edge in result.Edges)
            {
                var to = result.Nodes[edge.To];
                Assert.That(edge.End.X, Is.InRange(to.X - 0.01f, to.Right + 0.01f), edge.To);
                Assert.That(edge.End.Y, Is.InRange(to.Y - 0.01f, to.Bottom + 0.01f), edge.To);
            }
        }

        [Test]
        public void SameMap_SameLayout()
        {
            var a = RadialMapLayout.Compute(FullSizeMap(), SizeOf);
            var b = RadialMapLayout.Compute(FullSizeMap(), SizeOf);

            CollectionAssert.AreEqual(a.Nodes.OrderBy(n => n.Key).Select(n => (n.Key, n.Value.X, n.Value.Y)),
                b.Nodes.OrderBy(n => n.Key).Select(n => (n.Key, n.Value.X, n.Value.Y)));
        }

        [Test]
        public void EmptyMap_IsJustTheRoot()
        {
            var result = RadialMapLayout.Compute(CapabilityMap.Empty, SizeOf);

            Assert.AreEqual(RadialMapLayout.RootId, result.Nodes.Single().Key);
            CollectionAssert.IsEmpty(result.Edges);
        }
    }
}
