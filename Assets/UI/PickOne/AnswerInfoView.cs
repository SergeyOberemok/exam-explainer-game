using System;
using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>What the answer modal shows for one answer of an answered question.</summary>
    readonly struct AnswerInfo
    {
        public AnswerInfo(int index, string answerText, AnswerOutcome outcome, string feedback,
            IReadOnlyList<CastMember> components, FlowMapModel diagram, string diagramKey,
            IReadOnlyList<string> tests, ExplainedAnswer explained, bool isPlain)
        {
            Index = index;
            AnswerText = answerText;
            Outcome = outcome;
            Feedback = feedback;
            Components = components;
            Diagram = diagram;
            DiagramKey = diagramKey;
            Tests = tests;
            Explained = explained;
            IsPlain = isPlain;
        }

        public int Index { get; }
        public string AnswerText { get; }
        public AnswerOutcome Outcome { get; }
        public string Feedback { get; }

        /// <summary>The cast members the answer is made of; may be empty.</summary>
        public IReadOnlyList<CastMember> Components { get; }

        /// <summary>The answer's steps; empty hides the diagram column.</summary>
        public FlowMapModel Diagram { get; }

        /// <summary>What <see cref="Diagram"/> shows, so the same answer again keeps its layout.</summary>
        public string DiagramKey { get; }

        /// <summary>The explainer's tests, and how this answer does on them; null without an explainer.</summary>
        public IReadOnlyList<string> Tests { get; }
        public ExplainedAnswer Explained { get; }

        /// <summary>The explainer says in plain words what the answer does, which then stands for the tests.</summary>
        public bool IsPlain { get; }
    }

    /// <summary>
    /// The answer modal: the full explanation of one answer (its text, its cast and the source's feedback) with the
    /// diagram of its steps to the right, opened from the info button on its card. It uses the shared modal frame (<c>.criteria</c>). <see cref="PickOneScreen"/> decides what to bind.
    /// </summary>
    sealed class AnswerInfoView
    {
        const string HiddenClass = "map--hidden";
        const string ChipHiddenClass = "is-hidden";
        const string ImpactChipClass = "card__impact--";
        const string DiagramClass = "answer-info--diagram";

        static readonly AnswerImpact[] Impacts = { AnswerImpact.Success, AnswerImpact.Failure };

        readonly VisualElement _overlay;
        readonly VisualElement _closeButton;
        readonly Label _title;
        readonly VisualElement _impactChip;
        readonly Label _impactLabel;
        readonly VisualElement _body;
        readonly ScrollView _scroll;
        readonly Label _diagramCaption;
        readonly ScrollView _diagramScroll;
        readonly FlowMapCanvas _diagram;

        public AnswerInfoView(VisualElement root)
        {
            _overlay = root.Q("answerInfoOverlay");
            _closeButton = root.Q("answerInfoCloseButton");
            _title = root.Q<Label>("answerInfoTitle");
            _impactChip = root.Q("answerInfoImpact");
            _impactLabel = root.Q<Label>("answerInfoImpactLabel");
            _body = root.Q("answerInfoBody");
            _scroll = root.Q<ScrollView>("answerInfoScroll");
            _diagramCaption = root.Q<Label>("answerInfoDiagramCaption");
            _diagramScroll = root.Q<ScrollView>("answerInfoDiagramScroll");
            _diagram = new FlowMapCanvas(_diagramScroll, root.Q("answerInfoDiagramCanvas"));

            _overlay.RegisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.RegisterCallback<ClickEvent>(OnCloseClicked);
        }

        public event Action CloseRequested;

        public bool IsOpen => !_overlay.ClassListContains(HiddenClass);

        public void Open()
        {
            _overlay.RemoveFromClassList(HiddenClass);
            _diagram.Show();
        }

        public void Close()
        {
            _diagram.Hide();
            _overlay.AddToClassList(HiddenClass);
        }

        /// <summary>Forgets the bound diagram; see <see cref="FlowMapCanvas.Reset"/>.</summary>
        public void ResetDiagram() => _diagram.Reset();

        public void Dispose()
        {
            _diagram.Dispose();
            _overlay.UnregisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.UnregisterCallback<ClickEvent>(OnCloseClicked);
        }

        /// <summary>
        /// Fills the modal; a section without text isn't added. <paramref name="keepScroll"/> keeps the reading position.
        /// </summary>
        public void Bind(AnswerInfo info, bool keepScroll)
        {
            var outcome = info.Outcome;
            _title.text = $"Answer {(char)('A' + info.Index)}";
            _impactLabel.text = outcome == null ? string.Empty : ImpactText(outcome.Impact);
            _impactChip.EnableInClassList(ChipHiddenClass, outcome == null);
            foreach (var impact in Impacts)
                _impactChip.EnableInClassList(ImpactChipClass + ImpactName(impact), outcome != null && outcome.Impact == impact);

            _body.Clear();
            AddSection("ANSWER", info.AnswerText, "answer-info__text--strong");
            AddComponents(info.Components);
            if (info.Explained != null)
            {
                if (!info.IsPlain)
                    ExplainerView.AddResults(NewSection("RESULT"), info.Tests, info.Explained);
                AddSection(info.IsPlain ? "IN SIMPLE WORDS" : "IF YOU PICK IT", info.Explained.Then);
            }
            AddSection("EXPLANATION", info.Feedback);
            BindDiagram(info.Diagram, info.DiagramKey);

            if (!keepScroll)
            {
                _scroll.scrollOffset = UnityEngine.Vector2.zero;
                _diagramScroll.scrollOffset = UnityEngine.Vector2.zero;
            }
        }

        void BindDiagram(FlowMapModel diagram, string key)
        {
            _overlay.EnableInClassList(DiagramClass, !diagram.IsEmpty);
            _diagramCaption.text = diagram.Caption ?? string.Empty;
            _diagramCaption.EnableInClassList(ChipHiddenClass, string.IsNullOrEmpty(diagram.Caption));
            _diagram.Bind(diagram, key);
        }

        void AddSection(string label, string text, string textClass = null)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;
            NewSection(label).Add(NewText(text, textClass));
        }

        /// <summary>The answer's cast, each with its icon and name.</summary>
        void AddComponents(IReadOnlyList<CastMember> components)
        {
            if (components == null || components.Count == 0)
                return;
            var chips = new VisualElement();
            chips.AddToClassList("answer-info__entities");
            new EntityStripView(chips, compact: false, maxShown: components.Count).Bind(components);
            NewSection("COMPONENTS").Add(chips);
        }

        VisualElement NewSection(string label)
        {
            var section = new VisualElement();
            section.AddToClassList("answer-info__section");
            var heading = new Label(label) { enableRichText = false };
            heading.AddToClassList("answer-info__label");
            section.Add(heading);
            _body.Add(section);
            return section;
        }

        Label NewText(string text, string textClass = null)
        {
            var body = new Label(text) { enableRichText = false };
            body.AddToClassList("answer-info__text");
            if (textClass != null)
                body.AddToClassList(textClass);
            return body;
        }

        static string ImpactName(AnswerImpact impact) => impact switch
        {
            AnswerImpact.Success => "success",
            _ => "failure",
        };

        static string ImpactText(AnswerImpact impact) => impact switch
        {
            AnswerImpact.Success => "WORKS",
            _ => "FAILS",
        };

        void OnOverlayClicked(ClickEvent evt)
        {
            // Only a click on the dimmed backdrop itself, not on the panel.
            if (evt.target == _overlay)
                CloseRequested?.Invoke();
        }

        void OnCloseClicked(ClickEvent evt) => CloseRequested?.Invoke();
    }
}
