using System;
using System.Linq;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    /// <summary>Picking problems and domains on the capability map, and the board the pick makes.</summary>
    public class MapSelectionTests
    {
        // agents: a (5), b (3) under one capability, c (2) under another; tools: d (4) alone.
        static CapabilityMap SampleMap() => new CapabilityMap("Claude", new[]
        {
            new CapabilityDomain("agents", "Agents", 0, 3, 8, new[]
            {
                new MapCapability("Fix one", new[] { Problem("a", "Alpha", 5), Problem("b", "Beta", 3) }),
                new MapCapability("Fix two", new[] { Problem("c", "Gamma", 2) }),
            }),
            new CapabilityDomain("tools", "Tool use", 1, 1, 4, new[]
            {
                new MapCapability("Fix three", new[] { Problem("d", "Delta", 4) }),
            }),
        });

        static MapProblem Problem(string key, string title, int count) => new MapProblem(key, title, 0, -1, count);

        static MapSelection Selection()
        {
            var selection = new MapSelection();
            selection.Bind(SampleMap());
            return selection;
        }

        [Test]
        public void NothingPicked_MakesNoBoard()
        {
            var selection = Selection();

            Assert.IsTrue(selection.IsEmpty);
            Assert.IsNull(selection.ToRequest(24, BoardMode.Classic, ExamKind.Architect, false));
        }

        [Test]
        public void TheDefaultChoices_MakeAStoryBoardOfEveryCrate()
        {
            var selection = Selection();
            selection.ToggleDomain("agents");

            var story = BoardRequest.StoryByDefault;
            var request = selection.ToRequest(BoardRequest.AllQuestions, BoardMode.Classic,
                ExamKind.Architect, false, story);

            Assert.AreEqual(BoardFilter.Domain, request.Filter);
            Assert.IsTrue(request.IsStory);
        }

        [Test]
        public void AProblemToggles_AndAnUnknownOneIsRefused()
        {
            var selection = Selection();

            Assert.IsTrue(selection.ToggleProblem("b"));
            Assert.IsTrue(selection.IsSelected("b"));
            Assert.IsTrue(selection.ToggleProblem("b"));
            Assert.IsFalse(selection.IsSelected("b"));
            Assert.IsFalse(selection.ToggleProblem("nope"));
            Assert.IsTrue(selection.IsEmpty);
        }

        [Test]
        public void ADomain_PicksAllItsProblems_ThenDropsThem()
        {
            var selection = Selection();
            selection.ToggleProblem("a");
            Assert.IsTrue(selection.IsDomainPartlySelected("agents"));

            selection.ToggleDomain("agents");

            CollectionAssert.AreEqual(new[] { "a", "b", "c" }, selection.Problems.Select(p => p.Key));
            Assert.IsTrue(selection.IsDomainSelected("agents"));
            Assert.IsFalse(selection.IsDomainPartlySelected("agents"));
            selection.ToggleDomain("agents");
            Assert.IsTrue(selection.IsEmpty);
            Assert.IsFalse(selection.ToggleDomain("nope"));
        }

        [Test]
        public void OneProblem_IsAProblemBoard_WithItsExactCount()
        {
            var selection = Selection();
            selection.ToggleProblem("b");

            var request = selection.ToRequest(12, BoardMode.Explore, ExamKind.Developer, newOnly: true);

            Assert.AreEqual(BoardFilter.Problem, request.Filter);
            Assert.AreEqual("b", request.Value);
            Assert.AreEqual("Beta", request.Title);
            Assert.AreEqual(12, request.Count);
            Assert.AreEqual(BoardMode.Explore, request.Mode);
            Assert.AreEqual(ExamKind.Developer, request.Kind);
            Assert.IsTrue(request.NewOnly);
            Assert.AreEqual("3 questions", selection.DescribeCount(newOnly: false));
            // Learned questions are left out, so the count is only a bound then.
            Assert.AreEqual("up to 3 questions", selection.DescribeCount(newOnly: true));
        }

        [Test]
        public void AWholeDomain_IsADomainBoard_WithItsExactCount()
        {
            var selection = Selection();
            selection.ToggleDomain("agents");

            var request = selection.ToRequest(24, BoardMode.Classic, ExamKind.Architect, false);

            Assert.AreEqual(BoardFilter.Domain, request.Filter);
            Assert.AreEqual("agents", request.Value);
            Assert.AreEqual("Domain: Agents", request.Describe());
            // The domain's own count (problems share questions), not 5 + 3 + 2.
            Assert.AreEqual(8, selection.QuestionCount);
            Assert.AreEqual("8 questions", selection.DescribeCount(false));
        }

        [Test]
        public void ADomainOfOneProblem_StaysAProblemBoard()
        {
            var selection = Selection();
            selection.ToggleDomain("tools");

            Assert.AreEqual(BoardFilter.Problem, selection.ToRequest(24, BoardMode.Classic, ExamKind.Architect, false).Filter);
        }

        [Test]
        public void SeveralProblems_AreAProblemsBoard_UpToTheirSum()
        {
            var selection = Selection();
            selection.ToggleProblem("d");
            selection.ToggleProblem("a");
            selection.ToggleProblem("c");

            var request = selection.ToRequest(48, BoardMode.Classic, ExamKind.Architect, false);

            Assert.AreEqual(BoardFilter.Problems, request.Filter);
            // In map order, whatever order they were picked in.
            Assert.AreEqual("a,c,d", request.Value);
            CollectionAssert.AreEqual(new[] { "a", "c", "d" }, request.ProblemKeys);
            Assert.AreEqual("Problems: Alpha, Gamma +1", request.Describe());
            Assert.IsFalse(selection.IsQuestionCountExact);
            Assert.AreEqual("up to 11 questions", selection.DescribeCount(false));
        }

        [TestCase(new[] { "b" }, BoardFilter.Problem)]
        [TestCase(new[] { "a", "c" }, BoardFilter.Problems)]
        public void AStoryPickWithinOneDomain_NamesTheDomain(string[] picks, BoardFilter filter)
        {
            var selection = Selection();
            foreach (var key in picks)
                selection.ToggleProblem(key);

            var story = selection.ToRequest(0, BoardMode.Classic, ExamKind.Developer, false, story: true);
            var free = selection.ToRequest(0, BoardMode.Classic, ExamKind.Developer, false);

            Assert.AreEqual("agents", selection.CommonDomain.Key);
            Assert.AreEqual((filter, "agents"), (story.Filter, story.Domain));
            Assert.AreEqual(string.Join(",", picks), story.Value, "the pick stays what the board holds");
            // A free board isn't narrowed by its problems: with the domain it would hold all of it.
            Assert.AreEqual((filter, ""), (free.Filter, free.Domain));
        }

        [Test]
        public void APickAcrossDomains_NamesNoDomain()
        {
            var selection = Selection();
            Assert.IsNull(selection.CommonDomain);
            selection.ToggleProblem("a");
            selection.ToggleProblem("d");

            Assert.IsNull(selection.CommonDomain);
            Assert.AreEqual("", selection.ToRequest(0, BoardMode.Classic, ExamKind.Developer, false, story: true).Domain);
        }

        [Test]
        public void ADomainsOnlyProblem_NamesItsDomain()
        {
            var selection = Selection();
            selection.ToggleDomain("tools");

            Assert.AreEqual("tools", selection.ToRequest(0, BoardMode.Classic, ExamKind.Developer, false, story: true).Domain);
        }

        [Test]
        public void NeverNamesACapability()
        {
            var selection = Selection();
            selection.ToggleDomain("agents");
            selection.ToggleProblem("d");

            var request = selection.ToRequest(24, BoardMode.Classic, ExamKind.Architect, false);

            StringAssert.DoesNotContain("Fix", request.Describe());
        }

        [Test]
        public void BindingAgain_KeepsWhatTheMapStillHas()
        {
            var selection = Selection();
            selection.ToggleProblem("a");
            selection.ToggleProblem("d");

            selection.Bind(new CapabilityMap("Claude", new[]
            {
                new CapabilityDomain("agents", "Agents", 0, 1, 5, new[]
                {
                    new MapCapability("Fix one", new[] { Problem("a", "Alpha", 5) }),
                }),
            }));

            CollectionAssert.AreEqual(new[] { "a" }, selection.Problems.Select(p => p.Key));
            selection.Bind(null);
            Assert.IsTrue(selection.IsEmpty);
        }

        // ---------- the request ----------

        [Test]
        public void ProblemsRequest_KeepsEachKeyOnce_AndSurvivesSaving()
        {
            var request = new BoardRequest(BoardFilter.Problems, " b ,a,,b", 24, "Beta, Alpha", BoardMode.Explore,
                ExamKind.Developer, newOnly: true);

            var loaded = BoardRequest.TryParse(request.Serialize());

            Assert.AreEqual(BoardFilter.Problems, loaded.Filter);
            Assert.AreEqual("b,a", loaded.Value);
            CollectionAssert.AreEqual(new[] { "b", "a" }, loaded.ProblemKeys);
            Assert.AreEqual("Developer · Problems: Beta, Alpha · New only · Exploration", loaded.Describe());
            Assert.Throws<ArgumentException>(() => new BoardRequest(BoardFilter.Problems, " , ", 12));
        }

        [Test]
        public void DomainRequest_SurvivesSaving()
        {
            var loaded = BoardRequest.TryParse(new BoardRequest(BoardFilter.Domain, "tools", 12, "Tool use").Serialize());

            Assert.AreEqual(BoardFilter.Domain, loaded.Filter);
            Assert.AreEqual("tools", loaded.Value);
            Assert.AreEqual("Domain: Tool use", loaded.Describe());
            CollectionAssert.IsEmpty(loaded.ProblemKeys);
        }

        [Test]
        public void TheFiltersKeepTheirNumbers()
        {
            // Saved boards hold the number: the map's filters came last.
            Assert.AreEqual(5, (int)BoardFilter.Tag);
            Assert.AreEqual(6, (int)BoardFilter.Problems);
            Assert.AreEqual(7, (int)BoardFilter.Domain);
        }

        // ---------- the mock ----------

        static T Run<T>(System.Threading.Tasks.Task<T> task) => task.GetAwaiter().GetResult();

        [Test]
        public void Mock_PlaysAPickOfProblems_AndADomain()
        {
            var service = new MockQuestionService(latencyMs: 0);
            var map = Run(service.GetCapabilityMapAsync(ExamKind.Architect));
            var selection = new MapSelection();
            selection.Bind(map);
            foreach (var problem in map.Problems)
                selection.ToggleProblem(problem.Key);

            var all = selection.ToRequest(BoardRequest.AllQuestions, BoardMode.Classic, ExamKind.Architect, false);
            var run = Run(BoardRun.LoadAsync(Run(service.StartRoundAsync(all)), all.Target));
            var expected = map.Problems.Sum(p => p.Count);
            Assert.LessOrEqual(run.Count, expected);
            Assert.IsTrue(run.Questions.All(q => q.Problems.Any(p => selection.IsSelected(p.Key))));

            var domain = map.Domains[0];
            var board = new BoardRequest(BoardFilter.Domain, domain.Key, BoardRequest.AllQuestions, domain.Title);
            var domainRun = Run(BoardRun.LoadAsync(Run(service.StartRoundAsync(board)), board.Target));
            var keys = domain.Capabilities.SelectMany(c => c.Problems).Select(p => p.Key).ToArray();
            Assert.AreEqual(domain.QuestionCount, domainRun.Count);
            Assert.IsTrue(domainRun.Questions.All(q => q.Problems.Any(p => keys.Contains(p.Key))));
        }
    }
}
