using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ExamCards.Exam.Api;
using NUnit.Framework;
using UnityEngine;
using FakeTransport = ExamCards.Exam.Tests.ApiQuestionServiceTests.FakeTransport;

namespace ExamCards.Exam.Tests
{
    /// <summary>
    /// Parses real backend responses from <c>Contract/*.json</c>. The backend's <c>tests/test_contract.py</c> writes
    /// these files from the live code (and fails when its copy differs), so a wire change the game can't read fails
    /// here. Regenerate them with <c>UPDATE_CONTRACT=1 uv run --with pytest pytest tests/test_contract.py</c> in
    /// <c>../exam-explainer-api</c>.
    /// </summary>
    public class ContractTests
    {
        const string Q1 = "65f0000000000000000000a1";

        static string Contract(string name) =>
            File.ReadAllText(Path.Combine(Application.dataPath, "Tests", "EditMode", "Contract", name));

        static T Parse<T>(string name) => JsonUtility.FromJson<T>(Contract(name));

        static T Run<T>(Task<T> task) => task.GetAwaiter().GetResult();

        static Question RoundQuestion() => GameQuestionMapper.BuildQuestions(Parse<GameCardRoundDto>("v2_round.json")).Single();

        static Question AddedQuestion() =>
            GameQuestionMapper.ToAddedQuestion(Parse<GameCardRoundQuestionDto>("v2_add_question.json"), Q1);

        static Question SearchedQuestion() =>
            GameQuestionMapper.ToSearchResults(Parse<GameCardListDto>("v2_search.json")).Single();

        [Test]
        public void Round_Add_And_Search_AllBringTheSameCard()
        {
            foreach (var question in new[] { RoundQuestion(), AddedQuestion(), SearchedQuestion() })
            {
                Assert.AreEqual(Q1, question.Id);
                CollectionAssert.AreEqual(new[] { "Authorization", "x-api-key", "X-Key" }, question.Answers);
                Assert.AreEqual("Send the key in its own header", question.Tools[1].Label);
                Assert.AreEqual("api", question.Icon);
                CollectionAssert.AreEqual(new[] { "credential", "parameter", "tags" }, question.Tools.Select(t => t.Icon));
            }
        }

        [Test]
        public void Card_SendsTheCriteriaBeforeAnswering()
        {
            var question = RoundQuestion();

            Assert.IsNotEmpty(question.Requirements);
        }

        [Test]
        public void Card_HasTheStory_Objectives_AndTheStem()
        {
            var question = RoundQuestion();

            CollectionAssert.AreEqual(new[] { "tools-mcp-config", "tools-errors" }, question.Objectives);
            Assert.AreEqual(2, question.Difficulty);
            Assert.AreEqual("support", question.Scenario);
            Assert.AreEqual("build", question.Stage);
            Assert.AreEqual("The first API call of the support agent is refused.", question.Beat);
            // The scenario paragraph stays in the whole text; the stem is what the screen shows.
            StringAssert.StartsWith("SCENARIO:", question.Text);
            Assert.AreEqual("Which header carries the API key?", question.OriginalText);
        }

        [Test]
        public void Card_HasItsProblemsAndTags_FromEveryRoute()
        {
            foreach (var question in new[] { RoundQuestion(), AddedQuestion(), SearchedQuestion() })
            {
                var problem = question.Problems.Single();
                Assert.AreEqual("api-keys-leak", problem.Key);
                Assert.AreEqual("API keys leak into requests", problem.Title);
                Assert.AreEqual(0, problem.Order);
                Assert.AreEqual(3, problem.Colour, "the colour slot, not the order");
                CollectionAssert.AreEqual(new[] { "tools-and-mcps", "domain-2" }, question.Tags);
            }
        }

        [Test]
        public void Card_HasItsPatterns_FromEveryRoute()
        {
            foreach (var question in new[] { RoundQuestion(), AddedQuestion(), SearchedQuestion() })
            {
                CollectionAssert.AreEqual(new[] { "near-twin", "partial" }, question.Patterns.Select(p => p.Key));
                Assert.AreEqual("Near twin", question.Patterns[0].Title);
                Assert.AreEqual("pattern-near-twin", question.Patterns[0].Icon);
                Assert.IsNotEmpty(question.Patterns[0].Summary);
            }
        }

