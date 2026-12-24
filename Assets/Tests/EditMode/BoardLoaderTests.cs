using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ExamCards.Exam.Api;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace ExamCards.Exam.Tests
{
    /// <summary>Which board gets loaded: the saved one or a new one.</summary>
    public class BoardLoaderTests
    {
        const string ServerA = "http://a.test";
        const string ServerB = "http://b.test";
        const string SavedRound = "saved-round";

        static readonly BoardRequest SavedRequest = new BoardRequest(BoardFilter.Problem, "a-problem", 12);

        SynchronizationContext _savedContext;
        string _folder;
        BoardProgressStore _store;
        BoardLoader _loader;

        [SetUp]
        public void SetUp()
        {
            _savedContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            _folder = Path.Combine(Path.GetTempPath(), "examcards-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _store = new BoardProgressStore(Path.Combine(_folder, BoardProgressStore.FileName));
            _loader = new BoardLoader(_store);
        }

        [TearDown]
        public void TearDown()
        {
            SynchronizationContext.SetSynchronizationContext(_savedContext);
            Directory.Delete(_folder, true);
        }

        // Every task here has completed by the time it is run, so this never blocks.
        static T Run<T>(Task<T> task) => task.GetAwaiter().GetResult();

        [Test]
        public void Merge_OlderSavesFromTheServer_NeverPushOutNewerLocalOnes()
        {
            for (var i = 0; i < BoardProgressStore.MaxSaves; i++)
                _store.Save(Progress("local-" + i, null));
            var old = Enumerable.Range(0, 5).Select(i =>
                BoardProgressStore.ToJson(Progress("server-" + i, "2020-01-0" + (i + 1) + "T00:00:00.0000000Z")));

            _store.Merge(old);

            var kept = _store.LoadAll().Select(saved => saved.roundId).ToList();
            Assert.AreEqual(BoardProgressStore.MaxSaves, kept.Count);
            Assert.IsTrue(kept.All(id => id.StartsWith("local-")), string.Join(", ", kept));
        }

        static BoardProgress Progress(string roundId, string savedAtUtc) => new BoardProgress
        {
            roundId = roundId, server = ServerA, request = SavedRequest.Serialize(), questionIds = new[] { "q1" },
            savedAtUtc = savedAtUtc,
        };

        sealed class Round : IResumableRound
        {
            readonly LocalExamRound _inner;

            public Round(string id, IReadOnlyList<KeyedQuestion> questions)
            {
                RoundId = id;
                _inner = new LocalExamRound(questions);
            }

            public string RoundId { get; }
            public IReadOnlyList<Question> Questions => _inner.Questions;
            public int FiftyFiftyCharges => _inner.FiftyFiftyCharges;
            public bool HasMore => false;

            public Task<AnswerReview> SubmitAnswerAsync(string questionId, int answerIndex,
                CancellationToken cancellationToken = default) =>
                _inner.SubmitAnswerAsync(questionId, answerIndex, cancellationToken);

            public Task<FiftyFiftyResult> EliminateAsync(string questionId, CancellationToken cancellationToken = default) =>
                _inner.EliminateAsync(questionId, cancellationToken);

            public Task<Question> AddQuestionAsync(string questionId, CancellationToken cancellationToken = default) =>
                _inner.AddQuestionAsync(questionId, cancellationToken);

            public Task<IReadOnlyList<Question>> FetchMoreAsync(CancellationToken cancellationToken = default) =>
                _inner.FetchMoreAsync(cancellationToken);
        }

        class Server : IQuestionService, IRoundResumer
        {
            readonly string _address;

            public Server(string address) => _address = address;

            /// <summary>The questions the saved round has here; null when this server doesn't know it.</summary>
            public KeyedQuestion[] Held;

            public Dictionary<string, AnswerReview> Reviews;
            public Exception ResumeError;
            public Exception StartError;
            public readonly List<string> Resumed = new List<string>();
            public readonly List<BoardRequest> Started = new List<BoardRequest>();

            string IRoundResumer.Server => _address;

            public Task<ResumedRound> ResumeRoundAsync(string roundId, CancellationToken cancellationToken = default)
            {
                Resumed.Add(roundId);
                if (ResumeError != null)
                    return Task.FromException<ResumedRound>(ResumeError);
                return Held == null
                    ? Task.FromException<ResumedRound>(new RoundNotFoundException("round not found"))
                    : Task.FromResult(new ResumedRound(new Round(roundId, Held), Reviews, null, 0));
            }

            public Task<IExamRound> StartRoundAsync(CancellationToken cancellationToken = default) =>
                StartRoundAsync(SavedRequest, cancellationToken);

            public Task<IExamRound> StartRoundAsync(BoardRequest request, CancellationToken cancellationToken = default)
            {
                Started.Add(request);
                return StartError != null
                    ? Task.FromException<IExamRound>(StartError)
                    // Freeflow's round starts empty, like the backend's.
                    : Task.FromResult<IExamRound>(new Round("new-round", Keyed(request.IsFreeflow ? 0 : 2)));
            }

            public Task<BoardOptions> GetBoardOptionsAsync(ExamKind kind, bool newOnly = false,
                CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();
        }

        /// <summary>A server that also keeps the player's saves (<see cref="IRoundSaveSync"/>).</summary>
        sealed class SyncServer : Server, IRoundSaveSync
        {
            public SyncServer(string address) : base(address)
            {
            }

            public List<string> Saves = new List<string>();
            public Exception LoadError;
            public int Loads;

            public bool CanSyncSaves => true;

            public Task SaveAsync(string roundId, string progressJson, CancellationToken cancellationToken = default) =>
                Task.CompletedTask;

            public Task ForgetAsync(string roundId, CancellationToken cancellationToken = default) => Task.CompletedTask;

            public Task<IReadOnlyList<string>> LoadSavesAsync(CancellationToken cancellationToken = default)
            {
                Loads++;
                return LoadError != null
                    ? Task.FromException<IReadOnlyList<string>>(LoadError)
                    : Task.FromResult<IReadOnlyList<string>>(Saves);
            }
        }

        static KeyedQuestion[] Keyed(int count) =>
            Enumerable.Range(0, count).Select(_ => ExamSessionTests.MakeQuestion(1)).ToArray();

        /// <summary>Saves a board of two questions made on <paramref name="server"/>.</summary>
        KeyedQuestion[] Save(string server = ServerA)
        {
            var keyed = Keyed(2);
            _store.Save(new BoardProgress
            {
                roundId = SavedRound,
                server = server,
                request = SavedRequest.Serialize(),
                questionIds = keyed.Select(k => k.Question.Id).ToArray(),
            });
            return keyed;
        }

        BoardLoad Load(Server server, BoardRequest request = null) =>
            Run(_loader.LoadAsync(server, request ?? BoardRequest.All(24)));

        static void ExpectGoneWarning() => LogAssert.Expect(LogType.Warning, new Regex("can't be resumed"));

        [Test]
        public void AddingAnEditedQuestion_FailsWithItsReason_WithoutARetry()
        {
            var state = File.ReadAllText(
                Path.Combine(Application.dataPath, "Tests", "EditMode", "Contract", "v2_round_state.json"));
            var transport = new ApiQuestionServiceTests.FakeTransport()
                .Reply(200, state)
                .Reply(409, "{\"detail\":\"edited\",\"code\":\"question_changed\"}");
            var service = new ApiQuestionService(ServerA, 10, 5, transport, retryDelaySeconds: 0f);
            var resumed = Run(service.ResumeRoundAsync("65f000000000000000000001"));

            var error = Assert.Throws<ApiException>(
                () => Run(resumed.Round.AddQuestionAsync("65f0000000000000000000ff")));

            Assert.AreEqual(ApiErrorCodes.QuestionChanged, error.Code);
            Assert.AreEqual(2, transport.Requests.Count);
        }

        [Test]
        public void Freeflow_StartsAnEmptyGame()
        {
            var server = new Server(ServerA);

            var load = Load(server, BoardRequest.Freeflow());

            Assert.IsTrue(load.Run.IsFreeflow);
            Assert.AreEqual(0, load.Run.Count);
            Assert.IsTrue(server.Started.Single().IsFreeflow);
        }

        [Test]
        public void FreeflowSave_IsResumed_WithNothingPlayed_OrWithWhatWas()
        {
            var played = Keyed(2);
            _store.Save(new BoardProgress
            {
                roundId = SavedRound,
                server = ServerA,
                request = BoardRequest.Freeflow(BoardMode.Explore).Serialize(),
                // The questions opened so far; a round without them (or with nothing) still resumes.
                questionIds = played.Select(k => k.Question.Id).ToArray(),
            });

            var empty = Load(new Server(ServerA) { Held = Array.Empty<KeyedQuestion>() });
            var resumed = Load(new Server(ServerA) { Held = played });

            Assert.IsTrue(empty.Run.IsFreeflow);
            Assert.AreEqual(0, empty.Run.Count);
            Assert.AreEqual(BoardMode.Explore, empty.Run.Mode);
            Assert.AreEqual(SavedRound, resumed.Run.RoundId);
            CollectionAssert.AreEqual(played.Select(k => k.Question.Id), resumed.Run.Questions.Select(q => q.Id));
        }

        [Test]
        public void NoSave_StartsANewBoard()
        {
            var server = new Server(ServerA);

            var load = Load(server);

            Assert.AreEqual("new-round", load.Run.RoundId);
            Assert.IsNull(load.Saved);
            Assert.IsFalse(load.Expired);
            Assert.IsEmpty(server.Resumed);
        }

        [Test]
        public void Save_IsResumed_WithItsRequest()
        {
            var server = new Server(ServerA) { Held = Save() };
            BoardRequest announced = null;

            var load = Run(_loader.LoadAsync(server, BoardRequest.All(24), resuming: r => announced = r));

            Assert.AreEqual(SavedRound, load.Run.RoundId);
            Assert.AreEqual(SavedRound, load.Saved.roundId);
            Assert.AreEqual(SavedRequest.Serialize(), load.Request.Serialize());
            Assert.AreEqual(SavedRequest.Serialize(), announced.Serialize());
            Assert.IsEmpty(server.Started);
        }

        [Test]
        public void FailedResume_KeepsTheSave()
        {
            Save();
            var server = new Server(ServerA) { ResumeError = new InvalidOperationException("offline") };

            Assert.Throws<ResumeFailedException>(() => Load(server));

            Assert.IsNotNull(_store.Load());
            Assert.IsEmpty(server.Started);
        }

        [Test]
        public void UnknownOnAnotherServer_KeepsTheSave()
        {
            Save();
            var other = new Server(ServerB);
            ExpectGoneWarning();

            var load = Load(other);

            Assert.IsNull(load.Run);
            Assert.IsNotNull(_store.Load());
            Assert.IsEmpty(other.Started);
        }

        [Test]
        public void UnknownOnItsOwnServer_IsReplaced()
        {
            Save();
            var server = new Server(ServerA + "/");
            var startedOver = 0;
            ExpectGoneWarning();

            var load = Run(_loader.LoadAsync(server, BoardRequest.All(24), startingOver: () => startedOver++));

            Assert.IsTrue(load.Expired);
            Assert.AreEqual(1, startedOver);
            Assert.AreEqual(SavedRequest.Serialize(), server.Started.Single().Serialize());
            Assert.IsNull(_store.Load());
        }

        [Test]
        public void RoundWithNoneOfTheBoardLeft_IsReplaced_EvenAtANewAddress()
        {
            Save();
            // The server has the round, but only questions that aren't on the saved board.
            var moved = new Server(ServerB) { Held = Keyed(1) };
            ExpectGoneWarning();

            var load = Load(moved);

            Assert.IsTrue(load.Expired);
            Assert.AreEqual("new-round", load.Run.RoundId);
            Assert.IsNull(_store.Load());
        }

        [Test]
        public void UnreadableRound_IsReplaced()
        {
            Save();
            var server = new Server(ServerA) { ResumeError = new RoundUnreadableException("doesn't fit") };
            ExpectGoneWarning();

            var load = Load(server);

            Assert.IsTrue(load.Expired);
            Assert.AreEqual("new-round", load.Run.RoundId);
            Assert.IsNull(_store.Load());
        }

        [Test]
        public void BodyThatIsNotTheReply_KeepsTheSave()
        {
            Save();
            var server = new Server(ServerA) { ResumeError = new FormatException("not JSON") };

            Assert.Throws<ResumeFailedException>(() => Load(server));

            Assert.IsNotNull(_store.Load());
        }

        [Test]
        public void RoundThatDoesNotRestore_IsReplaced()
        {
            var keyed = Save();
            // An answered question whose review doesn't say what was answered.
            var server = new Server(ServerA)
            {
                Held = keyed,
                Reviews = new Dictionary<string, AnswerReview> { [keyed[0].Question.Id] = keyed[0].Review },
            };
            ExpectGoneWarning();

            var load = Load(server);

            Assert.IsTrue(load.Expired);
            Assert.IsNull(_store.Load());
        }

        [Test]
        public void ReplacementThatFails_IsStillCalledExpiredOnRetry()
        {
            Save();
            var server = new Server(ServerA) { StartError = new InvalidOperationException("rate limited") };
            ExpectGoneWarning();
            Assert.Throws<InvalidOperationException>(() => Load(server));

            server.StartError = null;
            Assert.IsTrue(Load(server, SavedRequest).Expired);

            // Once it has shown, that is settled.
            _loader.BoardShown();
            Assert.IsFalse(Load(server, SavedRequest).Expired);
        }

        [Test]
        public void ChoosingANewBoard_AfterAnExpiredOne_SaysNothingOfIt()
        {
            Save();
            var server = new Server(ServerA) { StartError = new InvalidOperationException("offline") };
            ExpectGoneWarning();
            Assert.Throws<InvalidOperationException>(() => Load(server));

            server.StartError = null;
            _loader.ChooseNewBoard(ServerA);

            Assert.IsFalse(Load(server).Expired);
        }

        [Test]
        public void ChosenBoard_IsStartedInsteadOfTheSaved_AlsoOnRetry()
        {
            var server = new Server(ServerA) { Held = Save(), StartError = new InvalidOperationException("offline") };
            _loader.ChooseNewBoard(ServerA);
            Assert.Throws<InvalidOperationException>(() => Load(server));

            server.StartError = null;
            var load = Load(server);

            Assert.AreEqual("new-round", load.Run.RoundId);
            Assert.IsEmpty(server.Resumed);
            Assert.IsNotNull(_store.Load(), "Only the new board's own save replaces the old one.");

            _loader.BoardShown();
            Assert.AreEqual(SavedRound, Load(server).Run.RoundId);
        }

        [Test]
        public void ResumingTheSave_AfterAChosenBoardFailed_ResumesIt()
        {
            var server = new Server(ServerA) { Held = Save(), StartError = new InvalidOperationException("offline") };
            _loader.ChooseNewBoard(ServerA);
            Assert.Throws<InvalidOperationException>(() => Load(server));

            // The capability map's Resume board.
            _loader.ResumeSaved();
            var load = Load(server);

            Assert.AreEqual(SavedRound, load.Run.RoundId);
            CollectionAssert.AreEqual(new[] { SavedRound }, server.Resumed);
            Assert.AreEqual(1, server.Started.Count, "only the chosen board's failed start");
        }

        [Test]
        public void ResumeSaved_WithARound_ResumesThatGame_AndOthersStayListed()
        {
            var keyed = Save();
            _store.Save(new BoardProgress
            {
                roundId = "other-round",
                server = ServerA,
                request = SavedRequest.Serialize(),
                questionIds = keyed.Select(k => k.Question.Id).ToArray(),
            });
            var server = new Server(ServerA) { Held = keyed };

            _loader.ResumeSaved(SavedRound);
            var load = Load(server);

            Assert.AreEqual(SavedRound, load.Run.RoundId);
            Assert.AreEqual(2, _store.LoadAll().Count);
        }

        [Test]
        public void GoneChosenGame_LeavesTheOthersSaved()
        {
            var keyed = Save();
            _store.Save(new BoardProgress
            {
                roundId = "other-round",
                server = ServerA,
                request = SavedRequest.Serialize(),
                questionIds = keyed.Select(k => k.Question.Id).ToArray(),
            });
            var server = new Server(ServerA);
            ExpectGoneWarning();

            _loader.ResumeSaved(SavedRound);
            Load(server);

            Assert.IsNull(_store.Load(SavedRound));
            Assert.IsNotNull(_store.Load("other-round"));
        }

        [Test]
        public void ChosenOnAnotherServer_DoesNotDropTheSaveOfThisOne()
        {
            var home = new Server(ServerA) { Held = Save() };
            var other = new Server(ServerB) { StartError = new InvalidOperationException("offline") };
            _loader.ChooseNewBoard(ServerB);
            Assert.Throws<InvalidOperationException>(() => Load(other));

            // Back to the server the save was made on.
            var load = Load(home);

            Assert.AreEqual(SavedRound, load.Run.RoundId);
            Assert.IsEmpty(home.Started);
        }
    
        static string ServerSave(KeyedQuestion[] keyed, string savedAt) => BoardProgressStore.ToJson(new BoardProgress
        {
            roundId = SavedRound,
            server = ServerA,
            request = SavedRequest.Serialize(),
            questionIds = keyed.Select(k => k.Question.Id).ToArray(),
            savedAtUtc = savedAt,
        });

        [Test]
        public void AfterAReinstall_TheServersSaveIsTakenIn_AndResumed()
        {
            var keyed = Keyed(2);
            var server = new SyncServer(ServerA) { Held = keyed };
            server.Saves.Add(ServerSave(keyed, "2026-12-18T10:00:00.0000000Z"));
            server.Saves.Add("not json");

            var load = Load(server);

            Assert.AreEqual(SavedRound, load.Run.RoundId);
            Assert.AreEqual(SavedRound, _store.Load().roundId);
            Assert.AreEqual("2026-12-18T10:00:00.0000000Z", _store.Load().savedAtUtc);
            Assert.IsEmpty(server.Started);
        }

        [Test]
        public void ANewerSaveOnTheDevice_IsKept_AndTheServerIsAskedOnce()
        {
            var keyed = Save();
            var local = _store.Load().savedAtUtc;
            var server = new SyncServer(ServerA) { Held = keyed };
            server.Saves.Add(ServerSave(keyed, "2000-01-01T00:00:00.0000000Z"));

            Load(server);
            _loader.ChooseNewBoard(ServerA);
            Load(server);

            Assert.AreEqual(local, _store.Load(SavedRound).savedAtUtc);
            Assert.AreEqual(1, server.Loads);
        }

        [Test]
        public void TheServersSavesUnreadable_OnlyWarns_AndAskedAgainNextTime()
        {
            var server = new SyncServer(ServerA) { LoadError = new InvalidOperationException("offline") };
            LogAssert.Expect(LogType.Warning, new Regex("from the server"));

            var load = Load(server);

            Assert.AreEqual("new-round", load.Run.RoundId);
            server.LoadError = null;
            Run(_loader.RestoreAsync(server));
            Assert.AreEqual(2, server.Loads);
        }
    }
}
