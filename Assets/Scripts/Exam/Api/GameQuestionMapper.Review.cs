using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam.Api
{
    /// <summary>What comes with an answer: the key, the outcomes and the explainer.</summary>
    public static partial class GameQuestionMapper
    {
        /// <param name="answerIndex">The answer sent; null for a recorded answer, which may be any.</param>
        /// <remarks>
        /// A multi-select result (<c>needed</c> &gt; 1) is partial before its scoring pick: no key, only which picked
        /// cards are correct and their held-back outcomes. <see cref="QuestionValidator.ValidateReview"/> checks
        /// <c>needed</c> against the question's own <see cref="Question.PickCount"/>, so a response can't turn a
        /// question into another kind; JsonUtility reads an older backend's result (no <c>needed</c>, no
        /// <c>scored</c>) as a scored single answer, from the fields' defaults.
        /// </remarks>
        /// <exception cref="FormatException">The response is for another answer, incomplete, or contradicts itself.</exception>
        public static AnswerReview ToReview(GameCardAnswerResultDto result, string questionId, int? answerIndex)
        {
            if (result == null)
                throw new FormatException($"Question {questionId}: the answer response is empty.");
            if (result.question_id != questionId || (answerIndex.HasValue && result.answer_index != answerIndex.Value))
                throw new FormatException($"Question {questionId}: the answer response is for question {result.question_id}, answer {result.answer_index}.");

            var needed = Math.Max(1, result.needed);
            var picked = result.picked ?? Array.Empty<int>();
            HashSet<int> correct;
            if (needed == 1)
            {
                if (result.is_correct != (result.correct_index == result.answer_index))
                    throw new FormatException($"Question {questionId}: the answer response contradicts itself about the correct answer.");
                if (result.correct_indices is { Length: > 0 } listed
                    && (listed.Length != 1 || listed[0] != result.correct_index))
                    throw new FormatException($"Question {questionId}: the correct answers contradict the correct answer.");
                correct = new HashSet<int> { result.correct_index };
            }
            else if (!result.scored)
            {
                var found = result.found ?? Array.Empty<int>();
                if (result.correct_index != -1 || result.correct_indices is { Length: > 0 })
                    throw new FormatException($"Question {questionId}: an unscored pick carries the key.");
                if (!picked.Contains(result.answer_index) || found.Any(i => !picked.Contains(i))
                    || result.is_correct != found.Contains(result.answer_index))
                    throw new FormatException($"Question {questionId}: the pick response contradicts itself.");
                // QuestionValidator.ValidateReview checks the picks against the question.
                return new AnswerReview
                {
                    AnsweredIndex = result.answer_index,
                    CorrectIndex = -1,
                    IsScored = false,
                    Needed = needed,
                    Picked = picked,
                    Found = found,
                    FiftyFiftyRemaining = result.fifty_fifty_remaining >= 0 ? result.fifty_fifty_remaining : (int?)null,
                    CorrectStreak = result.correct_streak >= 0 ? result.correct_streak : (int?)null,
                    RevealRemaining = result.reveal_remaining >= 0 ? result.reveal_remaining : (int?)null,
                    Review = new PromptReview { Explanation = string.Empty },
                    Resolution = new Resolution { Options = ToOutcomes(result, new HashSet<int>(found)) },
                };
            }
            else
            {
                var listed = result.correct_indices ?? Array.Empty<int>();
                correct = new HashSet<int>(listed);
                if (listed.Length != needed || correct.Count != needed || !correct.Contains(result.correct_index))
                    throw new FormatException($"Question {questionId}: the correct answers don't fit a question that takes {needed}.");
                var counted = picked.Take(needed).ToArray();
                if (counted.Length != needed || !picked.Contains(result.answer_index))
                    throw new FormatException($"Question {questionId}: a scored answer without its picks.");
                if (result.is_correct != correct.SetEquals(counted))
                    throw new FormatException($"Question {questionId}: the answer response contradicts itself about the correct answers.");
            }
            // JsonUtility fills a missing field with its default (correct_index 0, empty review) instead of failing,
            // and every playable question has at least two answers, so an empty feedback list means a missing review.
            if (result.review?.feedbacks == null || result.review.feedbacks.Length == 0)
                throw new FormatException($"Question {questionId}: the answer response has no review.");

            // QuestionValidator.ValidateReview checks the index range and feedback counts against the question.
            var resolution = new Resolution { Options = ToOutcomes(result, correct) };
            return new AnswerReview
            {
                AnsweredIndex = result.answer_index,
                CorrectIndex = result.correct_index,
                CorrectIndices = correct.OrderBy(i => i).ToArray(),
                Needed = needed,
                Picked = picked,
                FiftyFiftyRemaining = result.fifty_fifty_remaining >= 0 ? result.fifty_fifty_remaining : (int?)null,
                CorrectStreak = result.correct_streak >= 0 ? result.correct_streak : (int?)null,
                RevealRemaining = result.reveal_remaining >= 0 ? result.reveal_remaining : (int?)null,
                // Only a scored answer earns a skill.
                SkillEarned = result.skill_earned,
                Review = new PromptReview
                {
                    Explanation = result.review.explanation ?? string.Empty,
                    Feedbacks = result.review.feedbacks.Select(feedback => feedback ?? string.Empty).ToArray(),
                },
                Resolution = resolution.IsEmpty ? Resolution.Empty : resolution,
                AnalogyPayoff = result.analogy?.Trim() ?? string.Empty,
                Doors = ToDoors(result.doors, questionId),
                Explainer = ToExplainer(result.explainer, correct, result.review.feedbacks.Length),
            };
        }

        /// <summary>
        /// The question in simple words, leniently: it never fails an answer. Empty unless its table is whole (each of
        /// the <paramref name="answerCount"/> answers once, a result per test) and agrees with the key (exactly the
        /// <paramref name="correct"/> answers pass every test), since a table that argues for another answer would
        /// mislead. A trap that is no wrong answer, and blank terms or lines, are dropped on their own.
        /// </summary>
        static AnswerExplainer ToExplainer(GameExplainerDto dto, HashSet<int> correct, int answerCount)
        {
            var tests = dto?.tests ?? Array.Empty<string>();
            var options = dto?.options ?? Array.Empty<GameExplainedAnswerDto>();
            if (tests.Length == 0 || tests.Any(string.IsNullOrWhiteSpace) || options.Length != answerCount)
                return AnswerExplainer.Empty;
            var indices = new HashSet<int>();
            foreach (var option in options)
            {
                if (option?.results == null || option.index < 0 || option.index >= answerCount || !indices.Add(option.index)
                    || option.results.Length != tests.Length || option.results.Any(result => result == null)
                    || option.results.All(result => result.passes) != correct.Contains(option.index))
                    return AnswerExplainer.Empty;
            }

            var trap = dto.trap;
            var hasTrap = trap != null && indices.Contains(trap.index) && !correct.Contains(trap.index)
                && !(string.IsNullOrWhiteSpace(trap.shared) && string.IsNullOrWhiteSpace(trap.difference));
            return new AnswerExplainer
            {
                Cause = Trimmed(dto.cause),
                Fact = Trimmed(dto.fact),
                Tests = tests.Select(Trimmed).ToArray(),
                Options = options.OrderBy(option => option.index).Select(option => new ExplainedAnswer
                {
                    Index = option.index,
                    Results = option.results
                        .Select(result => new TestResult { Passes = result.passes, Text = Trimmed(result.result) }).ToArray(),
                    Then = Trimmed(option.then),
                }).ToArray(),
                Trap = hasTrap
                    ? new AnswerTrap { Index = trap.index, Shared = Trimmed(trap.shared), Difference = Trimmed(trap.difference) }
                    : null,
                Terms = ToTerms(dto.terms),
                Ignore = ToLines(dto.ignore),
                Rule = Trimmed(dto.rule),
                IsPlain = dto.plain && options.All(option => !string.IsNullOrWhiteSpace(option.then)),
            };
        }

        /// <summary>
        /// Every answer's outcome, or only the answer's own from a backend that sends no list. Drops outcomes with
        /// a negative or repeated index or an unknown verdict, and all of them if a verdict contradicts
        /// <paramref name="correct"/> (the correct answers; the correct picks of a partial result): verdicts that
        /// disagree with the key would mislead. One for an answer the question doesn't have is harmless, since the
        /// screen asks by index.
        /// </summary>
        static IReadOnlyList<AnswerOutcome> ToOutcomes(GameCardAnswerResultDto result, HashSet<int> correct)
        {
            var dtos = result.outcomes != null && result.outcomes.Length > 0
                ? result.outcomes
                : result.outcome != null && !string.IsNullOrEmpty(result.outcome.verdict)
                    ? new[] { result.outcome }
                    : Array.Empty<GameOutcomeDto>();

            var outcomes = new List<AnswerOutcome>();
            var indices = new HashSet<int>();
            foreach (var dto in dtos)
            {
                if (dto == null || dto.index < 0 || !indices.Add(dto.index))
                    continue;
                bool isCorrect;
                if (dto.verdict == "correct")
                    isCorrect = true;
                else if (dto.verdict == "incorrect")
                    isCorrect = false;
                else
                    continue;
                if (isCorrect != correct.Contains(dto.index))
                    return Array.Empty<AnswerOutcome>();
                outcomes.Add(new AnswerOutcome
                {
                    Index = dto.index,
                    IsCorrect = isCorrect,
                    // The verdict decides: an older backend's "partial" impact reads as a failure.
                    Impact = isCorrect ? AnswerImpact.Success : AnswerImpact.Failure,
                });
            }
            return outcomes;
        }
    }
}
