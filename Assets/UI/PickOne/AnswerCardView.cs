using System;
using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    public enum AnswerCardState
    {
        Interactive,
        Correct,
        Wrong,
        Dimmed,
        Eliminated,

        /// <summary>A correct answer of a multi-select question that the player didn't pick.</summary>
        Missed,
    }

    /// <summary>
    /// Binds one AnswerCard.uxml instance to one answer. The front shows the answer, its icon and cast; once
    /// answered the card flips to its back, which shows what the answer leads to, and a click flips it again.
    /// Once its info button explains the answer, the cast chips are in the answer modal instead. Before answering,
    /// the info button shows when the answer has steps, and opens their diagram.
    /// In a compact row (<c>cards-row--compact</c>, while the question has the room) the card shows only its
    /// header (letter, icon, cast chips, impact chip, info button) and what it proposes, and a click asks for room (<see cref="ExpandRequested"/>) instead.
    /// </summary>
    public sealed class AnswerCardView
    {
        const string InteractiveClass = "answer-card--interactive";
        const string CorrectClass = "answer-card--correct";
        const string WrongClass = "answer-card--wrong";
        const string DimmedClass = "answer-card--dimmed";
        const string EliminatedClass = "answer-card--eliminated";
        const string MissedClass = "answer-card--missed";
        const string ImpactCardClass = "answer-card--impact-";
        const string ImpactChipClass = "card__impact--";
        const string HiddenClass = "is-hidden";
        const string FlipOutClass = "answer-card--flip-out";
        const string BackClass = "answer-card--back";
        const string CompactRowClass = "cards-row--compact";
        const string ExplainedClass = "answer-card--explained";
        const string RevealedClass = "answer-card--revealed";
        const string RevealPulseClass = "answer-card--reveal-pulse";

        /// <summary>How often a revealed card blinks, and for how long each half of a blink lasts.</summary>
        const int RevealBlinks = 6;
        const long RevealBlinkHalfMs = 450;

        /// <summary>Half a flip: the time the card takes to squash to its edge (the USS transition-duration).</summary>
        const long FlipHalfMs = 140;

        static readonly AnswerImpact[] Impacts = { AnswerImpact.Success, AnswerImpact.Failure };

        /// <summary>Answer-only cast members a card shows; more would crowd out the text.</summary>
        const int MaxEntities = 4;

        readonly VisualElement _card;
        readonly Label _letterBadge;
        readonly Label _answerText;

        // The answer bound last: another one puts the card back on its front.
        string _boundAnswer;
        readonly Label _compactText;
        readonly Label _feedbackText;
        readonly VisualElement _resultRows;
        readonly VisualElement _impactChip;
        readonly Label _impactLabel;
        readonly VisualElement _infoButton;
        readonly ScrollView _scroll;
        readonly VisualElement _front;
        readonly VisualElement _back;
        readonly Label _selectLabel;
        readonly VisualElement _icon;
        readonly EntityStripView _entities;

        public AnswerCardView(VisualElement root, int index)
        {
            Root = root;
            Index = index;

            _card = root.Q("answerCard");
            _letterBadge = root.Q<Label>("letterBadge");
            _answerText = root.Q<Label>("answerText");
            _compactText = root.Q<Label>("compactText");
            _feedbackText = root.Q<Label>("feedbackText");
            _resultRows = root.Q("resultRows");
            _impactChip = root.Q("impactChip");
            _impactLabel = root.Q<Label>("impactLabel");
            _infoButton = root.Q("infoButton");
            _scroll = root.Q<ScrollView>("cardScroll");
            _front = root.Q("cardFront");
            _back = root.Q("cardBack");
            _selectLabel = root.Q<Label>("selectLabel");
            _icon = root.Q("cardIcon");
            _entities = new EntityStripView(root.Q("cardEntities"), compact: false, maxShown: MaxEntities,
                expandable: true);

            root.Q<Button>("selectButton").clicked += () => Selected?.Invoke(Index);
            // Noted before the button sees the press, so the click that answers doesn't also flip the card back.
            _card.RegisterCallback<PointerDownEvent>(_ => _pressedWhileAnswered = IsAnswered(_state), TrickleDown.TrickleDown);
            _card.RegisterCallback<ClickEvent>(OnCardClicked);
            _infoButton.RegisterCallback<ClickEvent>(OnInfoClicked);

            _letterBadge.text = ((char)('A' + index)).ToString();
        }

        public event Action<int> Selected;

        /// <summary>The card was clicked in a compact row: the player wants room to read the cards.</summary>
        public event Action<int> ExpandRequested;

        /// <summary>The info button was pressed: the player wants the full explanation of this answer.</summary>
        public event Action<int> InfoRequested;

        /// <summary>
        /// The info button of an unanswered card was pressed: the player wants the diagram of the answer's steps,
        /// which doesn't judge it.
        /// </summary>
        public event Action<int> StepsRequested;

        public VisualElement Root { get; }
        public int Index { get; }

        /// <summary>Whether the back (what the answer leads to) shows, or will once a running flip ends.</summary>
        public bool IsBackShown => _targetBack;

        AnswerCardState _state;
        AnswerOutcome _outcome;
        bool _tried;
        string _feedback = string.Empty;
        ExplainedAnswer _explained;
        bool _hasSteps;
        bool _backShown;
        bool _targetBack;
        bool _flipping;
        bool _pressedWhileAnswered;
        IVisualElementScheduledItem _flipStep;
        bool _revealed;
        IVisualElementScheduledItem _revealBlink;

        /// <summary>
        /// Marks the card as the correct one a Reveal points at: a violet frame and veil that blink a few times as it
        /// starts, then stay. Called on every redraw; only a change restarts the blinking.
        /// </summary>
        public void SetRevealed(bool revealed)
        {
            if (revealed == _revealed)
                return;
            _revealed = revealed;
            _revealBlink?.Pause();
            _revealBlink = null;
            _card.EnableInClassList(RevealedClass, revealed);
            _card.RemoveFromClassList(RevealPulseClass);
            if (!revealed)
                return;
            // An even number of toggles, so it ends steady, without the pulse.
            var toggles = 0;
            _revealBlink = _card.schedule.Execute(() =>
                {
                    _card.ToggleInClassList(RevealPulseClass);
                    toggles++;
                })
                .Every(RevealBlinkHalfMs)
                .Until(() => toggles >= RevealBlinks * 2);
        }

        /// <summary>True while the card sits in a compact row, where it shows only its letter, icon and label.</summary>
        bool IsCompact => Root.parent != null && Root.parent.ClassListContains(CompactRowClass);

        /// <summary>
        /// Sets the text only; doesn't change the card's state. Another answer puts the card on its front.
        /// <paramref name="compactText"/> is what the card says in a compact row (what the answer proposes); null
        /// or empty shows the answer itself.
        /// </summary>
        public void Bind(string answerText, string feedbackText, string compactText = null)
        {
            _compactText.text = string.IsNullOrWhiteSpace(compactText) ? answerText : compactText;
            if (_boundAnswer != answerText)
            {
                // Another question: the reused card starts on its front, unanswered.
                _scroll.scrollOffset = Vector2.zero;
                _state = AnswerCardState.Interactive;
                ShowFace(false, animate: false);
            }
            _boundAnswer = answerText;
            _answerText.text = answerText;
            _feedback = feedbackText ?? string.Empty;
            UpdateBackText();
        }

        /// <summary>Shows the large icon for what the answer proposes; null shows the default one.</summary>
        public void BindIcon(string iconKey) => EntityIcons.Show(_icon, iconKey);

        /// <summary>Shows the answer's cast chips; null or empty hides them. Doesn't touch the card's state.</summary>
        public void BindEntities(IReadOnlyList<CastMember> members) => _entities.Bind(members);

        /// <summary>
        /// Whether the answer has a diagram of its steps. While the card is unanswered, or tried while exploring, its
        /// info button then opens that diagram (<see cref="StepsRequested"/>). Once explained, the answer modal shows
        /// it. Doesn't touch the card's state.
        /// </summary>
        public void BindSteps(bool hasSteps)
        {
            _hasSteps = hasSteps;
            UpdateReviewVisibility();
        }

        /// <summary>
        /// Fills the card with what the answer leads to: the impact chip in the header. The back shows the source
        /// feedback; without it (a pick of a multi-select question not scored yet, or a card tried while exploring
        /// before the answer is revealed) a line saying whether the card answers the question. Doesn't touch the
        /// card's state. <paramref name="tried"/> is for a card tried while exploring: there is no answer modal yet,
        /// so its info button opens the answer's steps.
        /// </summary>
        public void BindResolution(AnswerOutcome outcome, bool tried = false)
        {
            _outcome = outcome;
            _tried = tried;
            foreach (var impact in Impacts)
            {
                var name = ImpactName(impact);
                var on = outcome != null && outcome.Impact == impact;
                _card.EnableInClassList(ImpactCardClass + name, on);
                _impactChip.EnableInClassList(ImpactChipClass + name, on);
            }
            _impactLabel.text = outcome == null ? string.Empty : ImpactText(outcome.Impact);
            UpdateBackText();
        }

        /// <summary>
        /// Shows on the back, in place of the source feedback, how the answer does on the explainer's tests and what
        /// picking it leads to, or only what a plain explainer says of it; null keeps the feedback. The answer modal has the feedback either way. Doesn't touch
        /// the card's state.
        /// </summary>
        public void BindExplained(IReadOnlyList<string> tests, ExplainedAnswer explained, bool plain)
        {
            if (!ReferenceEquals(explained, _explained))
            {
                _explained = explained;
                _resultRows.Clear();
                if (explained != null)
                {
                    if (!plain)
                        ExplainerView.AddResults(_resultRows, tests, explained);
                    if (!string.IsNullOrEmpty(explained.Then))
                    {
                        var then = new Label(plain ? explained.Then : $"If you pick it: {explained.Then}") { enableRichText = false };
                        then.AddToClassList("card__then");
                        _resultRows.Add(then);
                    }
                }
            }
            UpdateReviewVisibility();
        }

        /// <summary>The feedback, or without it the verdict of an outcome, so the card never turns over to an empty face.</summary>
        void UpdateBackText()
        {
            _feedbackText.text = !string.IsNullOrEmpty(_feedback) || _outcome == null
                ? _feedback
                : _outcome.IsCorrect ? HeldBackCorrectText : HeldBackWrongText;
            UpdateReviewVisibility();
        }

        const string HeldBackCorrectText = "One of the cards that answer it. The explanation comes with the answer.";

        const string HeldBackWrongText = "Not a card that answers it. The explanation comes with the answer.";

        /// <summary>
        /// Sets the card's state. Once answered the card flips to its back after <paramref name="flipDelayMs"/>,
        /// so the cards can flip one after another; the same state again leaves the face alone.
        /// </summary>
        public void SetState(AnswerCardState state, long flipDelayMs = 0)
        {
            var wasAnswered = IsAnswered(_state);
            _card.EnableInClassList(InteractiveClass, state == AnswerCardState.Interactive);
            _card.EnableInClassList(CorrectClass, state == AnswerCardState.Correct);
            _card.EnableInClassList(WrongClass, state == AnswerCardState.Wrong);
            _card.EnableInClassList(DimmedClass, state == AnswerCardState.Dimmed);
            _card.EnableInClassList(EliminatedClass, state == AnswerCardState.Eliminated);
            _card.EnableInClassList(MissedClass, state == AnswerCardState.Missed);
            _state = state;
            UpdateReviewVisibility();

            var answered = IsAnswered(state);
            if (!answered)
                ShowFace(false, animate: false);
            else if (!wasAnswered)
                ShowFace(HasBack, animate: true, flipDelayMs);

            _selectLabel.text = state switch
            {
                AnswerCardState.Eliminated => "Eliminated",
                AnswerCardState.Correct => "Correct!",
                AnswerCardState.Wrong => "Wrong",
                AnswerCardState.Dimmed => "Not Selected",
                AnswerCardState.Missed => "Missed",
                _ => "Select Card",
            };
        }

        /// <summary>Turns an answered card to its other side; does nothing before answering.</summary>
        public void Toggle()
        {
            if (IsAnswered(_state) && HasBack)
                ShowFace(!_targetBack, animate: true);
        }

        static bool IsAnswered(AnswerCardState state) =>
            state != AnswerCardState.Interactive && state != AnswerCardState.Eliminated;

        /// <summary>The back has something to show: the test results, the source feedback, or an outcome's verdict.</summary>
        bool HasBack => _explained != null || !string.IsNullOrEmpty(_feedbackText.text);

        void OnInfoClicked(ClickEvent evt)
        {
            // Not a flip, and not a pick: the button only opens the explanation, or without one yet the steps.
            evt.StopPropagation();
            if (IsExplained)
                InfoRequested?.Invoke(Index);
            else if (ShowsSteps)
                StepsRequested?.Invoke(Index);
        }

        /// <summary>Answered with something to explain: the info button opens the answer modal.</summary>
        bool IsExplained => IsAnswered(_state) && !string.IsNullOrEmpty(_feedback) && !_tried;

        /// <summary>
        /// Unanswered (and not removed by 50/50), or tried while exploring, with a diagram: the info button opens the
        /// steps.
        /// </summary>
        bool ShowsSteps => _hasSteps && (_state == AnswerCardState.Interactive || _tried && IsAnswered(_state));

        void OnCardClicked(ClickEvent evt)
        {
            // Compact, a card only asks for the room to be read and picked: no pick, no flip.
            if (IsCompact)
            {
                ExpandRequested?.Invoke(Index);
                return;
            }
            // A click on the scroll bar scrolls; it isn't a flip.
            if (evt.target is VisualElement target && (target is Scroller || target.GetFirstAncestorOfType<Scroller>() != null))
                return;
            if (_pressedWhileAnswered)
                Toggle();
        }

        /// <summary>
        /// Shows one face. Animated, the card squashes to its edge (after <paramref name="delayMs"/>), swaps
        /// faces and opens again; asking again while it flips only changes the face it lands on.
        /// </summary>
        void ShowFace(bool back, bool animate, long delayMs = 0)
        {
            _targetBack = back;
            if (!animate)
            {
                _flipStep?.Pause();
                _flipStep = null;
                _flipping = false;
                _card.RemoveFromClassList(FlipOutClass);
                ApplyFace(back);
                return;
            }
            if (_flipping || back == _backShown)
                return;

            _flipping = true;
            _flipStep = _card.schedule.Execute(() =>
            {
                if (_targetBack == _backShown)
                {
                    _flipping = false;
                    _flipStep = null;
                    return;
                }
                _card.AddToClassList(FlipOutClass);
                _flipStep = _card.schedule.Execute(() =>
                {
                    ApplyFace(_targetBack);
                    _card.RemoveFromClassList(FlipOutClass);
                    _flipping = false;
                    _flipStep = null;
                }).StartingIn(FlipHalfMs);
            }).StartingIn(delayMs);
        }

        void ApplyFace(bool back)
        {
            if (_backShown != back)
                _scroll.scrollOffset = Vector2.zero;
            _backShown = back;
            _front.EnableInClassList(HiddenClass, back);
            _back.EnableInClassList(HiddenClass, !back);
            _card.EnableInClassList(BackClass, back);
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

        /// <summary>The back's text and the impact chip show only once the question is answered.</summary>
        void UpdateReviewVisibility()
        {
            var answered = IsAnswered(_state);
            var hasOutcome = _outcome != null;
            _feedbackText.EnableInClassList(HiddenClass,
                !answered || _explained != null || string.IsNullOrEmpty(_feedbackText.text));
            _resultRows.EnableInClassList(HiddenClass, !answered || _explained == null);
            // With the info button, the cast chips leave the card: the answer modal shows them.
            var explained = IsExplained;
            // Without an explanation the same button opens the answer's steps. Unanswered, the cast chips stay on
            // the card; a tried card has its impact chip too, so there they leave the header.
            _infoButton.EnableInClassList(HiddenClass, !explained && !ShowsSteps);
            _card.EnableInClassList(ExplainedClass, explained || answered && ShowsSteps);
            _impactChip.EnableInClassList(HiddenClass, !answered || !hasOutcome);
        }
    }
}
