using System;
using System.Collections.Generic;
using System.Linq;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// Fills a container with a question's briefing, one group per role (<see cref="BriefingGroups"/>): a role chip,
    /// and beside it the role's statements, each with compact icons for the cast members it names, or, while the
    /// group is closed, only how many it holds. A click on the chip opens or closes the group, a click anywhere on
    /// a closed one opens it. A background group (general knowledge, not the scenario's) and the analogy's are
    /// tinted apart. For a new question the rows are built empty and handed to a <see cref="TypingSequence"/> as
    /// <see cref="Steps"/>, so the player reads what is open typed out item by item before the ask. The container
    /// is hidden while it has nothing to show.
    /// </summary>
    public sealed class QuestionPartsView
    {
        const string HiddenClass = "is-hidden";
        const string GroupClass = "briefing-group";
        const string ClosedClass = "briefing-group--closed";

        /// <summary>Icons per statement; the rest would crowd out the text.</summary>
        const int MaxRowCast = 4;

        readonly VisualElement _container;
        readonly List<TypingStep> _steps = new();

        /// <summary>The roles the player has opened or closed against their default, for the current question.</summary>
        readonly HashSet<PartRole> _toggled = new();
        IReadOnlyList<QuestionPart> _shown;

        /// <summary>
        /// Each statement's label and text, to write them again when the keywords change; typed ones are the typing's
        /// until it ends.
        /// </summary>
        readonly List<(Label Label, string Text, bool Typed)> _rows = new();
        IReadOnlyList<string> _phrases = Array.Empty<string>();

        public QuestionPartsView(VisualElement container)
        {
            _container = container;
        }

        /// <summary>The player opened (true) or closed a group.</summary>
        public event Action<bool> Toggled;

        /// <summary>
        /// What types, in order: each statement of an open group, the first bringing its group in with it, and
        /// the count of a closed one.
        /// </summary>
        public IReadOnlyList<TypingStep> Steps => _steps;

        /// <summary>Forgets the briefing and what the player opened or closed: for another question.</summary>
        public void Reset()
        {
            _toggled.Clear();
            Clear();
        }

        /// <param name="parts">The briefing; null or empty hides the container.</param>
        /// <param name="castFor">The cast members a statement's refs name; null shows no icons.</param>
        /// <param name="forTyping">Build the rows empty and hidden, for a <see cref="TypingSequence"/> to type
        /// from <see cref="Steps"/>. Otherwise the same briefing as last time is left as it is, only its keywords
        /// written again when they changed.</param>
        /// <param name="phrases">The keywords to show bold; none if null.</param>
        public void Bind(IReadOnlyList<QuestionPart> parts, Func<IReadOnlyList<string>, IReadOnlyList<CastMember>> castFor = null,
            bool forTyping = false, IReadOnlyList<string> phrases = null)
        {
            phrases ??= Array.Empty<string>();
            if (parts != null && parts.Count == 0)
                parts = null;
            if (!forTyping && ReferenceEquals(parts, _shown))
            {
                if (!phrases.SequenceEqual(_phrases))
                {
                    _phrases = phrases;
                    foreach (var (label, text, _) in _rows)
                        HighlightText.Set(label, text, _phrases);
                }
                return;
            }

            Clear();
            _shown = parts;
            _phrases = phrases;
            foreach (var group in BriefingGroups.Group(parts))
                _container.Add(CreateGroup(group, castFor, forTyping));
            _container.EnableInClassList(HiddenClass, _container.childCount == 0);
        }

        /// <summary>
        /// New keywords while the briefing types: the statements it doesn't type (a closed group's) are written again;
        /// the typed ones get them from the <see cref="TypingSequence"/>.
        /// </summary>
        public void SetPhrases(IReadOnlyList<string> phrases)
        {
            phrases ??= Array.Empty<string>();
            if (phrases.SequenceEqual(_phrases))
                return;
            _phrases = phrases;
            foreach (var (label, text, typed) in _rows)
            {
                if (!typed)
                    HighlightText.Set(label, text, _phrases);
            }
        }

        void Clear()
        {
            _shown = null;
            _container.Clear();
            _steps.Clear();
            _rows.Clear();
            _container.AddToClassList(HiddenClass);
        }

        VisualElement CreateGroup(BriefingGroup group, Func<IReadOnlyList<string>, IReadOnlyList<CastMember>> castFor,
            bool forTyping)
        {
            var closed = BriefingGroups.StartsOpen(group.Role) == _toggled.Contains(group.Role);
            var element = new VisualElement();
            element.AddToClassList(GroupClass);
            if (group.Role == PartRole.Background)
                element.AddToClassList("briefing-group--background");
            else if (group.Role == PartRole.Analogy)
                element.AddToClassList("briefing-group--analogy");
            element.EnableInClassList(ClosedClass, closed);

            var chip = new VisualElement();
            chip.AddToClassList("chip");
            chip.AddToClassList(RoleChipClass(group.Role));
            chip.AddToClassList("question-part__role");
            var role = new Label(RoleText(group.Role)) { enableRichText = false, pickingMode = PickingMode.Ignore };
            role.AddToClassList("chip__text");
            role.AddToClassList("briefing-group__role");
            chip.Add(role);
            var mark = new Label(Mark(closed)) { pickingMode = PickingMode.Ignore };
            mark.AddToClassList("chip__text");
            mark.AddToClassList("briefing-group__mark");
            chip.Add(mark);
            element.Add(chip);

            var body = new VisualElement();
            body.AddToClassList("briefing-group__body");
            element.Add(body);

            var summaryText = QuestionLabels.Statements(group.Parts.Count);
            var summary = new Label(summaryText) { enableRichText = false };
            summary.AddToClassList("briefing-group__summary");
            body.Add(summary);

            for (var i = 0; i < group.Parts.Count; i++)
            {
                var part = group.Parts[i];
                var (row, text) = CreateRow(part, castFor?.Invoke(part.EntityRefs));
                HighlightText.Set(text, part.Text, _phrases);
                var typed = forTyping && !closed;
                _rows.Add((text, part.Text, typed));
                if (i > 0)
                    row.AddToClassList("question-part--following");
                body.Add(row);
                // A closed group's statements don't type: they are whole whenever it is opened.
                if (!typed)
                    continue;
                text.text = string.Empty;
                row.AddToClassList(TypingSequence.PendingClass);
                _steps.Add(new TypingStep(text, part.Text, row, i == 0 ? element : null));
            }

            if (forTyping)
            {
                element.AddToClassList(TypingSequence.PendingClass);
                if (closed)
                {
                    summary.text = string.Empty;
                    _steps.Add(new TypingStep(summary, summaryText, element));
                }
            }

            chip.RegisterCallback<ClickEvent>(evt => Toggle(evt, element, mark, group.Role));
            element.RegisterCallback<ClickEvent>(evt =>
            {
                if (element.ClassListContains(ClosedClass))
                    Toggle(evt, element, mark, group.Role);
            });
            return element;
        }

        void Toggle(ClickEvent evt, VisualElement element, Label mark, PartRole role)
        {
            // Not typed yet, so invisible: the click is the panel's, which finishes the typing.
            if (element.ClassListContains(TypingSequence.PendingClass))
                return;
            evt.StopPropagation();

            var closed = !element.ClassListContains(ClosedClass);
            element.EnableInClassList(ClosedClass, closed);
            mark.text = Mark(closed);
            if (!_toggled.Remove(role))
                _toggled.Add(role);
            Toggled?.Invoke(!closed);
        }

        static string Mark(bool closed) => closed ? "+" : "–";

        static (VisualElement Row, Label Text) CreateRow(QuestionPart part, IReadOnlyList<CastMember> cast)
        {
            var row = new VisualElement();
            row.AddToClassList("question-part");

            var text = new Label(part.Text) { enableRichText = false };
            text.AddToClassList("question-part__text");
            row.Add(text);

            if (cast != null && cast.Count > 0)
            {
                var strip = new VisualElement();
                strip.AddToClassList("question-part__cast");
                new EntityStripView(strip, compact: true, maxShown: MaxRowCast).Bind(cast);
                row.Add(strip);
            }
            return (row, text);
        }

        static string RoleText(PartRole role) => role switch
        {
            PartRole.Context => "CONTEXT",
            PartRole.CurrentState => "NOW",
            PartRole.Problem => "PROBLEM",
            PartRole.Consequence => "RISK",
            PartRole.Goal => "GOAL",
            PartRole.Constraint => "CONSTRAINT",
            PartRole.Background => "BACKGROUND",
            PartRole.Analogy => "ANALOGY",
            _ => "QUESTION",
        };

        static string RoleChipClass(PartRole role) => role switch
        {
            PartRole.Problem or PartRole.Consequence => "chip--pink",
            PartRole.Goal => "chip--mint",
            PartRole.Constraint => "chip--gold",
            PartRole.Background => "chip--info",
            PartRole.Analogy => "chip--analogy",
            _ => "chip--sand",
        };
    }
}
