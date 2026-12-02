using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    public sealed class SafeAreaInsetsTests
    {
        const float Tolerance = 0.001f;

        static void AssertInsets(SafeAreaInsets insets, float left, float top, float right, float bottom)
        {
            Assert.That(insets.Left, Is.EqualTo(left).Within(Tolerance), "left");
            Assert.That(insets.Top, Is.EqualTo(top).Within(Tolerance), "top");
            Assert.That(insets.Right, Is.EqualTo(right).Within(Tolerance), "right");
            Assert.That(insets.Bottom, Is.EqualTo(bottom).Within(Tolerance), "bottom");
        }

        [Test]
        public void AWholeScreenSafeAreaNeedsNoInsets()
        {
            AssertInsets(SafeAreaInsets.Compute(0, 0, 1920, 1080, 1920, 1080, 1280, 720), 0, 0, 0, 0);
        }

        [Test]
        public void ScreenPixelsBecomePanelUnits()
        {
            // A cutout on the left, on a panel half the screen's size.
            AssertInsets(SafeAreaInsets.Compute(100, 0, 2300, 1080, 2400, 1080, 1200, 540), 50, 0, 0, 0);
            AssertInsets(SafeAreaInsets.Compute(0, 0, 2300, 1080, 2400, 1080, 1200, 540), 0, 0, 50, 0);
        }

        [Test]
        public void TheSafeAreaIsMeasuredFromTheBottom()
        {
            // 40 pixels kept free at the bottom of the screen, 100 at its top.
            AssertInsets(SafeAreaInsets.Compute(0, 40, 1080, 2260, 1080, 2400, 1080, 2400), 0, 100, 0, 40);
        }

        [Test]
        public void ASafeAreaBeyondTheScreenGivesNoNegativeInsets()
        {
            AssertInsets(SafeAreaInsets.Compute(-10, -10, 1940, 1100, 1920, 1080, 1920, 1080), 0, 0, 0, 0);
        }

        [TestCase(0f, 1080f, 1280f, 720f)]
        [TestCase(1920f, 1080f, 0f, 0f)]
        [TestCase(1920f, 1080f, float.NaN, float.NaN)]
        public void WithoutASizeThereAreNoInsets(float screenWidth, float screenHeight, float panelWidth,
            float panelHeight)
        {
            AssertInsets(SafeAreaInsets.Compute(100, 0, 1000, 700, screenWidth, screenHeight, panelWidth, panelHeight),
                0, 0, 0, 0);
        }
    }
}
