namespace ExamCards.Exam
{
    /// <summary>How a score stands against the real exam's pass mark: correct out of answered.</summary>
    public static class ExamPass
    {
        public const int PassPercent = 72;

        /// <summary>Rounded down, so a score below the pass mark never reads as the pass mark.</summary>
        public static int Percent(int correct, int answered) => answered <= 0 ? 0 : correct * 100 / answered;

        public static bool IsPassing(int correct, int answered) => answered > 0 && correct * 100 >= PassPercent * answered;
    }
}
