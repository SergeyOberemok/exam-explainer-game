using System;
using System.Collections.Generic;

namespace ExamCards.Exam
{
    /// <summary>
    /// Checks the data a question source hands the game, so a broken question fails loudly instead of
    /// misbehaving on screen. Every message names the question.
    /// </summary>
    public static class QuestionValidator
    {
        /// <exception cref="FormatException">The question can't be shown.</exception>
        public static void ValidateQuestion(Question question)
        {
            if (question == null || string.IsNullOrEmpty(question.Id))
                throw new FormatException("A question has no id.");

            var count = question.Answers.Count;
            if (count == 0)
                throw new FormatException($"Question {question.Id}: no answers.");
            if (count > Question.MaxAnswers)
                throw new FormatException($"Question {question.Id}: {count} answers, but at most {Question.MaxAnswers} are supported.");
            if (question.IsMultiSelect && question.PickCount >= count)
                throw new FormatException($"Question {question.Id}: takes {question.PickCount} picks of {count} answers.");
            for (var i = 0; i < count; i++)
            {
                if (question.Tools[i] == null || question.Tools[i].Index != i)
                    throw new FormatException($"Question {question.Id}: answer indices are not 0..{count - 1}.");
            }
        }

        /// <exception cref="FormatException">The review doesn't fit the question.</exception>
        public static void ValidateReview(Question question, AnswerReview review)
        {
            if (review == null)
                throw new FormatException($"Question {question.Id}: the answer came back without a review.");

            var count = question.Answers.Count;
            if (review.AnsweredIndex is int answered && (answered < 0 || answered >= count))
                throw new FormatException($"Question {question.Id}: invalid recorded answer {answered}.");

            if (question.IsMultiSelect)
            {
                ValidatePicks(question, review);
                if (!review.IsScored)
                    return;
                var correct = review.CorrectIndices;
                if (correct.Count != question.PickCount)
                    throw new FormatException($"Question {question.Id}: {correct.Count} correct answers for a question that takes {question.PickCount}.");
                var distinct = new HashSet<int>();
                foreach (var index in correct)
                {
                    if (index < 0 || index >= count || !distinct.Add(index))
                        throw new FormatException($"Question {question.Id}: invalid correct answer {index}.");
                }
                if (!distinct.Contains(review.CorrectIndex))
                    throw new FormatException($"Question {question.Id}: correct answer {review.CorrectIndex} isn't one of the correct answers.");
            }
            else if (!review.IsScored || review.Needed != 1)
            {
                throw new FormatException($"Question {question.Id}: a multi-select review for a single-answer question.");
            }

            if (review.CorrectIndex < 0 || review.CorrectIndex >= count)
                throw new FormatException($"Question {question.Id}: invalid correct answer {review.CorrectIndex}.");

            ValidatePromptReview(question.Id, review.Review, count);
        }

        /// <summary>
        /// The picks of a multi-select review: distinct answers, as many as scored or more once scored, fewer before,
        /// and the one the review is for among them.
        /// </summary>
        static void ValidatePicks(Question question, AnswerReview review)
        {
            var count = question.Answers.Count;
            var picks = review.Picked;
            if (review.Needed != question.PickCount)
                throw new FormatException($"Question {question.Id}: the review scores {review.Needed} picks, the question takes {question.PickCount}.");
            if (review.IsScored ? picks.Count < review.Needed : picks.Count == 0 || picks.Count >= review.Needed)
                throw new FormatException($"Question {question.Id}: {picks.Count} picks in a {(review.IsScored ? "scored" : "partial")} review.");
            var seen = new HashSet<int>();
            foreach (var index in picks)
            {
                if (index < 0 || index >= count || !seen.Add(index))
                    throw new FormatException($"Question {question.Id}: invalid pick {index}.");
            }
            if (review.AnsweredIndex is int answered && !seen.Contains(answered))
                throw new FormatException($"Question {question.Id}: the review is for answer {answered}, which isn't picked.");
            foreach (var index in review.Found)
            {
                if (!seen.Contains(index))
                    throw new FormatException($"Question {question.Id}: answer {index} is found but not picked.");
            }
        }

        /// <exception cref="FormatException">The indices aren't distinct answers, would remove every answer, or the
        /// charges left are negative.</exception>
        public static void ValidateFiftyFifty(Question question, FiftyFiftyResult result)
        {
            if (result == null)
                throw new FormatException($"Question {question.Id}: 50/50 returned nothing.");
            if (result.Remaining < 0)
                throw new FormatException($"Question {question.Id}: 50/50 left {result.Remaining} charges.");
            ValidateEliminated(question, result.Eliminated);
        }

        /// <exception cref="FormatException">The indices aren't distinct answers, or would leave fewer answers than the
        /// question takes (every answer, or on a multi-select question so many it can't be finished).</exception>
        public static void ValidateEliminated(Question question, IReadOnlyList<int> eliminated)
        {
            var count = question.Answers.Count;
            if (eliminated == null || eliminated.Count == 0)
                throw new FormatException($"Question {question.Id}: 50/50 removed no answers.");
            if (count - eliminated.Count < question.PickCount)
                throw new FormatException($"Question {question.Id}: 50/50 would leave fewer than the {question.PickCount} answers the question takes.");

            var seen = new HashSet<int>();
            foreach (var index in eliminated)
            {
                if (index < 0 || index >= count || !seen.Add(index))
                    throw new FormatException($"Question {question.Id}: 50/50 returned invalid answer {index}.");
            }
        }

        /// <exception cref="FormatException">The Reveal returned nothing, negative charges, or an answer that isn't one,
        /// was removed by 50/50 or is already picked.</exception>
        public static void ValidateReveal(Question question, RevealResult result, IEnumerable<int> eliminated,
            IEnumerable<int> picked)
        {
            if (result == null)
                throw new FormatException($"Question {question.Id}: the Reveal returned nothing.");
            if (result.Remaining < 0)
                throw new FormatException($"Question {question.Id}: the Reveal left {result.Remaining} charges.");
            ValidateRevealed(question, result.Index, eliminated);
            foreach (var pick in picked ?? Array.Empty<int>())
            {
                if (pick == result.Index)
                    throw new FormatException($"Question {question.Id}: the Reveal showed answer {pick}, already picked.");
            }
        }

        /// <exception cref="FormatException">The revealed answer isn't one, or was removed by 50/50.</exception>
        public static void ValidateRevealed(Question question, int index, IEnumerable<int> eliminated)
        {
            if (index < 0 || index >= question.Answers.Count)
                throw new FormatException($"Question {question.Id}: the Reveal showed invalid answer {index}.");
            foreach (var removed in eliminated ?? Array.Empty<int>())
            {
                if (removed == index)
                    throw new FormatException($"Question {question.Id}: the Reveal showed answer {index}, removed by 50/50.");
            }
        }

        static void ValidatePromptReview(string questionId, PromptReview review, int answerCount)
        {
            if (review?.Feedbacks == null)
                throw new FormatException($"Question {questionId}: the review has no feedback.");
            if (review.Feedbacks.Count != answerCount)
                throw new FormatException($"Question {questionId}: {answerCount} answers but {review.Feedbacks.Count} feedbacks.");
        }
    }
}
