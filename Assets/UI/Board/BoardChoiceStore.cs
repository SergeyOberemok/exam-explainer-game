using ExamCards.Exam;
using UnityEngine;

namespace ExamCards.UI
{
    /// <summary>The last board the player chose, kept in <see cref="PlayerPrefs"/> so the next launch starts it again.</summary>
    static class BoardChoiceStore
    {
        const string Key = "examcards.board";

        /// <returns>The saved request, or null when none is saved (or it no longer reads).</returns>
        public static BoardRequest Load() => BoardRequest.TryParse(PlayerPrefs.GetString(Key, string.Empty));

        public static void Save(BoardRequest request)
        {
            if (request == null)
                PlayerPrefs.DeleteKey(Key);
            else
                PlayerPrefs.SetString(Key, request.Serialize());
            PlayerPrefs.Save();
        }
    }
}
