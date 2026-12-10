namespace ExamCards.Exam
{
    /// <summary>
    /// Which colours a crate wears. A problem keeps its colour on every board and across vault changes (the backend
    /// gives it a colour slot once and never changes it), so the player can learn it; the section's corner is the
    /// exam domain.
    /// </summary>
    public static class BoardPalette
    {
        /// <summary>
        /// Colour slots with a colour of their own (<see cref="ProblemPaletteColours"/>, the generated
        /// <c>ProblemPalette.uss</c>). A slot past them repeats a colour: raise this and regenerate the style sheet.
        /// </summary>
        public const int ProblemColours = 128;

        /// <summary>The exam's domains, 1 to 5.</summary>
        public const int Domains = 5;

        /// <returns>
        /// The problem's colour slot, 0 to <see cref="ProblemColours"/> - 1: its <see cref="ProblemRef.Colour"/>, or
        /// its <see cref="ProblemRef.Order"/> from a backend without colours. -1 for a question in no problem.
        /// </returns>
        public static int SlotOf(ProblemRef problem) =>
            problem == null ? -1 : SlotOf(problem.Colour, problem.Order);

        /// <returns>The slot of a problem with this colour and order (see <see cref="SlotOf(ProblemRef)"/>).</returns>
        public static int SlotOf(int colour, int order) => Mod(colour >= 0 ? colour : order, ProblemColours);

        /// <returns>Whether a problem's colour would repeat another's: its slot is past <see cref="ProblemColours"/>.</returns>
        public static bool RepeatsAColour(int colour, int order) => (colour >= 0 ? colour : order) >= ProblemColours;

        /// <returns>The USS class of the slot's crate colour: <c>crate__body--problem-N</c>, or <c>--none</c>.</returns>
        public static string ClassOf(ProblemRef problem)
        {
            var slot = SlotOf(problem);
            return slot < 0 ? "crate__body--none" : "crate__body--problem-" + slot;
        }

        /// <returns>The USS class of the crate colour of a problem with this colour and order (a map's problem).</returns>
        public static string ClassOf(int colour, int order) => "crate__body--problem-" + SlotOf(colour, order);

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
