using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam
{
    /// <summary>
    /// A question-shape pattern ("Near twin", "Version trap"…), as the card shows it before answering: the shape of
    /// the question, never its fix. The backend's classifier labelled it with the key in view, but what it found per
    /// question (which options, why) is key and never reaches the game; only this key, title, icon and a summary
    /// that is the same for every question of the shape.
    /// </summary>
    [Serializable]
    public sealed class PatternRef
    {
        /// <summary>The vault tag's prefix: a pattern is <c>pattern/&lt;key&gt;</c> there.</summary>
        public const string TagPrefix = "pattern/";

        /// <summary>The most a question shows (the bank's most is 4).</summary>
        public const int MaxShown = 4;

        /// <summary>Kebab-case, without <see cref="TagPrefix"/>: <c>near-twin</c>.</summary>
        public string Key { get; set; }

        public string Title { get; set; }

        /// <summary>Icon key; null when the backend sends none (the icon then falls back to the default).</summary>
        public string Icon { get; set; }

        /// <summary>One generic line on the shape; empty from a backend without it.</summary>
        public string Summary { get; set; } = string.Empty;

        /// <summary>A title made from a key, for a pattern the backend sent without one: "near-twin" → "Near twin".</summary>
        public static string TitleFromKey(string key)
        {
            var words = (key ?? string.Empty).Replace('/', ' ').Replace('-', ' ').Trim();
            return words.Length == 0 ? string.Empty : char.ToUpperInvariant(words[0]) + words.Substring(1);
        }

        /// <summary>
        /// Every pattern on the given questions, once each, with how many of them have it, in the order first met
        /// (each card lists its patterns in the backend's display order).
        /// </summary>
        public static IReadOnlyList<(PatternRef Pattern, int Count)> CountOn(IEnumerable<Question> questions)
        {
            var counts = new Dictionary<string, int>();
            var firsts = new List<PatternRef>();
            foreach (var question in questions ?? Enumerable.Empty<Question>())
            foreach (var pattern in question?.Patterns ?? Array.Empty<PatternRef>())
            {
                if (counts.TryGetValue(pattern.Key, out var count))
                    counts[pattern.Key] = count + 1;
                else
                {
                    counts[pattern.Key] = 1;
                    firsts.Add(pattern);
                }
            }
            return firsts.Select(pattern => (pattern, counts[pattern.Key])).ToArray();
        }
    }
}
