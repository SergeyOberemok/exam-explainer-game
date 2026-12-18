using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam
{
    /// <summary>A question together with its answer key, for rounds played without a server.</summary>
    [Serializable]
    public sealed class KeyedQuestion
    {
        public Question Question { get; set; }

        /// <summary>The key; its <see cref="AnswerReview.StoryLine"/> is replaced by <see cref="Win"/> or <see cref="Fail"/>.</summary>
        public AnswerReview Review { get; set; }

        /// <summary>The chapter's story line after a correct answer; empty without one.</summary>
        public string Win { get; set; } = string.Empty;

        /// <summary>The chapter's story line after a wrong answer; empty without one.</summary>
        public string Fail { get; set; } = string.Empty;

        /// <summary>Every keyword of the question (part of the key); none if empty.</summary>
        public IReadOnlyList<string> Highlights { get; set; } = Array.Empty<string>();

        /// <summary>The keywords that may show before the question is scored, as the backend picks them.</summary>
        public IReadOnlyList<string> ContextHighlights { get; set; } = Array.Empty<string>();

        /// <returns>The review for <paramref name="answerIndex"/>, as the backend's answer result would carry it.</returns>
        public AnswerReview ReviewFor(int answerIndex) =>
            Review.WithAnsweredIndex(answerIndex, Review.IsCorrectAnswer(answerIndex) ? Win : Fail);

        /// <returns>
        /// The review of a multi-select question after <paramref name="picks"/> (in order, the last one just made), as
        /// the backend's answer result would carry it: partial, with the picked cards' held-back outcomes, until the
        /// picks reach <see cref="Question.PickCount"/>, then the whole key.
        /// </returns>
        public AnswerReview ReviewForPicks(IReadOnlyList<int> picks, int answerIndex)
        {
            var needed = Question.PickCount;
            var correct = Review.CorrectIndices;
            var review = Review.Copy();
            review.AnsweredIndex = answerIndex;
            review.Needed = needed;
            review.Picked = picks.ToArray();
            review.Found = picks.Where(i => correct.Contains(i)).ToArray();
            if (picks.Count >= needed)
            {
                review.StoryLine = review.IsCorrect ? Win : Fail;
                return review;
            }

            review.IsScored = false;
            review.CorrectIndex = -1;
            review.CorrectIndices = Array.Empty<int>();
            review.StoryLine = string.Empty;
            review.AnalogyPayoff = string.Empty;
            review.Review = new PromptReview { Explanation = string.Empty };
            review.Resolution = new Resolution
            {
                Options = picks
                    .Select(i => Review.Resolution.ForAnswer(i))
                    .Where(outcome => outcome != null)
                    .Select(HeldBack)
                    .ToArray(),
            };
            return review;
        }

        /// <summary>What a pick shows before the question is scored: only what can't name another correct card.</summary>
        static AnswerOutcome HeldBack(AnswerOutcome outcome) => new AnswerOutcome
        {
            Index = outcome.Index,
            IsCorrect = outcome.IsCorrect,
            Impact = outcome.Impact,
            Beats = outcome.Beats,
            Finding = outcome.Finding,
            NextMove = outcome.NextMove,
        };
    }
}