        [Test]
        public void Tags_GivePatternTitles()
        {
            var options = GameQuestionMapper.ToBoardOptions(null, null, null, null, Parse<GameTagListDto>("v2_tags.json"));

            var tag = options.For(BoardFilter.Tag).Single(o => o.Value == "pattern/near-twin");
            Assert.AreEqual("Near twin", tag.Title);
        }

        [Test]
        public void ProblemRound_HoldsOnlyItsQuestions()
        {
            var question = GameQuestionMapper.BuildQuestions(Parse<GameCardRoundDto>("v2_round_problem.json")).Single();

            Assert.AreEqual(Q1, question.Id);
            Assert.AreEqual("api-keys-leak", question.MainProblem.Key);
        }

        [TestCase("v2_round_problems.json")]
        [TestCase("v2_round_domain.json")]
        public void MapRound_HoldsOnlyThePickedProblemsQuestions(string name)
        {
            // Several problems (one without a served question, one unknown), or the map domain holding the first.
            var round = Parse<GameCardRoundDto>(name);
            var question = GameQuestionMapper.BuildQuestions(round).Single();

            Assert.AreEqual(Q1, question.Id);
            Assert.AreEqual("api-keys-leak", question.MainProblem.Key);
            Assert.AreEqual(1, round.total);
        }

        [Test]
        public void BoardOptions_ReadTheBackendsLists()
        {
            var options = GameQuestionMapper.ToBoardOptions(Parse<GameProblemListDto>("v2_problems.json"),
                Parse<GameStoryDto>("v2_story.json"), Parse<GameObjectiveListDto>("v2_objectives.json"),
                null, Parse<GameTagListDto>("v2_tags.json"));

            // A problem without a playable question is not offered.
            Assert.AreEqual("API keys leak into requests", options.For(BoardFilter.Problem).Single().Title);
            CollectionAssert.AreEquivalent(new[] { "domain-2", "pattern/near-twin", "pattern/partial", "tools-and-mcps" }, options.For(BoardFilter.Tag).Select(o => o.Value));
            Assert.IsTrue(options.For(BoardFilter.Chapter).All(o => o.Count > 0));
            Assert.IsTrue(options.For(BoardFilter.Objective).All(o => o.Count > 0 && o.Detail.Length > 0));
            // The story's total of playable questions, chapter or not.
            Assert.AreEqual(1, options.Total);
        }

        [Test]
        public void Card_HasTheBriefingAskCastAndActions()
        {
            var question = RoundQuestion();

            CollectionAssert.AreEqual(new[] { PartRole.Context, PartRole.Background, PartRole.Analogy }, question.Briefing.Select(p => p.Role));
            Assert.AreEqual("The API authenticates each request before it processes it.", question.Briefing[1].Text);
            CollectionAssert.AreEqual(new[] { "e1" }, question.Briefing[1].EntityRefs);
            Assert.AreEqual("A guard stops a visitor who holds the pass the wrong way.", question.Briefing[2].Text);
            Assert.AreEqual("A support agent calls the API.", question.Briefing[0].Text);
            CollectionAssert.AreEqual(new[] { "e1" }, question.Briefing[0].EntityRefs);
            Assert.AreEqual("Which header carries the API key?", question.Ask.Text);

            CollectionAssert.AreEqual(new[] { "e1", "e2", "e3" }, question.Cast.Select(c => c.Ref));
            Assert.AreEqual(CastType.Artifact, question.Cast[0].Type);
            CollectionAssert.AreEqual(new[] { "key" }, question.Cast[0].Aliases);
            Assert.AreEqual("API Key", question.SceneCast.Single().Name);
            // Only answer B names x-api-key, so only its card shows it.
            Assert.AreEqual("x-api-key", question.ToolCast(1).Single().Name);
            Assert.IsEmpty(question.ToolCast(0));

            var action = question.Actions.Single();
            Assert.AreEqual("e1", action.TargetRef);
            Assert.IsEmpty(action.ActorRef);
            Assert.AreEqual(3, question.Flow.Nodes.Count);
        }

