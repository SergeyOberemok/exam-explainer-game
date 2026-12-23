using System;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    /// <summary>
    /// Multi-select questions ("Select TWO") played one pick at a time, over the mock's sample q6 (A and C are
    /// correct), whose round follows the backend's rules.
    /// </summary>
    public class MultiSelectTests
    {
        const string Q6 = "q6";

        static T Run<T>(Task<T> task) => task.GetAwaiter().GetResult();

        static IExamRound MultiRound() =>
            Run(new MockQuestionService(latencyMs: 0).StartRoundAsync(new BoardRequest(BoardFilter.Tag, "sample/secrets", 12)));

        static ExamSession MultiSession() => new ExamSession(MultiRound());

        [Test]
        public void TheSample_TakesTwoPicks()
        {
            var question = MultiRound().Questions.Single();

            Assert.AreEqual(Q6, question.Id);
            Assert.AreEqual(2, question.PickCount);
            Assert.IsTrue(question.IsMultiSelect);
        }

        [Test]
        public void FirstPick_IsNotScored_AndLeavesTheQuestionOpen()
        {
            var session = MultiSession();

            var result = Run(session.AnswerAsync(0));

            Assert.IsFalse(result.IsScored);
            Assert.IsTrue(result.IsCorrect, "A is one of the correct cards");
            Assert.IsFalse(session.IsCurrentAnswered);
            CollectionAssert.AreEqual(new[] { 0 }, session.CurrentPicks);
            Assert.AreEqual(1, session.PicksLeft);
            Assert.IsTrue(session.IsPicked(0));
            Assert.IsFalse(session.CurrentPickReview.IsScored);
            Assert.AreEqual(0, session.Score);
            Assert.AreEqual(ExamSession.MaxLives, session.Lives);
            Assert.AreEqual(0, session.CorrectStreak, "only the scoring pick counts into the streak");
            // The held-back outcome says only that the card is a correct one.
            var outcome = session.CurrentPickReview.Resolution.ForAnswer(0);
            Assert.IsTrue(outcome.IsCorrect);
            Assert.AreEqual(AnswerImpact.Success, outcome.Impact);
            Assert.IsNull(session.CurrentPickReview.Resolution.ForAnswer(1), "only the picked cards' outcomes");
            Assert.Throws<InvalidOperationException>(() => Run(session.AnswerAsync(0)), "a card is picked once");
        }

        [Test]
        public void TheExplainer_ComesWithTheScoringPickOnly_AndACopyKeepsIt()
        {
            var service = new MockQuestionService(latencyMs: 0);
            var round = Run(service.StartRoundAsync(
                new BoardRequest(BoardFilter.Tag, "sample/api-errors", 12, kind: ExamKind.Developer)));
            var question = round.Questions.Single(q => q.IsMultiSelect);

            var first = Run(round.SubmitAnswerAsync(question.Id, 0));
            var scored = Run(round.SubmitAnswerAsync(question.Id, 1));

            Assert.IsFalse(first.IsScored);
            Assert.IsTrue(first.Explainer.IsEmpty);
            Assert.AreEqual(question.Answers.Count, scored.Explainer.Options.Count);
            Assert.AreSame(scored.Explainer, scored.Copy().Explainer);
            foreach (var option in scored.Explainer.Options)
                Assert.AreEqual(scored.IsCorrectAnswer(option.Index), option.Results.All(result => result.Passes));
        }

        [TestCase(BoardMode.Classic, false)]
        [TestCase(BoardMode.Explore, true)]
        public void TheGuide_ComesBeforeAnswering_OnAnExplorationBoardOnly(BoardMode mode, bool guide)
        {
            var round = Run(new MockQuestionService(latencyMs: 0).StartRoundAsync(
                new BoardRequest(BoardFilter.Tag, "sample/api-errors", 12, mode: mode, kind: ExamKind.Developer)));

            Assert.AreEqual(guide, !round.Questions.Single(q => q.IsMultiSelect).Guide.IsEmpty);
        }

        [Test]
        public void BothCorrectCards_ScoreTheQuestion()
        {
            var session = MultiSession();

            Run(session.AnswerAsync(2));
            var result = Run(session.AnswerAsync(0));

            Assert.IsTrue(result.IsScored);
            Assert.IsTrue(result.IsCorrect);
            Assert.IsTrue(session.IsCurrentAnswered);
            Assert.IsTrue(session.IsCurrentCorrect);
            Assert.AreEqual(1, session.Score);
            Assert.AreEqual(1, session.CorrectStreak);
            Assert.AreEqual(2, session.AnsweredIndex, "the first counted pick");
            CollectionAssert.AreEqual(new[] { 0, 2 }, session.CurrentReview.CorrectIndices);
            Assert.AreEqual(4, session.CurrentReview.Resolution.Options.Count, "the whole key once scored");
        }

        [Test]
        public void OneWrongCard_ScoresTheQuestionWrong()
        {
            var session = MultiSession();

            var first = Run(session.AnswerAsync(1));
            var result = Run(session.AnswerAsync(0));

            Assert.IsFalse(first.IsCorrect);
            Assert.IsTrue(result.IsScored);
            Assert.IsFalse(result.IsCorrect);
            Assert.IsFalse(session.IsCurrentCorrect);
            Assert.AreEqual(ExamSession.MaxLives - 1, session.Lives);
        }

        [Test]
        public void TheRoundsPicksWin_WhenAPicksResponseWasLost()
        {
            var round = MultiRound();
            var session = new ExamSession(round);
            // A pick reached the round but its response never came back.
            Run(round.SubmitAnswerAsync(Q6, 0));

            var result = Run(session.AnswerAsync(2));

            Assert.IsTrue(result.IsScored);
            Assert.IsTrue(result.IsCorrect);
            CollectionAssert.AreEqual(new[] { 0, 2 }, session.CurrentPicks);
        }

        [Test]
        public void FiftyFifty_RemovesOneWrongCard_AndNoneOnceACardIsPicked()
        {
            for (var n = 0; n < 10; n++)
            {
                var session = MultiSession();

                Assert.AreEqual(1, ExamSession.EliminatesFor(session.Current));
                Assert.IsTrue(Run(session.EliminateAsync()));
                var removed = Enumerable.Range(0, 4).Where(session.IsEliminated).ToArray();
                Assert.AreEqual(1, removed.Length);
                CollectionAssert.DoesNotContain(new[] { 0, 2 }, removed[0], "never a correct card");
            }

            var picked = MultiSession();
            Run(picked.AnswerAsync(0));
            Assert.IsFalse(picked.CanEliminate);
            Assert.IsFalse(Run(picked.EliminateAsync()));
        }

        [Test]
        public void FiftyFiftyAfterALostPick_ShowsThePickInstead()
        {
            var round = MultiRound();
            var session = new ExamSession(round);
            var charges = session.FiftyFiftyRemaining;
            // A pick reached the round but its response never came back.
            Run(round.SubmitAnswerAsync(Q6, 1));

            Assert.IsFalse(Run(session.EliminateAsync()));

            CollectionAssert.AreEqual(new[] { 1 }, session.CurrentPicks);
            Assert.IsFalse(session.IsEliminated(0) || session.IsEliminated(3));
            Assert.AreEqual(charges, session.FiftyFiftyRemaining, "no charge used");
            Assert.IsFalse(session.CanEliminate);
        }

        [Test]
        public void Validator_RefusesAFiftyFifty_ThatLeavesTooFewCardsToFinish()
        {
            var question = MultiRound().Questions.Single();

            Assert.DoesNotThrow(() => QuestionValidator.ValidateEliminated(question, new[] { 1, 3 }));
            Assert.Throws<FormatException>(() => QuestionValidator.ValidateEliminated(question, new[] { 0, 1, 3 }));
        }

        [Test]
        public void Validator_RefusesAScoredReview_WhoseCorrectIndexIsntACorrectAnswer()
        {
            var round = MultiRound();
            var question = round.Questions.Single();
            Run(round.SubmitAnswerAsync(Q6, 0));
            var scored = Run(round.SubmitAnswerAsync(Q6, 2));
            scored.CorrectIndex = 1;

            Assert.Throws<FormatException>(() => QuestionValidator.ValidateReview(question, scored));
        }

        [Test]
        public void AfterTheQuestionIsSolved_TheRoundRefusesANewPick()
        {
            var round = MultiRound();
            Run(round.SubmitAnswerAsync(Q6, 0));
            Run(round.SubmitAnswerAsync(Q6, 2));

            Assert.Throws<InvalidOperationException>(() => Run(round.SubmitAnswerAsync(Q6, 1)));
            // The same pick again repeats its result.
            Assert.IsTrue(Run(round.SubmitAnswerAsync(Q6, 2)).IsScored);
        }

        [Test]
        public void Board_ShowsAPickedCrate_AsPicking_UntilItIsScored()
        {
            var run = Run(BoardRun.LoadAsync(MultiRound(), 12));
            var session = run.Open(0);

            Run(session.AnswerAsync(0));
            Assert.AreEqual(CrateState.Picking, run.StateOf(0));
            Assert.AreEqual(0, run.AnsweredCount);

            Run(session.AnswerAsync(2));
            Assert.AreEqual(CrateState.Right, run.StateOf(0));
            Assert.AreEqual(1, run.Score);
            Assert.IsTrue(run.IsComplete);
        }

        [Test]
        public void Restore_TakesAPartialReview_AsThePicksSoFar()
        {
            var round = MultiRound();
            var partial = Run(round.SubmitAnswerAsync(Q6, 2));
            var session = new ExamSession(round);

            session.Restore(partial, null);

            Assert.IsFalse(session.IsCurrentAnswered);
            CollectionAssert.AreEqual(new[] { 2 }, session.CurrentPicks);
            var result = Run(session.AnswerAsync(0));
            Assert.IsTrue(result.IsScored);
            Assert.IsTrue(result.IsCorrect);
        }

        [Test]
        public void Validator_RefusesAReviewThatScoresAnotherNumberOfPicks()
        {
            var round = MultiRound();
            var question = round.Questions.Single();
            var partial = Run(round.SubmitAnswerAsync(Q6, 2));
            partial.Needed = 3;

            Assert.Throws<FormatException>(() => QuestionValidator.ValidateReview(question, partial));
        }
    }
}
