using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    public class BoardRunTests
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

        static KeyedQuestion[] Keyed(int count) =>
            Enumerable.Range(0, count).Select(_ => ExamSessionTests.MakeQuestion(1)).ToArray();

        static BoardRun Load(IExamRound round, int target) => Run(BoardRun.LoadAsync(round, target));

        [Test]
        public void Load_FetchesBatchesUpToTheTarget()
        {
            var first = Keyed(3);
            var more = Keyed(10);

            var run = Load(new LocalExamRound(first, more: more, batchSize: 4), 9);

            Assert.AreEqual(9, run.Count);
            CollectionAssert.AreEqual(
                first.Concat(more).Take(9).Select(k => k.Question.Id), run.Questions.Select(q => q.Id));
            Assert.IsNull(run.LoadError);
        }

        [Test]
        public void Load_RoundUsedUp_HasWhatThereIs()
        {
            var run = Load(new LocalExamRound(Keyed(2), more: Keyed(3)), 24);

            Assert.AreEqual(5, run.Count);
        }

        [Test]
        public void Load_RepeatedQuestion_IsOnTheBoardOnce()
        {
            var first = Keyed(2);
            var round = new ScriptedRound(new LocalExamRound(first),
                new[] { first[0].Question, Keyed(1)[0].Question });

            var run = Load(round, 24);

            Assert.AreEqual(3, run.Count);
        }

        [Test]
        public void Load_LaterBatchFails_KeepsWhatLoaded()
        {
            var failure = new InvalidOperationException("offline");
            var round = new ScriptedRound(new LocalExamRound(Keyed(2))) { Failure = failure };

            var run = Load(round, 24);

            Assert.AreEqual(2, run.Count);
            Assert.AreSame(failure, run.LoadError);
        }

        [Test]
        public void Load_LaterBatchHasABadQuestion_AddsNoneOfIt()
        {
            var round = new ScriptedRound(new LocalExamRound(Keyed(2)),
                new[] { Keyed(1)[0].Question, null });

            var run = Load(round, 24);

            Assert.AreEqual(2, run.Count);
            Assert.IsInstanceOf<FormatException>(run.LoadError);
        }

        [Test]
        public void Load_Cancelled_Throws()
        {
            var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var round = new LocalExamRound(Keyed(2), more: Keyed(2));

            Assert.Catch<OperationCanceledException>(() => Run(BoardRun.LoadAsync(round, 4, cancellation.Token)));
        }

        [Test]
        public void Load_NoQuestions_Throws()
        {
            Assert.Throws<NoQuestionsException>(() => Load(new LocalExamRound(Array.Empty<KeyedQuestion>()), 4));
        }

        [Test]
        public void Answers_InAnyOrder_AreScoredWithoutLives()
        {
            var run = Load(new LocalExamRound(Keyed(5)), 5);

            foreach (var index in new[] { 4, 0, 1, 2 })
                Run(run.Open(index).AnswerAsync(0));
            Run(run.Open(3).AnswerAsync(1));

            Assert.AreEqual(CrateState.Wrong, run.StateOf(4));
            Assert.AreEqual(CrateState.Right, run.StateOf(3));
            Assert.AreEqual(1, run.Score);
            Assert.AreEqual(5, run.AnsweredCount);
            Assert.IsTrue(run.IsComplete);
        }

        [TestCase(0, 10)]
        [TestCase(1, 10)]
        [TestCase(2, 20)]
        [TestCase(3, 30)]
        [TestCase(4, 30)]
        public void GoldReward_GrowsWithDifficulty(int difficulty, int gold)
        {
            Assert.AreEqual(gold, GoldReward.For(new Question { Difficulty = difficulty }));
        }

        [Test]
        public void Gold_IsEarnedByRightAnswersOnly_AndOnce()
        {
            var keyed = Keyed(3);
            keyed[0].Question.Difficulty = 3;
            keyed[1].Question.Difficulty = 2;
            var run = Load(new LocalExamRound(keyed), 3);
            Assert.AreEqual(0, run.Gold);

            Run(run.Open(0).AnswerAsync(1));
            Assert.AreEqual(30, run.Gold);
            Run(run.Open(1).AnswerAsync(0));
            Assert.AreEqual(30, run.Gold);
            run.Open(0);
            Assert.AreEqual(30, run.Gold);
            Run(run.Open(2).AnswerAsync(1));
            Assert.AreEqual(40, run.Gold);
        }

        [Test]
        public void Open_Again_ShowsTheSameSession()
        {
            var run = Load(new LocalExamRound(Keyed(2)), 2);
            var session = run.Open(0);
            Assert.AreEqual(CrateState.Unopened, run.StateOf(0));
            Run(session.AnswerAsync(1));

            Assert.AreSame(session, run.Open(0));
            Assert.IsTrue(run.Open(0).IsCurrentAnswered);
            Assert.IsTrue(session.IsLastQuestion);
            Assert.IsFalse(session.NeedsMore);
            Assert.IsFalse(run.IsComplete);
        }

        [Test]
        public void FiftyFifty_ChargesAreSharedByTheCrates()
        {
            var run = Load(new LocalExamRound(Keyed(3), new Random(1), 2), 3);
            var untouched = run.Open(2);

            Assert.IsTrue(Run(run.Open(0).EliminateAsync()));
            Assert.AreEqual(1, run.Open(1).FiftyFiftyRemaining);
            Assert.IsTrue(Run(run.Open(1).EliminateAsync()));

            Assert.AreEqual(0, run.FiftyFiftyRemaining);
            Assert.AreSame(untouched, run.Open(2));
            Assert.IsFalse(untouched.CanEliminate);
            // The first crate keeps what 50/50 removed.
            Assert.IsTrue(run.Open(0).IsCurrentEliminated);
            Assert.AreEqual(0, run.Open(0).FiftyFiftyRemaining);
        }

        [Test]
        public void Streak_RunsOverTheCrates_AndGivesAChargeBackToAll()
        {
            var run = Load(new LocalExamRound(Keyed(4), new Random(1), 1), 4);
            var untouched = run.Open(3);
            Run(run.Open(3).EliminateAsync());
            Assert.AreEqual(0, run.FiftyFiftyRemaining);

            // Keyed questions have answer 1 as the correct one; the crates are answered out of order.
            Run(run.Open(2).AnswerAsync(1));
            Run(run.Open(0).AnswerAsync(1));
            Assert.AreEqual(2, run.CorrectStreak);
            var third = run.Open(1);
            Run(third.AnswerAsync(1));

            Assert.AreEqual(0, run.CorrectStreak);
            Assert.AreEqual(1, run.FiftyFiftyRemaining);
            Assert.AreEqual(1, third.FiftyFiftyRemaining);
            Assert.AreSame(untouched, run.Open(3));
            Assert.AreEqual(1, untouched.FiftyFiftyRemaining);
        }

        [Test]
        public void OpenQuestion_OnTheBoard_IsItsCrate()
        {
            var keyed = Keyed(2);
            var run = Load(new LocalExamRound(keyed), 2);

            var session = Run(run.OpenQuestionAsync(keyed[1].Question.Id));

            Assert.AreSame(run.Open(1), session);
        }

        [Test]
        public void OpenQuestion_OffTheBoard_IsPlayedWithoutCounting()
        {
            var found = ExamSessionTests.MakeQuestion(1);
            var run = Load(new LocalExamRound(Keyed(2), catalog: new[] { found }), 2);

            Assert.IsFalse(run.Has(found.Question.Id));
            var session = Run(run.OpenQuestionAsync(found.Question.Id));
            Assert.IsTrue(run.Has(found.Question.Id));
            Assert.IsFalse(run.IsAnswered(found.Question.Id));
            Run(session.AnswerAsync(1));

            Assert.AreSame(session, Run(run.OpenQuestionAsync(found.Question.Id)));
            Assert.IsTrue(run.IsAnswered(found.Question.Id));
            Assert.AreEqual(2, run.Count);
            Assert.AreEqual(0, run.Score);
            Assert.AreEqual(0, run.Gold);
            Assert.AreEqual(0, run.AnsweredCount);
        }

        [Test]
        public void OpenQuestion_Unknown_ChangesNothing()
        {
            var run = Load(new LocalExamRound(Keyed(2)), 2);

            Assert.Throws<ArgumentException>(() => Run(run.OpenQuestionAsync("missing")));
            Assert.IsFalse(run.IsBusy);
        }

        /// <summary>A round whose later batches are given, or fail.</summary>
        sealed class ScriptedRound : IExamRound
        {
            readonly IExamRound _inner;
            readonly Queue<IReadOnlyList<Question>> _batches;

            public ScriptedRound(IExamRound inner, params IReadOnlyList<Question>[] batches)
            {
                _inner = inner;
                _batches = new Queue<IReadOnlyList<Question>>(batches);
            }

            public Exception Failure { get; set; }
            public IReadOnlyList<Question> Questions => _inner.Questions;
            public int FiftyFiftyCharges => _inner.FiftyFiftyCharges;
            public bool HasMore => _batches.Count > 0 || Failure != null;

            public Task<AnswerReview> SubmitAnswerAsync(string questionId, int answerIndex,
                CancellationToken cancellationToken = default) =>
                _inner.SubmitAnswerAsync(questionId, answerIndex, cancellationToken);

            public Task<FiftyFiftyResult> EliminateAsync(string questionId, CancellationToken cancellationToken = default) =>
                _inner.EliminateAsync(questionId, cancellationToken);

            public Task<Question> AddQuestionAsync(string questionId, CancellationToken cancellationToken = default) =>
                _inner.AddQuestionAsync(questionId, cancellationToken);

            public Task<IReadOnlyList<Question>> FetchMoreAsync(CancellationToken cancellationToken = default) =>
                _batches.Count > 0
                    ? Task.FromResult(_batches.Dequeue())
                    : Task.FromException<IReadOnlyList<Question>>(Failure);
        }
    }
}
