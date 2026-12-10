using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExamCards.Exam.Api;
using NUnit.Framework;
using UnityEngine;

namespace ExamCards.Exam.Tests
{
    /// <summary>
    /// The freeflow game: no board, an empty round, and each question chosen with search (either exam) joining the
    /// run and counting, until the player ends it.
    /// </summary>
    public class FreeflowTests
    {
        const string RoundId = "65f000000000000000000001";
        const string Q1 = "65f0000000000000000000a1";
        const string Q5 = "65f0000000000000000000a5";

        SynchronizationContext _savedContext;

        [SetUp]
        public void ClearSynchronizationContext()
        {
            _savedContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
        }

        [TearDown]
        public void RestoreSynchronizationContext() => SynchronizationContext.SetSynchronizationContext(_savedContext);

        // Every task here has completed by the time it is run, so this never blocks.
        static T Run<T>(Task<T> task) => task.GetAwaiter().GetResult();

        static void Run(Task task) => task.GetAwaiter().GetResult();

        static string Contract(string name) =>
            File.ReadAllText(Path.Combine(Application.dataPath, "Tests", "EditMode", "Contract", name));

        static ApiQuestionService MakeService(ApiQuestionServiceTests.FakeTransport transport) =>
            new ApiQuestionService("http://api.test", 10, 7, transport, retryDelaySeconds: 0f);

        // ---------- the request ----------

        [Test]
        public void Request_IsFreeflow_SurvivesSaving_AndOlderLinesAreBoards()
        {
            var request = BoardRequest.Freeflow(BoardMode.Explore);

            var loaded = BoardRequest.TryParse(request.Serialize());

            Assert.IsTrue(loaded.IsFreeflow);
            Assert.AreEqual(BoardMode.Explore, loaded.Mode);
            Assert.AreEqual(BoardFilter.All, loaded.Filter);
            Assert.AreEqual("Freeflow · Exploration", loaded.Describe());
            Assert.AreSame(loaded, loaded.WithCount(12), "freeflow has no count");
            Assert.IsFalse(BoardRequest.TryParse(BoardRequest.All(12).Serialize()).IsFreeflow);
            // Saved before the freeflow game: six parts.
            Assert.IsFalse(BoardRequest.TryParse(string.Join("\u001f", 0, 12, "", "", 0, 1)).IsFreeflow);
            Assert.IsNull(BoardRequest.TryParse(string.Join("\u001f", 0, 0, "", "", 0, 0, 2)), "not a flag");
            Assert.IsNull(BoardRequest.TryParse(string.Join("\u001f", 0, 12, "", "", 0, 0, 1)), "a count");
        }

        [Test]
        public void Progress_OfAFreeflowGame_IsUsableWithNothingPlayed()
        {
            var progress = new BoardProgress
            {
                roundId = RoundId,
                request = BoardRequest.Freeflow().Serialize(),
                questionIds = Array.Empty<string>(),
            };
            Assert.IsTrue(progress.IsUsable);

            progress.request = BoardRequest.All(12).Serialize();
            Assert.IsFalse(progress.IsUsable, "a board needs crates");
        }

        // ---------- the run ----------

        [Test]
        public void Run_StartsEmpty_AndEachQuestionOpenedJoinsIt_AndCounts()
        {
            var first = ExamSessionTests.MakeQuestion(1);
            var second = ExamSessionTests.MakeQuestion(1);
            var run = BoardRun.StartFreeflow(new LocalExamRound(Array.Empty<KeyedQuestion>(),
                catalog: new[] { first, second }));

            Assert.IsTrue(run.IsFreeflow);
            Assert.AreEqual(0, run.Count);
            Assert.IsFalse(run.IsComplete, "an empty freeflow game isn't complete");

            var session = Run(run.OpenQuestionAsync(first.Question.Id));
            Run(session.AnswerAsync(1));
            Run(Run(run.OpenQuestionAsync(second.Question.Id)).AnswerAsync(0));
            Assert.AreSame(session, Run(run.OpenQuestionAsync(first.Question.Id)), "opened again, not added again");

            CollectionAssert.AreEqual(new[] { first.Question.Id, second.Question.Id }, run.Questions.Select(q => q.Id));
            Assert.AreEqual(2, run.AnsweredCount);
            Assert.AreEqual(1, run.Score);
            Assert.AreEqual(GoldReward.For(first.Question), run.Gold);
            Assert.IsFalse(run.IsComplete, "only the player ends it");
            Assert.IsFalse(run.IsDone);
        }

