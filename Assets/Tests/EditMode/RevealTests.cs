using System;
using System.Collections.Generic;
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
    /// Secret crates and the Reveal: a correct answer on a secret crate earns a Reveal charge, and a Reveal shows one
    /// correct card of a question not scored yet (on a multi-select question, one not picked yet). A revealed question
    /// is never learned and leaves the streak as it is. <see cref="LocalExamRound"/> follows the backend's rules.
    /// </summary>
    public class RevealTests
    {
        const string Q1 = "65f0000000000000000000a1";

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

        static KeyedQuestion Keyed(int correct = 1, int difficulty = 0)
        {
            var keyed = ExamSessionTests.MakeQuestion(correct);
            keyed.Question.Difficulty = difficulty;
            return keyed;
        }

        /// <summary>A "Select TWO" question: A and C are correct.</summary>
        static KeyedQuestion MultiKeyed() => new KeyedQuestion
        {
            Question = new Question
            {
                Id = Guid.NewGuid().ToString(),
                Text = "pick two",
                Tools = ExamSessionTests.MakeTools(),
                PickCount = 2,
            },
            Review = new AnswerReview
            {
                CorrectIndex = 0,
                CorrectIndices = new[] { 0, 2 },
                Review = ExamSessionTests.MakeReview("pick two"),
            },
        };

        // ---------- which crates are secret ----------

        [Test]
        public void SecretCount_IsOnePerTwelveCrates_AtLeastOne_AtMostFour()
        {
            CollectionAssert.AreEqual(new[] { 0, 1, 1, 1, 2, 3, 4, 4 },
                new[] { 0, 1, 11, 12, 24, 36, 48, 200 }.Select(SecretCrates.CountFor));
        }

        [Test]
        public void Secrets_AreDrawnFromTheHardestQuestions()
        {
            var questions = new[] { 1, 3, 2, 3, 0, 1 }.Select(d => Keyed(difficulty: d).Question).ToList();
            var hardest = new[] { questions[1].Id, questions[3].Id };

            for (var seed = 0; seed < 20; seed++)
            {
                var random = new System.Random(seed);
                CollectionAssert.AreEquivalent(hardest, LocalExamRound.PickSecrets(questions, 24, random));
                CollectionAssert.IsSubsetOf(LocalExamRound.PickSecrets(questions, 12, random), hardest);
            }
            Assert.IsEmpty(LocalExamRound.PickSecrets(Array.Empty<Question>(), 24));
        }

        // ---------- earning a charge ----------

        [Test]
        public void ACorrectAnswerOnASecretCrate_EarnsOneChargeOnce()
        {
            var questions = new[] { Keyed(), Keyed(), Keyed() };
            var round = new LocalExamRound(questions, secrets: new[] { questions[0].Question.Id, questions[1].Question.Id });

            var plain = Run(round.SubmitAnswerAsync(questions[2].Question.Id, 1));
            Assert.IsFalse(plain.SkillEarned);
            Assert.AreEqual(0, plain.RevealRemaining);

            var earned = Run(round.SubmitAnswerAsync(questions[0].Question.Id, 1));
            Assert.IsTrue(earned.SkillEarned);
            Assert.AreEqual(1, earned.RevealRemaining);
            var again = Run(round.SubmitAnswerAsync(questions[0].Question.Id, 1));
            Assert.IsTrue(again.SkillEarned, "a repeated result says it again");
            Assert.AreEqual(1, again.RevealRemaining, "without a second charge");

            var wrong = Run(round.SubmitAnswerAsync(questions[1].Question.Id, 2));
            Assert.IsFalse(wrong.SkillEarned);
            Assert.AreEqual(1, wrong.RevealRemaining);
        }

        // ---------- using it ----------

        [Test]
        public void Reveal_ShowsTheCorrectCard_UsesACharge_AndRepeats()
        {
            var keyed = Keyed(correct: 2);
            var round = new LocalExamRound(new[] { keyed }, revealCharges: 1);
            var session = new ExamSession(round);

            Assert.IsTrue(session.CanReveal);
            Assert.IsTrue(Run(session.RevealAsync()));

            Assert.AreEqual(2, session.RevealedIndex);
            Assert.IsTrue(session.ShowsRevealed(2));
            Assert.IsFalse(session.ShowsRevealed(1));
            Assert.AreEqual(0, session.RevealRemaining);
            Assert.IsFalse(session.CanReveal, "once per question");
            Assert.AreEqual(2, Run(round.RevealAsync(keyed.Question.Id)).Index, "asking again repeats it");

            Run(session.AnswerAsync(2));
            Assert.IsFalse(session.ShowsRevealed(2), "the glow goes once the question is scored");
        }

        [Test]
        public void Reveal_IsUnavailable_WithoutACharge_OrOnceAnswered()
        {
            var session = new ExamSession(new LocalExamRound(new[] { Keyed() }));
            Assert.IsFalse(session.CanReveal);
            Assert.IsFalse(Run(session.RevealAsync()));

            var answered = new ExamSession(new LocalExamRound(new[] { Keyed() }, revealCharges: 1));
            Run(answered.AnswerAsync(0));
            Assert.IsFalse(answered.CanReveal);
        }

        [Test]
        public void ARevealedAnswer_Scores_ButIsNotLearned_AndKeepsTheStreak()
        {
            var learned = new List<string>();
            var questions = new[] { Keyed(), Keyed(), Keyed() };
            var round = new LocalExamRound(questions, onLearned: learned.Add,
                secrets: new[] { questions[1].Question.Id }, revealCharges: 2);

            var first = Run(round.SubmitAnswerAsync(questions[0].Question.Id, 1));
            Assert.AreEqual(1, first.CorrectStreak);

            Run(round.RevealAsync(questions[1].Question.Id));
            var helped = Run(round.SubmitAnswerAsync(questions[1].Question.Id, 1));
            Assert.IsTrue(helped.IsCorrect);
            Assert.AreEqual(1, helped.CorrectStreak, "a revealed answer doesn't count into the streak");
            Assert.IsFalse(helped.SkillEarned, "a secret crate answered after a Reveal earns nothing");
            Assert.AreEqual(1, helped.RevealRemaining);

            Run(round.RevealAsync(questions[2].Question.Id));
            Assert.AreEqual(1, Run(round.SubmitAnswerAsync(questions[2].Question.Id, 0)).CorrectStreak,
                "nor does a wrong one restart it");
            CollectionAssert.AreEqual(new[] { questions[0].Question.Id }, learned);
        }

        [Test]
        public void OnAMultiSelectQuestion_RevealShowsACorrectCardNotPickedYet()
        {
            var keyed = MultiKeyed();
            var session = new ExamSession(new LocalExamRound(new[] { keyed }, revealCharges: 1));

            Run(session.AnswerAsync(0));
            Assert.IsFalse(session.IsCurrentAnswered);
            Assert.IsTrue(session.CanReveal, "a pick doesn't stop a Reveal, unlike the 50/50");
            Assert.IsTrue(Run(session.RevealAsync()));

            Assert.AreEqual(2, session.RevealedIndex);
            Assert.IsTrue(session.ShowsRevealed(2));
            Run(session.AnswerAsync(2));
            Assert.IsTrue(session.IsCurrentCorrect);
            Assert.IsFalse(session.ShowsRevealed(2));
        }

        // ---------- on a board ----------

        [Test]
        public void ABoard_SharesTheCharges_AndAnnouncesASkillOnce()
        {
            var questions = new[] { Keyed(), Keyed(), Keyed() };
            var round = new LocalExamRound(questions, secrets: new[] { questions[0].Question.Id });
            var run = Run(BoardRun.LoadAsync(round, 3));

            Assert.IsTrue(run.IsSecret(0));
            Assert.IsFalse(run.IsSecret(1));
            var secret = run.Open(0);
            Run(secret.AnswerAsync(1));

            Assert.IsTrue(run.IsSkillEarned(0));
            Assert.AreEqual(1, run.RevealRemaining);
            Assert.IsTrue(run.AnnounceSkill(questions[0].Question.Id));
            Assert.IsFalse(run.AnnounceSkill(questions[0].Question.Id), "announced once");

            var other = run.Open(1);
            Assert.AreEqual(1, other.RevealRemaining);
            Assert.IsTrue(Run(other.RevealAsync()));
            Assert.AreEqual(0, run.RevealRemaining);
            Assert.AreEqual(0, run.Open(2).RevealRemaining, "another crate sees the charge used");
            // Reopened, the crate still shows what the Reveal pointed at.
            Assert.AreEqual(1, run.Open(1).RevealedIndex);
        }

        [Test]
        public void Freeflow_HasNoSecretCrates()
        {
            var keyed = Keyed();
            var round = new LocalExamRound(Array.Empty<KeyedQuestion>(), catalog: new[] { keyed },
                secrets: new[] { keyed.Question.Id });
            var run = BoardRun.StartFreeflow(round);
            Run(run.OpenQuestionAsync(keyed.Question.Id));

            Assert.IsFalse(run.IsSecret(0));
        }

        [Test]
        public void TheMock_GivesABoardSecretCrates_AndFreeflowNone()
        {
            var service = new MockQuestionService(latencyMs: 0);
            var board = Run(service.StartRoundAsync(new BoardRequest(BoardFilter.All, string.Empty, 12)));
            var freeflow = Run(service.StartRoundAsync(BoardRequest.Freeflow(BoardMode.Classic)));

            Assert.AreEqual(1, board.SecretIds.Count);
            CollectionAssert.IsSubsetOf(board.SecretIds, board.Questions.Select(q => q.Id));
            Assert.IsEmpty(freeflow.SecretIds);
        }

        // ---------- resuming ----------

        [Test]
        public void Restore_BringsBackTheRevealedCard()
        {
            var keyed = Keyed(correct: 3);
            var round = new ResumableRound(new LocalExamRound(new[] { keyed }), revealCharges: 2);
            var resumed = new ResumedRound(round, null, null, 0,
                revealed: new Dictionary<string, int> { [keyed.Question.Id] = 3 });

            var run = BoardRun.Restore(resumed, new[] { keyed.Question.Id });
            var session = run.Open(0);

            Assert.AreEqual(3, session.RevealedIndex);
            Assert.AreEqual(2, run.RevealRemaining);
            Assert.IsFalse(session.CanReveal);
        }

        [Test]
        public void Restore_RefusesARevealedCardThatIsNoAnswer()
        {
            var keyed = Keyed();
            var resumed = new ResumedRound(new ResumableRound(new LocalExamRound(new[] { keyed })), null, null, 0,
                revealed: new Dictionary<string, int> { [keyed.Question.Id] = 7 });

            Assert.Throws<FormatException>(() => BoardRun.Restore(resumed, new[] { keyed.Question.Id }));
        }

        [Test]
        public void ARevealTheRoundRefuses_ForNoChargeLeft_SetsTheCountToZero()
        {
            // The client counts a charge the round no longer has (a Reveal whose response was lost spent it).
            var keyed = Keyed();
            var resumed = new ResumedRound(new ResumableRound(new LocalExamRound(new[] { keyed }), revealCharges: 1),
                null, null, 0);
            var run = BoardRun.Restore(resumed, new[] { keyed.Question.Id });
            var session = run.Open(0);
            Assert.IsTrue(session.CanReveal);

            Assert.Throws<NoRevealChargesException>(() => Run(session.RevealAsync()));

            Assert.AreEqual(0, session.RevealRemaining);
            Assert.AreEqual(0, run.RevealRemaining);
            Assert.IsFalse(session.CanReveal);
            Assert.IsFalse(session.IsBusy);
            Assert.IsNull(session.RevealedIndex);
        }

        /// <summary>A local round with an id and the Reveal charges a read-back round would have.</summary>
        sealed class ResumableRound : IResumableRound
        {
            readonly LocalExamRound _round;

            public ResumableRound(LocalExamRound round, int revealCharges = 0)
            {
                _round = round;
                RevealCharges = revealCharges;
            }

            public string RoundId => "round";
            public IReadOnlyList<Question> Questions => _round.Questions;
            public int FiftyFiftyCharges => _round.FiftyFiftyCharges;
            public bool HasMore => false;
            public int RevealCharges { get; }
            public IReadOnlyCollection<string> SecretIds => Array.Empty<string>();

            public Task<AnswerReview> SubmitAnswerAsync(string questionId, int answerIndex,
                CancellationToken cancellationToken = default) =>
                _round.SubmitAnswerAsync(questionId, answerIndex, cancellationToken);

            public Task<FiftyFiftyResult> EliminateAsync(string questionId, CancellationToken cancellationToken = default) =>
                _round.EliminateAsync(questionId, cancellationToken);

            public Task<Question> AddQuestionAsync(string questionId, CancellationToken cancellationToken = default) =>
                _round.AddQuestionAsync(questionId, cancellationToken);

            public Task<IReadOnlyList<Question>> FetchMoreAsync(CancellationToken cancellationToken = default) =>
                _round.FetchMoreAsync(cancellationToken);

            public Task<RevealResult> RevealAsync(string questionId, CancellationToken cancellationToken = default) =>
                _round.RevealAsync(questionId, cancellationToken);
        }

        // ---------- the wire ----------

        static string Contract(string name) =>
            File.ReadAllText(Path.Combine(Application.dataPath, "Tests", "EditMode", "Contract", name));

        static T Parse<T>(string name) => JsonUtility.FromJson<T>(Contract(name));

        [Test]
        public void Contract_TheRoundListsItsSecretCrate()
        {
            var round = Parse<GameCardRoundDto>("v2_round.json");
            var questions = GameQuestionMapper.BuildQuestions(round);

            CollectionAssert.AreEqual(new[] { Q1 }, GameQuestionMapper.ToSecretIds(round.secret_ids, questions));
            CollectionAssert.IsEmpty(GameQuestionMapper.ToSecretIds(new[] { "not-in-the-round" }, questions));
        }

        [Test]
        public void NewRound_KeepsSecretsOfBatchesNotLoadedYet()
        {
            // A story walk spreads its secrets over the whole board, past the first batch.
            CollectionAssert.AreEqual(new[] { Q1, "later-batch" },
                GameQuestionMapper.ToSecretIds(new[] { Q1, "", null, "later-batch", Q1 }));
        }

        [Test]
        public void Contract_ACorrectAnswerOnTheSecretCrate_EarnsTheSkill()
        {
            var review = GameQuestionMapper.ToReview(Parse<GameCardAnswerResultDto>("v2_answer.json"), Q1, 1);

            Assert.IsTrue(review.SkillEarned);
            Assert.AreEqual(1, review.RevealRemaining);
        }

        [Test]
        public void Contract_TheRevealResponse_NamesTheCorrectCard()
        {
            var result = GameQuestionMapper.ToReveal(Parse<GameRevealResultDto>("v2_reveal.json"), Q1);

            Assert.AreEqual(1, result.Index);
            Assert.AreEqual(0, result.Remaining);
            Assert.Throws<FormatException>(() =>
                GameQuestionMapper.ToReveal(Parse<GameRevealResultDto>("v2_reveal.json"), "another"));
        }

        [Test]
        public void Contract_AnOlderAnswer_SaysNothingOfTheReveal()
        {
            var body = Contract("v2_answer.json")
                .Replace("\"reveal_remaining\": 1,", string.Empty)
                .Replace("\"skill_earned\": true,", string.Empty);
            var review = GameQuestionMapper.ToReview(JsonUtility.FromJson<GameCardAnswerResultDto>(body), Q1, 1);

            Assert.IsNull(review.RevealRemaining);
            Assert.IsFalse(review.SkillEarned);
        }

        [Test]
        public void Api_NoRevealChargesLeft_IsNoRevealChargesException()
        {
            var transport = new ApiQuestionServiceTests.FakeTransport()
                .Reply(201, Contract("v2_round.json"))
                .Reply(409, "{\"detail\":\"no Reveal charges left\",\"code\":\"no_reveal_charges\"}");
            var service = new ApiQuestionService("http://api.test/", 10, 5, transport, retryDelaySeconds: 0f);
            var round = Run(service.StartRoundAsync(new BoardRequest(BoardFilter.All, string.Empty, 24)));

            var e = Assert.Throws<NoRevealChargesException>(() => Run(round.RevealAsync(Q1)));

            Assert.AreEqual(Q1, e.QuestionId);
            Assert.AreEqual(2, transport.Requests.Count, "a refusal isn't retried");
        }

        [Test]
        public void Api_RevealPostsToTheRound_AndMapsTheAnswer()
        {
            var transport = new ApiQuestionServiceTests.FakeTransport()
                .Reply(201, Contract("v2_round.json"))
                .Reply(200, Contract("v2_reveal.json"));
            var service = new ApiQuestionService("http://api.test/", 10, 5, transport, retryDelaySeconds: 0f);

            var round = Run(service.StartRoundAsync(new BoardRequest(BoardFilter.All, string.Empty, 24)));
            Assert.AreEqual(Q1, round.SecretIds.Single());
            StringAssert.Contains("\"board_size\":24", transport.Requests[0].Body);

            var result = Run(round.RevealAsync(Q1));
            var request = transport.Requests[1];
            Assert.AreEqual("POST", request.Method);
            StringAssert.EndsWith("/reveal", request.Url);
            StringAssert.Contains(Q1, request.Body);
            Assert.AreEqual(1, result.Index);
        }
    }
}
