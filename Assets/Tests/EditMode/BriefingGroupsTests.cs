using System;
using System.Linq;
using ExamCards.Exam;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    public class BriefingGroupsTests
    {
        static QuestionPart Part(PartRole role, string text) => new() { Role = role, Text = text };

        [Test]
        public void Group_PutsEachRoleWhereItFirstAppears_KeepingItsStatementsInOrder()
        {
            var groups = BriefingGroups.Group(new[]
            {
                Part(PartRole.Context, "setting"),
                Part(PartRole.Constraint, "first limit"),
                Part(PartRole.Problem, "failure"),
                Part(PartRole.Constraint, "second limit"),
            });

            CollectionAssert.AreEqual(new[] { PartRole.Context, PartRole.Constraint, PartRole.Problem },
                groups.Select(g => g.Role));
            CollectionAssert.AreEqual(new[] { "first limit", "second limit" }, groups[1].Parts.Select(p => p.Text));
        }

        [Test]
        public void Group_LeavesTheAskOut()
        {
            var groups = BriefingGroups.Group(new[] { Part(PartRole.Goal, "goal"), Part(PartRole.Ask, "which?") });

            CollectionAssert.AreEqual(new[] { PartRole.Goal }, groups.Select(g => g.Role));
        }

        [Test]
        public void Group_WithoutABriefing_IsEmpty()
        {
            Assert.IsEmpty(BriefingGroups.Group(null));
            Assert.IsEmpty(BriefingGroups.Group(Array.Empty<QuestionPart>()));
        }

        [TestCase(PartRole.Context, true)]
        [TestCase(PartRole.Problem, true)]
        [TestCase(PartRole.Goal, true)]
        [TestCase(PartRole.CurrentState, false)]
        [TestCase(PartRole.Consequence, false)]
        [TestCase(PartRole.Constraint, false)]
        [TestCase(PartRole.Background, false)]
        [TestCase(PartRole.Analogy, false)]
        [TestCase(PartRole.Cause, true)]
        [TestCase(PartRole.Fact, false)]
        public void StartsOpen_TheSettingTheProblemTheGoalAndTheCause(PartRole role, bool open)
        {
            Assert.AreEqual(open, BriefingGroups.StartsOpen(role));
        }

        [Test]
        public void BriefingWithGuide_EndsWithTheCauseAndTheFact_AndIsKept()
        {
            var question = new Question
            {
                Briefing = new[] { Part(PartRole.Goal, "goal") },
                Guide = new QuestionGuide { Cause = "cause", Fact = "fact" },
            };

            var parts = question.BriefingWithGuide;

            CollectionAssert.AreEqual(new[] { "goal", "cause", "fact" }, parts.Select(p => p.Text));
            CollectionAssert.AreEqual(new[] { PartRole.Goal, PartRole.Cause, PartRole.Fact }, parts.Select(p => p.Role));
            Assert.AreSame(parts, question.BriefingWithGuide);
        }

        [Test]
        public void BriefingWithGuide_WithoutAGuide_IsTheBriefing()
        {
            var question = new Question { Briefing = new[] { Part(PartRole.Goal, "goal") } };

            CollectionAssert.AreEqual(question.Briefing, question.BriefingWithGuide);
        }

        [TestCase(1, "+ 1 statement")]
        [TestCase(3, "+ 3 statements")]
        public void Statements_CountsWhatAClosedGroupHolds(int count, string text)
        {
            Assert.AreEqual(text, QuestionLabels.Statements(count));
        }
    }
}
