using System;

namespace ExamCards.Exam
{
    /// <summary>Which side of the question view has the room: the question being read, or the answer cards.</summary>
    public enum PlayFocus
    {
        /// <summary>The question takes most of the height; the cards are one row of small cards.</summary>
        Question,

        /// <summary>The cards take most of the height, wrapped into rows so each has room for its text.</summary>
        Cards,
    }

    /// <summary>
    /// The rules of the question view's split between the question and the answer cards (pure, so they are
    /// tested): how much of the height the focused side gets, how the cards wrap, and where a dragged divider
    /// lands.
    /// </summary>
    public static class PlaySplit
    {
        /// <summary>The share of the height the focused side gets.</summary>
        public const float FocusedShare = 0.75f;

        /// <summary>The least share either side keeps while the divider is dragged.</summary>
        public const float MinShare = 0.2f;

        /// <summary>A drag that ends this close to a preset snaps to it.</summary>
        public const float SnapDistance = 0.08f;

        /// <summary>The most cards in one row: up to four share it; more wrap into two rows (3+2, 3+3).</summary>
        public const int MaxSingleRow = 4;

        /// <summary>The question's share of the height for <paramref name="focus"/>.</summary>
        public static float QuestionShare(PlayFocus focus) => focus == PlayFocus.Question ? FocusedShare : 1f - FocusedShare;

        /// <summary>Cards per row when the cards have the room: all of them up to four, else half rounded up.</summary>
        public static int Columns(int cards) => cards <= MaxSingleRow ? Math.Max(1, cards) : (cards + 1) / 2;

        /// <summary>Rows the cards take when they have the room (1 or 2).</summary>
        public static int Rows(int cards)
        {
            var columns = Columns(cards);
            return Math.Max(1, (cards + columns - 1) / columns);
        }

        /// <summary>
        /// The question's share of the height with the divider at <paramref name="pointerY"/>, in a split that
        /// starts at <paramref name="top"/> and is <paramref name="height"/> tall; each side keeps at least
        /// <see cref="MinShare"/>.
        /// </summary>
        public static float ShareAt(float pointerY, float top, float height)
        {
            if (!(height > 0f))
                return QuestionShare(PlayFocus.Question);
            var share = (pointerY - top) / height;
            return Math.Clamp(share, MinShare, 1f - MinShare);
        }

        /// <summary>The side a question share gives the room to: the cards once the question has less than half.</summary>
        public static PlayFocus FocusOf(float questionShare) => questionShare < 0.5f ? PlayFocus.Cards : PlayFocus.Question;

        /// <returns>The preset a share is close enough to snap to, or null to keep the share as dragged.</returns>
        public static PlayFocus? SnapOf(float questionShare)
        {
            foreach (var focus in new[] { PlayFocus.Question, PlayFocus.Cards })
            {
                if (Math.Abs(questionShare - QuestionShare(focus)) <= SnapDistance)
                    return focus;
            }
            return null;
        }
    }
}
