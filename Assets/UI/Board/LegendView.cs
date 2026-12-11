using System;
using System.Collections.Generic;
using System.Linq;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The legend modal: what the board's crate colours and corners stand for, a colour per problem and a corner per
    /// exam domain, with how many crates have each. It only informs; nothing in it chooses a board.
    /// </summary>
    sealed class LegendView : IDisposable
    {
        const string HiddenClass = "map--hidden";
        const string BoardCaption = "A crate's colour is its question's problem; its corner is the exam domain.";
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

        /// <param name="questions">The board's questions; null or empty while there is no board.</param>
        /// <param name="secretCount">How many of the board's crates hold a secret skill.</param>
        public void Open(IReadOnlyList<Question> questions, int secretCount = 0)
        {
            Bind(questions, secretCount);
            _overlay.RemoveFromClassList(HiddenClass);
        }

        public void Close() => _overlay.AddToClassList(HiddenClass);

        public void Dispose()
        {
            _overlay.UnregisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.UnregisterCallback<ClickEvent>(OnCloseClicked);
        }

        void Bind(IReadOnlyList<Question> questions, int secretCount)
        {
            _list.Clear();
            _scroll.scrollOffset = Vector2.zero;
            if (questions == null || questions.Count == 0)
            {
                _caption.text = NoBoardCaption;
                return;
            }
            _caption.text = BoardCaption;

            var problems = questions
                .GroupBy(q => q.MainProblem?.Key ?? string.Empty)
                .Select(group => (Problem: group.First().MainProblem, Count: group.Count()))
                .OrderBy(entry => entry.Problem == null ? int.MaxValue : entry.Problem.Order);
            foreach (var (problem, count) in problems)
                _list.Add(ProblemItem(problem, count));

            var domains = questions
                .Where(q => BoardPalette.DomainOf(q) > 0)
                .GroupBy(BoardPalette.DomainOf)
                .OrderBy(group => group.Key);
            foreach (var group in domains)
                _list.Add(DomainItem(group.Key, DomainName(group.First().Section), group.Count()));

            if (secretCount > 0)
                _list.Add(SecretItem(secretCount));
        }

        /// <summary>The secret crates' marker: a correct answer on one earns a Reveal.</summary>
        static VisualElement SecretItem(int count)
        {
            var swatch = Element("legend__swatch", "legend__swatch--secret");
            var marker = Element("crate__secret");
            marker.Add(Element("crate__secret-icon"));
            swatch.Add(marker);
            return Item(swatch, "Secret skill: answer right to earn a Reveal [H]", count);
        }

        static VisualElement ProblemItem(ProblemRef problem, int count)
        {
            var swatch = Element("legend__swatch");
            swatch.AddToClassList(BoardPalette.ClassOf(problem));
            return Item(swatch, problem?.Title ?? "No problem group", count);
        }

        static VisualElement DomainItem(int domain, string name, int count)
        {
            var swatch = Element("legend__swatch", "legend__swatch--domain");
            var corner = new CornerTriangle();
            corner.AddToClassList("crate__corner");
            corner.AddToClassList($"crate__corner--d{domain}");
            swatch.Add(corner);
            return Item(swatch, $"D{domain} {name}", count);
        }

        static VisualElement Item(VisualElement swatch, string text, int count)
        {
            var item = Element("legend__item");
            item.Add(swatch);
            var label = new Label($"{text} · {count}") { enableRichText = false };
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
