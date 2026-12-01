using System;
using UnityEngine;

namespace ExamCards.UI
{
    /// <summary>How large the reading text is. Each step is a class on the screen that redefines the --fs-* variables.</summary>
    enum FontStep
    {
        Normal = 0,
        Large = 1,
        ExtraLarge = 2,
    }

    /// <summary>The player's font size, kept in <see cref="PlayerPrefs"/> like the server address.</summary>
    static class FontScaleStore
    {
        public const string PrefsKey = "examcards.fontStep";

        public static FontStep Load()
        {
            try
            {
                return Parse(PlayerPrefs.GetInt(PrefsKey, 0));
            }
            catch (Exception)
            {
                return FontStep.Normal;
            }
        }

        public static void Save(FontStep step)
        {
            try
            {
                PlayerPrefs.SetInt(PrefsKey, (int)step);
                PlayerPrefs.Save();
            }
            catch (Exception)
            {
                // The size still applies for this session.
            }
        }

        /// <summary>A stored number that is no step reads as Normal.</summary>
        public static FontStep Parse(int value) =>
            Enum.IsDefined(typeof(FontStep), value) ? (FontStep)value : FontStep.Normal;

        /// <summary>The USS class that sets the step's sizes; none for Normal.</summary>
        public static string ClassFor(FontStep step) => step switch
        {
            FontStep.Large => "font--large",
            FontStep.ExtraLarge => "font--xlarge",
            _ => null,
        };
    }
}