        [Test]
        public void Answer_HasEveryOutcome_TheRequirementsAndTheStoryLine()
        {
            var question = RoundQuestion();

            var review = GameQuestionMapper.ToReview(Parse<GameCardAnswerResultDto>("v2_answer.json"), Q1, 1);
            QuestionValidator.ValidateReview(question, review);
            Assert.AreEqual(1, review.CorrectIndex);
            Assert.IsFalse(string.IsNullOrEmpty(review.Review.Explanation));
            Assert.AreEqual("The agent reaches the API.", review.StoryLine);
            Assert.AreEqual("The guard reads the pass only in its own slot.", review.AnalogyPayoff);
            Assert.IsEmpty(review.MisconceptionFor(1));

            var resolution = review.Resolution;
            CollectionAssert.AreEqual(new[] { AnswerImpact.Failure, AnswerImpact.Success, AnswerImpact.Partial },
                resolution.Options.Select(o => o.Impact));
            Assert.AreEqual("The review goes well.", resolution.ForAnswer(1).Consequence);
            Assert.IsTrue(resolution.HasRequirementMatches);
            Assert.AreEqual(1, resolution.MetCount(1));
            Assert.AreEqual(0, resolution.MetCount(2));
            Assert.AreEqual("Plan first when edits need review.", resolution.Rule);
            Assert.IsTrue(resolution.Flow.Nodes.Any(n => n.Added));
        }

        [Test]
        public void Answers_CarryTheRoundsChargesAndStreak()
        {
            var right = GameQuestionMapper.ToReview(Parse<GameCardAnswerResultDto>("v2_answer.json"), Q1, 1);
            var wrong = GameQuestionMapper.ToReview(Parse<GameCardAnswerResultDto>("v2_answer_wrong.json"), Q1, 2);

            Assert.AreEqual((2, 1), (right.FiftyFiftyRemaining.Value, right.CorrectStreak.Value));
            Assert.AreEqual((3, 0), (wrong.FiftyFiftyRemaining.Value, wrong.CorrectStreak.Value));
        }

        [Test]
        public void WrongAnswer_HasItsMisconceptionAndTheFailLine()
        {
            var question = RoundQuestion();

            var wrong = GameQuestionMapper.ToReview(Parse<GameCardAnswerResultDto>("v2_answer_wrong.json"), Q1, 2);
            QuestionValidator.ValidateReview(question, wrong);
            Assert.AreEqual("Header names are free to choose.", wrong.MisconceptionFor(2));
            Assert.AreEqual("Any HTTP auth header carries the key.", wrong.MisconceptionFor(0));
            Assert.AreEqual("Every call still comes back unauthorized.", wrong.StoryLine);
            Assert.AreEqual(AnswerImpact.Partial, wrong.Resolution.ForAnswer(2).Impact);
            CollectionAssert.AreEqual(new[] { "Edits before review" }, wrong.Resolution.ForAnswer(2).Gaps);
            var played = wrong.Resolution.ForAnswer(2);
            CollectionAssert.AreEqual(new[] { PlayoutBeatKind.Action, PlayoutBeatKind.Signal }, played.Beats.Select(beat => beat.Kind));
            Assert.AreEqual("The team tries it.", played.Beats[0].Text);
            Assert.AreEqual("Reviews need to come before edits.", played.Finding);
            Assert.AreEqual("Look at when the review happens.", played.NextMove);
        }

        [Test]
        public void FiftyFifty_MapsIndicesAndTheRoundsCount()
        {
            var result = GameQuestionMapper.ToFiftyFifty(Parse<GameFiftyFiftyResultDto>("fifty_fifty.json"), Q1);

            Assert.AreEqual(2, result.Remaining);
            Assert.IsFalse(result.Eliminated.Contains(1));
        }

        [Test]
        public void Highlights_BeforeAnswering_AreContextOnly()
        {
            var highlights = GameQuestionMapper.ToHighlights(Parse<GameHighlightsDto>("v2_highlights_context.json"), Q1);

            Assert.AreEqual(HighlightScope.Context, highlights.Scope);
            CollectionAssert.AreEqual(new[] { "API key" }, highlights.Phrases);
        }

