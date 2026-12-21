using System;
using System.Collections.Generic;

namespace ExamCards.Exam
{
    /// <summary>How well an answer goes in the story.</summary>
    public enum AnswerImpact
    {
        /// <summary>A correct answer: the problem is solved.</summary>
        Success,

        /// <summary>A wrong answer.</summary>
        Failure,
    }

    /// <summary>What one answer leads to: whether it is correct and its impact.</summary>
    [Serializable]
    public sealed class AnswerOutcome
    {
        /// <summary>The answer's index.</summary>
        public int Index { get; set; }

        public bool IsCorrect { get; set; }

        public AnswerImpact Impact { get; set; } = AnswerImpact.Failure;
    }

    /// <summary>
    /// Each answer's outcome, worked out by the backend with the key. Part of the key, so it only arrives with the
    /// <see cref="AnswerReview"/>. Empty for a question the backend has no outcomes for.
    /// </summary>
    /// <remarks>
    /// The backend stopped producing consequences, reasons, misconceptions, requirements, play-outs, the rule and the
    /// resolved flow on 2026-12-20 (its resolve and play-out steps are off), so only verdict and impact are left.
    /// </remarks>
    [Serializable]
    public sealed class Resolution
    {
        public static Resolution Empty => new Resolution();

        /// <summary>At most one per answer, by <see cref="AnswerOutcome.Index"/>; empty when the backend has none.</summary>
        public IReadOnlyList<AnswerOutcome> Options { get; set; } = Array.Empty<AnswerOutcome>();

        public bool IsEmpty => Options.Count == 0;

        /// <returns>The outcome of answer <paramref name="index"/>; null when there is none.</returns>
        public AnswerOutcome ForAnswer(int index)
        {
            foreach (var option in Options)
            {
                if (option.Index == index)
                    return option;
            }
            return null;
        }
    }
}
