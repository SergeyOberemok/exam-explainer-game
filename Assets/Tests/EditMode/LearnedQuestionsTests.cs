using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExamCards.Exam.Api;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    /// <summary>
    /// Learned questions over the mock service, which follows the backend: a correct scored answer is learned, a
    /// "new only" board and its counts leave learned questions out, and only a reset brings them back.
    /// </summary>
    public class LearnedQuestionsTests
    {
        static T Run<T>(Task<T> task) => task.GetAwaiter().GetResult();

        /// <summary>Answers 0 to every question of an architect board; returns the ids that were learned.</summary>
        static List<string> AnswerEveryQuestion(MockQuestionService service)
        {
            var request = BoardRequest.All(BoardRequest.AllQuestions);
            var round = Run(service.StartRoundAsync(request));
            var run = Run(BoardRun.LoadAsync(round, request.Target));
            var learned = new List<string>();
            foreach (var question in run.Questions)
            {
                var review = Run(round.SubmitAnswerAsync(question.Id, 0));
                if (review.IsScored && review.IsCorrect)
                    learned.Add(question.Id);
            }
            return learned;
        }

        [Test]
        public void ACorrectScoredAnswer_IsLearned_AndANewOnlyBoardLeavesItOut()
        {
            var service = new MockQuestionService(latencyMs: 0);

            var learned = AnswerEveryQuestion(service);

            Assert.IsNotEmpty(learned, "some sample question has answer 0 right");
            Assert.AreEqual(learned.Count, Run(service.GetCountsAsync()).Architect);
            var request = BoardRequest.All(BoardRequest.AllQuestions, newOnly: true);
            var run = Run(BoardRun.LoadAsync(Run(service.StartRoundAsync(request)), request.Target));
            Assert.IsEmpty(run.Questions.Select(q => q.Id).Intersect(learned));
            Assert.AreEqual(6 - learned.Count, run.Count);
            // An ordinary board still has them.
            var all = BoardRequest.All(BoardRequest.AllQuestions);
            Assert.AreEqual(6, Run(BoardRun.LoadAsync(Run(service.StartRoundAsync(all)), all.Target)).Count);
        }

        [Test]
        public void NewOnlyCounts_DropWithWhatWasLearned()
        {
            var service = new MockQuestionService(latencyMs: 0);
            var learned = AnswerEveryQuestion(service);

            var options = Run(service.GetBoardOptionsAsync(ExamKind.Architect, newOnly: true));

            Assert.AreEqual(6 - learned.Count, options.Total);
            Assert.AreEqual(6, Run(service.GetBoardOptionsAsync(ExamKind.Architect)).Total);
        }

        [Test]
        public void Reset_BringsLearnedQuestionsBack_OneExamOrAll()
        {
            var service = new MockQuestionService(latencyMs: 0);
            var learned = AnswerEveryQuestion(service);

            Assert.AreEqual(learned.Count, Run(service.ResetAsync(ExamKind.Developer)).Architect);
            Assert.AreEqual(0, Run(service.ResetAsync(null)).Total);
            Assert.AreEqual(6, Run(service.GetBoardOptionsAsync(ExamKind.Architect, newOnly: true)).Total);
        }

        [Test]
        public void ExplorationTries_AreNotLearned()
        {
            var service = new MockQuestionService(latencyMs: 0);
            var request = BoardRequest.All(BoardRequest.AllQuestions, BoardMode.Explore);
            var round = Run(service.StartRoundAsync(request));
            var run = Run(BoardRun.LoadAsync(round, request.Target, CancellationToken.None, BoardMode.Explore));

            for (var i = 0; i < run.Count; i++)
            {
                var session = run.Open(i);
                if (session.Current.IsMultiSelect)
                    continue;
                Run(session.AnswerAsync(0));
                if (session.IsCurrentCorrect)
                    continue;
                // Wrong first: trying every other card finds the right one, which scores nothing.
                for (var option = 1; option < session.Current.Answers.Count && session.IsExploring; option++)
                    session.Try(option);
            }

            var firstRight = Enumerable.Range(0, run.Count).Count(i => run.Open(i).IsCurrentCorrect);
            Assert.AreEqual(firstRight, Run(service.GetCountsAsync()).Total);
        }

        [Test]
        public void Search_MarksTheResultsAlreadyLearned()
        {
            var service = new MockQuestionService(latencyMs: 0);
            var learned = AnswerEveryQuestion(service);

            // Every sample's section starts with it.
            var results = Run(service.SearchAsync("Sample"));

            Assert.IsTrue(results.Any(q => learned.Contains(q.Id)));
            foreach (var question in results)
                Assert.AreEqual(learned.Contains(question.Id), service.IsLearned(question.Id), question.Id);
        }

        [Test]
        public void Request_KeepsNewOnly_AndAnOlderLineIsEveryQuestion()
        {
            var request = new BoardRequest(BoardFilter.Tag, "web", 12, "Web", newOnly: true);

            var loaded = BoardRequest.TryParse(request.Serialize());

            Assert.IsTrue(loaded.NewOnly);
            Assert.IsTrue(loaded.WithCount(24).NewOnly);
            Assert.AreEqual("Tag: Web · New only", loaded.Describe());
            // Saved before "new only": seven parts.
            var older = BoardRequest.TryParse(string.Join("\u001f", (int)BoardFilter.Tag, 12, "web", "Web", 0, 0, 0));
            Assert.IsFalse(older.NewOnly);
            Assert.IsNull(BoardRequest.TryParse(request.Serialize() + "2"), "a bad flag");
            Assert.IsFalse(BoardRequest.Freeflow().NewOnly);
            Assert.IsFalse(new BoardRequest(BoardFilter.All, null, 0, freeflow: true, newOnly: true).NewOnly);
        }

        [Test]
        public void TheFixedPlayerIdIsValidAndUsed()
        {
            Assert.IsTrue(PlayerIdStore.IsValid(PlayerIdStore.FixedId));
            Assert.AreEqual(PlayerIdStore.FixedId, PlayerIdStore.GetOrCreate());
        }

        [Test]
        public void PlayerIds_AreRandom_AndOnlyLettersDigitsAndHyphens()
        {
            var id = PlayerIdStore.NewId();

            Assert.IsTrue(PlayerIdStore.IsValid(id));
            Assert.AreNotEqual(id, PlayerIdStore.NewId());
            Assert.IsFalse(PlayerIdStore.IsValid("short"));
            Assert.IsFalse(PlayerIdStore.IsValid("has spaces in it, sixteen+"));
            Assert.IsFalse(PlayerIdStore.IsValid(null));
        }
    }
}
