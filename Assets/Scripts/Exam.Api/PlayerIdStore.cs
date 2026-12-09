using System;
using UnityEngine;

namespace ExamCards.Exam.Api
{
    /// <summary>
    /// The device's anonymous player id: made up on the first launch and kept in <see cref="PlayerPrefs"/>. The
    /// backend keeps the questions the player has learned under it (<see cref="ILearnedQuestions"/>). It names no
    /// one; each server keeps its own learned questions for it.
    /// </summary>
    public static class PlayerIdStore
    {
        public const string PrefsKey = "examcards.playerId";

        /// <summary>The saved id, or a new one saved now; null only when preferences can't be used at all.</summary>
        public static string GetOrCreate()
        {
            try
            {
                var saved = PlayerPrefs.GetString(PrefsKey, null);
                if (IsValid(saved))
                    return saved;
                var id = NewId();
                PlayerPrefs.SetString(PrefsKey, id);
                PlayerPrefs.Save();
                return id;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"No player id: {e.Message}. Nothing will be marked learned.");
                return null;
            }
        }

        /// <summary>A new random id: 32 hex digits.</summary>
        public static string NewId() => Guid.NewGuid().ToString("N");

        /// <summary>True for an id the backend takes: 16 to 64 letters, digits or hyphens.</summary>
        public static bool IsValid(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length < 16 || id.Length > 64)
                return false;
            foreach (var c in id)
                if (!(c is >= 'a' and <= 'z' || c is >= 'A' and <= 'Z' || c is >= '0' and <= '9' || c == '-'))
                    return false;
            return true;
        }
    }
}
