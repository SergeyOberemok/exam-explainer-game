using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExamCards.Exam.Api;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    public class ApiQuestionServiceTests
    {
        const string BaseUrl = "http://api.test/";

        // The fake transport completes immediately, so these never block.
        static T Run<T>(Task<T> task) => task.GetAwaiter().GetResult();

        static void Run(Task task) => task.GetAwaiter().GetResult();

        /// <summary>
        /// A round request as JsonUtility writes it: every filter, empty for "any", the exam (empty for both) and the
        /// most answers the game lays out, and the board's size (the count unless given; 0 for a round of no board).
        /// </summary>
        static string RoundBody(int count, string section = "", string objective = "", string scenario = "",
            string problem = "", string tag = "", string kind = "", string player = "", bool newOnly = false,
            string problems = "", string domain = "", int boardSize = -1, bool story = false) =>
            $"{{\"count\":{count},\"section\":\"{section}\",\"objective\":\"{objective}\",\"scenario\":\"{scenario}\","
            + $"\"ordered\":{(story ? "true" : "false")},\"walk\":\"{(story ? "route" : "")}\","
            + $"\"problem\":\"{problem}\",\"problems\":[{problems}],\"domain\":\"{domain}\","
            + $"\"tag\":\"{tag}\",\"assessment_type\":\"any\",\"kind\":\"{kind}\","
            + $"\"max_answers\":{Question.MaxAnswers},\"empty\":false,\"player_id\":\"{player}\","
            + $"\"new_only\":{(newOnly ? "true" : "false")},\"board_size\":{(boardSize < 0 ? count : boardSize)},"
            // A story walk of a whole domain asks for its campaign.
            + $"\"campaign\":{(story && domain.Length > 0 ? "true" : "false")},"
            // Every round asks for help before answering.
            + "\"guide\":true}";

        const string Player = "0123456789abcdef0123456789abcdef";

        static ApiQuestionService MakeService(FakeTransport transport, int count = 10, string playerId = null) =>
            new ApiQuestionService(BaseUrl, count, timeoutSeconds: 7, transport, retryDelaySeconds: 0f,
                playerId: playerId);

        [Test]
        public void StartRound_PostsTheCount_AndBuildsTheRound()
        {
            var transport = new FakeTransport().Reply(201, GameQuestionMapperTests.RoundJson);

            var round = Run(MakeService(transport, count: 3).StartRoundAsync());

            var request = transport.Requests[0];
            Assert.AreEqual("POST", request.Method);
            Assert.AreEqual("http://api.test/v2/game/rounds", request.Url);
            Assert.AreEqual(RoundBody(3, boardSize: 0), request.Body);
            Assert.AreEqual(7, request.TimeoutSeconds);
            Assert.AreEqual(2, round.Questions.Count);
            Assert.AreEqual(2, round.FiftyFiftyCharges);
            Assert.AreEqual("Team", round.Questions[0].Cast[0].Name);
        }

        [TestCase(BoardMode.Classic)]
        [TestCase(BoardMode.Explore)]
        public void StartRound_AsksForGuides_InEveryMode(BoardMode mode)
        {
            var transport = new FakeTransport().Reply(201, GameQuestionMapperTests.RoundJson)
                .Reply(201, "{\"round_id\":\"6b1c38fe4d57ee71a269ef80\",\"items\":[],\"total\":0,\"fifty_fifty_charges\":3}");
            var service = MakeService(transport);

            Run(service.StartRoundAsync(new BoardRequest(BoardFilter.All, "", 3, mode: mode)));
            Run(service.StartRoundAsync(BoardRequest.Freeflow(mode)));

            Assert.AreEqual(RoundBody(3, kind: "architect"), transport.Requests[0].Body);
            StringAssert.Contains("\"guide\":true", transport.Requests[1].Body);
        }

        [Test]
        public void StartRound_ClampsTheCount()
        {
            var transport = new FakeTransport().Reply(201, GameQuestionMapperTests.RoundJson);

            Run(MakeService(transport, count: 500).StartRoundAsync());

            Assert.AreEqual(RoundBody(ExamApiSettings.MaxQuestionCount, boardSize: 0), transport.Requests[0].Body);
        }

        [TestCase(BoardFilter.Problem, "", "", "", "a-problem", "")]
        [TestCase(BoardFilter.Chapter, "", "", "a-problem", "", "")]
        [TestCase(BoardFilter.Objective, "", "a-problem", "", "", "")]
        [TestCase(BoardFilter.Section, "a-problem", "", "", "", "")]
        [TestCase(BoardFilter.Tag, "", "", "", "", "a-problem")]
        public void StartBoardRound_SendsItsFilter(BoardFilter filter, string section, string objective,
            string scenario, string problem, string tag)
        {
            var transport = new FakeTransport().Reply(201, GameQuestionMapperTests.RoundJson);

            Run(MakeService(transport).StartRoundAsync(new BoardRequest(filter, "a-problem", 24)));

            Assert.AreEqual(RoundBody(24, section, objective, scenario, problem, tag, "architect"),
                transport.Requests[0].Body);
        }

        [Test]
        public void StartBoardRound_SendsSeveralProblems_AsAList()
        {
            var transport = new FakeTransport().Reply(201, GameQuestionMapperTests.RoundJson);

            Run(MakeService(transport).StartRoundAsync(
                new BoardRequest(BoardFilter.Problems, "p-one, p-two,p-one", 24, "P one, P two")));

            Assert.AreEqual(RoundBody(24, kind: "architect", problems: "\"p-one\",\"p-two\""), transport.Requests[0].Body);
        }

        [Test]
        public void StartBoardRound_StoryPath_AsksForARouteWalk_AndKeepsEachCardsStation()
        {
            var transport = new FakeTransport().Reply(201, GameQuestionMapperTests.RoundJson);

            var round = Run(MakeService(transport).StartRoundAsync(
                new BoardRequest(BoardFilter.Domain, "tools", 12, "Tool use", story: true)));

            Assert.AreEqual(RoundBody(12, kind: "architect", domain: "tools", story: true), transport.Requests[0].Body);
            Assert.AreEqual(0, round.Walk.Count, "a round without a walk names no station");
        }

        [Test]
        public void StartBoardRound_StoryOfProblemsOfOneDomain_SendsTheDomainToo_ForItsCampaign()
        {
            var transport = new FakeTransport()
                .Reply(201, GameQuestionMapperTests.RoundJson).Reply(201, GameQuestionMapperTests.RoundJson);
            var service = MakeService(transport);

            Run(service.StartRoundAsync(
                new BoardRequest(BoardFilter.Problems, "p-one,p-two", 24, "P", story: true, domain: "tools")));
            Run(service.StartRoundAsync(
                new BoardRequest(BoardFilter.Problem, "p-one", 24, "P", story: true, domain: "tools")));

            Assert.AreEqual(RoundBody(24, kind: "architect", problems: "\"p-one\",\"p-two\"", domain: "tools", story: true),
                transport.Requests[0].Body);
            Assert.AreEqual(RoundBody(24, kind: "architect", problem: "p-one", domain: "tools", story: true),
                transport.Requests[1].Body);
        }

        [TestCase(true, null)]
        [TestCase(false, "tools")]
        public void StartBoardRound_ProblemsOfSeveralDomains_OrAFreeBoard_SendNoDomain(bool story, string domain)
        {
            var transport = new FakeTransport().Reply(201, GameQuestionMapperTests.RoundJson);

            Run(MakeService(transport).StartRoundAsync(
                new BoardRequest(BoardFilter.Problems, "p-one,p-two", 24, "P", story: story, domain: domain)));

            // `campaign` is false in both bodies: with it off, a domain would add all of its questions.
            Assert.AreEqual(RoundBody(24, kind: "architect", problems: "\"p-one\",\"p-two\"", story: story),
                transport.Requests[0].Body);
        }

        [Test]
        public void StartBoardRound_SendsAMapDomain()
        {
            var transport = new FakeTransport().Reply(201, GameQuestionMapperTests.RoundJson);

            Run(MakeService(transport).StartRoundAsync(new BoardRequest(BoardFilter.Domain, "tools", 12, "Tool use")));

            Assert.AreEqual(RoundBody(12, kind: "architect", domain: "tools"), transport.Requests[0].Body);
        }

        [Test]
        public void StartBoardRound_SendsItsExam()
        {
            var transport = new FakeTransport().Reply(201, GameQuestionMapperTests.RoundJson);

            Run(MakeService(transport).StartRoundAsync(BoardRequest.All(12, kind: ExamKind.Developer)));

            Assert.AreEqual(RoundBody(12, kind: "developer"), transport.Requests[0].Body);
        }

        [Test]
        public void StartBoardRound_SendsThePlayer_AndNewOnly()
        {
            var transport = new FakeTransport()
                .Reply(201, GameQuestionMapperTests.RoundJson)
                .Reply(201, GameQuestionMapperTests.RoundJson);
            var service = MakeService(transport, playerId: Player);

            Run(service.StartRoundAsync(BoardRequest.All(12, newOnly: true)));
            Run(service.StartRoundAsync(BoardRequest.All(12)));

            Assert.AreEqual(RoundBody(12, kind: "architect", player: Player, newOnly: true), transport.Requests[0].Body);
            Assert.AreEqual(RoundBody(12, kind: "architect", player: Player), transport.Requests[1].Body);
        }

        [Test]
        public void StartBoardRound_WithoutAPlayer_IsNeverNewOnly()
        {
            var transport = new FakeTransport().Reply(201, GameQuestionMapperTests.RoundJson);

            Run(MakeService(transport, playerId: "not valid").StartRoundAsync(BoardRequest.All(12, newOnly: true)));

            Assert.AreEqual(RoundBody(12, kind: "architect"), transport.Requests[0].Body);
        }

        [Test]
        public void BoardOptions_NewOnly_CountsWithoutWhatThePlayerLearned()
        {
            var transport = new FakeTransport();
            for (var i = 0; i < 5; i++)
                transport.Reply(200, "{\"items\":[]}");

            Run(MakeService(transport, playerId: Player).GetBoardOptionsAsync(ExamKind.Architect, newOnly: true));

            StringAssert.EndsWith($"&player_id={Player}&new_only=true", transport.Requests[0].Url);
        }

        [Test]
        public void Learned_ReadsTheCounts_AndResetsOneExam()
        {
            var transport = new FakeTransport()
                .Reply(200, "{\"total\":5,\"architect\":3,\"developer\":2}")
                .Reply(200, "{\"total\":3,\"architect\":3,\"developer\":0}");
            var service = MakeService(transport, playerId: Player);

            var counts = Run(service.GetCountsAsync());
            var after = Run(service.ResetAsync(ExamKind.Developer));

            Assert.AreEqual($"http://api.test/v2/game/players/{Player}/learned", transport.Requests[0].Url);
            Assert.AreEqual((3, 2, 5), (counts.Architect, counts.Developer, counts.Total));
            Assert.AreEqual("POST", transport.Requests[1].Method);
            Assert.AreEqual($"http://api.test/v2/game/players/{Player}/learned/reset", transport.Requests[1].Url);
            Assert.AreEqual("{\"kind\":\"developer\"}", transport.Requests[1].Body);
            Assert.AreEqual(0, after.Developer);
        }

        [Test]
        public void BoardSaves_ArePutListedAndDropped_UnderThePlayer()
        {
            var transport = new FakeTransport()
                .Reply(200, "{\"round_id\":\"r1\",\"saved_at\":\"2026-12-18T10:00:00.000Z\"}")
                .Reply(200, "{\"items\":[{\"round_id\":\"r1\",\"saved_at\":\"x\",\"progress\":\"{\\\"roundId\\\":\\\"r1\\\"}\"},"
                    + "{\"round_id\":\"r2\",\"saved_at\":\"x\",\"progress\":\"\"}]}")
                .Reply(204, "")
                .Reply(404, "{\"detail\":\"gone\",\"code\":\"round_not_found\"}");
            var service = MakeService(transport, playerId: Player);

            Run(service.SaveAsync("r1", "{\"roundId\":\"r1\"}"));
            var saves = Run(service.LoadSavesAsync());
            Run(service.ForgetAsync("r1"));
            // A round the server no longer has has nothing to drop.
            Run(service.ForgetAsync("r2"));

            Assert.AreEqual(("PUT", "http://api.test/v2/game/rounds/r1/device"),
                (transport.Requests[0].Method, transport.Requests[0].Url));
            Assert.AreEqual("{\"progress\":\"{\\\"roundId\\\":\\\"r1\\\"}\"}", transport.Requests[0].Body);
            Assert.AreEqual($"http://api.test/v2/game/players/{Player}/rounds?limit={BoardProgressStore.MaxSaves}",
                transport.Requests[1].Url);
            CollectionAssert.AreEqual(new[] { "{\"roundId\":\"r1\"}" }, saves);
            Assert.AreEqual(("DELETE", "http://api.test/v2/game/rounds/r1/device"),
                (transport.Requests[2].Method, transport.Requests[2].Url));
            Assert.AreEqual(4, transport.Requests.Count);
        }

        [Test]
        public void Flag_SendsThePlayerTheStateAndTheNote()
        {
            var transport = new FakeTransport().Reply(200, "{\"question_id\":\"q1\",\"state\":\"needs_update\"}");
            var service = MakeService(transport, playerId: Player);

            Run(service.FlagAsync("q1", FlagState.NeedsUpdate, " outdated "));

            Assert.AreEqual(("PUT", "http://api.test/v2/game/questions/q1/flag"),
                (transport.Requests[0].Method, transport.Requests[0].Url));
            Assert.AreEqual($"{{\"player_id\":\"{Player}\",\"state\":\"needs_update\",\"note\":\"outdated\"}}",
                transport.Requests[0].Body);
            Assert.IsFalse(MakeService(new FakeTransport()).CanFlag);
        }

        [Test]
        public void BoardSaves_WithoutAPlayer_SendNothing()
        {
            var transport = new FakeTransport();
            var service = MakeService(transport);

            Assert.IsFalse(service.CanSyncSaves);
            Run(service.SaveAsync("r1", "{}"));
            Run(service.ForgetAsync("r1"));
            Assert.IsEmpty(Run(service.LoadSavesAsync()));
            Assert.IsEmpty(transport.Requests);
        }

        [Test]
        public void Learned_WithoutAPlayer_Throws()
        {
            var service = MakeService(new FakeTransport());

            Assert.IsFalse(service.CanLearn);
            Assert.IsTrue(MakeService(new FakeTransport(), playerId: Player).CanLearn);
            Assert.Throws<InvalidOperationException>(() => Run(service.GetCountsAsync()));
        }

        [TestCase("{\"chapters\":[{\"key\":\"front-desk\",\"title\":\"Front Desk\",\"count\":4}],\"total\":0}", 0)]
        [TestCase("{\"chapters\":[{\"key\":\"front-desk\",\"title\":\"Front Desk\",\"count\":4}],\"total\":9}", 9)]
        [TestCase("{\"chapters\":[{\"key\":\"front-desk\",\"title\":\"Front Desk\",\"count\":4}]}", 4)]
        [TestCase("{\"chapters\":[]}", -1)]
        public void BoardOptions_Total_IsTheStorysTotal_ElseTheChaptersSum(string story, int total)
        {
            var transport = new FakeTransport()
                .Reply(200, "{\"items\":[]}")
                .Reply(200, story)
                .Reply(200, "{\"items\":[]}")
                .Reply(200, "{\"items\":[]}")
                .Reply(200, "{\"items\":[]}");

            var options = Run(MakeService(transport, playerId: Player).GetBoardOptionsAsync(ExamKind.Developer, newOnly: true));

            // 0 from a backend that sends the total is a new-only board with everything learned; without one, unknown.
            Assert.AreEqual(total, options.Total);
        }

        [Test]
        public void Search_MarksTheResultsThePlayerLearned()
        {
            var transport = new FakeTransport().Reply(200, SearchJson.TrimEnd().TrimEnd('}') + ",\"learned_ids\":[\"s2\"]}");
            var service = MakeService(transport, playerId: Player);

            Run(service.SearchAsync("query"));

            StringAssert.Contains($"\"player_id\":\"{Player}\"", transport.Requests[0].Body);
            Assert.IsFalse(service.IsLearned("s1"));
            Assert.IsTrue(service.IsLearned("s2"));
        }

        [Test]
        public void StartBoardRound_AllQuestions_AsksForTheMostPerRequest_AndBatchesAsMany()
        {
            var transport = new FakeTransport()
                .Reply(201, GameQuestionMapperTests.RoundJson)
                .Reply(200, "{\"batch_index\":1,\"items\":[],\"remaining\":0}");

            var round = Run(MakeService(transport, count: 3).StartRoundAsync(BoardRequest.All(BoardRequest.AllQuestions)));
            Run(round.FetchMoreAsync());

            // The secret crates are counted for the whole board, not the first request.
            Assert.AreEqual(RoundBody(ExamApiSettings.MaxQuestionCount, kind: "architect", boardSize: BoardRun.MaxQuestions),
                transport.Requests[0].Body);
            StringAssert.Contains($"\"count\":{ExamApiSettings.MaxQuestionCount}", transport.Requests[1].Body);
        }

        [Test]
        public void BoardOptions_ReadsEveryList_AndSurvivesAMissingOne()
        {
            var transport = new FakeTransport()
                .Reply(200, "{\"items\":[{\"key\":\"p-two\",\"title\":\"Two\",\"order\":1,\"colour\":9,\"count\":2,\"domain\":\"api\"},"
                    + "{\"key\":\"p-one\",\"title\":\"One\",\"order\":0,\"count\":3},"
                    + "{\"key\":\"p-empty\",\"title\":\"Empty\",\"order\":2,\"count\":0}]}")
                .Reply(200, "{\"company\":\"C\",\"chapters\":[{\"key\":\"support\",\"title\":\"Front Desk\",\"district\":\"D\",\"count\":5}]}")
                .Reply(404, "{\"detail\":\"Not Found\"}")
                .Reply(200, "{\"items\":[\"Domain 1: Agents\"]}")
                .Reply(200, "{\"items\":[{\"key\":\"domain-1\",\"count\":4},{\"key\":\"Bad Tag\",\"count\":1}]}");

            var options = Run(MakeService(transport).GetBoardOptionsAsync(ExamKind.Developer));

            // The counts are of the exam's questions of every assessment type, as its rounds serve them.
            CollectionAssert.AreEqual(new[] { "problems", "story", "objectives", "sections", "tags" }
                    .Select(list => $"http://api.test/v2/game/{list}?assessment_type=any&kind=developer"
                        + $"&max_answers={Question.MaxAnswers}"),
                transport.Requests.Select(r => r.Url));
            CollectionAssert.AreEqual(new[] { "p-one", "p-two" }, options.For(BoardFilter.Problem).Select(o => o.Value));
            Assert.AreEqual("Front Desk", options.For(BoardFilter.Chapter).Single().Title);
            Assert.IsEmpty(options.For(BoardFilter.Objective));
            Assert.AreEqual("Domain 1: Agents", options.For(BoardFilter.Section).Single().Value);
            CollectionAssert.AreEqual(new[] { "domain-1" }, options.For(BoardFilter.Tag).Select(o => o.Value));
            Assert.AreEqual(5, options.Total);
            // A missing route is the backend having no such list, not a failure to load it again.
            Assert.IsTrue(options.IsComplete);
            Assert.AreEqual(0, options.For(BoardFilter.Problem)[0].Order);
            // A problem without a colour slot (an older backend) has -1, and its order picks the colour.
            Assert.AreEqual(-1, options.For(BoardFilter.Problem)[0].Colour);
            Assert.AreEqual(9, options.For(BoardFilter.Problem)[1].Colour);
            // The domain goes with a story board only, for its campaign; an older backend names none.
            var two = options.For(BoardFilter.Problem)[1];
            Assert.AreEqual("api", two.ToRequest(0, kind: ExamKind.Developer, story: true).Domain);
            Assert.AreEqual("", two.ToRequest(0, kind: ExamKind.Developer).Domain);
            Assert.AreEqual("", options.For(BoardFilter.Problem)[0].ToRequest(0, story: true).Domain);
        }

        [Test]
        public void BoardOptions_AFailedList_IsUnavailable_AndNotRetried()
        {
            var transport = new FakeTransport()
                .Reply(503, "{\"detail\":\"Busy\"}")
                .Reply(200, "{\"company\":\"C\",\"chapters\":[{\"key\":\"support\",\"title\":\"Front Desk\",\"count\":5}]}")
                .Reply(200, "{\"items\":[]}")
                .Reply(200, "{\"items\":[]}")
                .Fail("Connection timed out");

            var options = Run(MakeService(transport).GetBoardOptionsAsync(ExamKind.Architect));

            Assert.AreEqual(5, transport.Requests.Count, "the lists are not retried");
            Assert.IsFalse(options.IsComplete);
            CollectionAssert.AreEquivalent(new[] { BoardFilter.Problem, BoardFilter.Tag }, options.Unavailable);
            Assert.IsTrue(options.IsUnavailable(BoardFilter.Problem));
            Assert.IsFalse(options.IsUnavailable(BoardFilter.Chapter));
            Assert.AreEqual("Front Desk", options.For(BoardFilter.Chapter).Single().Title);
        }

        [Test]
        public void BoardOptions_EveryListFailing_Throws()
        {
            var transport = new FakeTransport();
            for (var i = 0; i < 5; i++)
                transport.Reply(500, "{\"detail\":\"Down\"}");

            var error = Assert.Throws<ApiException>(() => Run(MakeService(transport).GetBoardOptionsAsync(ExamKind.Architect)));
            Assert.AreEqual(500, error.StatusCode);
            Assert.AreEqual(5, transport.Requests.Count);
        }

        [Test]
        public void SubmitAnswer_PostsToTheRound_AndReturnsTheReview()
        {
            var transport = new FakeTransport()
                .Reply(201, GameQuestionMapperTests.RoundJson.Replace("\"r1\"", "\"r 1/x\""))
                .Reply(200, GameQuestionMapperTests.AnswerJson);
            var round = Run(MakeService(transport).StartRoundAsync());

            var review = Run(round.SubmitAnswerAsync("q1", 0));

            var request = transport.Requests[1];
            // The round id is escaped as a path segment: a space is %20, not +.
            Assert.AreEqual("http://api.test/v2/game/rounds/r%201%2Fx/answers", request.Url);
            Assert.AreEqual("{\"question_id\":\"q1\",\"answer_index\":0}", request.Body);
            Assert.AreEqual(1, review.CorrectIndex);
            Assert.AreEqual("Because.", review.Review.Explanation);
        }

        [Test]
        public void Eliminate_PostsToTheRound_AndReturnsTheIndices()
        {
            var transport = new FakeTransport()
                .Reply(201, GameQuestionMapperTests.RoundJson)
                .Reply(200, "{\"question_id\":\"q1\",\"eliminated_indices\":[0,3],\"fifty_fifty_remaining\":1}");
            var round = Run(MakeService(transport).StartRoundAsync());

            var result = Run(round.EliminateAsync("q1"));

            Assert.AreEqual("http://api.test/v2/game/rounds/r1/fifty-fifty", transport.Requests[1].Url);
            Assert.AreEqual("{\"question_id\":\"q1\"}", transport.Requests[1].Body);
            CollectionAssert.AreEqual(new[] { 0, 3 }, result.Eliminated);
            Assert.AreEqual(1, result.Remaining);
        }

        [Test]
        public void HttpError_ThrowsWithStatusAndTheServersDetail()
        {
            var transport = new FakeTransport()
                .Reply(201, GameQuestionMapperTests.RoundJson)
                .Reply(409, "{\"detail\":\"question already answered\"}");
            var round = Run(MakeService(transport).StartRoundAsync());

            var e = Assert.Throws<ApiException>(() => Run(round.SubmitAnswerAsync("q1", 0)));

            Assert.AreEqual(409, e.StatusCode);
            Assert.AreEqual("question already answered", e.Detail);
            StringAssert.Contains("http://api.test/v2/game/rounds/r1/answers", e.Message);
            StringAssert.Contains("HTTP 409", e.Message);
        }

        [Test]
        public void HttpError_WithAListDetail_FallsBackToTheBody()
        {
            const string body = "{\"detail\":[{\"loc\":[\"body\",\"count\"],\"msg\":\"too big\"}]}";
            var transport = new FakeTransport().Reply(422, body);

            var e = Assert.Throws<ApiException>(() => Run(MakeService(transport).StartRoundAsync()));

            StringAssert.Contains("too big", e.Detail);
        }

        [Test]
        public void NoResponse_ThrowsWithTheTransportError()
        {
            var transport = new FakeTransport().Fail("Cannot connect to destination host");

            var e = Assert.Throws<ApiException>(() => Run(MakeService(transport).StartRoundAsync()));

            Assert.AreEqual(0, e.StatusCode);
            StringAssert.Contains("no response", e.Message);
            StringAssert.Contains("Cannot connect", e.Message);
        }

        [TestCase("")]
        [TestCase("not json")]
        public void BadBody_ThrowsFormatException(string body)
        {
            var transport = new FakeTransport().Reply(201, body);

            Assert.Throws<FormatException>(() => Run(MakeService(transport).StartRoundAsync()));
        }

        [Test]
        public void Cancellation_ThrowsOperationCanceled()
        {
            var transport = new FakeTransport().Reply(201, GameQuestionMapperTests.RoundJson);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            Assert.Throws<OperationCanceledException>(() => Run(MakeService(transport).StartRoundAsync(cancellation.Token)));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("127.0.0.1:8000")]
        [TestCase("ftp://example.com")]
        [TestCase("https://example.com/?x=1")]
        public void InvalidBaseUrl_IsRejected(string baseUrl)
        {
            Assert.IsFalse(ExamApiSettings.TryValidateBaseUrl(baseUrl, out var error));
            Assert.IsNotEmpty(error);
            Assert.Throws<ArgumentException>(() => new ApiQuestionService(baseUrl, 10, 15, new FakeTransport()));
        }

        const string SearchJson = @"{
            ""items"": [
                {""id"": ""s1"", ""section"": ""Web"", ""assessment_type"": ""mc"",
                 ""question"": ""What is CORS?"", ""tools"": [{""index"": 1, ""text"": ""B""}, {""index"": 0, ""text"": ""A""}],
                 ""cast"": [{""ref"": ""e1"", ""name"": ""Browser"", ""type"": ""system"", ""scene"": true}]},
                {""id"": ""s2"", ""section"": ""Web"", ""assessment_type"": ""mc"",
                 ""question"": ""What is DNS?"", ""tools"": [{""index"": 0, ""text"": ""A""}, {""index"": 1, ""text"": ""B""}]}
            ],
            ""total"": 2
        }";

        const string AddedJson = @"{
            ""item"": {""id"": ""s1"", ""section"": ""Web"", ""assessment_type"": ""mc"",
                       ""question"": ""What is CORS?"", ""tools"": [{""index"": 0, ""text"": ""A""}, {""index"": 1, ""text"": ""B""}],
                       ""briefing"": [{""role"": ""context"", ""text"": ""A page calls an API."", ""entity_ids"": []}],
                       ""ask"": {""text"": ""What is CORS?"", ""entity_ids"": []}}
        }";

        [Test]
        public void Search_PostsTheTextInTheBody_AndMapsTheResults()
        {
            var transport = new FakeTransport().Reply(200, SearchJson);
            var service = new ApiQuestionService(BaseUrl, 10, timeoutSeconds: 7, transport, searchLimit: 3);

            var results = Run(service.SearchAsync("  a&b c/d \"x\"  "));

            var request = transport.Requests[0];
            Assert.AreEqual("POST", request.Method);
            Assert.AreEqual("http://api.test/v2/search/game-questions", request.Url);
            Assert.AreEqual("{\"q\":\"a&b c/d \\\"x\\\"\",\"limit\":3,\"assessment_type\":\"any\",\"max_answers\":" + Question.MaxAnswers + ",\"player_id\":\"\"}",
                request.Body);
            Assert.AreEqual(new[] { "s1", "s2" }, new[] { results[0].Id, results[1].Id });
            CollectionAssert.AreEqual(new[] { "A", "B" }, results[0].Answers);
            // v2 search results are whole cards, cast included.
            Assert.AreEqual("Browser", results[0].Cast.Single().Name);
        }

        [Test]
        public void Search_ClampsTheLimit()
        {
            var transport = new FakeTransport().Reply(200, "{\"items\":[],\"total\":0}");
            var service = new ApiQuestionService(BaseUrl, 10, 7, transport, searchLimit: 500);

            Assert.AreEqual(0, Run(service.SearchAsync("caching")).Count);
            StringAssert.Contains($",\"limit\":{ExamApiSettings.MaxSearchLimit},", transport.Requests[0].Body);
        }

        [Test]
        public void Search_RetriesATransientFailureOnce()
        {
            var transport = new FakeTransport().Reply(503, "{}").Reply(200, SearchJson);

            Assert.AreEqual(2, Run(MakeService(transport).SearchAsync("cors")).Count);
            Assert.AreEqual(2, transport.Requests.Count);
        }

        [Test]
        public void Search_APastedQuestion_SendsItOnOneLine_CutToTheMaxLength()
        {
            var transport = new FakeTransport().Reply(200, "{\"items\":[],\"total\":0}");
            var pasted = "Which\r\n approach\t\tshould\n\nyou use? " + new string('x', 3000);

            Run(MakeService(transport).SearchAsync(pasted));

            var q = UnityEngine.JsonUtility.FromJson<GameSearchRequestDto>(transport.Requests[0].Body).q;
            StringAssert.StartsWith("Which approach should you use? xxx", q);
            Assert.AreEqual(IQuestionSearch.MaxTextLength, q.Length);
        }

        [Test]
        public void Search_TooShort_ThrowsWithoutARequest()
        {
            var transport = new FakeTransport();

            Assert.Throws<ArgumentException>(() => Run(MakeService(transport).SearchAsync(" a ")));
            Assert.AreEqual(0, transport.Requests.Count);
        }

        [Test]
        public void Search_RejectsDuplicateResults()
        {
            var duplicate = new FakeTransport().Reply(200, SearchJson.Replace("\"s2\"", "\"s1\""));
            Assert.Throws<FormatException>(() => Run(MakeService(duplicate).SearchAsync("cors")));
        }

        [Test]
        public void AddQuestion_PostsToTheRound_AndReturnsTheWholeCard()
        {
            var transport = new FakeTransport()
                .Reply(201, GameQuestionMapperTests.RoundJson)
                .Reply(200, AddedJson);
            var round = Run(MakeService(transport).StartRoundAsync());

            var question = Run(round.AddQuestionAsync("s1"));

            var request = transport.Requests[1];
            Assert.AreEqual("POST", request.Method);
            Assert.AreEqual("http://api.test/v2/game/rounds/r1/questions", request.Url);
            Assert.AreEqual("{\"question_id\":\"s1\"}", request.Body);
            Assert.AreEqual("s1", question.Id);
            Assert.AreEqual("A page calls an API.", question.Briefing.Single().Text);
            Assert.AreEqual("What is CORS?", question.Ask.Text);
        }

        [Test]
        [TestCase("s9")]
        [TestCase("")]
        public void AddQuestion_ForAnotherQuestion_Throws(string returnedId)
        {
            var transport = new FakeTransport()
                .Reply(201, GameQuestionMapperTests.RoundJson)
                .Reply(200, AddedJson.Replace("\"s1\"", returnedId.Length == 0 ? "\"\"" : $"\"{returnedId}\""));
            var round = Run(MakeService(transport).StartRoundAsync());

            Assert.Throws<FormatException>(() => Run(round.AddQuestionAsync("s1")));
        }

        [Test]
        public void AddQuestion_NotFound_ThrowsTheDetail()
        {
            var transport = new FakeTransport()
                .Reply(201, GameQuestionMapperTests.RoundJson)
                .Reply(404, "{\"detail\":\"question not found\"}");
            var round = Run(MakeService(transport).StartRoundAsync());

            var e = Assert.Throws<ApiException>(() => Run(round.AddQuestionAsync("s1")));
            Assert.AreEqual(404, e.StatusCode);
            Assert.AreEqual("question not found", e.Detail);
        }

        [TestCase("http://127.0.0.1:8000")]
        [TestCase("https://exam.example.com/api/")]
        public void ValidBaseUrl_IsAccepted(string baseUrl)
        {
            Assert.IsTrue(ExamApiSettings.TryValidateBaseUrl(baseUrl, out var error), error);
        }

        internal sealed class FakeTransport : IHttpTransport
        {
            readonly Queue<HttpResponse> _responses = new Queue<HttpResponse>();

            public readonly List<(string Method, string Url, string Body, int TimeoutSeconds)> Requests =
                new List<(string, string, string, int)>();

            public FakeTransport Reply(long status, string body)
            {
                _responses.Enqueue(new HttpResponse(status, body));
                return this;
            }

            public FakeTransport Fail(string error)
            {
                _responses.Enqueue(new HttpResponse(0, null, error));
                return this;
            }

            public Task<HttpResponse> SendAsync(string method, string url, string jsonBody, int timeoutSeconds,
                CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Requests.Add((method, url, jsonBody, timeoutSeconds));
                return Task.FromResult(_responses.Dequeue());
            }
        }
    }
}
