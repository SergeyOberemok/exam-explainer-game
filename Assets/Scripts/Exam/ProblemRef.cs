using System;

namespace ExamCards.Exam
{
    /// <summary>
    /// A problem that recurs across questions (a hub of the study vault), as the game may show it before answering:
    /// its key, title and place in the vault's list. What the vault says about fixing it never reaches the game.
    /// </summary>
    [Serializable]
    public sealed class ProblemRef
    {
        public string Key { get; set; }
        public string Title { get; set; }

        /// <summary>The problem's place in the vault's list, from 0. Stable, so it picks the problem's colour.</summary>
        public int Order { get; set; }
    }
}
