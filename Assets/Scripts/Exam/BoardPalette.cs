namespace ExamCards.Exam
{
    /// <summary>
    /// Which colours a crate wears. A problem keeps its colour on every board (it comes from the problem's place in
    /// the vault's list), so the player can learn it; the section's corner is the exam domain.
    /// </summary>
    public static class BoardPalette
    {
        /// <summary>Distinct hues for problems; the next problems take them again in a deeper tone.</summary>
        public const int ProblemHues = 10;

        /// <summary>Tones of each hue.</summary>
        public const int ProblemTones = 3;

        /// <summary>Problems with a colour of their own: every hue in every tone. Later problems repeat a colour.</summary>
        public const int DistinctProblemColours = ProblemHues * ProblemTones;

        /// <summary>The exam's domains, 1 to 5.</summary>
        public const int Domains = 5;

        /// <returns>The problem's hue, 0 to <see cref="ProblemHues"/> - 1; -1 for a question in no problem.</returns>
        public static int HueOf(ProblemRef problem) =>
            problem == null ? -1 : Mod(problem.Order, ProblemHues);

        /// <returns>The tone, 0 to <see cref="ProblemTones"/> - 1: one deeper every <see cref="ProblemHues"/> problems.</returns>
        public static int ToneOf(ProblemRef problem) =>
            problem == null ? 0 : Mod(problem.Order / ProblemHues, ProblemTones);

        /// <returns>The question's domain, 1 to <see cref="Domains"/>; 0 when its section isn't a domain.</returns>
        public static int DomainOf(Question question)
        {
            var domain = question?.Domain ?? 0;
            return domain >= 1 && domain <= Domains ? domain : 0;
        }

        /// <returns>How many of the 3 difficulty segments are filled: the difficulty, 0 when untagged.</returns>
        public static int DifficultyBars(Question question)
        {
            var difficulty = question?.Difficulty ?? 0;
            return difficulty < 0 ? 0 : difficulty > 3 ? 3 : difficulty;
        }

        static int Mod(int value, int count) => ((value % count) + count) % count;
    }
}
