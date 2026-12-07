using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    public class PlaySplitTests
    {
        [TestCase(1, 1, 1)]
        [TestCase(3, 3, 1)]
        [TestCase(4, 4, 1)]
        [TestCase(5, 3, 2)]
        [TestCase(6, 3, 2)]
        public void Cards_ShareOneRowUpToFour_ThenWrapIntoTwo(int cards, int columns, int rows)
        {
            Assert.AreEqual(columns, PlaySplit.Columns(cards));
            Assert.AreEqual(rows, PlaySplit.Rows(cards));
        }

        [Test]
        public void TheFocusedSide_HasThreeQuarters()
        {
            Assert.AreEqual(0.75f, PlaySplit.QuestionShare(PlayFocus.Question));
            Assert.AreEqual(0.25f, PlaySplit.QuestionShare(PlayFocus.Cards));
        }

        [Test]
        public void ADraggedDivider_KeepsEachSideItsMinimum()
        {
            Assert.AreEqual(0.5f, PlaySplit.ShareAt(300f, 100f, 400f));
            Assert.AreEqual(PlaySplit.MinShare, PlaySplit.ShareAt(0f, 100f, 400f));
            Assert.AreEqual(1f - PlaySplit.MinShare, PlaySplit.ShareAt(900f, 100f, 400f));
            Assert.AreEqual(0.75f, PlaySplit.ShareAt(10f, 0f, 0f), "no layout yet: the reading preset");
        }

        [Test]
        public void TheSideWithMoreRoom_DecidesHowTheCardsShow_AndANearPresetSnaps()
        {
            Assert.AreEqual(PlayFocus.Cards, PlaySplit.FocusOf(0.4f));
            Assert.AreEqual(PlayFocus.Question, PlaySplit.FocusOf(0.6f));
            Assert.AreEqual(PlayFocus.Question, PlaySplit.SnapOf(0.7f));
            Assert.AreEqual(PlayFocus.Cards, PlaySplit.SnapOf(0.3f));
            Assert.IsNull(PlaySplit.SnapOf(0.5f));
        }
    }
}
