using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    public class ExamSessionTests
    {
        internal static AnswerTool[] MakeTools() => new[]
        {
            new AnswerTool { Index = 0, Text = "a" },
            new AnswerTool { Index = 1, Text = "b" },
            new AnswerTool { Index = 2, Text = "c" },
            new AnswerTool { Index = 3, Text = "d" },
        };

        internal static PromptReview MakeReview(string text) => new PromptReview
        {
            Explanation = text + " explanation",
            Feedbacks = new[] { "fa", "fb", "fc", "fd" },
        };

        internal static KeyedQuestion MakeQuestion(int correctIndex) => new KeyedQuestion
        {
            Question = new Question
            {
                Id = Guid.NewGuid().ToString(),
                Text = "original",
                Tools = MakeTools(),
            },
            Review = new AnswerReview
            {
                CorrectIndex = correctIndex,
                Review = MakeReview("original"),
            },
        };

        static ExamSession MakeSession(params KeyedQuestion[] questions) => new ExamSession(new LocalExamRound(questions));

        static ExamSession MakeSession(Random random, int charges, params KeyedQuestion[] questions) =>
            new ExamSession(new LocalExamRound(questions, random, charges));

        SynchronizationContext _savedContext;

        // Without Unity's context, a continuation runs inline when PendingRound completes its task, instead of
        // being queued to the main thread that Run is blocking.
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

        static AnswerResult Answer(ExamSession session, int index) => Run(session.AnswerAsync(index));
        static bool Eliminate(ExamSession session) => Run(session.EliminateAsync());

        [Test]
        public void Answer_Correct_IncrementsScore()
        {
            var session = MakeSession(MakeQuestion(2));

            var result = Answer(session, 2);

            Assert.IsTrue(result.IsCorrect);
            Assert.AreEqual(2, result.CorrectIndex);
            Assert.AreEqual(1, session.Score);
            Assert.AreEqual(ExamSession.MaxLives, session.Lives);
        }

        [Test]
        public void Answer_Wrong_CostsALifeAndReportsCorrectIndex()
        {
            var session = MakeSession(MakeQuestion(2));

            var result = Answer(session, 0);

            Assert.IsFalse(result.IsCorrect);
            Assert.AreEqual(2, result.CorrectIndex);
            Assert.AreEqual(0, session.Score);
            Assert.AreEqual(ExamSession.MaxLives - 1, session.Lives);
        }

        [Test]
        public void Answer_SetsReview()
        {
            var question = MakeQuestion(1);
            var session = MakeSession(question);
            Assert.IsNull(session.CurrentReview);

            Answer(session, 1);
            Assert.AreEqual(1, session.CurrentReview.CorrectIndex);
            Assert.AreSame(question.Review.Review, session.CurrentReview.Review);
        }

        [Test]
        public void Answer_Twice_Throws()
        {
            var session = MakeSession(MakeQuestion(0));
            Answer(session, 0);

            Assert.Throws<InvalidOperationException>(() => Answer(session, 1));
        }

        [TestCase(-1)]
        [TestCase(4)]
        public void Answer_OutOfRange_Throws(int index)
        {
            var session = MakeSession(MakeQuestion(0));

            Assert.Throws<ArgumentOutOfRangeException>(() => Answer(session, index));
        }

        [Test]
        public void Answer_WhileARequestRuns_Throws()
        {
            var round = new PendingRound(MakeQuestion(0));
            var session = new ExamSession(round);

            var first = session.AnswerAsync(0);
            Assert.IsTrue(session.IsBusy);
            Assert.IsFalse(session.CanEliminate);
            Assert.Throws<InvalidOperationException>(() => Run(session.AnswerAsync(1)));

            round.Complete();
            Run(first);
            Assert.IsFalse(session.IsBusy);
            Assert.AreEqual(0, session.AnsweredIndex);
        }

        [Test]
        public void Answer_WhenTheRoundFails_ChangesNothingAndCanBeRetried()
        {
            var round = new PendingRound(MakeQuestion(0));
            var session = new ExamSession(round);

            var failed = session.AnswerAsync(0);
            round.Fail(new InvalidOperationException("offline"));
            Assert.Throws<InvalidOperationException>(() => Run(failed));
            Assert.IsFalse(session.IsBusy);
            Assert.IsFalse(session.IsCurrentAnswered);
            Assert.AreEqual(ExamSession.MaxLives, session.Lives);

            var retry = session.AnswerAsync(0);
            round.Complete();
            Assert.IsTrue(Run(retry).IsCorrect);
        }

        [Test]
        public void Answer_ReviewThatDoesNotFit_ThrowsFormatException()
        {
            var question = MakeQuestion(0);
            var round = new PendingRound(question);
            var session = new ExamSession(round);

            var pending = session.AnswerAsync(0);
            round.Complete(new AnswerReview { CorrectIndex = 9, Review = MakeReview("x") });

            Assert.Throws<FormatException>(() => Run(pending));
            Assert.IsFalse(session.IsCurrentAnswered);
        }

        [Test]
        public void MoveNext_WalksAllQuestionsThenStops()
        {
            var session = MakeSession(MakeQuestion(0), MakeQuestion(1));

            Assert.AreEqual(0, session.CurrentIndex);
            Answer(session, 0);
            Assert.IsTrue(session.MoveNext());
            Assert.AreEqual(1, session.CurrentIndex);
            Assert.IsFalse(session.IsCurrentAnswered);
            Assert.IsNull(session.CurrentReview);
            Answer(session, 1);
            Assert.IsFalse(session.MoveNext());
            Assert.AreEqual(1, session.CurrentIndex);
            Assert.AreEqual(2, session.Score);
        }

        [Test]
        public void MoveNext_Unanswered_Throws()
        {
            var session = MakeSession(MakeQuestion(0), MakeQuestion(1));

            Assert.Throws<InvalidOperationException>(() => session.MoveNext());
            Assert.AreEqual(0, session.CurrentIndex);
        }

        [Test]
        public void MoveNext_PastLastQuestion_FinishesExam()
        {
            var session = MakeSession(MakeQuestion(0));
            Answer(session, 0);
            Assert.IsFalse(session.IsFinished);

            Assert.IsFalse(session.MoveNext());

            Assert.IsTrue(session.IsFinished);
        }

        [Test]
        public void MoveNext_OutOfLives_FinishesExam()
        {
            var session = MakeSession(Enumerable.Range(0, ExamSession.MaxLives + 1).Select(_ => MakeQuestion(0)).ToArray());
            for (var i = 0; i < ExamSession.MaxLives - 1; i++)
            {
                Answer(session, 1);
                Assert.IsTrue(session.MoveNext());
            }

            Answer(session, 1);

            Assert.AreEqual(0, session.Lives);
            Assert.IsFalse(session.MoveNext());
            Assert.IsTrue(session.IsFinished);
        }

        [Test]
        public void AnsweredIndex_TracksPickAndClearsOnNextQuestion()
        {
            var session = MakeSession(MakeQuestion(0), MakeQuestion(1));
            Assert.IsNull(session.AnsweredIndex);

            Answer(session, 3);
            Assert.AreEqual(3, session.AnsweredIndex);

            session.MoveNext();
            Assert.IsNull(session.AnsweredIndex);
        }

        [Test]
        public void AnsweredCount_CountsTheCurrentQuestionOnceAnswered()
        {
            var session = MakeSession(MakeQuestion(0), MakeQuestion(1));
            Assert.AreEqual(0, session.AnsweredCount);

            Answer(session, 0);
            Assert.AreEqual(1, session.AnsweredCount);

            session.MoveNext();
            Assert.AreEqual(1, session.AnsweredCount);

            Answer(session, 1);
            Assert.AreEqual(2, session.AnsweredCount);
        }

        [Test]
        public void Constructor_EmptyRound_Throws()
        {
            Assert.Throws<ArgumentException>(() => MakeSession());
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void Eliminate_RemovesTwoWrongAnswersAndKeepsTheCorrectOne(int correctIndex)
        {
            for (var seed = 0; seed < 20; seed++)
            {
                var session = MakeSession(new Random(seed), 2, MakeQuestion(correctIndex));

                Assert.IsTrue(Eliminate(session));

                var eliminated = 0;
                for (var i = 0; i < 4; i++)
                    eliminated += session.IsEliminated(i) ? 1 : 0;
                Assert.AreEqual(ExamSession.EliminatedPerUse, eliminated);
                Assert.IsFalse(session.IsEliminated(correctIndex));
            }
        }

        [Test]
        public void Eliminate_UsesACharge_AndWorksOncePerQuestion()
        {
            var session = MakeSession(MakeQuestion(0), MakeQuestion(0));
            Assert.AreEqual(3, session.FiftyFiftyRemaining);

            Assert.IsTrue(Eliminate(session));
            Assert.AreEqual(2, session.FiftyFiftyRemaining);
            Assert.IsFalse(Eliminate(session));
            Assert.AreEqual(2, session.FiftyFiftyRemaining);
        }

        [Test]
        public void Eliminate_StartsWithTheRoundsCharges_AndRunsOut()
        {
            var session = MakeSession(null, 1, MakeQuestion(0), MakeQuestion(0));
            Assert.AreEqual(1, session.FiftyFiftyRemaining);
            Eliminate(session);
            Answer(session, 0);
            session.MoveNext();

            Assert.IsFalse(session.CanEliminate);
            Assert.IsFalse(Eliminate(session));
        }

        [Test]
        public void Eliminate_AfterAnswering_ReturnsFalse()
        {
            var session = MakeSession(MakeQuestion(0));
            Answer(session, 0);

            Assert.IsFalse(Eliminate(session));
            Assert.AreEqual(3, session.FiftyFiftyRemaining);
        }

        [Test]
        public void Answers_ThreeCorrectInARow_GiveACharge_Back()
        {
            var session = MakeSession(null, 1, MakeQuestion(0), MakeQuestion(0), MakeQuestion(0), MakeQuestion(0));
            Eliminate(session);
            Assert.AreEqual(0, session.FiftyFiftyRemaining);

            for (var i = 1; i <= 2; i++)
            {
                Answer(session, 0);
                Assert.AreEqual(i, session.CorrectStreak);
                Assert.AreEqual(0, session.FiftyFiftyRemaining);
                session.MoveNext();
            }
            Answer(session, 0);

            Assert.AreEqual(0, session.CorrectStreak);
            Assert.AreEqual(1, session.FiftyFiftyRemaining);
            session.MoveNext();
            Assert.IsTrue(session.CanEliminate);
        }

        [Test]
        public void Answer_ReviewWithoutCharges_KeepsTheSessionsCount()
        {
            var round = new PendingRound(MakeQuestion(0));
            var session = new ExamSession(round);

            var pending = session.AnswerAsync(0);
            round.Complete();
            Run(pending);

            Assert.AreEqual(2, session.FiftyFiftyRemaining);
            Assert.AreEqual(0, session.CorrectStreak);
        }

        [Test]
        public void Eliminate_InvalidIndicesFromTheRound_ThrowsAndKeepsTheCharge()
        {
            var round = new PendingRound(MakeQuestion(0));
            var session = new ExamSession(round);

            var pending = session.EliminateAsync();
            round.CompleteElimination(new[] { 1, 1 });

            Assert.Throws<FormatException>(() => Run(pending));
            Assert.IsFalse(session.IsCurrentEliminated);
            Assert.AreEqual(2, session.FiftyFiftyRemaining);
        }

        [Test]
        public void Answer_EliminatedOption_Throws()
        {
            var session = MakeSession(new Random(1), 2, MakeQuestion(0));
            Eliminate(session);
            var eliminated = Enumerable.Range(0, 4).First(session.IsEliminated);

            Assert.Throws<InvalidOperationException>(() => Answer(session, eliminated));
        }

        [Test]
        public void MoveNext_ClearsEliminatedAnswers()
        {
            var session = MakeSession(MakeQuestion(0), MakeQuestion(0));
            Eliminate(session);
            Answer(session, 0);

            session.MoveNext();

            Assert.IsFalse(session.IsCurrentEliminated);
            for (var i = 0; i < 4; i++)
                Assert.IsFalse(session.IsEliminated(i));
        }

        static ExamSession MakeSessionWithCatalog(KeyedQuestion[] questions, params KeyedQuestion[] catalog) =>
            new ExamSession(new LocalExamRound(questions, catalog: catalog));

        static PlayNowOutcome PlayNow(ExamSession session, string id) => Run(session.PlayNowAsync(id));

        [Test]
        public void PlayNow_AfterAnswering_AddsTheQuestionNextAndCountsIt()
        {
            var first = MakeQuestion(0);
            var second = MakeQuestion(0);
            var found = MakeQuestion(2);
            var session = MakeSessionWithCatalog(new[] { first, second }, found);
            Answer(session, 0);

            Assert.AreEqual(PlayNowOutcome.Moved, PlayNow(session, found.Question.Id));

            Assert.AreEqual(1, session.CurrentIndex);
            Assert.AreSame(found.Question, session.Current);
            Assert.AreEqual(3, session.Total);
            Assert.IsFalse(session.IsCurrentAnswered);
            Assert.IsTrue(Answer(session, 2).IsCorrect);
            Assert.AreEqual(2, session.Score);
            Assert.IsTrue(session.MoveNext());
            Assert.AreSame(second.Question, session.Current);
        }

        [Test]
        public void PlayNow_FromAnUnansweredQuestion_ShowsItAgainRightAfter_WithItsEliminatedAnswers()
        {
            var skipped = MakeQuestion(0);
            var found = MakeQuestion(1);
            var session = new ExamSession(new LocalExamRound(new[] { skipped }, new Random(1), 2, new[] { found }));
            Eliminate(session);
            var eliminated = Enumerable.Range(0, 4).Where(session.IsEliminated).ToList();

            PlayNow(session, found.Question.Id);

            Assert.AreEqual(0, session.CurrentIndex);
            Assert.AreSame(found.Question, session.Current);
            Assert.IsFalse(session.IsCurrentEliminated);
            Assert.AreEqual(0, session.AnsweredCount);
            Answer(session, 1);
            session.MoveNext();
            Assert.AreSame(skipped.Question, session.Current);
            CollectionAssert.AreEqual(eliminated, Enumerable.Range(0, 4).Where(session.IsEliminated));
            Assert.AreEqual(1, session.FiftyFiftyRemaining);
        }

        [Test]
        public void PlayNow_ALaterQuestionOfTheRound_MovesItUpWithoutAddingIt()
        {
            var a = MakeQuestion(0);
            var b = MakeQuestion(0);
            var c = MakeQuestion(0);
            var session = MakeSession(a, b, c);
            Answer(session, 0);

            Assert.AreEqual(PlayNowOutcome.Moved, PlayNow(session, c.Question.Id));

            Assert.AreSame(c.Question, session.Current);
            Assert.AreEqual(3, session.Total);
            Answer(session, 0);
            session.MoveNext();
            Assert.AreSame(b.Question, session.Current);
            Answer(session, 0);
            Assert.IsFalse(session.MoveNext());
        }

        [Test]
        public void PlayNow_TheCurrentOrAnAnsweredQuestion_ChangesNothing()
        {
            var a = MakeQuestion(0);
            var b = MakeQuestion(0);
            var session = MakeSession(a, b);
            Answer(session, 0);
            session.MoveNext();

            Assert.AreEqual(PlayNowOutcome.AlreadyCurrent, PlayNow(session, b.Question.Id));
            Assert.AreEqual(PlayNowOutcome.AlreadyAnswered, PlayNow(session, a.Question.Id));
            Assert.AreSame(b.Question, session.Current);
            Assert.AreEqual(2, session.Total);
        }

        [Test]
        public void PlayNow_AnUnknownQuestion_ThrowsAndChangesNothing()
        {
            var a = MakeQuestion(0);
            var session = MakeSession(a);

            Assert.Throws<ArgumentException>(() => PlayNow(session, "missing"));

            Assert.AreSame(a.Question, session.Current);
            Assert.AreEqual(1, session.Total);
            Assert.IsFalse(session.IsBusy);
        }

        [Test]
        public void PlayNow_IsBusyWhileTheRoundAddsTheQuestion()
        {
            var round = new PendingRound(MakeQuestion(0));
            var session = new ExamSession(round);
            var found = MakeQuestion(1).Question;

            var pending = session.PlayNowAsync(found.Id);

            Assert.IsTrue(session.IsBusy);
            Assert.IsFalse(session.CanPlayNow);
            Assert.IsFalse(session.CanEliminate);
            Assert.Throws<InvalidOperationException>(() => Run(session.PlayNowAsync(found.Id)));
            round.CompleteAdd(found);
            Assert.AreEqual(PlayNowOutcome.Moved, Run(pending));
            Assert.AreSame(found, session.Current);
        }

        [Test]
        public void PlayNow_WhenTheRoundAddsAnotherQuestion_ThrowsAndChangesNothing()
        {
            var round = new PendingRound(MakeQuestion(0));
            var session = new ExamSession(round);

            var pending = session.PlayNowAsync("wanted");
            round.CompleteAdd(MakeQuestion(1).Question);

            Assert.Throws<FormatException>(() => Run(pending));
            Assert.AreEqual(1, session.Total);
            Assert.IsFalse(session.IsBusy);
        }

        [Test]
        public void PlayNow_WhenTheRequestFails_ChangesNothing()
        {
            var first = MakeQuestion(0);
            var round = new PendingRound(first);
            var session = new ExamSession(round);

            var pending = session.PlayNowAsync("wanted");
            round.FailAdd(new InvalidOperationException("offline"));

            Assert.Throws<InvalidOperationException>(() => Run(pending));
            Assert.AreSame(first.Question, session.Current);
            Assert.IsFalse(session.IsBusy);
        }

        [Test]
        public void PlayNow_OutOfLivesOrFinished_Throws()
        {
            var found = MakeQuestion(0);
            var session = MakeSessionWithCatalog(
                Enumerable.Range(0, ExamSession.MaxLives).Select(_ => MakeQuestion(0)).ToArray(), found);
            for (var i = 0; i < ExamSession.MaxLives; i++)
            {
                Answer(session, 1);
                if (i < ExamSession.MaxLives - 1)
                    session.MoveNext();
            }

            Assert.IsFalse(session.CanPlayNow);
            Assert.Throws<InvalidOperationException>(() => PlayNow(session, found.Question.Id));
            Assert.IsFalse(session.MoveNext());
            Assert.Throws<InvalidOperationException>(() => PlayNow(session, found.Question.Id));
        }

        /// <summary>A round whose requests finish only when the test says so, like a slow server.</summary>
        sealed class PendingRound : IExamRound
        {
            readonly KeyedQuestion _question;
            TaskCompletionSource<AnswerReview> _answer;
            TaskCompletionSource<FiftyFiftyResult> _elimination;
            TaskCompletionSource<Question> _add;

            public PendingRound(KeyedQuestion question)
            {
                _question = question;
                Questions = new[] { question.Question };
            }

            public IReadOnlyList<Question> Questions { get; }
            public int FiftyFiftyCharges => 2;
            public bool HasMore => false;

            public Task<AnswerReview> SubmitAnswerAsync(string questionId, int answerIndex, CancellationToken cancellationToken = default)
            {
                _answer = new TaskCompletionSource<AnswerReview>();
                return _answer.Task;
            }

            public Task<FiftyFiftyResult> EliminateAsync(string questionId, CancellationToken cancellationToken = default)
            {
                _elimination = new TaskCompletionSource<FiftyFiftyResult>();
                return _elimination.Task;
            }

            public Task<IReadOnlyList<Question>> FetchMoreAsync(CancellationToken cancellationToken = default) =>
                Task.FromResult<IReadOnlyList<Question>>(Array.Empty<Question>());

            public Task<Question> AddQuestionAsync(string questionId, CancellationToken cancellationToken = default)
            {
                _add = new TaskCompletionSource<Question>();
                return _add.Task;
            }

            public void CompleteAdd(Question question) => _add.SetResult(question);
            public void FailAdd(Exception e) => _add.SetException(e);

            public void Complete(AnswerReview review = null) => _answer.SetResult(review ?? _question.Review);
            public void Fail(Exception e) => _answer.SetException(e);
            public void CompleteElimination(IReadOnlyList<int> indices, int remaining = 1) =>
                _elimination.SetResult(new FiftyFiftyResult(indices, remaining));
        }
    }
}
