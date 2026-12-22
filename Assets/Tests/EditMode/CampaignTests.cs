using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExamCards.Exam.Api;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    /// <summary>
    /// A campaign board: one path over all its crates, doors to related questions once a question is settled, a way
    /// back, a meter counted from the answers, and acts whose texts come as they are finished.
    /// </summary>
    public class CampaignTests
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
        static void Run(Task task) => task.GetAwaiter().GetResult();

        static readonly string[] Levels = { "Best", "Good", "Middle", "Bad", "Worst" };

        static Campaign Story() => new Campaign("cost", "The Bill", "Forecast it.", "It begins.", "Bill", Levels,
            new[]
            {
                new CampaignAct("p", "First", "First begins.", false, "First ends.", "On to the second."),
                new CampaignAct("q", "Second", "Second begins.", false, "Second ends."),
            }, good: "Well done.", mixed: "Half done.", bad: "Undone.");

        /// <summary>Five questions, correct answer 1: act p has 0–2 (over two chapters), act q 3 and 4.</summary>
        /// <remarks>
        /// 0 leads to 1, and to 4 by contrast; its wrong answer 0 leads to 3. 1 and 2 are on the path only, 3 leads back to 0.
        /// </remarks>
        static KeyedQuestion[] Questions()
        {
            var keyed = new[] { ("a", "p"), ("b", "p"), ("a", "p"), ("a", "q"), ("a", "q") }.Select(place =>
            {
                var question = ExamSessionTests.MakeQuestion(1);
                question.Question.Scenario = place.Item1;
                question.Question.Problems = new[] { new ProblemRef { Key = place.Item2, Title = place.Item2.ToUpperInvariant() } };
                return question;
            }).ToArray();
            QuestionDoor To(int i, DoorType type, string line) => new QuestionDoor(keyed[i].Question.Id, type, line);
            keyed[0].Doors = new (QuestionDoor, int?)[]
            {
                (To(1, DoorType.LeadsTo, "0 to 1"), null), (To(4, DoorType.ContrastsWith, "0 to 4"), null),
                (To(3, DoorType.Repairs, "0 wrong to 3"), 0),
            };
            keyed[1].Doors = new (QuestionDoor, int?)[] { (To(2, DoorType.Next, "1 to 2"), null) };
            keyed[3].Doors = new (QuestionDoor, int?)[]
            {
                (To(4, DoorType.Next, "3 to 4"), null), (To(0, DoorType.SameCase, "3 to 0"), null),
                (new QuestionDoor("elsewhere", DoorType.Deepens, "off the board"), null),
            };
            return keyed;
        }

        static BoardRun Board(KeyedQuestion[] keyed, BoardMode mode = BoardMode.Classic, bool story = true) =>
            Run(BoardRun.LoadAsync(new LocalExamRound(keyed, campaign: Story()), keyed.Length, mode: mode, story: story));

        static void Answer(BoardRun run, int crate, bool right) => Run(run.Open(crate).AnswerAsync(right ? 1 : 0));

        static string Id(BoardRun run, int crate) => run.Questions[crate].Id;

        static int[] OpenCrates(BoardRun run) =>
            Enumerable.Range(0, run.Count).Where(i => run.StateOf(i) != CrateState.Sealed).ToArray();

        [Test]
        public void Acts_AreTheStations_WhateverTheChapters()
        {
            var run = Board(Questions());

            Assert.IsNotNull(run.Campaign);
            CollectionAssert.AreEqual(new[] { (0, 3), (3, 2) }, run.Walk.Steps.Select(step => (step.First, step.Count)));
            Assert.AreEqual("Act 1/2: First", CampaignLines.Progress(run.Campaign, run.Walk, 0));
            Assert.AreEqual("Act 1/2: First\nFirst begins.", CampaignLines.Opened(run.Campaign, run.Walk, 0));
            Assert.IsNull(Board(Questions(), story: false).Campaign, "a free board plays none");
        }

        [Test]
        public void OnlyThePathsNextCrate_AndThoseAnAnswerLeadsTo_AreOpen()
        {
            var run = Board(Questions());
            CollectionAssert.AreEqual(new[] { 0 }, OpenCrates(run));

            Answer(run, 0, right: true);

            // 1 is the path's next, 4 the contrast; 3 is only behind the wrong answer.
            CollectionAssert.AreEqual(new[] { 0, 1, 4 }, OpenCrates(run));
            Assert.Throws<InvalidOperationException>(() => run.Open(3));
            CollectionAssert.AreEqual(new[] { (0, 4) }, run.OpenDoors());

            Answer(run, 1, right: true);
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 4 }, OpenCrates(run));
        }

        [Test]
        public void AWrongAnswer_OpensItsOwnDoor_AndThePathStillGoesOn()
        {
            var run = Board(Questions());

            Answer(run, 0, right: false);

            CollectionAssert.AreEqual(new[] { 0, 1, 3, 4 }, OpenCrates(run));
            var offers = run.Offers(Id(run, 0));
            CollectionAssert.AreEqual(new[] { (1, true, "0 to 1"), (4, false, "0 to 4"), (3, false, "0 wrong to 3") },
                offers.Select(offer => (offer.Crate, offer.IsContinue, offer.Line)));
            Assert.AreEqual("YOUR MISTAKE SHOWS UP HERE", CampaignLines.Tag(offers[2]));
        }

        [Test]
        public void Offers_FromASideDoor_ContinueOnThePath_AndLeaveOutWhatIsNotOnTheBoard()
        {
            var run = Board(Questions());
            Answer(run, 0, right: false);
            Assert.IsEmpty(run.Offers(Id(run, 3)), "nothing before the answer");

            Answer(run, 3, right: true);

            var offers = run.Offers(Id(run, 3));
            // Back to the path at 1, with the line the path has there; 4 is only 3's next, not a door from here.
            CollectionAssert.AreEqual(new[] { (1, true, false, "0 to 1"), (0, false, true, "3 to 0") },
                offers.Select(offer => (offer.Crate, offer.IsContinue, offer.IsAnswered, offer.Line)));
        }

        [Test]
        public void Exploration_WaitsUntilTheQuestionIsSolvedOrGivenUp()
        {
            var run = Board(Questions(), BoardMode.Explore);

            Answer(run, 0, right: false);
            Assert.IsEmpty(run.Offers(Id(run, 0)));
            Assert.AreEqual(2, run.MeterLevel);
            CollectionAssert.AreEqual(new[] { 0 }, OpenCrates(run));

            run.Open(0).GiveUp();
            Assert.AreEqual(3, run.Offers(Id(run, 0)).Count);
            Assert.AreEqual(3, run.MeterLevel);
        }

        [Test]
        public void AWithdrawnQuestion_IsPassedOver_AndNeverOffered()
        {
            var run = Board(Questions());
            Answer(run, 0, right: true);
            run.MarkWithdrawn(Id(run, 1));
            run.MarkWithdrawn(Id(run, 4));

            var offer = run.Offers(Id(run, 0)).Single();

            Assert.AreEqual((2, true), (offer.Crate, offer.IsContinue));
            Assert.AreEqual(2, run.NextCrate);
        }

        [Test]
        public void TheTrail_LeadsBackTheWayThePlayerCame()
        {
            var run = Board(Questions());
            Answer(run, 0, right: false);

            run.GoThrough(Id(run, 0), Id(run, 3));
            Assert.AreEqual(Id(run, 0), run.CameFrom);
            Answer(run, 3, right: true);
            run.GoThrough(Id(run, 3), Id(run, 1));
            CollectionAssert.AreEqual(new[] { Id(run, 0), Id(run, 3) }, run.SavedTrail());

            Assert.AreEqual(Id(run, 3), run.GoBack());
            // A door to where the player came from is a step back too, not a loop.
            run.GoThrough(Id(run, 3), Id(run, 0));
            Assert.IsNull(run.CameFrom);
            Assert.IsNull(run.GoBack());
        }

        [Test]
        public void TheMeter_StartsInTheMiddle_AndMovesWithEachAnswer_InTheOrderGiven()
        {
            var run = Board(Questions());
            Assert.AreEqual(2, run.MeterLevel);
            Assert.IsNull(run.MeterChange(Id(run, 0)));

            Answer(run, 0, right: false);
            Assert.AreEqual(3, run.MeterLevel);
            Answer(run, 3, right: true); // before 1 and 2, through the door
            Assert.AreEqual(2, run.MeterLevel);
            Answer(run, 1, right: false);

            Assert.AreEqual((2, 3), run.MeterChange(Id(run, 0)));
            Assert.AreEqual((3, 2), run.MeterChange(Id(run, 3)));
            Assert.AreEqual((2, 3), run.MeterChange(Id(run, 1)));
            Assert.AreEqual("Bill: Middle \u2192 Bad", CampaignLines.MeterChange(run.Campaign, 2, 3));
            Assert.AreEqual(0, CampaignMeter.Level(new[] { true, true, true, true }, 5), "it stops at the end");
            Assert.AreEqual(4, CampaignMeter.Level(new[] { false, false, false, false }, 5));
        }

        [Test]
        public void AnActsLastAnswer_FinishesIt_AndItsTextsCome()
        {
            var run = Board(Questions());
            Answer(run, 0, right: true);
            Answer(run, 1, right: true);
            Assert.IsFalse(run.NeedsCampaignTexts);
            Assert.AreEqual(-1, run.FinishedAct(Id(run, 1)));

            Answer(run, 2, right: true);

            Assert.AreEqual(0, run.FinishedAct(Id(run, 2)));
            Assert.AreEqual(-1, run.FinishedAct(Id(run, 1)), "only the answer that finished it");
            var offer = run.Offers(Id(run, 2))[0];
            Assert.IsTrue(offer.ChangesAct);
            Assert.AreEqual("NEXT ACT", CampaignLines.Tag(offer));
            Assert.IsTrue(run.NeedsCampaignTexts);
            Assert.IsEmpty(run.Campaign.Acts[0].Outro);

            Run(run.LoadCampaignAsync());

            Assert.IsFalse(run.NeedsCampaignTexts);
            Assert.AreEqual("First ends.", run.Campaign.Acts[0].Outro);
            Assert.AreEqual("Second begins.", run.Campaign.Acts[1].Intro);
            Assert.IsEmpty(run.Campaign.Good, "no ending yet");

            Answer(run, 3, right: true);
            Answer(run, 4, right: false);
            Assert.IsTrue(run.NeedsCampaignTexts);
            Run(run.LoadCampaignAsync());
            Assert.IsTrue(run.IsDone);
            Assert.IsFalse(run.Offers(Id(run, 4)).Any(o => o.IsContinue));
            Assert.AreEqual("Well done.", run.Campaign.EndingFor(run.MeterLevel));
            Assert.AreEqual("Half done.", run.Campaign.EndingFor(2));
            Assert.AreEqual("Undone.", run.Campaign.EndingFor(3));
        }

        [Test]
        public void AResumedBoard_KeepsItsDoorsMeterAndTrail()
        {
            var keyed = Questions();
            var ids = keyed.Select(k => k.Question.Id).ToArray();
            var reviews = new Dictionary<string, AnswerReview>
            {
                [ids[0]] = keyed[0].ReviewFor(0),
                [ids[3]] = keyed[3].ReviewFor(1),
                [ids[1]] = keyed[1].ReviewFor(1),
            };
            var round = new Resumable(keyed);

            var run = BoardRun.Restore(new ResumedRound(round, reviews, null, 0), ids, story: true,
                settledOrder: new[] { ids[3], ids[0], "gone" }, trail: new[] { ids[0], "gone" });

            // 1 is missing from the save: it counts after those the save has.
            CollectionAssert.AreEqual(new[] { ids[3], ids[0], ids[1] }, run.SavedSettledOrder());
            Assert.AreEqual((2, 1), run.MeterChange(ids[3]));
            Assert.AreEqual((1, 2), run.MeterChange(ids[0]));
            Assert.AreEqual(ids[0], run.CameFrom);
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4 }, OpenCrates(run));
            Assert.AreEqual(2, run.NextCrate);
        }

        [Test]
        public void Exploration_KeepsAnActsTexts_UntilItsLastQuestionIsSolved_AlsoResumed()
        {
            var keyed = Questions();
            var ids = keyed.Select(k => k.Question.Id).ToArray();
            // The round counts every scored answer, so it sends all the texts; the last question of each act was
            // answered wrong and not solved before the game was closed.
            var reviews = ids.Select((id, i) => (id, i)).ToDictionary(q => q.id,
                q => keyed[q.i].ReviewFor(q.i == 2 || q.i == 4 ? 0 : 1));
            var round = new Scripted(keyed) { Told = Told(true) };

            var run = BoardRun.Restore(new ResumedRound(round, reviews, null, 0), ids, BoardMode.Explore, story: true);

            Assert.IsTrue(run.Campaign.IsFinished);
            Assert.AreEqual(("First begins.", "", ""), run.ActTexts(0));
            Assert.AreEqual(("", "", ""), run.ActTexts(1), "its intro follows act 1's answers");
            Assert.AreEqual("now", CampaignLines.ActState(run, 0));
            Assert.IsEmpty(run.Ending);

            run.Open(2).GiveUp();
            Assert.AreEqual(("First begins.", "First ends.", "On to the second."), run.ActTexts(0));
            Assert.AreEqual(("Second begins.", "", ""), run.ActTexts(1));
            Assert.IsEmpty(run.Ending);

            run.Open(4).GiveUp();
            Assert.AreEqual("Second ends.", run.ActTexts(1).Outro);
            // Three right, then two wrong: back in the middle.
            Assert.AreEqual("Half done.", run.Ending);
        }

        [Test]
        public void AFinishedAct_IsComplete_BeforeItsTextsCome()
        {
            var run = Board(Questions());
            CollectionAssert.AreEqual(new[] { "now", "to come" }, States(run));

            for (var crate = 0; crate < 3; crate++)
                Answer(run, crate, right: true);
            Assert.IsTrue(run.NeedsCampaignTexts);
            CollectionAssert.AreEqual(new[] { "complete", "now" }, States(run));

            Answer(run, 3, right: true);
            Answer(run, 4, right: true);
            CollectionAssert.AreEqual(new[] { "complete", "complete" }, States(run));
        }

        static string[] States(BoardRun run) =>
            run.Walk.Steps.Select(step => CampaignLines.ActState(run, step.Index)).ToArray();

        [Test]
        public void ACampaignsMissingBatch_IsAskedForOnceMore_AndTheBoardsOwnSizeIsSent()
        {
            var keyed = Questions();
            var round = new Scripted(keyed.Take(3).ToArray(), keyed.Skip(3).ToArray()) { BatchFailures = 1 };
            var run = Run(BoardRun.LoadAsync(round, 5, story: true));
            Assert.AreEqual(5, run.Count);
            Assert.IsNull(run.LoadError);

            // Still failing: the smaller board is played, and ends by its own crates.
            keyed = Questions();
            round = new Scripted(keyed.Take(3).ToArray(), keyed.Skip(3).ToArray()) { BatchFailures = 2 };
            run = Run(BoardRun.LoadAsync(round, 5, story: true));
            Assert.AreEqual(3, run.Count);
            Assert.IsNotNull(run.LoadError);
            for (var crate = 0; crate < 3; crate++)
                Answer(run, crate, right: true);
            round.Replies.Enqueue(Task.FromResult(Told(true)));

            Assert.IsTrue(Load(run));

            Assert.AreEqual(3, round.BoardSize);
            Assert.AreEqual("Well done.", run.Ending);
        }

        [Test]
        public void AResumedBoard_SendsItsFullSize_WhenAQuestionIsLeftOut()
        {
            var keyed = Questions();
            var round = new Scripted(keyed.Take(4).ToArray());
            var ids = keyed.Select(k => k.Question.Id).ToArray();
            var run = BoardRun.Restore(new ResumedRound(round, new Dictionary<string, AnswerReview>(), null, 0), ids,
                story: true);
            Assert.AreEqual(4, run.Count);

            round.Replies.Enqueue(Task.FromResult(Told(false)));
            Run(run.LoadCampaignAsync());

            Assert.AreEqual(5, round.BoardSize);
        }

        [Test]
        public void TheMockRound_FinishesByTheBoardAlone_LikeTheBackend()
        {
            var keyed = Questions();
            // Act q is never reached: the board is the first three, and two more could follow.
            var round = new LocalExamRound(keyed.Take(3).ToArray(), more: keyed.Skip(3).ToArray(), campaign: Story());
            var run = Run(BoardRun.LoadAsync(round, 3, story: true));
            for (var crate = 0; crate < 3; crate++)
                Answer(run, crate, right: true);
            Assert.IsFalse(round.Campaign.IsFinished, "the whole round isn't");

            Assert.IsTrue(Load(run));

            Assert.AreEqual("Well done.", run.Ending);
            Assert.AreEqual("First ends.", run.ActTexts(0).Outro);
            Assert.AreEqual((false, ""), (run.Campaign.Acts[1].IsFinished, run.Campaign.Acts[1].Outro));
        }

        [Test]
        public void TheMockRound_AQuestionAddedByItsId_HoldsBackItsAct_AndFinishesNone()
        {
            var keyed = Questions();
            var round = new LocalExamRound(new[] { keyed[0] }, catalog: new[] { keyed[1], keyed[3] }, campaign: Story());
            Run(round.AddQuestionAsync(keyed[1].Question.Id));
            Run(round.AddQuestionAsync(keyed[3].Question.Id));
            Run(round.SubmitAnswerAsync(keyed[0].Question.Id, 1));
            Run(round.SubmitAnswerAsync(keyed[3].Question.Id, 1));
            CollectionAssert.AreEqual(new[] { false, false }, round.Campaign.Acts.Select(act => act.IsFinished));

            Run(round.SubmitAnswerAsync(keyed[1].Question.Id, 1));

            CollectionAssert.AreEqual(new[] { true, false }, round.Campaign.Acts.Select(act => act.IsFinished));
        }

        [Test]
        public void ACallForTextsWhileOneRuns_AsksAgain_SoTheEndingIsNotMissed()
        {
            var (run, round) = Finished();
            var slow = new TaskCompletionSource<Campaign>();
            round.Replies.Enqueue(slow.Task);
            round.Replies.Enqueue(Task.FromResult(Told(true)));

            var first = run.LoadCampaignTextsAsync(() => false, NoWait, null);
            Assert.IsFalse(Load(run), "the running call takes it over");
            Assert.AreEqual(1, round.Asked);
            slow.SetResult(Told(false)); // from before the last answer

            Assert.IsTrue(Run(first));
            Assert.AreEqual(2, round.Asked);
            Assert.AreEqual("Well done.", run.Ending);
        }

        [Test]
        public void AFailedLoad_IsTriedAgain_OnlyWhileAskedTo_AndNotForever()
        {
            var (run, round) = Finished();
            Fail(round, 1);
            var failures = 0;
            Assert.IsFalse(Run(run.LoadCampaignTextsAsync(() => false, NoWait, _ => failures++)));
            Assert.AreEqual((1, 1), (round.Asked, failures));

            Fail(round, 2);
            round.Replies.Enqueue(Task.FromResult(Told(true)));
            Assert.IsTrue(Load(run, keepTrying: true));
            Assert.AreEqual(4, round.Asked);
            Assert.AreEqual("Well done.", run.Ending);
            Assert.IsFalse(Load(run, keepTrying: true), "nothing is missing");

            (run, round) = Finished();
            Fail(round, BoardRun.MaxTextAttempts + 3);
            Assert.IsFalse(Load(run, keepTrying: true));
            Assert.AreEqual(BoardRun.MaxTextAttempts, round.Asked);
        }

        [Test]
        public void AnActAnnouncedBeforeItsIntroCame_IsAnnouncedAgainOnce()
        {
            var round = new Scripted(Questions());
            var run = Run(BoardRun.LoadAsync(round, 5, story: true));
            Assert.AreEqual(0, run.TakeOpenedStep());
            Assert.AreEqual(-1, run.TakeLateIntro(), "it had its intro");
            for (var crate = 0; crate < 3; crate++)
                Answer(run, crate, right: true);
            Assert.AreEqual(1, run.TakeOpenedStep());
            Assert.AreEqual(-1, run.TakeLateIntro());

            round.Replies.Enqueue(Task.FromResult(Told(false)));
            Assert.IsTrue(Load(run));

            Assert.AreEqual(1, run.TakeLateIntro());
            Assert.AreEqual("Act 2/2: Second\nSecond begins.", CampaignLines.Opened(run.Campaign, run.Walk, 1));
            Assert.AreEqual(-1, run.TakeLateIntro());
        }

        static Task NoWait(CancellationToken token) => Task.CompletedTask;

        static bool Load(BoardRun run, bool keepTrying = false) =>
            Run(run.LoadCampaignTextsAsync(() => keepTrying, NoWait, null));

        static void Fail(Scripted round, int times)
        {
            for (var i = 0; i < times; i++)
                round.Replies.Enqueue(Task.FromException<Campaign>(new InvalidOperationException("offline")));
        }

        /// <summary>A board with every crate answered right, whose texts haven't been read.</summary>
        static (BoardRun, Scripted) Finished()
        {
            var round = new Scripted(Questions());
            var run = Run(BoardRun.LoadAsync(round, 5, story: true));
            for (var crate = 0; crate < 5; crate++)
                Answer(run, crate, right: true);
            return (run, round);
        }

        /// <summary>What the round tells after act one, or at the end.</summary>
        static Campaign Told(bool all)
        {
            var story = Story();
            var (first, second) = (story.Acts[0], story.Acts[1]);
            return new Campaign(story.Key, story.Title, story.Goal, story.Opening, story.MeterName, story.MeterLevels, new[]
            {
                new CampaignAct(first.Station, first.Title, first.Intro, true, first.Outro, first.Bridge),
                new CampaignAct(second.Station, second.Title, second.Intro, all, all ? second.Outro : null),
            }, all, all ? story.Good : null, all ? story.Mixed : null, all ? story.Bad : null);
        }

        [Test]
        public void Doors_AreReadLeniently()
        {
            var dto = new GameCardAnswerResultDto
            {
                question_id = "q", answer_index = 0, is_correct = true, correct_index = 0,
                review = new GameReviewDto { feedbacks = new[] { "a", "b" } },
                doors = new[]
                {
                    new GameDoorDto { question_id = "x", type = "SOMETHING_NEW", line = " On. " },
                    new GameDoorDto { question_id = "x", type = "DEEPENS" },
                    new GameDoorDto { question_id = "q", type = "DEEPENS" },
                    new GameDoorDto { type = "DEEPENS" },
                    null,
                },
            };

            var door = GameQuestionMapper.ToReview(dto, "q", 0).Doors.Single();

            Assert.AreEqual(("x", DoorType.Next, "On."), (door.QuestionId, door.Type, door.Line));
            dto.doors = null;
            Assert.IsEmpty(GameQuestionMapper.ToReview(dto, "q", 0).Doors, "an older backend");
        }

        [Test]
        public void MockService_PlaysASampleCampaign_OnADomainsStoryBoard()
        {
            var service = new MockQuestionService(latencyMs: 0);
            var domain = Run(service.GetCapabilityMapAsync(ExamKind.Architect)).Domains[0].Key;
            var request = new BoardRequest(BoardFilter.Domain, domain, BoardRequest.AllQuestions, story: true);

            var run = Run(BoardRun.LoadAsync(Run(service.StartRoundAsync(request)), request.Target, story: true));

            Assert.AreEqual("The Sample Campaign", run.Campaign.Title);
            for (var crate = 0; crate < run.Count; crate++)
            {
                Assert.AreEqual(crate, run.NextCrate);
                var session = run.Open(crate);
                while (!session.IsCurrentAnswered)
                    Run(session.AnswerAsync(Enumerable.Range(0, 6).First(i => !session.IsPicked(i))));
            }
            Assert.IsTrue(run.IsDone);
        }

        [Test]
        public void MockService_PlaysAPartOfTheCampaign_OnAStoryPickOfADomain()
        {
            var service = new MockQuestionService(latencyMs: 0);
            var domain = Run(service.GetCapabilityMapAsync(ExamKind.Architect)).Domains[0];
            var picked = domain.Capabilities[0].Problems[0];
            BoardRun Load(bool story, string of)
            {
                var request = new BoardRequest(BoardFilter.Problem, picked.Key, BoardRequest.AllQuestions, story: story, domain: of);
                return Run(BoardRun.LoadAsync(Run(service.StartRoundAsync(request)), request.Target, story: request.IsStory));
            }

            var run = Load(story: true, domain.Key);

            Assert.AreEqual(domain.Key, run.Campaign.Key);
            Assert.AreEqual(picked.Count, run.Count);
            Assert.IsTrue(run.Questions.All(q => q.Problems.Any(p => p.Key == picked.Key)));
            Assert.IsNull(Load(story: true, null).Campaign, "a pick across domains");
            Assert.IsNull(Load(story: false, domain.Key).Campaign, "a free board");
        }

        /// <summary>A round whose campaign replies and failing batches the test sets.</summary>
        sealed class Scripted : Resumable
        {
            public Scripted(KeyedQuestion[] questions, KeyedQuestion[] more = null) : base(questions, more)
            {
            }

            public Queue<Task<Campaign>> Replies { get; } = new Queue<Task<Campaign>>();
            public Campaign Told { get; set; }
            public int Asked { get; private set; }
            public int BoardSize { get; private set; }
            public int BatchFailures { get; set; }

            public override Campaign Campaign => Told ?? base.Campaign;

            public override Task<Campaign> LoadCampaignAsync(int boardSize, CancellationToken cancellationToken = default)
            {
                Asked++;
                BoardSize = boardSize;
                return Replies.Dequeue();
            }

            public override Task<IReadOnlyList<Question>> FetchMoreAsync(CancellationToken cancellationToken = default) =>
                BatchFailures-- > 0
                    ? Task.FromException<IReadOnlyList<Question>>(new InvalidOperationException("offline"))
                    : base.FetchMoreAsync(cancellationToken);
        }

        class Resumable : IResumableRound
        {
            readonly LocalExamRound _inner;

            public Resumable(KeyedQuestion[] questions, KeyedQuestion[] more = null) =>
                _inner = new LocalExamRound(questions, more: more, campaign: Story());

            public string RoundId => "round";
            public virtual Campaign Campaign => _inner.Campaign;

            public virtual Task<Campaign> LoadCampaignAsync(int boardSize, CancellationToken cancellationToken = default) =>
                Task.FromResult(Campaign);

            public IReadOnlyList<Question> Questions => _inner.Questions;
            public int FiftyFiftyCharges => _inner.FiftyFiftyCharges;
            public bool HasMore => _inner.HasMore;

            public Task<AnswerReview> SubmitAnswerAsync(string questionId, int answerIndex,
                CancellationToken cancellationToken = default) =>
                _inner.SubmitAnswerAsync(questionId, answerIndex, cancellationToken);

            public Task<FiftyFiftyResult> EliminateAsync(string questionId, CancellationToken cancellationToken = default) =>
                _inner.EliminateAsync(questionId, cancellationToken);

            public Task<Question> AddQuestionAsync(string questionId, CancellationToken cancellationToken = default) =>
                _inner.AddQuestionAsync(questionId, cancellationToken);

            public virtual Task<IReadOnlyList<Question>> FetchMoreAsync(CancellationToken cancellationToken = default) =>
                _inner.FetchMoreAsync(cancellationToken);
        }
    }
}
