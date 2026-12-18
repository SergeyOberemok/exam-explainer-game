using System;
using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>What the answer modal shows for one answer of an answered question.</summary>
    readonly struct AnswerInfo
    {
        public AnswerInfo(int index, string answerText, AnswerOutcome outcome, string feedback, int met, int total, string misconception,
            IReadOnlyList<CastMember> components, FlowMapModel diagram, string diagramKey)
        {
            Index = index;
            AnswerText = answerText;
            Outcome = outcome;
            Feedback = feedback;
            Met = met;
            Total = total;
            Misconception = misconception;
            Components = components;
            Diagram = diagram;
            DiagramKey = diagramKey;
        }

        public int Index { get; }
        public string AnswerText { get; }
        public AnswerOutcome Outcome { get; }
        public string Feedback { get; }
        public int Met { get; }

        /// <summary>Requirements to count against; 0 hides the count.</summary>
        public int Total { get; }

        /// <summary>Why a wrong answer was tempting; empty for the correct one.</summary>
        public string Misconception { get; }

        /// <summary>The cast members the answer is made of; may be empty.</summary>
        public IReadOnlyList<CastMember> Components { get; }

        /// <summary>The answer's steps; empty hides the diagram column.</summary>
        public FlowMapModel Diagram { get; }

        /// <summary>What <see cref="Diagram"/> shows, so the same answer again keeps its layout.</summary>
        public string DiagramKey { get; }
    }

    /// <summary>
    /// The answer modal: the full explanation of one answer (its cast, consequences, why, the source's feedback, the
    /// requirements it meets and misses) with the diagram of its steps to the right, opened from the info button on
    /// its card. It reuses the criteria modal's frame. <see cref="PickOneScreen"/> decides what to bind.
    /// </summary>
    sealed class AnswerInfoView
    {
        const string HiddenClass = "map--hidden";
        const string ChipHiddenClass = "is-hidden";
        const string ImpactChipClass = "card__impact--";
        const string DiagramClass = "answer-info--diagram";

        static readonly AnswerImpact[] Impacts = { AnswerImpact.Success, AnswerImpact.Partial, AnswerImpact.Failure };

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

        // The keywords shown bold in the texts being built.
        IReadOnlyList<string> _phrases;

        /// <summary>
        /// Fills the modal; a section without text isn't added. <paramref name="keepScroll"/> keeps the reading position.
        /// <paramref name="phrases"/> are the keywords to show bold.
        /// </summary>
        public void Bind(AnswerInfo info, bool keepScroll, IReadOnlyList<string> phrases = null)
        {
            _phrases = phrases;
            var outcome = info.Outcome;
            _title.text = $"Answer {(char)('A' + info.Index)}";
            _impactLabel.text = outcome == null ? string.Empty : ImpactText(outcome.Impact);
            _impactChip.EnableInClassList(ChipHiddenClass, outcome == null);
            foreach (var impact in Impacts)
                _impactChip.EnableInClassList(ImpactChipClass + ImpactName(impact), outcome != null && outcome.Impact == impact);

            _body.Clear();
            AddSection("ANSWER", info.AnswerText, "answer-info__text--strong");
            AddComponents(info.Components);
            AddConsequences(outcome);
            AddSection("WHY", outcome?.Reason);
            AddSection("EXPLANATION", info.Feedback);
            if (outcome != null && info.Total > 0)
                AddSection("REQUIREMENTS", $"Meets {info.Met} of {info.Total} requirements", "answer-info__text--met");
            if (outcome != null && !outcome.IsCorrect && outcome.Gaps.Count > 0)
                AddSection("MISSING", string.Join("; ", outcome.Gaps), "answer-info__text--gaps");
            AddSection("WHY IT WAS TEMPTING", info.Misconception);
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

        /// <summary>
        /// What the answer leads to, as one section: the consequence, the steps of trying it, what that teaches
        /// and what to look for next. Each part without text is left out.
        /// </summary>
        void AddConsequences(AnswerOutcome outcome)
        {
            if (outcome == null || (string.IsNullOrWhiteSpace(outcome.Consequence) && outcome.Beats.Count == 0
                    && string.IsNullOrWhiteSpace(outcome.Finding) && string.IsNullOrWhiteSpace(outcome.NextMove)))
                return;

            var section = NewSection("CONSEQUENCES");
            if (!string.IsNullOrWhiteSpace(outcome.Consequence))
                section.Add(NewText(outcome.Consequence));
            foreach (var beat in outcome.Beats)
                section.Add(NewRow(BeatTag(beat.Kind), beat.Text, "answer-info__tag--" + BeatName(beat.Kind)));
            if (!string.IsNullOrWhiteSpace(outcome.Finding))
                section.Add(NewRow("FINDING", outcome.Finding));
            if (!string.IsNullOrWhiteSpace(outcome.NextMove))
                section.Add(NewRow("NEXT MOVE", outcome.NextMove));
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
            var body = new Label();
            // A bold text's keywords are marked instead, since bold wouldn't show.
            HighlightText.Set(body, text, _phrases,
                textClass == null ? HighlightStyle.Bold : HighlightStyle.Mark);
            body.AddToClassList("answer-info__text");
            if (textClass != null)
                body.AddToClassList(textClass);
            return body;
        }

        VisualElement NewRow(string tag, string text, string tagClass = null)
        {
            var row = new VisualElement();
            row.AddToClassList("answer-info__row");
            var chip = new Label(tag) { enableRichText = false };
            chip.AddToClassList("answer-info__tag");
            if (tagClass != null)
                chip.AddToClassList(tagClass);
            var body = NewText(text);
            body.AddToClassList("answer-info__row-text");
            row.Add(chip);
            row.Add(body);
            return row;
        }

        static string BeatName(PlayoutBeatKind kind) => kind switch
        {
            PlayoutBeatKind.Action => "action",
            PlayoutBeatKind.Effect => "effect",
            _ => "signal",
        };

        static string BeatTag(PlayoutBeatKind kind) => kind switch
        {
            PlayoutBeatKind.Action => "ACTION",
            PlayoutBeatKind.Effect => "EFFECT",
            _ => "SIGNAL",
        };

        static string ImpactName(AnswerImpact impact) => impact switch
        {
            AnswerImpact.Success => "success",
            AnswerImpact.Partial => "partial",
            _ => "failure",
        };

        static string ImpactText(AnswerImpact impact) => impact switch
        {
            AnswerImpact.Success => "WORKS",
            AnswerImpact.Partial => "PARTLY WORKS",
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
