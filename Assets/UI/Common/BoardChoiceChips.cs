using System;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>The choices every way of starting a board offers: the new-board modal and the capability map's tray.</summary>
    static class BoardChoiceChips
    {
        /// <summary>CLASSIC / EXPLORATION (T).</summary>
        public static ChipGroup<BoardMode> Modes(VisualElement row, string chipClass, Action<BoardMode> chosen) =>
            new(row, chipClass, chosen,
                (BoardMode.Classic, BoardRequest.ModeLabel(BoardMode.Classic)),
                (BoardMode.Explore, BoardRequest.ModeLabel(BoardMode.Explore)));

        /// <summary>FREE / STORY (W); true is the story walk.</summary>
        public static ChipGroup<bool> Paths(VisualElement row, string chipClass, Action<bool> chosen) =>
            new(row, chipClass, chosen, (false, BoardRequest.FreeLabel), (true, BoardRequest.StoryLabel));

        /// <summary>ALL / NEW ONLY (L); true leaves out what the player learned.</summary>
        public static ChipGroup<bool> Questions(VisualElement row, string chipClass, Action<bool> chosen) =>
            new(row, chipClass, chosen, (false, "All"), (true, BoardRequest.NewOnlyLabel));

        public static BoardMode Other(BoardMode mode) =>
            mode == BoardMode.Classic ? BoardMode.Explore : BoardMode.Classic;
    }
}
