using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExamCards.Exam.Api;
using NUnit.Framework;
using FakeTransport = ExamCards.Exam.Tests.ApiQuestionServiceTests.FakeTransport;

namespace ExamCards.Exam.Tests
{
    /// <summary>Taking a board up again after the game was closed.</summary>
    public class BoardResumeTests
    {
        const string Q1 = "65f0000000000000000000a1";
        const string RoundId = "65f000000000000000000001";

        SynchronizationContext _savedContext;
        string _folder;

        [SetUp]
        public void SetUp()
        {
            _savedContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            _folder = Path.Combine(Path.GetTempPath(), "examcards-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            SynchronizationContext.SetSynchronizationContext(_savedContext);
            Directory.Delete(_folder, true);
        }

        // Every task here has completed by the time it is run, so this never blocks.
        static T Run<T>(Task<T> task) => task.GetAwaiter().GetResult();

        static string Contract(string name) => File.ReadAllText(
            Path.Combine(UnityEngine.Application.dataPath, "Tests", "EditMode", "Contract", name));

        static ApiQuestionService MakeService(FakeTransport transport) =>
            new ApiQuestionService("http://api.test/", 10, 5, transport, retryDelaySeconds: 0f);

        static KeyedQuestion[] Keyed(int count) =>
            Enumerable.Range(0, count).Select(_ => ExamSessionTests.MakeQuestion(1)).ToArray();

        static AnswerReview Review(KeyedQuestion keyed, int answer) => keyed.ReviewFor(answer);

        // ---------- the saved pointer ----------

        static BoardProgress Progress() => new BoardProgress
        {
            roundId = RoundId,
            server = "http://api.test",
            request = new BoardRequest(BoardFilter.Problem, "a-problem", 24).Serialize(),
            questionIds = new[] { "a", "b" },
            elapsedSeconds = 75,
            areaAspect = 1.6f,
            openQuestionId = "b",
        };

        BoardProgressStore Store() => new BoardProgressStore(Path.Combine(_folder, BoardProgressStore.FileName));

        [Test]
        public void Store_ReadsBackWhatWasSaved_AndOverwrites()
        {
            var store = Store();
            Assert.IsNull(store.Load());

            store.Save(Progress());
            var second = Progress();
            second.elapsedSeconds = 90;
            store.Save(second);
            var loaded = Store().Load();

            Assert.AreEqual(RoundId, loaded.roundId);
            Assert.AreEqual("http://api.test", loaded.server);
            Assert.AreEqual(second.request, loaded.request);
            CollectionAssert.AreEqual(new[] { "a", "b" }, loaded.questionIds);
            Assert.AreEqual(90, loaded.elapsedSeconds);
            Assert.AreEqual(1.6f, loaded.areaAspect);
            Assert.AreEqual("b", loaded.openQuestionId);

            store.Delete(RoundId);
            Assert.IsNull(store.Load());
        }

        [Test]
        public void Store_KeepsEveryGame_NewestFirst_AndDeletesOnlyTheOneAsked()
        {
            var store = Store();
            var first = Progress();
            first.roundId = "first";
            var second = Progress();
            second.roundId = "second";
            store.Save(first);
            System.Threading.Thread.Sleep(5);
            store.Save(second);

            CollectionAssert.AreEqual(new[] { "second", "first" }, store.LoadAll().Select(p => p.roundId));
            Assert.AreEqual("second", store.Load().roundId);
            Assert.AreEqual("first", store.Load("first").roundId);

            store.Delete("second");
            CollectionAssert.AreEqual(new[] { "first" }, store.LoadAll().Select(p => p.roundId));
        }

        [Test]
        public void Store_MovesTheOlderSingleFileIntoTheList()
        {
            var path = Path.Combine(_folder, BoardProgressStore.FileName);
            File.WriteAllText(path, UnityEngine.JsonUtility.ToJson(Progress()));

            var all = Store().LoadAll();

            Assert.AreEqual(RoundId, all.Single().roundId);
            Assert.IsFalse(File.Exists(path));
        }

        [Test]
        public void Store_KeepsAtMostMaxSaves()
        {
            var store = Store();
            for (var i = 0; i < BoardProgressStore.MaxSaves + 3; i++)
            {
                var progress = Progress();
                progress.roundId = "r" + i;
                store.Save(progress);
            }

            Assert.AreEqual(BoardProgressStore.MaxSaves, store.LoadAll().Count);
        }

        [Test]
        public void QuestEntry_DescribesASaveWithoutTheKey()
        {
            var saved = Progress();
            saved.savedAtUtc = new System.DateTime(2026, 1, 1, 10, 0, 0, System.DateTimeKind.Utc).ToString("o");

            var entry = QuestEntry.From(saved, new System.DateTime(2026, 1, 1, 12, 0, 0, System.DateTimeKind.Utc));

            Assert.AreEqual(RoundId, entry.RoundId);
            Assert.AreEqual(BoardRequest.TryParse(saved.request).Describe(), entry.Title);
            StringAssert.Contains("2 crates", entry.Detail);
            StringAssert.Contains("1:15", entry.Detail);
            StringAssert.Contains("2 h ago", entry.Detail);
            Assert.IsNull(QuestEntry.From(new BoardProgress(), System.DateTime.UtcNow));
        }

        [Test]
        public void Store_KeepsWhetherTheBoardIsDone_AndAnOlderSaveIsNot()
        {
            var store = Store();
            var done = Progress();
            done.done = true;
            store.Save(done);
            Assert.IsTrue(Store().Load().done);

            // A save written before the field: still resumable, and not done.
            var path = Path.Combine(_folder, BoardProgressStore.FileName);
            var older = UnityEngine.JsonUtility.ToJson(Progress()).Replace(",\"done\":false", string.Empty);
            StringAssert.DoesNotContain("done", older);
            File.WriteAllText(path, older);
            Assert.IsFalse(Store().Load().done);
        }

        [TestCase("")]
        [TestCase("not json")]
        [TestCase("{}")]
        [TestCase("{\"roundId\":\"r\",\"request\":\"nonsense\",\"questionIds\":[\"a\"]}")]
        public void Store_UnusableFile_IsNoSave(string content)
        {
            var path = Path.Combine(_folder, BoardProgressStore.FileName);
            File.WriteAllText(path, content);

            Assert.IsNull(new BoardProgressStore(path).Load());
        }

        [Test]
        public void Clock_ResumesFromTheSavedSeconds()
        {
            var clock = new BoardClock();

            clock.Resume(1000, 75);

            Assert.AreEqual(75, clock.Seconds(1000));
            Assert.AreEqual(80, clock.Seconds(1005));
        }

        // ---------- restoring a run ----------

        sealed class FakeRound : IResumableRound
        {
            readonly LocalExamRound _inner;

            public FakeRound(IReadOnlyList<KeyedQuestion> questions) => _inner = new LocalExamRound(questions);

            public int Requests { get; private set; }
            public string RoundId => BoardResumeTests.RoundId;
            public IReadOnlyList<Question> Questions => _inner.Questions;
            public int FiftyFiftyCharges => 1;
            public bool HasMore => false;

            public Task<AnswerReview> SubmitAnswerAsync(string questionId, int answerIndex,
                CancellationToken cancellationToken = default)
            {
                Requests++;
                return _inner.SubmitAnswerAsync(questionId, answerIndex, cancellationToken);
            }

            public Task<FiftyFiftyResult> EliminateAsync(string questionId, CancellationToken cancellationToken = default)
            {
                Requests++;
                return _inner.EliminateAsync(questionId, cancellationToken);
            }

            public Task<Question> AddQuestionAsync(string questionId, CancellationToken cancellationToken = default)
            {
                Requests++;
                return _inner.AddQuestionAsync(questionId, cancellationToken);
            }

            public Task<IReadOnlyList<Question>> FetchMoreAsync(CancellationToken cancellationToken = default)
            {
                Requests++;
                return _inner.FetchMoreAsync(cancellationToken);
            }
        }

        static ResumedRound Resumed(FakeRound round, Dictionary<string, AnswerReview> reviews = null,
            Dictionary<string, IReadOnlyList<int>> eliminated = null, int streak = 0) =>
            new ResumedRound(round, reviews, eliminated, streak);

        [Test]
        public void Restore_BringsBackAnswers_FiftyFifty_AndTheRoundsCounts()
        {
            var keyed = Keyed(5);
            var ids = keyed.Select(k => k.Question.Id).ToArray();
            var round = new FakeRound(keyed);
            // Crate 0 right, crate 1 wrong, crate 2 halved; question 3 was found by search and answered.
            var reviews = new Dictionary<string, AnswerReview>
            {
                [ids[0]] = Review(keyed[0], 1),
                [ids[1]] = Review(keyed[1], 0),
                [ids[3]] = Review(keyed[3], 1),
            };
            var eliminated = new Dictionary<string, IReadOnlyList<int>> { [ids[2]] = new[] { 0, 3 } };

            var run = BoardRun.Restore(Resumed(round, reviews, eliminated, streak: 2),
                new[] { ids[2], ids[0], ids[1] });

            CollectionAssert.AreEqual(new[] { ids[2], ids[0], ids[1] }, run.Questions.Select(q => q.Id));
            CollectionAssert.AreEqual(new[] { CrateState.Unopened, CrateState.Right, CrateState.Wrong },
                Enumerable.Range(0, run.Count).Select(run.StateOf));
            Assert.AreEqual(2, run.AnsweredCount);
            Assert.AreEqual(1, run.Score);
            Assert.AreEqual(GoldReward.For(keyed[0].Question), run.Gold);
            Assert.AreEqual(1, run.FiftyFiftyRemaining);
            Assert.AreEqual(2, run.CorrectStreak);
            Assert.AreEqual(RoundId, run.RoundId);
            Assert.IsTrue(run.IsAnswered(ids[3]));

            var halved = run.Open(0);
            Assert.IsTrue(halved.IsEliminated(0));
            Assert.IsTrue(halved.IsEliminated(3));
            Assert.IsFalse(halved.IsEliminated(1));
            Assert.AreEqual(1, halved.FiftyFiftyRemaining);
            Assert.AreEqual(1, run.Open(1).AnsweredIndex);
            Assert.AreEqual(0, round.Requests);
        }

        [Test]
        public void Restore_UnansweredQuestionOffTheBoard_OpensWithoutARequest()
        {
            var keyed = Keyed(2);
            var round = new FakeRound(keyed);
            var run = BoardRun.Restore(Resumed(round), new[] { keyed[0].Question.Id });

            // Not opened yet, so it doesn't count as part of the game.
            Assert.IsFalse(run.Has(keyed[1].Question.Id));
            var session = Run(run.OpenQuestionAsync(keyed[1].Question.Id));

            Assert.AreEqual(keyed[1].Question.Id, session.Current.Id);
            Assert.AreSame(session, Run(run.OpenQuestionAsync(keyed[1].Question.Id)));
            Assert.AreEqual(0, round.Requests);
        }

        [Test]
        public void Restore_LeavesOutQuestionsTheRoundNoLongerServes()
        {
            var keyed = Keyed(2);

            var run = BoardRun.Restore(Resumed(new FakeRound(keyed)),
                new[] { "gone", keyed[1].Question.Id, keyed[0].Question.Id });

            CollectionAssert.AreEqual(new[] { keyed[1].Question.Id, keyed[0].Question.Id },
                run.Questions.Select(q => q.Id));
        }

        [Test]
        public void Restore_NoneOfTheBoardLeft_IsAMissingRound()
        {
            var resumed = Resumed(new FakeRound(Keyed(2)));

            Assert.Throws<RoundNotFoundException>(() => BoardRun.Restore(resumed, new[] { "gone" }));
        }

        [Test]
        public void Restore_ReviewThatDoesNotFit_Fails()
        {
            var keyed = Keyed(1);
            var id = keyed[0].Question.Id;
            var reviews = new Dictionary<string, AnswerReview>
            {
                [id] = new AnswerReview { CorrectIndex = 9, AnsweredIndex = 0 },
            };

            Assert.Throws<FormatException>(
                () => BoardRun.Restore(Resumed(new FakeRound(keyed), reviews), new[] { id }));
        }

        [Test]
        public void SessionRestore_OnlyOnce()
        {
            var keyed = Keyed(1);
            var session = new ExamSession(new LocalExamRound(keyed));
            session.Restore(Review(keyed[0], 1), null);

            Assert.IsTrue(session.IsCurrentAnswered);
            Assert.AreEqual(1, session.Score);
            Assert.Throws<InvalidOperationException>(() => session.Restore(Review(keyed[0], 1), null));
        }

        // ---------- reading the round back ----------

        [Test]
        public void Resume_ReadsTheRoundBack_FromTheRealBody()
        {
            var transport = new FakeTransport().Reply(200, Contract("v2_round_state.json"));

            var resumed = Run(MakeService(transport).ResumeRoundAsync(RoundId));

            var request = transport.Requests.Single();
            Assert.AreEqual("GET", request.Method);
            Assert.AreEqual("http://api.test/v2/game/rounds/" + RoundId, request.Url);
            Assert.AreEqual(RoundId, resumed.Round.RoundId);
            Assert.AreEqual(Q1, resumed.Round.Questions.Single().Id);
            Assert.AreEqual(2, resumed.Round.FiftyFiftyCharges);
            Assert.AreEqual(1, resumed.CorrectStreak);
            Assert.IsFalse(resumed.Round.HasMore);
            Assert.AreEqual(1, resumed.Reviews[Q1].AnsweredIndex);
            Assert.AreEqual("The agent reaches the API.", resumed.Reviews[Q1].StoryLine);
            Assert.AreEqual("The guard reads the pass only in its own slot.", resumed.Reviews[Q1].AnalogyPayoff);
            CollectionAssert.AreEqual(new[] { 0, 2 }, resumed.Eliminated[Q1]);

            var run = BoardRun.Restore(resumed, new[] { Q1 });
            Assert.AreEqual(CrateState.Right, run.StateOf(0));
        }

        [Test]
        public void Resume_LaterBatches_ContinueWhereTheRoundWas()
        {
            var body = Contract("v2_round_state.json")
                .Replace("\"batch_count\": 1", "\"batch_count\": 3")
                .Replace("\"remaining\": 0", "\"remaining\": 4");
            var transport = new FakeTransport()
                .Reply(200, body)
                .Reply(200, "{\"batch_index\":3,\"items\":[],\"remaining\":0}");

            var resumed = Run(MakeService(transport).ResumeRoundAsync(RoundId));
            Assert.IsTrue(resumed.Round.HasMore);
            Run(resumed.Round.FetchMoreAsync());

            StringAssert.Contains("\"batch_index\":3", transport.Requests[1].Body);
        }

        [Test]
        public void Resume_ABatchWithEverythingWithdrawn_GoesOnToTheNext()
        {
            var body = Contract("v2_round_state.json").Replace("\"remaining\": 0", "\"remaining\": 4");
            var transport = new FakeTransport()
                .Reply(200, body)
                .Reply(200, "{\"batch_index\":1,\"items\":[],\"remaining\":4}")
                .Reply(200, "{\"batch_index\":2,\"items\":[],\"remaining\":0}");

            var resumed = Run(MakeService(transport).ResumeRoundAsync(RoundId));
            Run(resumed.Round.FetchMoreAsync());

            StringAssert.Contains("\"batch_index\":2", transport.Requests[2].Body);
            Assert.IsFalse(resumed.Round.HasMore);
        }

        [Test]
        public void Resume_UnknownRound_SaysSo()
        {
            var transport = new FakeTransport().Reply(404, Contract("error_round_not_found.json"));

            Assert.Throws<RoundNotFoundException>(() => Run(MakeService(transport).ResumeRoundAsync(RoundId)));
        }

        [Test]
        public void Resume_ServerWithoutTheRoute_IsNotAMissingRound()
        {
            var transport = new FakeTransport().Reply(404, "{\"detail\":\"Not Found\"}");

            Assert.Throws<ApiException>(() => Run(MakeService(transport).ResumeRoundAsync(RoundId)));
        }

        [Test]
        public void Resume_TransientFailure_IsRetriedOnce()
        {
            var transport = new FakeTransport().Fail("offline").Reply(200, Contract("v2_round_state.json"));

            Run(MakeService(transport).ResumeRoundAsync(RoundId));

            Assert.AreEqual(2, transport.Requests.Count);
        }

        [Test]
        public void Resume_AnotherRoundsState_Fails()
        {
            var transport = new FakeTransport().Reply(200, Contract("v2_round_state.json"));

            Assert.Throws<RoundUnreadableException>(() => Run(MakeService(transport).ResumeRoundAsync("other")));
        }
    }
}