        [Test]
        public void Highlights_AfterAnswering_AreFull()
        {
            var highlights = GameQuestionMapper.ToHighlights(Parse<GameHighlightsDto>("v2_highlights.json"), Q1);

            Assert.AreEqual(HighlightScope.Full, highlights.Scope);
            CollectionAssert.AreEqual(new[] { "API key", "request header" }, highlights.Phrases);
        }

        [Test]
        public void EmptyBatch_MapsToNone()
        {
            Assert.AreEqual(0, GameQuestionMapper.BuildBatch(Parse<GameCardBatchDto>("v2_batch_empty.json"), 1).Count);
        }

        [Test]
        public void Errors_CarryDetailAndCode()
        {
            var transport = new FakeTransport()
                .Reply(422, Contract("error_validation.json"));
            var service = new ApiQuestionService("http://api.test", 10, 5, transport, retryDelaySeconds: 0f);

            var e = Assert.Throws<ApiException>(() => Run(service.StartRoundAsync()));

            Assert.AreEqual("validation_error", e.Code);
            StringAssert.Contains("count", e.Detail);

            var conflict = JsonUtility.FromJson<ApiErrorDto>(Contract("error_already_answered.json"));
            Assert.AreEqual(ApiErrorCodes.AlreadyAnswered, conflict.code);
        }

        [Test]
        public void LostAnswerResponse_RecoversFromTheRealBodies()
        {
            var transport = new FakeTransport()
                .Reply(201, Contract("v2_round.json"))
                .Reply(409, Contract("error_already_answered.json"))
                .Reply(200, Contract("v2_answer.json"));
            var round = Run(new ApiQuestionService("http://api.test", 10, 5, transport, retryDelaySeconds: 0f)
                .StartRoundAsync());
            var session = new ExamSession(round);

            var result = Run(session.AnswerAsync(0));

            // The server recorded answer 1 before the player picked 0; answer 1 counts.
            Assert.AreEqual(1, result.AnsweredIndex);
            Assert.IsTrue(result.IsCorrect);
            Assert.AreEqual(1, session.Score);
            Assert.AreEqual("The agent reaches the API.", session.CurrentReview.StoryLine);
        }

        // ---------- multi-select ("Select TWO"): A and C are correct ----------

        const string Q4 = "65f0000000000000000000a4";
        const string RoundId = "65f000000000000000000001";

        static ResumedRound ResumeMultiPicking() =>
            Run(new ApiQuestionService("http://api.test", 10, 5,
                    new FakeTransport().Reply(200, Contract("v2_round_state_multi_picking.json")), retryDelaySeconds: 0f)
                .ResumeRoundAsync(RoundId));

        static Question MultiQuestion() => ResumeMultiPicking().Round.Questions.Single();

        static AnswerReview MultiReview(string name, int answer)
        {
            var review = GameQuestionMapper.ToReview(Parse<GameCardAnswerResultDto>(name), Q4, answer);
            QuestionValidator.ValidateReview(MultiQuestion(), review);
            return review;
        }

        [Test]
        public void SingleAnswer_ListsItsOneCorrectAnswer_AndIsScored()
        {
            var review = GameQuestionMapper.ToReview(Parse<GameCardAnswerResultDto>("v2_answer.json"), Q1, 1);

            Assert.AreEqual(1, RoundQuestion().PickCount);
            Assert.IsTrue(review.IsScored);
            CollectionAssert.AreEqual(new[] { 1 }, review.CorrectIndices);
            CollectionAssert.AreEqual(new[] { 1 }, review.Picked);
            Assert.IsTrue(review.IsCorrect);
        }

