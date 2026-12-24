using System;
using System.Globalization;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;
using static ExamCards.UI.UiElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The capability map's domain panel (<c>domainOverlay</c>, in the legend's modal frame), opened by a domain box's
    /// "i": its problem and question counts and what the player has learned there, its problems in crate colours, the
    /// domains it builds on and those building on it, and the principles its problems rest on. What it shows comes from
    /// <see cref="DomainDetails"/>, which leaves out whatever names a fix while play is unsettled. It only informs.
    /// </summary>
    sealed class CapabilityMapDomainView : ModalView
    {
        readonly Label _title;
        readonly Label _caption;
        readonly ScrollView _scroll;
        readonly VisualElement _body;

        public CapabilityMapDomainView(VisualElement root)
            : base(root, "domainOverlay", "domainCloseButton")
        {
            _title = root.Q<Label>("domainTitle");
            _caption = root.Q<Label>("domainCaption");
            _scroll = root.Q<ScrollView>("domainScroll");
            _body = root.Q("domainBody");

        }

        /// <summary>The domain on show, or null while closed.</summary>
        public string DomainKey { get; private set; }

        public void Open(DomainDetails details)
        {
            if (details == null)
                return;
            _scroll.scrollOffset = Vector2.zero;
            Bind(details);
            ShowOverlay();
        }

        /// <summary>Shows <paramref name="details"/> again (new mastery) without moving the scroll.</summary>
        public void Refresh(DomainDetails details)
        {
            if (IsOpen && details != null && details.Key == DomainKey)
                Bind(details);
        }

        public override void Close()
        {
            DomainKey = null;
            base.Close();
        }

        void Bind(DomainDetails details)
        {
            DomainKey = details.Key;
            _title.text = details.Title;
            var caption = Plural(details.ProblemCount, "problem") + " · " + Plural(details.QuestionCount, "question");
            if (details.Learned >= 0)
                caption += " · " + Count(details.Learned) + " learned";
            _caption.text = caption;

            _body.Clear();
            _body.Add(Heading("Problems"));
            foreach (var line in details.Problems)
                _body.Add(ProblemItem(line));
            if (details.BuildsOn.Count > 0)
            {
                _body.Add(Heading("Builds on"));
                foreach (var related in details.BuildsOn)
                    _body.Add(TextItem(related.Title, related.Label));
            }
            if (details.LeadsTo.Count > 0)
            {
                _body.Add(Heading("Leads to"));
                foreach (var related in details.LeadsTo)
                    _body.Add(TextItem(related.Title, related.Label));
            }
            if (details.Principles.Count > 0)
            {
                _body.Add(Heading("Principles"));
                foreach (var principle in details.Principles)
                    _body.Add(TextItem(principle.Principle, Plural(principle.Count, "problem")));
            }
        }

        static VisualElement ProblemItem(DomainProblemLine line)
        {
            var item = Element("legend__item", "capmap-domain__problem");
            var swatch = Element("legend__swatch");
            swatch.AddToClassList(BoardPalette.ClassOf(line.Problem.Colour, line.Problem.Order));
            item.Add(swatch);
            var text = Text(line.Problem.Title, "legend__text");
            text.AddToClassList("capmap-domain__problem-title");
            item.Add(text);
            var count = line.Learned >= 0
                ? Count(line.Learned) + " / " + Count(line.Problem.Count) + " learned"
                : Plural(line.Problem.Count, "question");
            item.Add(Text(count, "capmap-domain__problem-count"));
            return item;
        }

        static VisualElement TextItem(string title, string detail)
        {
            var item = Element("capmap-domain__item");
            item.Add(Text(title, "capmap-domain__item-title"));
            if (!string.IsNullOrEmpty(detail))
                item.Add(Text(detail, "capmap-domain__item-detail"));
            return item;
        }

        static Label Heading(string text) => Text(text.ToUpperInvariant(), "capmap-domain__heading");
    }
}
