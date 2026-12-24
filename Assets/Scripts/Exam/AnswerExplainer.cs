using System;
using System.Collections.Generic;

namespace ExamCards.Exam
{
    /// <summary>How one answer does on one test: whether it passes, and what is seen.</summary>
    [Serializable]
    public sealed class TestResult
    {
        public bool Passes { get; set; }
        public string Text { get; set; } = string.Empty;
    }

    /// <summary>One answer in the explainer.</summary>
    [Serializable]
    public sealed class ExplainedAnswer
    {
        /// <summary>The answer's index.</summary>
        public int Index { get; set; }

        /// <summary>One result per <see cref="AnswerExplainer.Tests"/>, in the same order.</summary>
        public IReadOnlyList<TestResult> Results { get; set; } = Array.Empty<TestResult>();

        /// <summary>
        /// In a plain explainer (<see cref="AnswerExplainer.IsPlain"/>) what this answer does and why that does or
        /// does not solve the problem; else what is seen after a wrong answer is tried, empty for a correct one.
        /// </summary>
        public string Then { get; set; } = string.Empty;
    }

    /// <summary>The wrong answer nearest to a correct one: what both share, and what separates them.</summary>
    [Serializable]
    public sealed class AnswerTrap
    {
        public int Index { get; set; }
        public string Shared { get; set; } = string.Empty;
        public string Difference { get; set; } = string.Empty;
    }

    /// <summary>A term the answer depends on, in plain words.</summary>
    [Serializable]
    public sealed class ExplainedTerm
    {
        public string Term { get; set; } = string.Empty;
        public string Meaning { get; set; } = string.Empty;
    }

    /// <summary>
    /// The part of an <see cref="AnswerExplainer"/> an exploration board shows before the question is solved: what
    /// happens, what to know and what to ask of every answer, never how an answer does on it. It hints at the answer
    /// on purpose. Empty on a classic board and for a question without an explainer.
    /// </summary>
    [Serializable]
    public sealed class QuestionGuide
    {
        public static QuestionGuide Empty => new QuestionGuide();

        public string Cause { get; set; } = string.Empty;
        public string Fact { get; set; } = string.Empty;
        public IReadOnlyList<string> Tests { get; set; } = Array.Empty<string>();
        public IReadOnlyList<ExplainedTerm> Terms { get; set; } = Array.Empty<ExplainedTerm>();
        public IReadOnlyList<string> Ignore { get; set; } = Array.Empty<string>();

        public bool IsEmpty => Tests.Count == 0;
    }

    /// <summary>
    /// The question in simple words, written by the backend with the key: why the problem happens, a few yes/no tests
    /// asked of every answer (every correct answer passes them all, every wrong one fails at least one), the nearest
    /// wrong answer and the rule to remember. Part of the key, so it only arrives with a scored
    /// <see cref="AnswerReview"/>. Empty for a question without one (the architect questions, today).
    /// </summary>
    [Serializable]
    public sealed class AnswerExplainer
    {
        public static AnswerExplainer Empty => new AnswerExplainer();

        /// <summary>Why the problem happens.</summary>
        public string Cause { get; set; } = string.Empty;

        /// <summary>The product rule to know; empty when the question can be solved from what it says.</summary>
        public string Fact { get; set; } = string.Empty;

        /// <summary>The yes/no questions to ask of every answer.</summary>
        public IReadOnlyList<string> Tests { get; set; } = Array.Empty<string>();

        /// <summary>One per answer, by <see cref="ExplainedAnswer.Index"/>.</summary>
        public IReadOnlyList<ExplainedAnswer> Options { get; set; } = Array.Empty<ExplainedAnswer>();

        /// <summary>Null without a usable one.</summary>
        public AnswerTrap Trap { get; set; }

        public IReadOnlyList<ExplainedTerm> Terms { get; set; } = Array.Empty<ExplainedTerm>();

        /// <summary>Scenario facts that don't matter for the answer.</summary>
        public IReadOnlyList<string> Ignore { get; set; } = Array.Empty<string>();

        /// <summary>What to take to similar questions.</summary>
        public string Rule { get; set; } = string.Empty;

        /// <summary>Every answer's <see cref="ExplainedAnswer.Then"/> explains it, so its results need not show.</summary>
        public bool IsPlain { get; set; }

        public bool IsEmpty => Tests.Count == 0 || Options.Count == 0;

        /// <returns>What it says about answer <paramref name="index"/>; null when it says nothing.</returns>
        public ExplainedAnswer ForAnswer(int index)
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
