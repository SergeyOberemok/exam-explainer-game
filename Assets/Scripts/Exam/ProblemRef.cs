using System;

namespace ExamCards.Exam
{
    /// <summary>
    /// A problem that recurs across questions (a hub of the study vault), as the game may show it before answering:
    /// its key, title, place in the vault's list and crate colour. What the vault says about fixing it never reaches
    /// the game.
    /// </summary>
    [Serializable]
    public sealed class ProblemRef
    {
        public string Key { get; set; }
        public string Title { get; set; }

        /// <summary>The problem's place in the vault's list, from 0. It moves when the vault's list changes.</summary>
        public int Order { get; set; }

        /// <summary>
        /// The problem's permanent crate colour, a slot from 0 the backend gives it once and never changes; -1 when
        /// the backend has none (an older backend), and <see cref="BoardPalette.SlotOf(ProblemRef)"/> then uses
        /// <see cref="Order"/>.
        /// </summary>
        public int Colour { get; set; } = -1;
    }
}