        [Test]
        public void MultiSelect_FirstPick_IsPartial_WithTheHeldBackOutcomeOnly()
        {
            var review = MultiReview("v2_answer_multi_first_pick.json", 2);

            Assert.AreEqual(2, MultiQuestion().PickCount);
            Assert.IsFalse(review.IsScored);
            Assert.AreEqual(-1, review.CorrectIndex);
            Assert.IsEmpty(review.CorrectIndices);
            CollectionAssert.AreEqual(new[] { 2 }, review.Picked);
            Assert.IsTrue(review.IsCorrectAnswer(2));
            Assert.IsEmpty(review.StoryLine);
            Assert.IsEmpty(review.AnalogyPayoff);
            var outcome = review.Resolution.Options.Single();
            Assert.AreEqual(2, outcome.Index);
            Assert.IsTrue(outcome.IsCorrect);
            Assert.IsNotEmpty(outcome.Beats);
            Assert.AreEqual("Reviews need to come before edits.", outcome.Finding);
            Assert.IsEmpty(outcome.Consequence);
        }

        [Test]
        public void MultiSelect_ScoringPick_BringsTheWholeKey_AndEveryOutcome()
        {
            var review = MultiReview("v2_answer_multi_scored.json", 1);

            Assert.IsTrue(review.IsScored);
            CollectionAssert.AreEqual(new[] { 0, 2 }, review.CorrectIndices);
            CollectionAssert.AreEqual(new[] { 2, 1 }, review.CountedPicks);
            Assert.IsFalse(review.IsCorrect, "C and B are not A and C");
            Assert.AreEqual(4, review.Resolution.Options.Count, "the second correct verdict doesn't contradict the key");
            Assert.IsEmpty(review.MisconceptionFor(0));
            Assert.IsEmpty(review.MisconceptionFor(2));
            Assert.IsNotEmpty(review.MisconceptionFor(1));
            Assert.IsNotEmpty(review.StoryLine);
            // A and C together meet every requirement.
            Assert.IsTrue(review.Resolution.RequirementsMetBy(new[] { 0, 2 }).All(met => met));
        }

        const string Q5 = "65f0000000000000000000a5";

        static Question DeveloperQuestion() =>
            GameQuestionMapper.BuildQuestions(Parse<GameCardRoundDto>("v2_round_developer.json")).Single();

        [Test]
        public void Developer_Round_HasFiveAnswers_NoChapter_AndItsExam()
        {
            var question = DeveloperQuestion();

            Assert.AreEqual(Q5, question.Id);
            Assert.AreEqual(ExamKind.Developer, question.Kind);
            Assert.AreEqual(5, question.Tools.Count);
            Assert.AreEqual(2, question.PickCount);
            Assert.IsEmpty(question.Scenario);
            Assert.AreEqual(question.Text, question.OriginalText, "a developer stem is the whole question");
            Assert.AreEqual(ExamKind.Architect, RoundQuestion().Kind);
        }

        [Test]
        public void Developer_ScoringPick_BringsTheWholeKey_ForFiveAnswers()
        {
            var review = GameQuestionMapper.ToReview(Parse<GameCardAnswerResultDto>("v2_answer_developer_scored.json"),
                Q5, 1);
            QuestionValidator.ValidateReview(DeveloperQuestion(), review);

            Assert.IsTrue(review.IsScored);
            Assert.IsTrue(review.IsCorrect);
            CollectionAssert.AreEqual(new[] { 0, 1 }, review.CorrectIndices);
            Assert.AreEqual(5, review.Resolution.Options.Count);
            Assert.AreEqual(5, review.Review.Feedbacks.Count);
        }

        [Test]
        public void Developer_Options_ListOnlyTheDevelopersObjectivesAndSections()
        {
            var objectives = Parse<GameObjectiveListDto>("v2_objectives_developer.json");
            var sections = Parse<GameSectionListDto>("v2_sections_developer.json");

            var options = GameQuestionMapper.ToBoardOptions(null, null, objectives, sections, null, null);

            Assert.AreEqual("dev-apps-requirements", options.For(BoardFilter.Objective).Single(o => o.Count > 0).Value);
            CollectionAssert.AreEqual(new[] { "Applications and Integration" },
                options.For(BoardFilter.Section).Select(o => o.Value));
        }

