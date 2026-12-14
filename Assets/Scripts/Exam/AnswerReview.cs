using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam
{
    /// <summary>
    /// What answering a question reveals: the correct answer(s), the review, and every answer's outcome.
    /// <para>
    /// A multi-select question (<see cref="Question.PickCount"/> &gt; 1) is answered one pick per request. Before the
    /// scoring pick the review is partial (<see cref="IsScored"/> false): it says only which of the picked cards are
    /// correct (<see cref="Found"/>) and carries their held-back outcomes (impact and play-out, no consequence, reason
    /// or misconception); <see cref="CorrectIndex"/> is -1 and there is no <see cref="Review"/> feedback. The pick that
    /// reaches <see cref="Needed"/> scores the question, all or nothing, and brings the whole key.
    /// </para>
    /// </summary>
    [Serializable]
    public sealed class AnswerReview
    {
        IReadOnlyList<int> _correctIndices = Array.Empty<int>();
        IReadOnlyList<int> _picked = Array.Empty<int>();
        IReadOnlyList<int> _found;

        /// <summary>
        /// The answer the round recorded, or null for "the one just sent". It differs from the one sent when an
        /// earlier answer reached the round but its response was lost: that earlier answer is the one that counts.
        /// On a multi-select question it is the pick this result is for.
        /// </summary>
        public int? AnsweredIndex { get; set; }

        /// <summary>The first correct answer; -1 in a partial review.</summary>
        public int CorrectIndex { get; set; }

        /// <summary>
        /// Every correct answer, ascending: <c>[CorrectIndex]</c> for a single answer when none were listed, empty in a
        /// partial review.
        /// </summary>
        public IReadOnlyList<int> CorrectIndices
        {
            get => _correctIndices.Count > 0 || !IsScored || CorrectIndex < 0
                ? _correctIndices
                : new[] { CorrectIndex };
            set => _correctIndices = value ?? Array.Empty<int>();
        }

        /// <summary>False for a partial review of a multi-select question, before its scoring pick.</summary>
        public bool IsScored { get; set; } = true;

        /// <summary>How many picks are scored: 1, or the question's <see cref="Question.PickCount"/>.</summary>
        public int Needed { get; set; } = 1;

        /// <summary>
        /// The picks the round holds, in order (the server's list wins over the client's). For a single answer, just the
        /// <see cref="AnsweredIndex"/> when none were listed.
        /// </summary>
        public IReadOnlyList<int> Picked
        {
            get => _picked.Count > 0 || AnsweredIndex is not int answered ? _picked : new[] { answered };
            set => _picked = value ?? Array.Empty<int>();
        }

        /// <summary>The picked cards that are correct; what a partial review says about the picks so far.</summary>
        public IReadOnlyList<int> Found
        {
            get => _found ?? Picked.Where(i => CorrectIndices.Contains(i)).ToArray();
            set => _found = value;
        }

        /// <summary>The picks that are scored: the first <see cref="Needed"/>.</summary>
        public IReadOnlyList<int> CountedPicks => Picked.Take(Math.Max(1, Needed)).ToArray();

        /// <summary>Scored and the counted picks are exactly the correct answers.</summary>
        public bool IsCorrect =>
            IsScored && CountedPicks.Count == CorrectIndices.Count && CountedPicks.All(i => CorrectIndices.Contains(i));

        /// <summary>Every correct answer has been picked.</summary>
        public bool IsSolved => IsScored && CorrectIndices.All(i => Picked.Contains(i));

        /// <returns>
        /// True if answer <paramref name="index"/> is a correct one. In a partial review only the picked cards are known.
        /// </returns>
        public bool IsCorrectAnswer(int index) => IsScored ? CorrectIndices.Contains(index) : Found.Contains(index);

        /// <summary>The round's 50/50 charges after this answer; null when the round doesn't say.</summary>
        public int? FiftyFiftyRemaining { get; set; }

        /// <summary>The round's correct answers in a row towards the next charge; null when it doesn't say.</summary>
        public int? CorrectStreak { get; set; }

        /// <summary>The round's Reveal charges after this answer; null when the round doesn't say.</summary>
        public int? RevealRemaining { get; set; }

        /// <summary>
        /// True when the question is a secret crate whose skill has been earned (read from the round, so a repeated
        /// result says it again). False from a backend without secret crates.
        /// </summary>
        public bool SkillEarned { get; set; }

        /// <summary>Feedback per answer and the explanation. Empty feedback in a partial review.</summary>
        public PromptReview Review { get; set; }

        /// <summary>Requirements, outcomes per answer, the resolved flow and the rule; <see cref="Exam.Resolution.Empty"/> when the backend has none.</summary>
        public Resolution Resolution { get; set; } = Resolution.Empty;

        /// <summary>
        /// The chapter's story line after the answer that counts (its win or fail line). Empty when the backend
        /// has no story for the question, and in a partial review.
        /// </summary>
        public string StoryLine { get; set; } = string.Empty;

        /// <summary>
        /// The line that finishes the briefing's analogy (<see cref="PartRole.Analogy"/>) with the correct
        /// mechanism. Empty without one, and in a partial review.
        /// </summary>
        public string AnalogyPayoff { get; set; } = string.Empty;

        /// <returns>
        /// What answer <paramref name="index"/> suggests the player got wrong; empty for a correct answer and
        /// when the backend has nothing to say about it.
        /// </returns>
        public string MisconceptionFor(int index) =>
            IsCorrectAnswer(index) ? string.Empty : Resolution.ForAnswer(index)?.Misconception ?? string.Empty;

        /// <summary>A copy that records <paramref name="answeredIndex"/> as the answer, with its story line.</summary>
        public AnswerReview WithAnsweredIndex(int answeredIndex, string storyLine)
        {
            var copy = Copy();
            copy.AnsweredIndex = answeredIndex;
            copy._picked = new[] { answeredIndex };
            copy._found = null;
            copy.StoryLine = storyLine ?? string.Empty;
            return copy;
        }

        /// <summary>A shallow copy (the lists and the resolution are shared; none of them is changed in place).</summary>
        public AnswerReview Copy() => new AnswerReview
        {
            AnsweredIndex = AnsweredIndex,
            CorrectIndex = CorrectIndex,
            _correctIndices = _correctIndices,
            IsScored = IsScored,
            Needed = Needed,
            _picked = _picked,
            _found = _found,
            FiftyFiftyRemaining = FiftyFiftyRemaining,
            CorrectStreak = CorrectStreak,
            RevealRemaining = RevealRemaining,
            SkillEarned = SkillEarned,
            Review = Review,
            Resolution = Resolution,
            StoryLine = StoryLine,
            AnalogyPayoff = AnalogyPayoff,
        };
    }
}
