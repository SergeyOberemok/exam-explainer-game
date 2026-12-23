using System;
using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The SIMPLE tab: an answered question's <see cref="AnswerExplainer"/>, from the cause to the rule to remember,
    /// or before that, on an exploration board, its <see cref="QuestionGuide"/>. A section without text is left out. The verdict rows are shared with the card backs and the answer
    /// modal (<see cref="AddResults"/>).
    /// </summary>
    sealed class ExplainerView
    {
        const string CorrectRowClass = "verdict-row--correct";

        readonly VisualElement _root;
        object _bound;

        public ExplainerView(VisualElement root) => _root = root;

        /// <summary>
        /// Fills the section with the explainer, or without one with the guide; with neither (null) it is empty. The
        /// same one again is left alone.
        /// </summary>
        public void Bind(AnswerExplainer explainer, QuestionGuide guide)
        {
            var shown = (object)explainer ?? guide;
            if (ReferenceEquals(shown, _bound))
                return;
            _bound = shown;
            _root.Clear();
            if (explainer != null)
                AddExplainer(explainer);
            else if (guide != null)
                AddGuide(guide);
        }

        void AddGuide(QuestionGuide guide)
        {
            AddText("What is going on", guide.Cause);
            AddText("What you need to know", guide.Fact);
            var section = AddSection("What to ask of every answer");
            foreach (var test in guide.Tests)
                section.Add(NewLabel(test, "simple__test"));
            AddTerms(guide.Terms);
            AddIgnore(guide.Ignore);
        }

        void AddExplainer(AnswerExplainer explainer)
        {
            AddText("What is going on", explainer.Cause);
            AddText("What you need to know", explainer.Fact);
            AddTests(explainer);
            AddTrap(explainer.Trap);
            AddTerms(explainer.Terms);
            AddIgnore(explainer.Ignore);
            if (!string.IsNullOrEmpty(explainer.Rule))
            {
                var section = AddSection("Remember");
                section.AddToClassList("simple__section--rule");
                section.Add(NewLabel(explainer.Rule, "simple__text"));
            }
        }

        /// <summary>
        /// Adds one answer's result per test to <paramref name="parent"/>. With several tests each result follows its
        /// question, since the rows are read apart from the other answers'.
        /// </summary>
        public static void AddResults(VisualElement parent, IReadOnlyList<string> tests, ExplainedAnswer answer)
        {
            for (var i = 0; i < answer.Results.Count; i++)
            {
                if (tests.Count > 1 && i < tests.Count)
                    parent.Add(NewLabel(tests[i], "verdict-row__test"));
                parent.Add(NewRow(null, answer.Results[i]));
            }
        }

        /// <summary>Each test, then how every answer does on it, so the answers can be compared.</summary>
        void AddTests(AnswerExplainer explainer)
        {
            var section = AddSection("What to ask of every answer");
            for (var test = 0; test < explainer.Tests.Count; test++)
            {
                section.Add(NewLabel(explainer.Tests[test], "simple__test"));
                foreach (var option in explainer.Options)
                {
                    var row = NewRow(Letter(option.Index), option.Results[test]);
                    row.EnableInClassList(CorrectRowClass, IsCorrect(option));
                    section.Add(row);
                }
            }
        }

        void AddTrap(AnswerTrap trap)
        {
            if (trap == null)
                return;
            var section = AddSection($"Nearest wrong answer: {Letter(trap.Index)}");
            foreach (var text in new[] { trap.Shared, trap.Difference })
            {
                if (!string.IsNullOrEmpty(text))
                    section.Add(NewLabel(text, "simple__text"));
            }
        }

        void AddTerms(IReadOnlyList<ExplainedTerm> terms)
        {
            if (terms.Count == 0)
                return;
            var section = AddSection("Words to know");
            foreach (var term in terms)
            {
                section.Add(NewLabel(term.Term, "simple__term"));
                section.Add(NewLabel(term.Meaning, "simple__text"));
            }
        }

        void AddIgnore(IReadOnlyList<string> lines)
        {
            if (lines.Count == 0)
                return;
            var section = AddSection("Does not matter here");
            foreach (var line in lines)
                section.Add(NewLabel(line, "simple__text"));
        }

        void AddText(string title, string text)
        {
            if (!string.IsNullOrEmpty(text))
                AddSection(title).Add(NewLabel(text, "simple__text"));
        }

        VisualElement AddSection(string title)
        {
            var section = new VisualElement();
            section.AddToClassList("simple__section");
            section.Add(NewLabel(title, "explanation__title"));
            _root.Add(section);
            return section;
        }

        /// <summary>The correct answers are the ones that pass every test (the mapper checks it against the key).</summary>
        static bool IsCorrect(ExplainedAnswer option)
        {
            foreach (var result in option.Results)
            {
                if (!result.Passes)
                    return false;
            }
            return true;
        }

        static string Letter(int index) => ((char)('A' + index)).ToString();

        /// <summary>A letter (left out when null), YES or NO, and what is seen.</summary>
        static VisualElement NewRow(string letter, TestResult result)
        {
            var row = new VisualElement();
            row.AddToClassList("verdict-row");
            if (letter != null)
                row.Add(NewLabel(letter, "verdict-row__letter"));
            var verdict = NewLabel(result.Passes ? "YES" : "NO", "verdict-row__verdict");
            verdict.AddToClassList(result.Passes ? "verdict-row__verdict--yes" : "verdict-row__verdict--no");
            row.Add(verdict);
            row.Add(NewLabel(result.Text, "verdict-row__text"));
            return row;
        }

        static Label NewLabel(string text, string className)
        {
            var label = new Label(text) { enableRichText = false };
            label.AddToClassList(className);
            return label;
        }
    }
}