        [Test]
        public void MultiSelect_LaterPick_KeepsTheScoredResult_AndSaysItIsSolved()
        {
            var review = MultiReview("v2_answer_multi_solved.json", 0);

            CollectionAssert.AreEqual(new[] { 2, 1, 0 }, review.Picked);
            CollectionAssert.AreEqual(new[] { 2, 1 }, review.CountedPicks);
            Assert.IsFalse(review.IsCorrect, "later picks score nothing");
            Assert.IsTrue(review.IsSolved);
        }

        [Test]
        public void MultiSelect_ResumedWhilePicking_RestoresThePick()
        {
            var resumed = ResumeMultiPicking();

            Assert.IsEmpty(resumed.Reviews);
            Assert.IsFalse(resumed.Picks[Q4].IsScored);

            var run = BoardRun.Restore(resumed, new[] { Q4 });
            var session = run.Open(0);

            Assert.AreEqual(CrateState.Picking, run.StateOf(0));
            Assert.AreEqual(0, run.AnsweredCount);
            CollectionAssert.AreEqual(new[] { 2 }, session.CurrentPicks);
            Assert.AreEqual(1, session.PicksLeft);
            Assert.IsFalse(session.CanEliminate, "no 50/50 once a card is picked");
        }

        [Test]
        public void MultiSelect_FiftyFiftyAfterALostPick_CatchesUpWithThePick()
        {
            // The round recorded pick C, but its response was lost: the session doesn't know it.
            var transport = new FakeTransport()
                .Reply(200, Contract("v2_round_state_multi_picking.json"))
                .Reply(409, Contract("error_already_answered.json"))
                .Reply(200, Contract("v2_answer_multi_first_pick.json"));
            var resumed = Run(new ApiQuestionService("http://api.test", 10, 5, transport, retryDelaySeconds: 0f)
                .ResumeRoundAsync(RoundId));
            var session = new ExamSession(resumed.Round);
            Assert.IsTrue(session.CanEliminate);

            Assert.IsFalse(Run(session.EliminateAsync()));

            Assert.AreEqual("GET", transport.Requests[2].Method);
            StringAssert.EndsWith("/answers/" + Q4, transport.Requests[2].Url);
            CollectionAssert.AreEqual(new[] { 2 }, session.CurrentPicks);
            Assert.IsFalse(session.IsCurrentAnswered);
            Assert.IsFalse(session.CanEliminate);
        }

        [Test]
        public void Learned_CountsResetAndSearchMarks_AreRead()
        {
            const string player = "0123456789abcdef0123456789abcdef";
            var transport = new FakeTransport()
                .Reply(200, Contract("v2_learned.json"))
                .Reply(200, Contract("v2_learned_reset.json"))
                .Reply(200, Contract("v2_search_learned.json"));
            var service = new ApiQuestionService("http://api.test", 10, 7, transport, playerId: player);

            var counts = Run(service.GetCountsAsync());
            var reset = Run(service.ResetAsync(null));
            var found = Run(service.SearchAsync("key"));

            Assert.AreEqual((1, 0, 1), (counts.Architect, counts.Developer, counts.Total));
            Assert.AreEqual(0, reset.Total);
            Assert.AreEqual(Q1, found.Single().Id);
            Assert.IsTrue(service.IsLearned(Q1));
        }

        [Test]
        public void OldBackendAnswer_WithoutThePickFields_IsAScoredSingleAnswer()
        {
            // An answer from before multi-select: no correct_indices, picked, needed or scored.
            const string json = "{\"question_id\":\"q1\",\"answer_index\":1,\"is_correct\":true,\"correct_index\":1,"
                + "\"fifty_fifty_remaining\":2,\"correct_streak\":1,"
                + "\"outcome\":{\"index\":1,\"verdict\":\"correct\",\"impact\":\"success\"},"
                + "\"review\":{\"explanation\":\"\",\"feedbacks\":[\"a\",\"b\",\"c\"]}}";

            var review = GameQuestionMapper.ToReview(JsonUtility.FromJson<GameCardAnswerResultDto>(json), "q1", 1);

            Assert.IsTrue(review.IsScored);
            Assert.AreEqual(1, review.Needed);
            CollectionAssert.AreEqual(new[] { 1 }, review.CorrectIndices);
            Assert.IsTrue(review.IsCorrect);
        }
    }
}
