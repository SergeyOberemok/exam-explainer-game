using System;

namespace ExamCards.Exam
{
    /// <summary>
    /// What a Reveal showed: one correct answer of a question not scored yet (on a multi-select question, one not picked
    /// yet), and the Reveal charges the round has left (the round's count is the one that counts).
    /// </summary>
    public sealed class RevealResult
    {
        public RevealResult(int index, int remaining)
        {
            Index = index;
            Remaining = Math.Max(0, remaining);
        }

        /// <summary>The index of the correct answer shown.</summary>
        public int Index { get; }

        /// <summary>Reveal charges left in the round after this one.</summary>
        public int Remaining { get; }
    }

    /// <summary>
    /// The round refused a Reveal because it has no charge left, though the client still counted one (a Reveal whose
    /// response was lost). The session and the board then take 0 as the count.
    /// </summary>
    public sealed class NoRevealChargesException : InvalidOperationException
    {
        public NoRevealChargesException(string questionId, Exception innerException = null)
            : base($"No Reveal charges left for question {questionId}.", innerException)
        {
            QuestionId = questionId;
        }

        public string QuestionId { get; }
    }

    /// <summary>
    /// Secret crates: a board gets one per <see cref="CratesPerSecret"/> crates, at least one and at most
    /// <see cref="MaxSecrets"/>, among its hardest questions. The backend draws them; this rule is the mock's copy.
    /// </summary>
    public static class SecretCrates
    {
        public const int CratesPerSecret = 12;
        public const int MaxSecrets = 4;

        /// <returns>How many secret crates a board of <paramref name="boardSize"/> crates gets (0 for none).</returns>
        public static int CountFor(int boardSize) =>
            boardSize <= 0 ? 0 : Math.Max(1, Math.Min(MaxSecrets, boardSize / CratesPerSecret));
    }
}
