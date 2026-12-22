using System;
using System.Collections.Generic;
using System.Linq;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The legend modal: what the board's crate colours, corners and small icons stand for, a colour per problem, a
    /// corner per exam domain and an icon per question shape, each with its crates answered correctly, answered and
    /// in total. It only informs; nothing in it chooses a board.
    /// </summary>
    sealed class LegendView : IDisposable
    {
        const string HiddenClass = "map--hidden";
        const string BoardCaption = "A crate's colour is its question's problem; its corner is the exam domain; its small icons are the question's shapes. Counts are correct / answered / total.";
        const string NoBoardCaption = "There is no board yet.";

        readonly VisualElement _overlay;
        readonly VisualElement _closeButton;
        readonly Label _caption;
        readonly ScrollView _scroll;
        readonly VisualElement _list;

        public LegendView(VisualElement root)
        {
            _overlay = root.Q("legendOverlay");
            _closeButton = root.Q("legendCloseButton");
            _caption = root.Q<Label>("legendCaption");
            _scroll = root.Q<ScrollView>("legendScroll");
            _list = root.Q("legendList");

            _overlay.RegisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.RegisterCallback<ClickEvent>(OnCloseClicked);
        }

        public event Action CloseRequested;

        public bool IsOpen => !_overlay.ClassListContains(HiddenClass);

        /// <param name="run">The board being played; null or without questions while there is no board.</param>
        public void Open(BoardRun run)
        {
            Bind(run);
            _overlay.RemoveFromClassList(HiddenClass);
        }

        public void Close() => _overlay.AddToClassList(HiddenClass);

        public void Dispose()
        {
            _overlay.UnregisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.UnregisterCallback<ClickEvent>(OnCloseClicked);
        }

        void Bind(BoardRun run)
        {
            _list.Clear();
            _scroll.scrollOffset = Vector2.zero;
            if (run == null || run.Count == 0)
            {
                _caption.text = NoBoardCaption;
                return;
            }
            _caption.text = BoardCaption;

            var questions = run.Questions;
            var crates = Enumerable.Range(0, run.Count).ToList();

            var problems = crates
                .GroupBy(i => questions[i].MainProblem?.Key ?? string.Empty)
                .Select(group => (Problem: questions[group.First()].MainProblem, Counts: Counts(run, group)))
                .OrderBy(entry => entry.Problem == null ? int.MaxValue : entry.Problem.Order);
            foreach (var (problem, counts) in problems)
                _list.Add(ProblemItem(problem, counts));

            var domains = crates
                .Where(i => BoardPalette.DomainOf(questions[i]) > 0)
                .GroupBy(i => BoardPalette.DomainOf(questions[i]))
                .OrderBy(group => group.Key);
            foreach (var group in domains)
                _list.Add(DomainItem(group.Key, DomainName(questions[group.First()].Section), Counts(run, group)));

            // The question shapes the crates' small icons stand for, the most common first.
            foreach (var (pattern, _) in PatternRef.CountOn(crates.Select(i => questions[i])).OrderByDescending(c => c.Count))
            {
                var key = pattern.Key;
                var with = crates.Where(i => questions[i].Patterns.Any(p => p.Key == key));
                _list.Add(PatternItem(pattern, Counts(run, with)));
            }

            var secrets = crates.Where(run.IsSecret).ToList();
            if (secrets.Count > 0)
                _list.Add(SecretItem(Counts(run, secrets)));

            // A story walk: the stations still sealed, and how many there are.
            if (run.IsStory)
            {
                var sealedCrates = crates.Where(run.IsSealed).ToList();
                var played = Math.Min(run.CurrentStep, run.Walk.StepCount);
                _list.Add(SealedItem(run.Campaign != null
                    ? $"Campaign: {run.Walk.StepCount - played} of {run.Walk.StepCount} acts to play; a sealed crate opens "
                      + "when the path reaches it, or when an answer leads to it"
                    : $"Story walk: {run.Walk.StepCount - played} of {run.Walk.StepCount} stations to play; sealed crates "
                      + "open station by station", Counts(run, sealedCrates)));
            }
        }

        /// <summary>A story walk's sealed crates: their stations open one by one as the current one is played.</summary>
        static VisualElement SealedItem(string text, string counts)
        {
            var swatch = Element("legend__swatch", "legend__swatch--sealed");
            var icon = Element("legend__pattern-icon");
            EntityIcons.Show(icon, "sealed");
            swatch.Add(icon);
            return Item(swatch, text, counts);
        }

        /// <summary>"correct/answered/total" over some of the board's crates.</summary>
        static string Counts(BoardRun run, IEnumerable<int> crates)
        {
            int correct = 0, answered = 0, total = 0;
            foreach (var i in crates)
            {
                total++;
                var state = run.StateOf(i);
                if (state == CrateState.Right)
                    correct++;
                if (state is CrateState.Right or CrateState.Wrong)
                    answered++;
            }
            return $"{correct}/{answered}/{total}";
        }

        /// <summary>The secret crates' marker: a correct answer on one earns a Reveal.</summary>
        static VisualElement SecretItem(string counts)
        {
            var swatch = Element("legend__swatch", "legend__swatch--secret");
            return Item(swatch, "Secret skill: answer right to earn a Reveal [H]", counts);
        }

        /// <summary>A question shape: its icon (the one on the crates), title and what it means.</summary>
        static VisualElement PatternItem(PatternRef pattern, string counts)
        {
            var swatch = Element("legend__swatch", "legend__swatch--pattern");
            var icon = Element("legend__pattern-icon");
            EntityIcons.Show(icon, pattern.Icon);
            swatch.Add(icon);
            var text = string.IsNullOrEmpty(pattern.Summary) ? pattern.Title : $"{pattern.Title}: {pattern.Summary}";
            return Item(swatch, text, counts);
        }

        static VisualElement ProblemItem(ProblemRef problem, string counts)
        {
            var swatch = Element("legend__swatch");
            swatch.AddToClassList(BoardPalette.ClassOf(problem));
            return Item(swatch, problem?.Title ?? "No problem group", counts);
        }

        static VisualElement DomainItem(int domain, string name, string counts)
        {
            var swatch = Element("legend__swatch", "legend__swatch--domain");
            var corner = new CornerTriangle();
            corner.AddToClassList("crate__corner");
            corner.AddToClassList($"crate__corner--d{domain}");
            swatch.Add(corner);
            return Item(swatch, $"D{domain} {name}", counts);
        }

        static VisualElement Item(VisualElement swatch, string text, string counts)
        {
            var item = Element("legend__item");
            item.Add(swatch);
            var label = new Label($"{text} · {counts}") { enableRichText = false };
            label.AddToClassList("legend__text");
            item.Add(label);
            return item;
        }

        static VisualElement Element(params string[] classes)
        {
            var element = new VisualElement();
            foreach (var name in classes)
                element.AddToClassList(name);
            return element;
        }

        /// <summary>"Domain 2: Tool Design &amp; MCP Integration" → "Tool Design &amp; MCP Integration".</summary>
        static string DomainName(string section)
        {
            if (string.IsNullOrEmpty(section))
                return string.Empty;
            var colon = section.IndexOf(':');
            return colon >= 0 ? section.Substring(colon + 1).Trim() : section;
        }

        void OnOverlayClicked(ClickEvent evt)
        {
            // Only a click on the dimmed backdrop itself, not on the panel.
            if (evt.target == _overlay)
                CloseRequested?.Invoke();
        }

        void OnCloseClicked(ClickEvent evt) => CloseRequested?.Invoke();
    }
}
