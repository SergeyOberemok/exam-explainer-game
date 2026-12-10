using System;
using System.Linq;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    /// <summary>The capability map's mastery, layers and domain panel (iteration 3).</summary>
    public class CapabilityMapLayersTests
    {
        // agents: a (5, principle P), b (3, principles P and Q) under one capability, c (2) under another;
        // tools: d (4, principle Q). Tools build on agents; a and d share a question.
        static CapabilityMap SampleMap() => new CapabilityMap("Claude", new[]
            {
                new CapabilityDomain("agents", "Agents", 0, 3, 9, new[]
                {
                    new MapCapability("Fix one", new[]
                    {
                        Problem("a", 5, "Principle P"), Problem("b", 3, "Principle P", "Principle Q"),
                    }),
                    new MapCapability("Fix two", new[] { Problem("c", 2) }),
                }),
                new CapabilityDomain("tools", "Tool use", 1, 1, 4, new[]
                {
                    new MapCapability("Fix three", new[] { Problem("d", 4, "Principle Q") }),
                }),
            },
            new[] { new DomainRelation("agents", "tools", "strict tools fix it") },
            new[]
            {
                new PrincipleLink("agents", "Principle Q", 1), new PrincipleLink("agents", "Principle P", 2),
                new PrincipleLink("tools", "Principle Q", 1),
            },
            new[] { new SharedProblems("a", "d", 1) });

        static MapProblem Problem(string key, int count, params string[] principles) =>
            new MapProblem(key, key.ToUpperInvariant(), 0, -1, count, principles);

        /// <summary>The sample map counted without the learned questions: a 2 left, b gone, c 2, d 1; tools 1.</summary>
        static CapabilityMap NewOnlyMap() => new CapabilityMap("Claude", new[]
        {
            new CapabilityDomain("agents", "Agents", 0, 2, 4, new[]
            {
                new MapCapability("Fix one", new[] { Problem("a", 2) }),
                new MapCapability("Fix two", new[] { Problem("c", 2) }),
            }),
            new CapabilityDomain("tools", "Tool use", 1, 1, 1, new[]
            {
                new MapCapability("Fix three", new[] { Problem("d", 1) }),
            }),
        });

        static MapProblem Find(CapabilityMap map, string key) => map.Problems.Single(p => p.Key == key);

        // ---------- mastery ----------

        [Test]
        public void Mastery_IsAllLessNew()
        {
            var map = SampleMap();
            var mastery = MapMastery.From(map, NewOnlyMap());

            Assert.IsTrue(mastery.IsKnown);
            Assert.AreEqual(3, mastery.LearnedOf(Find(map, "a")));
            Assert.AreEqual(0, mastery.LearnedOf(Find(map, "c")));
            Assert.AreEqual(3, mastery.LearnedOf(Find(map, "d")));
            Assert.AreEqual(5, mastery.LearnedOf(map.Domains[0]));
            Assert.AreEqual(3, mastery.LearnedOf(map.Domains[1]));
            Assert.AreEqual(0.75f, mastery.ShareOf(Find(map, "d")), 0.0001f);
        }

        [Test]
        public void Mastery_ProblemMissingFromNewOnly_IsWhollyLearned()
        {
            var map = SampleMap();
            var mastery = MapMastery.From(map, NewOnlyMap());

            Assert.AreEqual(3, mastery.LearnedOf(Find(map, "b")));
            Assert.IsTrue(mastery.IsMastered(Find(map, "b")));
            Assert.IsFalse(mastery.IsMastered(Find(map, "a")));
        }

        [Test]
        public void Mastery_DomainMissingFromNewOnly_IsWhollyLearned()
        {
            var map = SampleMap();
            var newOnly = new CapabilityMap("Claude", new[] { NewOnlyMap().Domains[0] });
            var mastery = MapMastery.From(map, newOnly);

            Assert.AreEqual(4, mastery.LearnedOf(map.Domains[1]));
            Assert.AreEqual(1f, mastery.ShareOf(map.Domains[1]));
        }

        [Test]
        public void Mastery_NewOnlyAboveAll_IsNothingLearned()
        {
            var map = SampleMap();
            var bigger = new CapabilityMap("Claude", new[]
            {
                new CapabilityDomain("agents", "Agents", 0, 1, 50, new[]
                {
                    new MapCapability("Fix one", new[] { Problem("a", 9) }),
                }),
            });
            var mastery = MapMastery.From(map, bigger);

            Assert.AreEqual(0, mastery.LearnedOf(Find(map, "a")));
            Assert.AreEqual(0, mastery.LearnedOf(map.Domains[0]));
        }

        [Test]
        public void Mastery_None_KnowsNothing()
        {
            var map = SampleMap();

            Assert.IsFalse(MapMastery.None.IsKnown);
            Assert.AreSame(MapMastery.None, MapMastery.From(map, null));
            Assert.AreEqual(0, MapMastery.None.LearnedOf(Find(map, "a")));
            Assert.IsFalse(MapMastery.None.IsMastered(Find(map, "a")));
        }

        [Test]
        public void Mastery_OfAProblemNotOnTheMap_IsZero()
        {
            var mastery = MapMastery.From(SampleMap(), NewOnlyMap());

            Assert.AreEqual(0, mastery.LearnedOf(Problem("zzz", 4)));
        }

        // ---------- layers ----------

        static RadialMapLayoutResult Layout(CapabilityMap map) =>
            RadialMapLayout.Compute(map, id => id == RadialMapLayout.RootId ? new FlowSize(120, 56)
                : id.StartsWith("d:") ? new FlowSize(170, 58)
                : id.StartsWith("c:") ? new FlowSize(170, 34) : new FlowSize(190, 40), true, 1.6f);

        static bool Inside(FlowRect rect, FlowPoint point) =>
            point.X > rect.X && point.X < rect.Right && point.Y > rect.Y && point.Y < rect.Bottom;

        [Test]
        public void Relations_RunFromSourceToTargetOutsideBothBoxes()
        {
            var map = SampleMap();
            var layout = Layout(map);
            var links = CapabilityMapLayers.Relations(map, layout, showLabels: true);

            Assert.AreEqual(1, links.Count);
            var link = links[0];
            Assert.AreEqual(RadialMapLayout.DomainId("agents"), link.From);
            Assert.AreEqual(RadialMapLayout.DomainId("tools"), link.To);
            Assert.IsTrue(link.HasArrow);
            Assert.AreEqual("strict tools fix it", link.Label);
            var source = layout.Nodes[link.From];
            var target = layout.Nodes[link.To];
            Assert.IsFalse(Inside(source, link.Start), "starts outside its source box");
            Assert.IsFalse(Inside(target, link.End), "ends outside its target box");
            // Close to the target: within the margin of its edge.
            var dx = Math.Max(Math.Max(target.X - link.End.X, link.End.X - target.Right), 0f);
            var dy = Math.Max(Math.Max(target.Y - link.End.Y, link.End.Y - target.Bottom), 0f);
            Assert.Less(Math.Sqrt(dx * dx + dy * dy), 6.0);
        }

        [Test]
        public void Relations_ArrowheadPointsIntoTheTarget()
        {
            var map = SampleMap();
            var layout = Layout(map);
            var link = CapabilityMapLayers.Relations(map, layout, true)[0];
            var target = layout.Nodes[link.To];
            var centre = new FlowPoint(target.CenterX, target.Y + target.Height / 2f);

            // The tip is nearer the target's centre than the arrowhead's back corners.
            float Distance(FlowPoint p) => (float)Math.Sqrt((p.X - centre.X) * (p.X - centre.X)
                                                            + (p.Y - centre.Y) * (p.Y - centre.Y));
            Assert.Less(Distance(link.End), Distance(link.ArrowLeft));
            Assert.Less(Distance(link.End), Distance(link.ArrowRight));
        }

        [Test]
        public void Relations_HideTheirLabelsWhileCapabilitiesAreHidden()
        {
            var map = SampleMap();

            var link = CapabilityMapLayers.Relations(map, Layout(map), showLabels: false).Single();

            Assert.AreEqual(string.Empty, link.Label);
        }

        [Test]
        public void Relations_SkipDomainsNotLaidOut()
        {
            var map = SampleMap();
            var other = new CapabilityMap("Claude", new[] { map.Domains[0] });

            Assert.IsEmpty(CapabilityMapLayers.Relations(map, Layout(other), true));
        }

        [Test]
        public void Shared_JoinsTheTwoProblemsWithTheirCount()
        {
            var map = SampleMap();
            var link = CapabilityMapLayers.Shared(map, Layout(map)).Single();

            Assert.AreEqual(RadialMapLayout.ProblemId("a"), link.From);
            Assert.AreEqual(RadialMapLayout.ProblemId("d"), link.To);
            Assert.AreEqual(MapLinkKind.Shared, link.Kind);
            Assert.IsFalse(link.HasArrow);
            Assert.AreEqual("1 shared", link.Label);
        }

        [Test]
        public void Principles_MostSharedFirstWithTheirProblems()
        {
            var principles = CapabilityMapLayers.Principles(SampleMap());

            Assert.AreEqual(new[] { "Principle P", "Principle Q" }, principles.Select(p => p.Title).ToArray());
            Assert.AreEqual(new[] { "a", "b" }, principles[0].ProblemKeys.ToArray());
            Assert.AreEqual(new[] { "b", "d" }, principles[1].ProblemKeys.ToArray());
        }

        [Test]
        public void PrinciplesLayer_OnlyWithCapabilitiesShown()
        {
            var all = MapLayers.Relations | MapLayers.Shared | MapLayers.Principles;

            Assert.IsFalse(CapabilityMapLayers.Allows(MapLayers.Principles, showCapabilities: false));
            Assert.IsTrue(CapabilityMapLayers.Allows(MapLayers.Relations | MapLayers.Shared, false));
            Assert.AreEqual(MapLayers.Relations | MapLayers.Shared, CapabilityMapLayers.Shown(all, false));
            Assert.AreEqual(all, CapabilityMapLayers.Shown(all, true));
        }

        // ---------- the domain panel ----------

        [Test]
        public void DomainDetails_HasCountsProblemsAndRelations()
        {
            var map = SampleMap();
            var details = DomainDetails.For(map, "tools", MapMastery.From(map, NewOnlyMap()), true);

            Assert.AreEqual("Tool use", details.Title);
            Assert.AreEqual(1, details.ProblemCount);
            Assert.AreEqual(4, details.QuestionCount);
            Assert.AreEqual(3, details.Learned);
            Assert.AreEqual("d", details.Problems.Single().Problem.Key);
            Assert.AreEqual(3, details.Problems.Single().Learned);
            Assert.AreEqual("Agents", details.BuildsOn.Single().Title);
            Assert.AreEqual("strict tools fix it", details.BuildsOn.Single().Label);
            Assert.IsEmpty(details.LeadsTo);
            Assert.AreEqual("Principle Q", details.Principles.Single().Principle);
        }

        [Test]
        public void DomainDetails_PrinciplesMostSharedFirst()
        {
            var details = DomainDetails.For(SampleMap(), "agents", null, true);

            Assert.AreEqual(new[] { "Principle P", "Principle Q" },
                details.Principles.Select(p => p.Principle).ToArray());
            Assert.AreEqual("Tool use", details.LeadsTo.Single().Title);
        }

        [Test]
        public void DomainDetails_WhileCapabilitiesAreHidden_NamesNoFix()
        {
            var details = DomainDetails.For(SampleMap(), "tools", null, showCapabilities: false);

            Assert.AreEqual(string.Empty, details.BuildsOn.Single().Label);
            Assert.AreEqual("Agents", details.BuildsOn.Single().Title);
            Assert.IsEmpty(details.Principles);
        }

        [Test]
        public void DomainDetails_WithoutMastery_LearnedIsUnknown()
        {
            var details = DomainDetails.For(SampleMap(), "agents", MapMastery.None, true);

            Assert.AreEqual(-1, details.Learned);
            Assert.IsTrue(details.Problems.All(p => p.Learned == -1));
            Assert.AreEqual(new[] { "a", "b", "c" }, details.Problems.Select(p => p.Problem.Key).ToArray());
        }

        [Test]
        public void DomainDetails_OfAnUnknownDomain_IsNull()
        {
            Assert.IsNull(DomainDetails.For(SampleMap(), "nope", null, true));
            Assert.IsNull(DomainDetails.For(null, "agents", null, true));
        }
    }
}
