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

        /// <summary>The key.</summary>
        public AnswerReview Review { get; set; }

        /// <summary>
        /// A campaign's doors from this question; one with an <c>Answer</c> opens only when that wrong answer was given,
        /// and then takes the place of any other to the same question.
        /// </summary>
        public IReadOnlyList<(QuestionDoor Door, int? Answer)> Doors { get; set; } =
            Array.Empty<(QuestionDoor, int?)>();

        IReadOnlyList<QuestionDoor> OpenDoors(IReadOnlyList<int> picks)
        {
            var open = new List<QuestionDoor>();
            foreach (var (door, answer) in Doors)
            {
                if (answer is int wrong && !picks.Contains(wrong))
                    continue;
                var at = open.FindIndex(other => other.QuestionId == door.QuestionId);
                if (at < 0)
                    open.Add(door);
                else if (answer != null)
                    open[at] = door;
            }
            return open;
        }

        /// <returns>The review for <paramref name="answerIndex"/>, as the backend's answer result would carry it.</returns>
        public AnswerReview ReviewFor(int answerIndex)
        {
            var review = Review.WithAnsweredIndex(answerIndex);
            review.Doors = OpenDoors(new[] { answerIndex });
            return review;
        }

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
                review.Doors = OpenDoors(picks.Take(needed).ToArray());
                return review;
            }

            review.IsScored = false;
            review.CorrectIndex = -1;
            review.CorrectIndices = Array.Empty<int>();
            review.AnalogyPayoff = string.Empty;
            review.Explainer = AnswerExplainer.Empty;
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

        /// <summary>What a pick shows before the question is scored: its verdict and impact.</summary>
        static AnswerOutcome HeldBack(AnswerOutcome outcome) => new AnswerOutcome
        {
            Index = outcome.Index,
            IsCorrect = outcome.IsCorrect,
            Impact = outcome.Impact,
        };
    }
}
