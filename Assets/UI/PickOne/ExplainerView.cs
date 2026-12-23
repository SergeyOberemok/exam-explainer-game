using System;
using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// What the debrief says after the explanation: an answered question's <see cref="AnswerExplainer"/> from the
    /// nearest wrong answer to the rule to remember (its cause and fact are in the briefing). A section without text is
    /// left out. The verdict rows are for the card backs and the answer modal (<see cref="AddResults"/>).
    /// </summary>
    sealed class ExplainerView
    {
        readonly VisualElement _root;
        AnswerExplainer _bound;

        public ExplainerView(VisualElement root) => _root = root;

        /// <summary>Fills the section; with null it is empty. The same explainer again is left alone.</summary>
        public void Bind(AnswerExplainer explainer)
        {
            if (ReferenceEquals(explainer, _bound))
                return;
            _bound = explainer;
            _root.Clear();
            if (explainer == null)
                return;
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
                parent.Add(NewRow(answer.Results[i]));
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

        VisualElement AddSection(string title)
        {
            var section = new VisualElement();
            section.AddToClassList("simple__section");
            section.Add(NewLabel(title, "explanation__title"));
            _root.Add(section);
            return section;
        }

        static string Letter(int index) => ((char)('A' + index)).ToString();

        /// <summary>YES or NO, and what is seen.</summary>
        static VisualElement NewRow(TestResult result)
        {
            var row = new VisualElement();
            row.AddToClassList("verdict-row");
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