        [Test]
        public void Run_IgnoresAQuestionAnOlderBackendStartsTheRoundWith()
        {
            var served = ExamSessionTests.MakeQuestion(1);

            var run = BoardRun.StartFreeflow(new LocalExamRound(new[] { served }));

            Assert.AreEqual(0, run.Count);
            Assert.AreEqual(0, run.AnsweredCount);
        }

        [Test]
        public void Run_OnABoard_StillPlaysSearchResultsOffIt()
        {
            var found = ExamSessionTests.MakeQuestion(1);
            var run = Run(BoardRun.LoadAsync(new LocalExamRound(new[] { ExamSessionTests.MakeQuestion(1) },
                catalog: new[] { found }), 1));

            Run(run.OpenQuestionAsync(found.Question.Id));

            Assert.IsFalse(run.IsFreeflow);
            Assert.AreEqual(1, run.Count);
        }

        [Test]
        public void Run_ChosenQuestion_JoinsOnlyOnceOpened()
        {
            var found = ExamSessionTests.MakeQuestion(1);
            var run = BoardRun.StartFreeflow(new LocalExamRound(Array.Empty<KeyedQuestion>(), catalog: new[] { found }));

            Run(run.AddQuestionAsync(found.Question.Id));

            Assert.AreEqual(0, run.Count, "added, but the player turned away before it opened");
            Assert.IsFalse(run.Has(found.Question.Id));
            Assert.IsTrue(run.TryOpen(found.Question.Id, out var session), "opens without a request");
            Assert.AreSame(found.Question, session.Current);
            CollectionAssert.AreEqual(new[] { found.Question.Id }, run.Questions.Select(q => q.Id));
        }

        [Test]
        public void Run_ExplorationQuestionLeftUnsolved_IsUnsolvedById()
        {
            var found = ExamSessionTests.MakeQuestion(1);
            var run = BoardRun.StartFreeflow(new LocalExamRound(Array.Empty<KeyedQuestion>(), catalog: new[] { found }),
                BoardMode.Explore);

            var session = Run(run.OpenQuestionAsync(found.Question.Id));
            Run(session.AnswerAsync(0));

            Assert.IsTrue(run.IsAnswered(found.Question.Id));
            Assert.IsTrue(run.IsUnsolved(found.Question.Id), "search says TRY AGAIN, not ANSWERED");
            session.GiveUp();
            Assert.IsFalse(run.IsUnsolved(found.Question.Id));
            Assert.IsFalse(run.IsUnsolved("other"));
        }

        [Test]
        public void Run_IsSettled_OnlyWithNothingOpenUnansweredOrUnsolved()
        {
            var found = ExamSessionTests.MakeQuestion(1);
            var run = BoardRun.StartFreeflow(new LocalExamRound(Array.Empty<KeyedQuestion>(), catalog: new[] { found }),
                BoardMode.Explore);
            Assert.IsTrue(run.IsSettled, "nothing played yet");

            var session = Run(run.OpenQuestionAsync(found.Question.Id));
            Assert.IsFalse(run.IsSettled, "opened, unanswered");
            Run(session.AnswerAsync(0));
            Assert.IsFalse(run.IsSettled, "answered wrong, still to solve");
            session.GiveUp();
            Assert.IsTrue(run.IsSettled);
            Assert.IsFalse(run.IsDone, "a freeflow game is never done");
        }

        [Test]
        public void Restore_TakesTheSavedOrder_ThenTheRoundsOtherPlayedOnes_AndAllowsNone()
        {
            var keyed = Enumerable.Range(0, 4).Select(_ => ExamSessionTests.MakeQuestion(1)).ToArray();
            var round = new Resumable(keyed);
            // keyed[1] was answered but never saved; keyed[0] and keyed[3] the round holds and nothing happened to.
            var review = Run(round.SubmitAnswerAsync(keyed[1].Question.Id, 1));
            var resumed = new ResumedRound(round,
                new System.Collections.Generic.Dictionary<string, AnswerReview> { [keyed[1].Question.Id] = review },
                null, 0);

            var run = BoardRun.Restore(resumed, new[] { keyed[2].Question.Id, "gone" }, freeflow: true);
            var none = BoardRun.Restore(new ResumedRound(new Resumable(Array.Empty<KeyedQuestion>()), null, null, 0),
                Array.Empty<string>(), freeflow: true);

            Assert.IsTrue(run.IsFreeflow);
            CollectionAssert.AreEqual(new[] { keyed[2], keyed[1] }.Select(k => k.Question.Id),
                run.Questions.Select(q => q.Id));
            Assert.AreEqual(1, run.AnsweredCount);
            Assert.IsTrue(run.TryOpen(keyed[0].Question.Id, out _), "an unplayed one waits off the game");
            CollectionAssert.AreEqual(new[] { keyed[2], keyed[1], keyed[0] }.Select(k => k.Question.Id),
                run.Questions.Select(q => q.Id), "and joins once opened");
            Assert.AreEqual(0, none.Count);
            Assert.Throws<RoundNotFoundException>(() =>
                BoardRun.Restore(new ResumedRound(new Resumable(keyed), null, null, 0), Array.Empty<string>()),
                "a board still needs crates");
        }

