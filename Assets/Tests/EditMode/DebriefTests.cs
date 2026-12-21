using System.Linq;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    /// <summary>The domain helpers behind the debrief and the cards: outcomes by answer, card cast and chip texts.</summary>
    public class DebriefTests
    {
        [Test]
        public void ForAnswer_FindsTheOutcomeByIndex_AndIsNullWithoutOne()
        {
            var resolution = new Resolution
            {
                Options = new[]
                {
                    new AnswerOutcome { Index = 1, IsCorrect = true, Impact = AnswerImpact.Success },
                    new AnswerOutcome { Index = 0 },
                },
            };

            Assert.AreEqual(AnswerImpact.Success, resolution.ForAnswer(1).Impact);
            Assert.AreEqual(AnswerImpact.Failure, resolution.ForAnswer(0).Impact);
            Assert.IsNull(resolution.ForAnswer(2));
            Assert.IsNull(Resolution.Empty.ForAnswer(0));
            Assert.IsTrue(Resolution.Empty.IsEmpty);
        }

        static CastMember Member(string reference, bool scene) => new CastMember { Ref = reference, Name = reference, InScene = scene };

        static Question MakeQuestion() => new Question
        {
            Id = "q",
            Cast = new[] { Member("e1", true), Member("e6", false), Member("e7", false) },
            Tools = new[]
            {
                new AnswerTool { Index = 0, Text = "a", ComponentRefs = new[] { "e1", "e7" } },
                new AnswerTool { Index = 1, Text = "b", ComponentRefs = new[] { "e1", "ghost" } },
            },
        };

        [Test]
        public void ToolCast_LeavesOutTheScenesMembers_AndUnknownRefs()
        {
            var question = MakeQuestion();

            CollectionAssert.AreEqual(new[] { "e7" }, question.ToolCast(0).Select(m => m.Ref));
            Assert.IsEmpty(question.ToolCast(1));
            Assert.IsEmpty(question.ToolCast(2));
            CollectionAssert.AreEqual(new[] { "e1" }, question.SceneCast.Select(m => m.Ref));
        }

        [Test]
        public void ToolComponents_PutsTheAnswersOwnMembersFirst_AndDropsUnknownRefs()
        {
            var question = MakeQuestion();

            CollectionAssert.AreEqual(new[] { "e7", "e1" }, question.ToolComponents(0).Select(m => m.Ref));
            CollectionAssert.AreEqual(new[] { "e1" }, question.ToolComponents(1).Select(m => m.Ref));
            Assert.IsEmpty(question.ToolComponents(2));
        }

        [Test]
        public void CastFor_KeepsTheOrder_AndDropsRepeatsAndUnknownRefs()
        {
            var question = MakeQuestion();

            CollectionAssert.AreEqual(new[] { "e7", "e1" },
                question.CastFor(new[] { "e7", "ghost", "e1", "e7", null }).Select(m => m.Ref));
            Assert.IsNull(question.FindCast("ghost"));
        }

        [TestCase(0, "")]
        [TestCase(1, "EASY")]
        [TestCase(2, "MEDIUM")]
        [TestCase(3, "HARD")]
        [TestCase(4, "")]
        public void Difficulty_HasAWordForEachLevel(int difficulty, string text) =>
            Assert.AreEqual(text, QuestionLabels.Difficulty(difficulty));

        [TestCase("agents-sessions", "AGENTS · SESSIONS")]
        [TestCase("tools-mcp-config", "TOOLS · MCP CONFIG")]
        [TestCase(" prompting ", "PROMPTING")]
        [TestCase("", "")]
        [TestCase(null, "")]
        public void Objective_SplitsTheAreaFromTheRest(string key, string text) =>
            Assert.AreEqual(text, QuestionLabels.Objective(key));
    }
}
