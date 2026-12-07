using System;
using System.Linq;
using ExamCards.Exam.Api;
using NUnit.Framework;
using UnityEngine;

namespace ExamCards.Exam.Tests
{
    /// <summary>What a board holds and how its crates look: the request, the lead, the palette, problems and tags.</summary>
    public class BoardChoiceTests
    {
        static CastMember Member(string reference, string name, CastType type = CastType.Object, bool scene = true) =>
            new CastMember { Ref = reference, Name = name, Type = type, InScene = scene };

        static QuestionAction Action(string actor, int sequence) => new QuestionAction { ActorRef = actor, Sequence = sequence };

        // ---------- lead ----------

        [Test]
        public void Lead_IsTheSceneMemberThatActsMost()
        {
            var question = new Question
            {
                Cast = new[] { Member("e1", "Engineer", CastType.Actor), Member("e2", "CI Pipeline", CastType.System) },
                Actions = new[] { Action("e1", 1), Action("e2", 2), Action("e2", 3) },
            };

            Assert.AreEqual("CI Pipeline", QuestionLead.TitleFor(question));
        }

        [Test]
        public void Lead_TieGoesToWhoActsFirst()
        {
            var question = new Question
            {
                Cast = new[] { Member("e1", "Agent"), Member("e2", "Reviewer") },
                Actions = new[] { Action("e2", 1), Action("e1", 2) },
            };

            Assert.AreEqual("Reviewer", QuestionLead.TitleFor(question));
        }

        [Test]
        public void Lead_NeverNamesWhatOnlyAnAnswerHas()
        {
            var question = new Question
            {
                Cast = new[] { Member("e1", "Hook", scene: false), Member("e2", "Team", CastType.Actor) },
                Actions = new[] { Action("e1", 1), Action("e1", 2) },
            };

            Assert.AreEqual("Team", QuestionLead.TitleFor(question));
        }

        [Test]
        public void Lead_WithoutActions_IsTheFirstActor_ThenTheFirstMember()
        {
            var withActor = new Question { Cast = new[] { Member("e1", "Repo"), Member("e2", "Lead", CastType.Actor) } };
            var withoutActor = new Question { Cast = new[] { Member("e1", "Repo"), Member("e2", "Config") } };

            Assert.AreEqual("Lead", QuestionLead.TitleFor(withActor));
            Assert.AreEqual("Repo", QuestionLead.TitleFor(withoutActor));
            Assert.AreEqual(string.Empty, QuestionLead.TitleFor(new Question()));
        }

        // ---------- palette ----------

        [TestCase(0, 0, 0)]
        [TestCase(9, 9, 0)]
        [TestCase(10, 0, 1)]
        [TestCase(18, 8, 1)]
        [TestCase(20, 0, 2)]
        [TestCase(29, 9, 2)]
        [TestCase(30, 0, 0)]
        public void ProblemColour_FollowsItsOrder(int order, int hue, int tone)
        {
            var problem = new ProblemRef { Key = "p", Title = "P", Order = order };

            Assert.AreEqual(hue, BoardPalette.HueOf(problem));
            Assert.AreEqual(tone, BoardPalette.ToneOf(problem));
        }

        [Test]
        public void ProblemColours_AreDistinct_UpToTheirCount()
        {
            var colours = Enumerable.Range(0, BoardPalette.DistinctProblemColours)
                .Select(order => new ProblemRef { Key = "p", Title = "P", Order = order })
                .Select(problem => (BoardPalette.HueOf(problem), BoardPalette.ToneOf(problem)))
                .ToList();

            Assert.AreEqual(colours.Count, colours.Distinct().Count());
        }

        [Test]
        public void NoProblem_IsNeutral()
        {
            Assert.AreEqual(-1, BoardPalette.HueOf(null));
            Assert.IsNull(new Question().MainProblem);
        }

        [TestCase("Domain 1: Agentic Architecture & Orchestration", 1)]
        [TestCase("Domain 5: Context Management & Reliability", 5)]
        [TestCase("domain 3: lower case", 3)]
        [TestCase("Domain 12: no such domain", 0)]
        [TestCase("Tools and MCPs", 0)]
        [TestCase(null, 0)]
        public void Domain_ComesFromTheSection(string section, int domain)
        {
            Assert.AreEqual(domain, Question.DomainOf(section));
        }

