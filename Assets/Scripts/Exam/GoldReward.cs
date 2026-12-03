namespace ExamCards.Exam
{
    /// <summary>How much gold a correct answer earns: more for a harder question.</summary>
    public static class GoldReward
    {
        /// <summary>What a question of difficulty 1, or an untagged one, earns; each step of difficulty adds as much.</summary>
        public const int PerDifficulty = 10;

        const int MaxDifficulty = 3;

        public static int For(Question question)
        {
            var difficulty = question?.Difficulty ?? 0;
            return PerDifficulty * (difficulty < 1 ? 1 : difficulty > MaxDifficulty ? MaxDifficulty : difficulty);
        }
    }
}