        [Test]
        public void MockService_StartsAnEmptyRound_ThatAddsEitherExam()
        {
            var service = new MockQuestionService(latencyMs: 0);

            var round = Run(service.StartRoundAsync(BoardRequest.Freeflow()));
            var results = Run(service.SearchAsync("the"));

            Assert.IsEmpty(round.Questions);
            Assert.IsFalse(round.HasMore);
            Assert.IsNotEmpty(results);
            Assert.AreEqual(results[0].Id, Run(round.AddQuestionAsync(results[0].Id)).Id);
        }

        // ---------- the backend ----------

        [Test]
        public void ApiService_AsksForAnEmptyRound_OfBothExams()
        {
            var transport = new ApiQuestionServiceTests.FakeTransport().Reply(201, Contract("v2_round_empty.json"));

            var round = Run(MakeService(transport).StartRoundAsync(BoardRequest.Freeflow(BoardMode.Explore)));

            Assert.IsEmpty(round.Questions);
            Assert.IsFalse(round.HasMore);
            Assert.AreEqual(3, round.FiftyFiftyCharges);
            Assert.AreEqual(RoundId, ((IResumableRound)round).RoundId);
            Assert.AreEqual("http://api.test/v2/game/rounds", transport.Requests[0].Url);
            var body = transport.Requests[0].Body;
            StringAssert.Contains("\"empty\":true", body);
            StringAssert.Contains("\"kind\":\"\"", body);
            StringAssert.Contains("\"assessment_type\":\"any\"", body);
            StringAssert.Contains($"\"max_answers\":{Question.MaxAnswers}", body);
        }

        [Test]
        public void ApiService_ResumesAFreeflowRound_WithItsQuestionsOfBothExams()
        {
            var transport = new ApiQuestionServiceTests.FakeTransport()
                .Reply(200, Contract("v2_round_state_empty.json"));

            var resumed = Run(MakeService(transport).ResumeRoundAsync(RoundId));
            // Q5 was opened (saved) but not answered; Q1 was answered.
            var run = BoardRun.Restore(resumed, new[] { Q5 }, freeflow: true);
            var unsaved = BoardRun.Restore(resumed, Array.Empty<string>(), freeflow: true);

            Assert.IsFalse(resumed.Round.HasMore, "an empty round serves no batches");
            CollectionAssert.AreEqual(new[] { Q1 }, unsaved.Questions.Select(q => q.Id), "only what was played");
            CollectionAssert.AreEqual(new[] { Q5, Q1 }, run.Questions.Select(q => q.Id));
            CollectionAssert.AreEqual(new[] { ExamKind.Developer, ExamKind.Architect }, run.Questions.Select(q => q.Kind));
            Assert.IsTrue(run.IsAnswered(Q1));
            Assert.IsFalse(run.IsAnswered(Q5));
            Assert.AreEqual(1, run.AnsweredCount);
        }
        sealed class Resumable : IResumableRound
        {
            readonly LocalExamRound _inner;

            public Resumable(KeyedQuestion[] questions) => _inner = new LocalExamRound(questions);

            public string RoundId => "round";
            public System.Collections.Generic.IReadOnlyList<Question> Questions => _inner.Questions;
            public int FiftyFiftyCharges => _inner.FiftyFiftyCharges;
            public bool HasMore => false;

            public Task<AnswerReview> SubmitAnswerAsync(string questionId, int answerIndex,
                CancellationToken cancellationToken = default) =>
                _inner.SubmitAnswerAsync(questionId, answerIndex, cancellationToken);

            public Task<FiftyFiftyResult> EliminateAsync(string questionId, CancellationToken cancellationToken = default) =>
                _inner.EliminateAsync(questionId, cancellationToken);

            public Task<Question> AddQuestionAsync(string questionId, CancellationToken cancellationToken = default) =>
                _inner.AddQuestionAsync(questionId, cancellationToken);

            public Task<System.Collections.Generic.IReadOnlyList<Question>> FetchMoreAsync(
                CancellationToken cancellationToken = default) =>
                _inner.FetchMoreAsync(cancellationToken);
        }
    }
}