        [TestCase(0, 0)]
        [TestCase(2, 2)]
        [TestCase(7, 3)]
        public void DifficultyBars_AreTheDifficulty(int difficulty, int bars)
        {
            Assert.AreEqual(bars, BoardPalette.DifficultyBars(new Question { Difficulty = difficulty }));
        }

        // ---------- request ----------

        [Test]
        public void Request_AllQuestions_TargetsTheBoardsMaximum()
        {
            Assert.AreEqual(BoardRun.MaxQuestions, BoardRequest.All(BoardRequest.AllQuestions).Target);
            Assert.AreEqual(24, BoardRequest.All().Target);
            Assert.AreEqual("All questions", BoardRequest.All().Describe());
        }

        [Test]
        public void Request_NeedsAValue_ExceptForAll()
        {
            Assert.Throws<ArgumentException>(() => new BoardRequest(BoardFilter.Problem, " ", 12));
            Assert.AreEqual(string.Empty, new BoardRequest(BoardFilter.All, "ignored", 12).Value);
        }

        [Test]
        public void Request_SurvivesSavingAndLoading()
        {
            var request = new BoardRequest(BoardFilter.Problem, "a-problem", 48, "A problem: with a colon");

            var loaded = BoardRequest.TryParse(request.Serialize());

            Assert.AreEqual(BoardFilter.Problem, loaded.Filter);
            Assert.AreEqual("a-problem", loaded.Value);
            Assert.AreEqual(48, loaded.Count);
            Assert.AreEqual("Problem: A problem: with a colon", loaded.Describe());
            Assert.IsNull(BoardRequest.TryParse("garbage"));
            Assert.IsNull(BoardRequest.TryParse(null));
        }

        [Test]
        public void Request_KeepsItsExam_AndAnOlderLineIsAnArchitectBoard()
        {
            var request = BoardRequest.All(24, BoardMode.Explore, ExamKind.Developer);

            var loaded = BoardRequest.TryParse(request.Serialize());

            Assert.AreEqual(ExamKind.Developer, loaded.Kind);
            Assert.AreEqual(BoardMode.Explore, loaded.Mode);
            Assert.AreEqual(ExamKind.Developer, loaded.WithCount(12).Kind);
            Assert.AreEqual("Developer \u00b7 All questions \u00b7 Exploration", loaded.Describe());
            // Saved before boards had an exam: five parts.
            var older = BoardRequest.TryParse(string.Join("\u001f", (int)BoardFilter.Tag, 12, "web", "Web", 0));
            Assert.AreEqual(ExamKind.Architect, older.Kind);
            Assert.AreEqual("Tag: Web", older.Describe());
            Assert.IsNull(BoardRequest.TryParse(string.Join("\u001f", 0, 12, "", "", 0, 9)), "an unknown exam");
        }

        [Test]
        public void ExamKinds_ReadTheBackendsKeys()
        {
            Assert.AreEqual(ExamKind.Developer, ExamKinds.Parse("developer"));
            Assert.AreEqual(ExamKind.Architect, ExamKinds.Parse("architect"));
            Assert.AreEqual(ExamKind.Architect, ExamKinds.Parse(""));
            Assert.AreEqual(ExamKind.Architect, ExamKinds.Parse(null));
            Assert.AreEqual(ExamKind.Architect, ExamKinds.Parse("auditor"));
            Assert.AreEqual("developer", ExamKinds.Key(ExamKind.Developer));
        }

        // ---------- mapper ----------

        [Test]
        public void Mapper_DropsBadProblemRefsAndTags()
        {
            var json = GameQuestionMapperTests.RoundJson.Replace(
                "\"section\": \"Domain 5\",",
                "\"section\": \"Domain 5\", \"problems\": [{\"key\": \"good-one\", \"title\": \" Good \", \"order\": 3},"
                + " {\"key\": \"Bad Key\", \"title\": \"Bad\", \"order\": 1}, {\"key\": \"no-title\", \"title\": \"\"},"
                + " {\"key\": \"good-one\", \"title\": \"Again\"}], \"tags\": [\"support\", \"domain/4\", \"Bad\", \"-x\", \"support\"],");

            var question = GameQuestionMapper.BuildQuestions(JsonUtility.FromJson<GameCardRoundDto>(json))[0];

            Assert.AreEqual("good-one", question.Problems.Single().Key);
            Assert.AreEqual("Good", question.Problems[0].Title);
            Assert.AreEqual(3, question.Problems[0].Order);
            CollectionAssert.AreEqual(new[] { "support", "domain/4" }, question.Tags);
        }

        // ---------- mock ----------

