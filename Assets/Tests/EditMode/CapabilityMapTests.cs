using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ExamCards.Exam.Api;
using NUnit.Framework;
using UnityEngine;
using FakeTransport = ExamCards.Exam.Tests.ApiQuestionServiceTests.FakeTransport;

namespace ExamCards.Exam.Tests
{
    public class CapabilityMapTests
    {
        const string Player = "0123456789abcdef0123456789abcdef";

        static T Run<T>(Task<T> task) => task.GetAwaiter().GetResult();

        static CapabilityMap ContractMap() => GameQuestionMapper.ToCapabilityMap(JsonUtility.FromJson<GameCapabilityMapDto>(
            File.ReadAllText(Path.Combine(Application.dataPath, "Tests", "EditMode", "Contract", "v2_capability_map.json"))));

        [Test]
        public void Contract_ReadsDomainsCapabilitiesAndProblems()
        {
            var map = ContractMap();

            Assert.AreEqual("Claude", map.Root);
            // The Messages API domain's only problem has no playable question, so the domain goes with it.
            var domain = map.Domains.Single();
            Assert.AreEqual("security", domain.Key);
            Assert.AreEqual("Security and data", domain.Title);
            Assert.AreEqual(1, domain.QuestionCount);
            var capability = domain.Capabilities.Single();
            Assert.AreEqual("API keys, workspaces and federation", capability.Title);
            var problem = capability.Problems.Single();
            Assert.AreEqual("api-keys-leak", problem.Key);
            Assert.AreEqual(3, problem.Colour);
            Assert.AreEqual(1, problem.Count);
            CollectionAssert.AreEqual(new[] { "Isolation comes from scoping" }, problem.Principles);
            // Its relation names a domain that is gone.
            CollectionAssert.IsEmpty(map.Relations);
            Assert.AreEqual("Isolation comes from scoping", map.Principles.Single().Principle);
        }

        [Test]
        public void Mapper_DropsWhatCannotBeShown()
        {
            var dto = new GameCapabilityMapDto
            {
                root = " ",
                domains = new[]
                {
                    new GameCapabilityDomainDto
                    {
                        key = "tools", title = "Tool use", order = 1, question_count = 9,
                        capabilities = new[]
                        {
                            new GameCapabilityDto
                            {
                                title = " Names ", problems = new[]
                                {
                                    new GameMapProblemDto { key = "b-problem", title = "B", order = 2, count = 3 },
                                    new GameMapProblemDto { key = "a-problem", title = "A", order = 1, count = 2, colour = 7 },
                                    new GameMapProblemDto { key = "Not A Key", title = "Bad", count = 1 },
                                    new GameMapProblemDto { key = "no-title", title = "", count = 1 },
                                },
                            },
                            new GameCapabilityDto { title = "Empty", problems = new GameMapProblemDto[0] },
                        },
                    },
                    new GameCapabilityDomainDto
                    {
                        key = "api", title = "Messages API", order = 0,
                        capabilities = new[]
                        {
                            new GameCapabilityDto
                            {
                                title = "Again", problems = new[]
                                {
                                    new GameMapProblemDto { key = "c-problem", title = "C", count = 1 },
                                    // Placed twice: kept where it came first (api comes first by order).
                                    new GameMapProblemDto { key = "a-problem", title = "A", count = 2 },
                                },
                            },
                        },
                    },
                },
                relations = new[]
                {
                    new GameDomainRelationDto { source = "api", target = "tools", label = "rides on" },
                    new GameDomainRelationDto { source = "api", target = "gone" },
                },
                shared = new[]
                {
                    new GameSharedProblemsDto { source = "a-problem", target = "b-problem", count = 1 },
                    new GameSharedProblemsDto { source = "a-problem", target = "no-title", count = 1 },
                },
            };

            var map = GameQuestionMapper.ToCapabilityMap(dto);

            Assert.AreEqual("Claude", map.Root);
            CollectionAssert.AreEqual(new[] { "api", "tools" }, map.Domains.Select(d => d.Key));
            CollectionAssert.AreEqual(new[] { "a-problem", "c-problem" },
                map.Domains[0].Capabilities.Single().Problems.Select(p => p.Key).OrderBy(k => k));
            var tools = map.Domains[1];
            Assert.AreEqual("Names", tools.Capabilities.Single().Title);
            CollectionAssert.AreEqual(new[] { "b-problem" }, tools.Capabilities.Single().Problems.Select(p => p.Key));
            Assert.AreEqual(1, tools.ProblemCount);
            Assert.AreEqual(-1, map.Problems.Single(p => p.Key == "c-problem").Colour);
            Assert.AreEqual("rides on", map.Relations.Single().Label);
            Assert.AreEqual(1, map.Shared.Count);
            Assert.AreEqual(3, map.ProblemCount);
        }

        [Test]
        public void Mapper_NullIsEmpty()
        {
            Assert.IsTrue(GameQuestionMapper.ToCapabilityMap(null).IsEmpty);
            Assert.IsTrue(GameQuestionMapper.ToCapabilityMap(new GameCapabilityMapDto()).IsEmpty);
        }

        [Test]
        public void Api_RequestsTheMapOfOneExam()
        {
            var transport = new FakeTransport().Reply(200, "{\"root\":\"Claude\",\"domains\":[]}");

            var map = Run(new ApiQuestionService("http://api.test/", 10, 7, transport, retryDelaySeconds: 0f,
                playerId: Player).GetCapabilityMapAsync(ExamKind.Developer, newOnly: true));

            Assert.IsTrue(map.IsEmpty);
            Assert.AreEqual("http://api.test/v2/game/capability-map?assessment_type=any&kind=developer&max_answers="
                + Question.MaxAnswers + $"&player_id={Player}&new_only=true", transport.Requests[0].Url);
        }

        [Test]
        public void Api_OlderBackendWithoutTheRoute_IsAnEmptyMap()
        {
            var transport = new FakeTransport().Reply(404, "{\"detail\":\"Not Found\"}");

            var map = Run(new ApiQuestionService("http://api.test/", 10, 7, transport, retryDelaySeconds: 0f)
                .GetCapabilityMapAsync(ExamKind.Architect));

            Assert.IsTrue(map.IsEmpty);
        }

        [Test]
        public void Mock_MapsItsSampleProblems()
        {
            var map = Run(new MockQuestionService(latencyMs: 0).GetCapabilityMapAsync(ExamKind.Architect));

            Assert.IsFalse(map.IsEmpty);
            Assert.IsTrue(map.Problems.All(p => p.Count > 0));
            Assert.AreEqual(map.ProblemCount, map.Problems.Select(p => p.Key).Distinct().Count());
        }

        [Test]
        public void Capabilities_ShowOnlyWhenNoBoardCanStillBePlayed()
        {
            Assert.IsTrue(CapabilityMapVisibility.ShowsCapabilities(boardUnfinished: false, hasResumableSave: false));
            Assert.IsFalse(CapabilityMapVisibility.ShowsCapabilities(boardUnfinished: true, hasResumableSave: false));
            Assert.IsFalse(CapabilityMapVisibility.ShowsCapabilities(boardUnfinished: false, hasResumableSave: true));
        }

        [Test]
        public void Palette_ClassOfAMapProblem_IsItsCrateColour()
        {
            Assert.AreEqual("crate__body--problem-7", BoardPalette.ClassOf(7, 2));
            Assert.AreEqual("crate__body--problem-2", BoardPalette.ClassOf(-1, 2));
            Assert.AreEqual("crate__body--problem-1", BoardPalette.ClassOf(129, 0));
        }
    }
}
