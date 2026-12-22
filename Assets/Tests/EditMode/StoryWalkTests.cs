using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExamCards.Exam.Api;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    /// <summary>A story walk: crates in story order, opened station by station as the player's answers settle them.</summary>
    public class StoryWalkTests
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

        static T Run<T>(Task<T> task) => task.GetAwaiter().GetResult();

        /// <summary>A question of a chapter and a main problem, whose correct answer is 1.</summary>
        static KeyedQuestion Keyed(string chapter, string problem)
        {
            var keyed = ExamSessionTests.MakeQuestion(1);
            keyed.Question.Scenario = chapter;
            keyed.Question.Problems = problem == null
                ? Array.Empty<ProblemRef>()
                : new[] { new ProblemRef { Key = problem, Title = problem.ToUpperInvariant() } };
            return keyed;
        }

        /// <summary>Two stations in chapter "a" (p: 2 crates, q: 1), then one in chapter "b" (p: 1).</summary>
        static KeyedQuestion[] Walk() => new[]
        {
            Keyed("a", "p"), Keyed("a", "p"), Keyed("a", "q"), Keyed("b", "p"),
        };

        static BoardRun Board(KeyedQuestion[] keyed, BoardMode mode = BoardMode.Classic, bool story = true) =>
            Run(BoardRun.LoadAsync(new LocalExamRound(keyed), keyed.Length, mode: mode, story: story));

        [Test]
        public void Build_GroupsConsecutiveQuestionsOfOneChapterAndStation()
        {
            var questions = Walk().Select(k => k.Question).ToList();

            var walk = StoryWalk.Build(questions, null);

            Assert.AreEqual(3, walk.StepCount);
            CollectionAssert.AreEqual(new[] { 0, 0, 1, 2 }, Enumerable.Range(0, 4).Select(walk.StepOf));
            Assert.AreEqual(("a", "p", "P", 0, 2),
                (walk.Steps[0].Chapter, walk.Steps[0].Station, walk.Steps[0].StationTitle, walk.Steps[0].First,
                    walk.Steps[0].Count));
            Assert.IsTrue(walk.IsChapterStart(0));
            Assert.IsFalse(walk.IsChapterStart(1));
            Assert.IsTrue(walk.IsChapterEnd(1));
            Assert.IsTrue(walk.IsChapterStart(2));
            Assert.AreEqual((2, 2), walk.PlaceInChapter(1));
            Assert.AreEqual(2, walk.ChapterCount);
        }

        [Test]
        public void Build_TakesTheBackendsPlaces_OverTheMainProblem()
        {
            var questions = Walk().Select(k => k.Question).ToList();
            // The backend walks the second question under station q, with the third.
            var places = new Dictionary<string, WalkPlace>
            {
                [questions[1].Id] = new WalkPlace("a", "q", "Queue"),
                [questions[2].Id] = new WalkPlace("a", "q", "Queue"),
            };

            var walk = StoryWalk.Build(questions, places);

            CollectionAssert.AreEqual(new[] { 0, 1, 1, 2 }, Enumerable.Range(0, 4).Select(walk.StepOf));
            Assert.AreEqual("Queue", walk.Steps[1].StationTitle);
        }

        [Test]
        public void Board_OpensTheNextStation_OnceEachCrateOfThisOneIsAnswered_RightOrWrong()
        {
            var run = Board(Walk());

            Assert.IsTrue(run.IsStory);
            Assert.AreEqual(0, run.CurrentStep);
            CollectionAssert.AreEqual(
                new[] { CrateState.Unopened, CrateState.Unopened, CrateState.Sealed, CrateState.Sealed },
                Enumerable.Range(0, 4).Select(run.StateOf));
            Assert.Throws<InvalidOperationException>(() => run.Open(2));

            Run(run.Open(0).AnswerAsync(1));
            Assert.IsTrue(run.IsSealed(2), "one crate of the station is still to answer");

            Run(run.Open(1).AnswerAsync(0)); // wrong: the story moves on all the same
            Assert.AreEqual(1, run.CurrentStep);
            Assert.AreEqual(CrateState.Unopened, run.StateOf(2));
            Assert.IsTrue(run.IsSealed(3));
            Assert.AreEqual(2, run.AnsweredCount);
            Assert.AreEqual(1, run.Score);
        }

        [Test]
        public void Board_PassesOverAWithdrawnCrate_SoTheWalkNeverLocks()
        {
            var run = Board(Walk());
            Run(run.Open(0).AnswerAsync(1));

            // The round refuses crate 1 as withdrawn (422 question_not_playable): it can never be answered.
            run.MarkWithdrawn(run.Questions[1].Id);

            Assert.IsTrue(run.IsCrateSettled(1));
            Assert.AreEqual(1, run.CurrentStep);
            Assert.IsFalse(run.IsSealed(2));
            Assert.AreEqual(1, run.AnsweredCount, "a withdrawn crate isn't counted as answered");
        }

        [Test]
        public void Board_InExploration_WaitsUntilTheCrateIsSolvedOrGivenUp()
        {
            var keyed = new[] { Keyed("a", "p"), Keyed("a", "q") };
            var run = Board(keyed, BoardMode.Explore);
            var session = run.Open(0);

            Run(session.AnswerAsync(0));
            Assert.IsTrue(run.IsSealed(1), "a wrong first answer leaves the crate to solve");

            session.GiveUp();
            Assert.IsFalse(run.IsSealed(1));
        }

        [Test]
        public void TakeOpenedStep_AnnouncesEachStationOnce()
        {
            var run = Board(Walk());

            Assert.AreEqual(0, run.TakeOpenedStep());
            Assert.AreEqual(-1, run.TakeOpenedStep());
            Run(run.Open(0).AnswerAsync(1));
            Run(run.Open(1).AnswerAsync(1));
            Assert.AreEqual(1, run.TakeOpenedStep());
            Assert.AreEqual(-1, run.TakeOpenedStep());
            Run(run.Open(2).AnswerAsync(1));
            Run(run.Open(3).AnswerAsync(1));
            Assert.AreEqual(-1, run.TakeOpenedStep(), "every station played: nothing more opens");
            Assert.IsTrue(run.IsDone);
        }

        [Test]
        public void FreeBoard_HasNoWalk_AndEveryCrateOpen()
        {
            var run = Board(Walk(), story: false);

            Assert.IsFalse(run.IsStory);
            Assert.AreEqual(-1, run.CurrentStep);
            Assert.IsFalse(Enumerable.Range(0, 4).Any(run.IsSealed));
            Assert.AreEqual(-1, run.TakeOpenedStep());
        }

        [Test]
        public void Restore_SealsWhatTheAnswersLeaveSealed_WithoutAnnouncingTheStationAgain()
        {
            var keyed = Walk();
            var round = new Resumable(keyed);
            var first = keyed[0];
            var second = keyed[1];
            var reviews = new Dictionary<string, AnswerReview>
            {
                [first.Question.Id] = first.ReviewFor(1),
                [second.Question.Id] = second.ReviewFor(1),
            };

            var run = BoardRun.Restore(new ResumedRound(round, reviews, null, 0),
                keyed.Select(k => k.Question.Id).ToArray(), story: true);

            Assert.AreEqual(1, run.CurrentStep);
            Assert.IsFalse(run.IsSealed(2));
            Assert.IsTrue(run.IsSealed(3));
            Assert.AreEqual(-1, run.TakeOpenedStep());
        }

        [Test]
        public void Lines_EnterAChapter_WithTheLastOnesCloseAndTheNewOnesOpening()
        {
            var walk = StoryWalk.Build(Walk().Select(k => k.Question).ToList(), null);
            var catalog = new StoryCatalog(new[]
            {
                new StoryChapter("a", "Alpha", intro: "Alpha begins.", outro: "Alpha ends."),
                new StoryChapter("b", "Beta", intro: "Beta begins."),
            });

            Assert.AreEqual("Chapter: Alpha \u2014 Alpha begins.\nStation 1/2: P", StoryLines.Opened(walk, 0, catalog));
            Assert.AreEqual("Unsealed \u00b7 Station 2/2: Q", StoryLines.Opened(walk, 1, catalog));
            Assert.AreEqual("Alpha ends.\nChapter: Beta \u2014 Beta begins.\nStation: P", StoryLines.Opened(walk, 2, catalog));
            Assert.AreEqual("Alpha \u00b7 Station 2/2", StoryLines.Progress(walk, 1, catalog));
            // Without the catalog, a chapter is named by its key.
            Assert.AreEqual("Chapter: A\nStation 1/2: P", StoryLines.Opened(walk, 0, StoryCatalog.Empty));
            Assert.IsNull(StoryLines.Opened(walk, 3, catalog));

            // The main story's opening is told once, as the walk begins.
            var told = new StoryCatalog(new[] { new StoryChapter("a", "Alpha") }, " The company. ");
            Assert.AreEqual("The company.\nChapter: Alpha\nStation 1/2: P", StoryLines.Opened(walk, 0, told));
            Assert.AreEqual("Chapter: B\nStation: P", StoryLines.Opened(walk, 2, told));
        }

        [Test]
        public void Request_KeepsTheStoryPath_ForFiltersThatCanWalk()
        {
            var story = new BoardRequest(BoardFilter.Problems, "p,q", BoardRequest.AllQuestions, "P, Q", story: true);
            var parsed = BoardRequest.TryParse(story.Serialize());

            Assert.IsTrue(parsed.IsStory);
            Assert.IsTrue(parsed.WithCount(12).IsStory);
            StringAssert.EndsWith("\u00b7 Story", story.Describe());
            Assert.IsFalse(new BoardRequest(BoardFilter.Tag, "t", 12, story: true).IsStory, "a tag can't walk");
            Assert.IsFalse(BoardRequest.Freeflow().IsStory);
            // A line saved before story walks (eight parts) is a free board.
            var eight = string.Join("\u001f", story.Serialize().Split('\u001f').Take(8));
            Assert.IsFalse(BoardRequest.TryParse(eight).IsStory);
            Assert.IsNull(BoardRequest.TryParse(eight + "\u001f2"));
        }

        [Test]
        public void Request_KeepsTheDomainOfItsProblems_OnlyOnAStoryBoard()
        {
            var story = new BoardRequest(BoardFilter.Problems, "p,q", BoardRequest.AllQuestions, "P, Q", story: true,
                domain: " api ");
            var parsed = BoardRequest.TryParse(story.Serialize());

            Assert.AreEqual("api", parsed.Domain);
            Assert.IsTrue(parsed.IsStory);
            Assert.AreEqual("api", parsed.WithCount(12).Domain);
            // A line saved before (nine parts) has none, and a request without one is still saved as such a line.
            var nine = string.Join("\u001f", story.Serialize().Split('\u001f').Take(9));
            Assert.AreEqual("", BoardRequest.TryParse(nine).Domain);
            Assert.AreEqual(nine, BoardRequest.TryParse(nine).Serialize());

            Assert.AreEqual("", new BoardRequest(BoardFilter.Problem, "p", 0, domain: "api").Domain, "a free board");
            Assert.AreEqual("", new BoardRequest(BoardFilter.Chapter, "c", 0, story: true, domain: "api").Domain);
            Assert.AreEqual("", new BoardRequest(BoardFilter.Domain, "api", 0, story: true, domain: "api").Domain);
        }

        [Test]
        public void StoryPlace_FollowsTheAnswers_AndRoundTripsThroughASave()
        {
            var run = Board(Walk());
            Run(run.Open(0).AnswerAsync(1));
            Run(run.Open(1).AnswerAsync(0));

            var place = run.StoryPlace;
            Assert.AreEqual(("a", "q", 1, 3), (place.Chapter, place.Station, place.Step, place.Steps));
            CollectionAssert.AreEqual(new[] { "p" }, place.Walked);

            var progress = new BoardProgress();
            place.WriteTo(progress);
            var back = StoryPlace.From(progress);
            Assert.AreEqual(("a", "q", 1, 3), (back.Chapter, back.Station, back.Step, back.Steps));
            CollectionAssert.AreEqual(new[] { "p" }, back.Walked);
            Assert.IsNull(StoryPlace.From(new BoardProgress()), "a save from before, or of a free board");
            Assert.IsNull(Board(Walk(), story: false).StoryPlace);
        }

        [Test]
        public void MapMark_NamesTheStationAndThePlayedOnes_OnlyWhereTheMapHasThem()
        {
            var map = new CapabilityMap("Claude", new[]
            {
                new CapabilityDomain("d", "D", 0, 2, 5, new[]
                {
                    new MapCapability("c", new[] { new MapProblem("p", "P", 0, -1, 3), new MapProblem("q", "Q", 1, -1, 2) }),
                }),
            });

            var mark = MapStoryMark.From(new StoryPlace("b", "q", 3, 5, new[] { "p", "q", "gone" }), map);
            Assert.IsTrue(mark.IsStation("q"));
            Assert.IsFalse(mark.IsWalked("q"), "played in an earlier chapter, it is the station again now");
            Assert.IsTrue(mark.IsWalked("p"));
            Assert.IsFalse(mark.IsWalked("gone"));

            var offMap = MapStoryMark.From(new StoryPlace("b", "gone", 1, 2, null), map);
            Assert.IsTrue(offMap.IsEmpty);
            // Every station played: nothing is next.
            var played = MapStoryMark.From(new StoryPlace("", "", 2, 2, new[] { "p", "q" }), map);
            Assert.IsFalse(played.IsStation(""));
            Assert.IsTrue(played.IsWalked("q"));
            Assert.IsTrue(MapStoryMark.From(null, map).IsEmpty);
        }

        [Test]
        public void Mapper_DropsWalkEntriesItCantPlace()
        {
            var questions = Walk().Select(k => k.Question).ToList();
            var steps = new[]
            {
                new GameWalkStepDto { question_id = questions[0].Id, chapter = "a", station = "p", station_title = "P" },
                new GameWalkStepDto { question_id = questions[0].Id, chapter = "a", station = "q" },
                new GameWalkStepDto { question_id = "unknown", chapter = "a", station = "p" },
                new GameWalkStepDto { question_id = questions[1].Id, chapter = "a", station = " " },
                null,
            };

            var walk = GameQuestionMapper.ToWalk(steps, questions);

            Assert.AreEqual(1, walk.Count);
            Assert.AreEqual("p", walk[questions[0].Id].Station);
        }

        [Test]
        public void MockService_StoryBoard_ComesStationByStation()
        {
            var service = new MockQuestionService(latencyMs: 0);
            var request = new BoardRequest(BoardFilter.Chapter, MockQuestionService.SampleScenario,
                BoardRequest.AllQuestions, story: true);

            var round = Run(service.StartRoundAsync(request));
            var run = Run(BoardRun.LoadAsync(round, request.Target, story: request.IsStory));

            Assert.IsTrue(run.IsStory);
            var stations = run.Questions.Select(q => q.MainProblem?.Key ?? string.Empty).ToList();
            // Each station's crates are together: a station never comes back after another.
            var seen = new List<string>();
            foreach (var station in stations)
            {
                if (seen.Count == 0 || seen[seen.Count - 1] != station)
                {
                    CollectionAssert.DoesNotContain(seen, station);
                    seen.Add(station);
                }
            }
        }

        sealed class Resumable : IResumableRound
        {
            readonly LocalExamRound _inner;

            public Resumable(KeyedQuestion[] questions) => _inner = new LocalExamRound(questions);

            public string RoundId => "round";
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
    }
}