        static T Run<T>(System.Threading.Tasks.Task<T> task) => task.GetAwaiter().GetResult();

        [Test]
        public void Mock_ProblemBoard_HoldsOnlyItsQuestions()
        {
            var service = new MockQuestionService(latencyMs: 0);
            var request = new BoardRequest(BoardFilter.Problem, MockQuestionService.DataProblem.Key, BoardRequest.AllQuestions);

            var run = Run(BoardRun.LoadAsync(Run(service.StartRoundAsync(request)), request.Target));

            CollectionAssert.AreEquivalent(new[] { "q2", "q5" }, run.Questions.Select(q => q.Id));
        }

        [Test]
        public void Mock_AllBoard_LoadsEveryQuestionInBatches()
        {
            var service = new MockQuestionService(latencyMs: 0);
            var request = BoardRequest.All(BoardRequest.AllQuestions);

            var round = Run(service.StartRoundAsync(request));
            var run = Run(BoardRun.LoadAsync(round, request.Target));

            Assert.AreEqual(MockQuestionService.BatchSize, round.Questions.Count);
            // Five single-answer samples and one multi-select one.
            Assert.AreEqual(6, run.Count);
        }

        [Test]
        public void Mock_NothingMatches_Throws()
        {
            var service = new MockQuestionService(latencyMs: 0);

            Assert.Throws<NoQuestionsException>(() =>
                Run(service.StartRoundAsync(new BoardRequest(BoardFilter.Tag, "nothing-has-this", 12))));
        }

        [Test]
        public void Mock_Options_CountTheSampleQuestions()
        {
            var options = Run(new MockQuestionService(latencyMs: 0).GetBoardOptionsAsync(ExamKind.Architect));

            CollectionAssert.AreEqual(new[] { MockQuestionService.WrongAnswerProblem.Key, MockQuestionService.DataProblem.Key },
                options.For(BoardFilter.Problem).Select(o => o.Value));
            Assert.IsTrue(options.For(BoardFilter.Problem).All(o => o.Count == 2));
            Assert.AreEqual(2, options.For(BoardFilter.Tag).Single(o => o.Value == "web").Count);
            Assert.AreEqual(6, options.Total);
            Assert.AreEqual(6, options.For(BoardFilter.Chapter).Single().Count);
        }

        [Test]
        public void Mock_DeveloperBoard_HasOnlyDeveloperQuestions_AndNoChapter()
        {
            var service = new MockQuestionService(latencyMs: 0);

            var round = Run(service.StartRoundAsync(BoardRequest.All(12, kind: ExamKind.Developer)));
            var all = round.Questions.Concat(Run(round.FetchMoreAsync())).ToList();
            var options = Run(service.GetBoardOptionsAsync(ExamKind.Developer));

            CollectionAssert.AreEquivalent(new[] { "d1", "d2" }, all.Select(q => q.Id));
            Assert.IsTrue(all.All(q => q.Kind == ExamKind.Developer && q.Scenario.Length == 0));
            Assert.AreEqual(5, all.Single(q => q.Id == "d1").Answers.Count);
            Assert.IsEmpty(options.For(BoardFilter.Chapter));
            Assert.AreEqual(2, options.Total);
            Assert.IsFalse(Run(service.StartRoundAsync(BoardRequest.All(48))).Questions.Any(q => q.Kind == ExamKind.Developer));
        }

        [Test]
        public void FiveAndSixAnswers_AreValid_AndFiftyFiftyKeepsEnoughForThePicks()
        {
            var service = new MockQuestionService(latencyMs: 0);
            var five = Run(service.SearchAsync("Messages API")).Single(q => q.Id == "d1");

            QuestionValidator.ValidateQuestion(five);
            Assert.AreEqual(1, ExamSession.EliminatesFor(five), "half the three wrong answers, rounded down");

            var six = new Question
            {
                Id = "six",
                Tools = Enumerable.Range(0, 6).Select(i => new AnswerTool { Index = i, Text = $"Answer {i}" }).ToArray(),
            };
            QuestionValidator.ValidateQuestion(six);
            Assert.AreEqual(ExamSession.EliminatedPerUse, ExamSession.EliminatesFor(six));
            var seven = new Question
            {
                Id = "seven",
                Tools = Enumerable.Range(0, 7).Select(i => new AnswerTool { Index = i, Text = $"Answer {i}" }).ToArray(),
            };
            Assert.Throws<FormatException>(() => QuestionValidator.ValidateQuestion(seven));
        }
    }
}
