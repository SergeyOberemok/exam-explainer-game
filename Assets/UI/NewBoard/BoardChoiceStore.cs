using ExamCards.Exam;
using UnityEngine;

namespace ExamCards.UI
{
    /// <summary>The last board the player chose, kept in <see cref="PlayerPrefs"/> so the next launch starts it again.</summary>
    static class BoardChoiceStore
    {
        const string Key = "examcards.board";

        // The questions chips' last choice, kept apart: a freeflow game, which has none, mustn't forget it.
        const string NewOnlyKey = "examcards.newOnly";

        // Free or story path, kept apart like the questions chips: a board that can't walk mustn't forget it.
        const string StoryKey = "examcards.story";

        /// <returns>The saved request, or null when none is saved (or it no longer reads).</returns>
        public static BoardRequest Load() => BoardRequest.TryParse(PlayerPrefs.GetString(Key, string.Empty));

        public static void Save(BoardRequest request)
        {
            if (request == null)
                PlayerPrefs.DeleteKey(Key);
            else
                PlayerPrefs.SetString(Key, request.Serialize());
            if (request is { IsFreeflow: false })
                PlayerPrefs.SetInt(NewOnlyKey, request.NewOnly ? 1 : 0);
            if (request is { IsFreeflow: false } && BoardRequest.CanWalk(request.Filter))
                PlayerPrefs.SetInt(StoryKey, request.IsStory ? 1 : 0);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// Whether the player last chose only new questions for a board; from before the key, the saved board's
        /// choice.
        /// </summary>
        public static bool LoadNewOnly() =>
            PlayerPrefs.HasKey(NewOnlyKey) ? PlayerPrefs.GetInt(NewOnlyKey, 0) == 1 : Load()?.NewOnly ?? false;

        /// <summary>Whether the player last chose the story path for a board that can walk one.</summary>
        /// <remarks>Before any choice, <see cref="BoardRequest.StoryByDefault"/>.</remarks>
        public static bool LoadStory() =>
            PlayerPrefs.HasKey(StoryKey) ? PlayerPrefs.GetInt(StoryKey, 0) == 1 : BoardRequest.StoryByDefault;
    }
}
