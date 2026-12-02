using System;

namespace ExamCards.Exam
{
    /// <summary>
    /// How far the UI keeps from each edge of the panel so that nothing lies under a display cutout, a rounded
    /// corner or a system bar. In panel units, from the top left.
    /// </summary>
    public readonly struct SafeAreaInsets
    {
        public readonly float Left;
        public readonly float Top;
        public readonly float Right;
        public readonly float Bottom;

        public SafeAreaInsets(float left, float top, float right, float bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        /// <summary>
        /// The insets for a safe area given in screen pixels from the <b>bottom</b> left, as Unity reports it,
        /// on a panel that covers the whole screen. Zero while the screen or the panel has no size.
        /// </summary>
        public static SafeAreaInsets Compute(float safeX, float safeY, float safeWidth, float safeHeight,
            float screenWidth, float screenHeight, float panelWidth, float panelHeight)
        {
            // Written so that a NaN size, a panel without a layout, also counts as none.
            if (!(screenWidth > 0 && screenHeight > 0 && panelWidth > 0 && panelHeight > 0))
                return default;

            var unitsX = panelWidth / screenWidth;
            var unitsY = panelHeight / screenHeight;
            return new SafeAreaInsets(
                Math.Max(0, safeX) * unitsX,
                Math.Max(0, screenHeight - (safeY + safeHeight)) * unitsY,
                Math.Max(0, screenWidth - (safeX + safeWidth)) * unitsX,
                Math.Max(0, safeY) * unitsY);
        }
    }
}
