using System;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The question view's split between the question panel and the answer cards (<c>playSplit</c>). Reading, the
    /// question has three quarters of the height and the cards are one row of small cards (letter, icon and what
    /// each proposes); choosing, the cards have three quarters, wrapped into rows (<see cref="PlaySplit.Columns"/>).
    /// The divider between them can be dragged: the side with more room decides how the cards show, and a drop near a
    /// preset snaps to it. Everything is USS classes except a dragged share, which is a data-driven
    /// <c>flex-grow</c> on the two sides.
    /// </summary>
    sealed class PlaySplitView : IDisposable
    {
        const string ReadingClass = "play-split--reading";
        const string ChoosingClass = "play-split--choosing";
        const string DraggingClass = "play-split--dragging";
        const string CompactRowClass = "cards-row--compact";
        const string WrapRowClass = "cards-row--wrap";
        const string ColumnsClassPrefix = "cards-row--cols-";
        const string RowsClassPrefix = "cards-row--rows-";

        readonly VisualElement _split;
        readonly VisualElement _question;
        readonly VisualElement _divider;
        readonly VisualElement _cards;
        int _cardCount;
        int _pointerId = PointerId.invalidPointerId;

        /// <summary>How far below the question's bottom edge the divider was grabbed, so it stays under the pointer.</summary>
        float _grabOffset;

        public PlaySplitView(VisualElement split, VisualElement question, VisualElement divider, VisualElement cards)
        {
            _split = split ?? throw new ArgumentNullException(nameof(split));
            _question = question ?? throw new ArgumentNullException(nameof(question));
            _divider = divider ?? throw new ArgumentNullException(nameof(divider));
            _cards = cards ?? throw new ArgumentNullException(nameof(cards));

            _divider.RegisterCallback<PointerDownEvent>(OnPointerDown);
            _divider.RegisterCallback<PointerMoveEvent>(OnPointerMove);
            _divider.RegisterCallback<PointerUpEvent>(OnPointerUp);
            _divider.RegisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
            Apply(PlayFocus.Question);
        }

        /// <summary>The side that has the room.</summary>
        public PlayFocus Focus { get; private set; }

        /// <summary>True while the cards are one row of small cards (the question has the room).</summary>
        public bool CardsCompact => Focus == PlayFocus.Question;

        /// <summary>The room moved to the other side, by a click, a key or a drag.</summary>
        public event Action<PlayFocus> FocusChanged;

        /// <summary>Gives the room to <paramref name="focus"/>'s side at its preset share; a dragged share goes.</summary>
        public void SetFocus(PlayFocus focus)
        {
            ClearDraggedShare();
            if (focus == Focus)
                return;
            Apply(focus);
            FocusChanged?.Invoke(focus);
        }

        /// <summary>Gives the room to the other side (Tab).</summary>
        public void Toggle() => SetFocus(Focus == PlayFocus.Question ? PlayFocus.Cards : PlayFocus.Question);

        /// <summary>Lays the cards out for <paramref name="count"/> answers (how many columns and rows they wrap into).</summary>
        public void SetCardCount(int count)
        {
            _cardCount = Math.Max(0, count);
            ApplyGrid();
        }

        public void Dispose()
        {
            _divider.UnregisterCallback<PointerDownEvent>(OnPointerDown);
            _divider.UnregisterCallback<PointerMoveEvent>(OnPointerMove);
            _divider.UnregisterCallback<PointerUpEvent>(OnPointerUp);
            _divider.UnregisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
        }

        void Apply(PlayFocus focus)
        {
            Focus = focus;
            _split.EnableInClassList(ReadingClass, focus == PlayFocus.Question);
            _split.EnableInClassList(ChoosingClass, focus == PlayFocus.Cards);
            ApplyGrid();
        }

        void ApplyGrid()
        {
            var compact = CardsCompact;
            _cards.EnableInClassList(CompactRowClass, compact);
            _cards.EnableInClassList(WrapRowClass, !compact);
            var columns = PlaySplit.Columns(_cardCount);
            var rows = PlaySplit.Rows(_cardCount);
            for (var n = 1; n <= Question.MaxAnswers; n++)
            {
                _cards.EnableInClassList(ColumnsClassPrefix + n, !compact && n == columns);
                _cards.EnableInClassList(RowsClassPrefix + n, !compact && n == rows);
            }
        }

        // ---------- dragging the divider ----------

        void OnPointerDown(PointerDownEvent evt)
        {
            if (evt.button != 0 || _pointerId != PointerId.invalidPointerId)
                return;
            // A double click puts the split back on its side's preset.
            if (evt.clickCount >= 2)
            {
                ClearDraggedShare();
                evt.StopPropagation();
                return;
            }
            _pointerId = evt.pointerId;
            _grabOffset = evt.position.y - _question.worldBound.yMax;
            _divider.CapturePointer(evt.pointerId);
            _split.AddToClassList(DraggingClass);
            evt.StopPropagation();
        }

        void OnPointerMove(PointerMoveEvent evt)
        {
            if (evt.pointerId != _pointerId || !_divider.HasPointerCapture(evt.pointerId))
                return;
            var share = ShareAt(evt.position);
            SetShare(share);
            var focus = PlaySplit.FocusOf(share);
            if (focus != Focus)
            {
                Apply(focus);
                FocusChanged?.Invoke(focus);
            }
            evt.StopPropagation();
        }

        void OnPointerUp(PointerUpEvent evt)
        {
            if (evt.pointerId != _pointerId)
                return;
            var snap = PlaySplit.SnapOf(ShareAt(evt.position));
            EndDrag();
            if (snap is { } focus)
                SetFocus(focus);
            evt.StopPropagation();
        }

        void OnCaptureOut(PointerCaptureOutEvent evt) => EndDrag();

        void EndDrag()
        {
            if (_pointerId != PointerId.invalidPointerId && _divider.HasPointerCapture(_pointerId))
                _divider.ReleasePointer(_pointerId);
            _pointerId = PointerId.invalidPointerId;
            _split.RemoveFromClassList(DraggingClass);
        }

        /// <summary>
        /// The question's share with its bottom edge where the pointer puts it. The share is of the height the two sides
        /// grow into: not the split's, which also holds the divider and the cards' margins, and not their padding and
        /// borders, which each side keeps before it grows (a basis of 0 still has them).
        /// </summary>
        float ShareAt(Vector2 panelPosition)
        {
            var questionFixed = FixedHeight(_question);
            var free = _question.layout.height + _cards.layout.height - questionFixed - FixedHeight(_cards);
            return PlaySplit.ShareAt(panelPosition.y - _grabOffset, _question.worldBound.yMin + questionFixed, free);
        }

        static float FixedHeight(VisualElement element)
        {
            var style = element.resolvedStyle;
            return style.paddingTop + style.paddingBottom + style.borderTopWidth + style.borderBottomWidth;
        }

        /// <summary>The question's share of the height as dragged: both sides' flex-grow (their basis is 0).</summary>
        void SetShare(float questionShare)
        {
            _question.style.flexGrow = questionShare;
            _cards.style.flexGrow = 1f - questionShare;
        }

        void ClearDraggedShare()
        {
            _question.style.flexGrow = StyleKeyword.Null;
            _cards.style.flexGrow = StyleKeyword.Null;
        }
    }
}
