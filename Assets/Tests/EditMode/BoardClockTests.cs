using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    public class BoardClockTests
    {
        [Test]
        public void CountsFromStartUntilStop()
        {
            var clock = new BoardClock();
            Assert.AreEqual(0, clock.Seconds(100));

            clock.Start(100);
            Assert.AreEqual(7, clock.Seconds(107.9));
            clock.Stop(130);
            clock.Stop(200);

            Assert.IsFalse(clock.IsRunning);
            Assert.AreEqual(30, clock.Seconds(500));
        }

        [Test]
        public void StartAgain_CountsFromZero_AndResetClears()
        {
            var clock = new BoardClock();
            clock.Start(10);
            clock.Stop(50);

            clock.Start(60);
            Assert.AreEqual(5, clock.Seconds(65));

            clock.Reset();
            Assert.IsFalse(clock.IsRunning);
            Assert.AreEqual(0, clock.Seconds(70));
        }

        [TestCase(0, "0:00")]
        [TestCase(7, "0:07")]
        [TestCase(750, "12:30")]
        [TestCase(3723, "1:02:03")]
        public void Format_ShowsMinutesAndHours(int seconds, string text)
        {
            Assert.AreEqual(text, BoardClock.Format(seconds));
        }
    }
}
