using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExamCards.Exam.Api;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    /// <summary>Exploration boards (try until solved) and the partly-works crate.</summary>
    public class ExplorationTests
    {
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

        /// <summary>A question whose correct answer is 1; answer 0 would partly work, the others fail.</summary>
        static KeyedQuestion Keyed()
        {
            var keyed = ExamSessionTests.MakeQuestion(1);
            keyed.Review.Resolution = new Resolution
            {
                Rule = "The rule.",
                Options = Enumerable.Range(0, keyed.Question.Answers.Count).Select(i => new AnswerOutcome
                {
                    Index = i,
                    IsCorrect = i == 1,
                    Impact = i == 1 ? AnswerImpact.Success : i == 0 ? AnswerImpact.Partial : AnswerImpact.Failure,
                    Consequence = "Consequence " + i,
                    Finding = "Finding " + i,
                    NextMove = "Next " + i,
                    Reason = "Reason " + i,
                    Misconception = i == 1 ? string.Empty : "Misconception " + i,
                    Gaps = new[] { "Gap " + i },
                    SupportedRequirements = new[] { "Requirement " + i },
                }).ToArray(),
            };
            return keyed;
        }

        static BoardRun Board(BoardMode mode, params KeyedQuestion[] keyed) =>
            Run(BoardRun.LoadAsync(new LocalExamRound(keyed), keyed.Length, CancellationToken.None, mode));

        [Test]
        public void Request_KeepsItsMode_AndAnOldOneIsClassic()
        {
            var request = new BoardRequest(BoardFilter.Tag, "a-tag", 12, "A tag", BoardMode.Explore);

            var loaded = BoardRequest.TryParse(request.Serialize());
            var old = BoardRequest.TryParse(string.Join("\u001f", (int)BoardFilter.All, 24, "", ""));

            Assert.AreEqual(BoardMode.Explore, loaded.Mode);
            Assert.AreEqual(BoardMode.Explore, loaded.WithCount(24).Mode);
            Assert.AreEqual(BoardMode.Classic, old.Mode);
            Assert.AreEqual(24, old.Count);
            Assert.IsNull(BoardRequest.TryParse(string.Join("\u001f", (int)BoardFilter.All, 24, "", "", 7)));
        }

        [Test]
        public void Classic_AWrongAnswer_RevealsAtOnce()
        {
            var session = Board(BoardMode.Classic, Keyed()).Open(0);

            Run(session.AnswerAsync(2));

            Assert.IsTrue(session.IsRevealed);
            Assert.IsFalse(session.Try(1));
            Assert.AreEqual("Reason 3", session.ShownOutcome(3).Reason);
        }

        [Test]
        public void Explore_AWrongAnswer_HoldsTheKeyBack()
        {
            var session = Board(BoardMode.Explore, Keyed()).Open(0);

            Run(session.AnswerAsync(2));

            Assert.IsTrue(session.IsExploring);
            Assert.IsNull(session.ShownOutcome(1), "an untried card shows nothing");
            var tried = session.ShownOutcome(2);
            Assert.AreEqual("Consequence 2", tried.Consequence);
            Assert.AreEqual("Next 2", tried.NextMove);
            Assert.IsEmpty(tried.Reason);
            Assert.IsEmpty(tried.Misconception);
            Assert.IsEmpty(tried.Gaps);
            Assert.IsEmpty(tried.SupportedRequirements);
        }

        [Test]
        public void Explore_TriesUntilSolved_WithoutChangingTheScore()
        {
            var run = Board(BoardMode.Explore, Keyed());
            var session = run.Open(0);
            Run(session.AnswerAsync(2));

            Assert.IsTrue(session.Try(0));
            Assert.IsFalse(session.Try(0), "a card is tried once");
            Assert.IsFalse(session.Try(2), "so is the one answered");
            Assert.IsTrue(session.IsExploring);
            Assert.IsTrue(session.Try(1));

            Assert.IsTrue(session.IsRevealed);
            Assert.AreEqual(2, session.AnsweredIndex);
            Assert.AreEqual(0, session.Score);
            Assert.AreEqual(0, session.CorrectStreak);
            Assert.AreEqual(ExamSession.MaxLives - 1, session.Lives);
            Assert.AreEqual(CrateState.Wrong, run.StateOf(0));
            Assert.AreEqual("Reason 3", session.ShownOutcome(3).Reason);
        }

        [Test]
        public void Explore_ARightFirstAnswer_RevealsAtOnce()
        {
            var session = Board(BoardMode.Explore, Keyed()).Open(0);

            Run(session.AnswerAsync(1));

            Assert.IsTrue(session.IsRevealed);
        }

        [Test]
        public void Explore_TheBoardIsDoneOnlyOnceEveryQuestionIsSolvedOrGivenUp()
        {
            var run = Board(BoardMode.Explore, Keyed());
            var session = run.Open(0);
            Run(session.AnswerAsync(2));

            Assert.IsTrue(run.IsComplete);
            Assert.IsTrue(run.IsUnsolved(0));
            Assert.IsFalse(run.IsDone);

            Assert.IsTrue(session.GiveUp());

            Assert.IsTrue(session.IsRevealed);
            Assert.IsTrue(run.IsDone);
        }

        [Test]
        public void Explore_MultiSelect_IsRevealedOnceEveryCorrectCardIsTried()
        {
            var round = Run(new MockQuestionService(latencyMs: 0)
                .StartRoundAsync(new BoardRequest(BoardFilter.Tag, "sample/secrets", 12)));
            var session = new ExamSession(round, BoardMode.Explore);
            Run(session.AnswerAsync(0));
            Run(session.AnswerAsync(1));

            Assert.IsTrue(session.IsExploring);
            var found = session.ShownOutcome(0);
            Assert.IsEmpty(found.Consequence, "a correct card's story may name the other");
            Assert.IsTrue(session.Try(2));
            Assert.IsTrue(session.IsRevealed);
            Assert.IsFalse(session.IsCurrentCorrect);
        }

        [Test]
        public void PartlyWorkingAnswer_IsItsOwnCrateState_AndCountsAsAnswered()
        {
            var run = Board(BoardMode.Classic, Keyed());

            Run(run.Open(0).AnswerAsync(0));

            Assert.AreEqual(CrateState.Partial, run.StateOf(0));
            Assert.AreEqual(1, run.AnsweredCount);
            Assert.AreEqual(0, run.Score);
            Assert.IsTrue(run.IsDone);
        }

        [Test]
        public void Tries_SurviveTheSaveFile_AndARestore()
        {
            var keyed = new[] { Keyed(), Keyed() };
            var ids = keyed.Select(k => k.Question.Id).ToArray();
            var run = Board(BoardMode.Explore, keyed);
            Run(run.Open(0).AnswerAsync(2));
            run.Open(0).Try(3);
            Run(run.Open(1).AnswerAsync(0));
            run.Open(1).GiveUp();

            var path = Path.Combine(Path.GetTempPath(), "examcards-tries-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var store = new BoardProgressStore(path);
                store.Save(new BoardProgress
                {
                    roundId = "round",
                    request = BoardRequest.All(12, BoardMode.Explore).Serialize(),
                    questionIds = ids,
                    tries = run.SavedTries(),
                });
                var saved = store.Load();

                var reviews = new System.Collections.Generic.Dictionary<string, AnswerReview>
                {
                    [ids[0]] = keyed[0].ReviewFor(2),
                    [ids[1]] = keyed[1].ReviewFor(0),
                };
                var restored = BoardRun.Restore(new ResumedRound(new Resumable(keyed), reviews, null, 0), ids,
                    BoardRequest.TryParse(saved.request).Mode, saved.tries);

                CollectionAssert.AreEqual(new[] { 3 }, restored.Open(0).Tries);
                Assert.IsTrue(restored.Open(0).IsExploring);
                Assert.IsTrue(restored.Open(1).HasGivenUp);
                Assert.IsTrue(restored.Open(1).IsRevealed);
            }
            finally
            {
                File.Delete(path);
            }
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
                throw new InvalidOperationException("Restoring and trying ask the round nothing.");

            public Task<FiftyFiftyResult> EliminateAsync(string questionId, CancellationToken cancellationToken = default) =>
                throw new InvalidOperationException("Restoring and trying ask the round nothing.");

            public Task<Question> AddQuestionAsync(string questionId, CancellationToken cancellationToken = default) =>
                throw new InvalidOperationException("Restoring and trying ask the round nothing.");

            public Task<System.Collections.Generic.IReadOnlyList<Question>> FetchMoreAsync(
                CancellationToken cancellationToken = default) =>
                throw new InvalidOperationException("Restoring and trying ask the round nothing.");
        }
    }
}
