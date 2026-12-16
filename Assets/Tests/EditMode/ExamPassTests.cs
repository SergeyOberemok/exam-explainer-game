using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    public class ExamPassTests
    {
        [TestCase(0, 0, 0, false)]
        [TestCase(0, 3, 0, false)]
        [TestCase(5, 7, 71, false)]
        [TestCase(53, 74, 71, false)] // 71.6%: must not round up to the pass mark
        [TestCase(18, 25, 72, true)]
        [TestCase(21, 28, 75, true)]
        [TestCase(28, 28, 100, true)]
        public void PercentAndPass(int correct, int answered, int percent, bool passing)
        {
            Assert.AreEqual(percent, ExamPass.Percent(correct, answered));
            Assert.AreEqual(passing, ExamPass.IsPassing(correct, answered));
        }
    }
}
