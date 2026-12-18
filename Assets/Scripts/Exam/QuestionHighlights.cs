using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ExamCards.Exam
{
    /// <summary>What a question's keywords may show.</summary>
    public enum HighlightScope
    {
        /// <summary>
        /// Before the round scored the question: only phrases shown outside the answer cards that occur in every card
        /// or in none, so they never point at the answer.
        /// </summary>
        Context,

        /// <summary>Once scored: every keyword, the answer side included. Part of the key.</summary>
        Full,
    }

    /// <summary>
    /// A question's keywords (<c>GET /v2/game/rounds/{id}/highlights/{question_id}</c>): plain phrases the game finds in
    /// the texts it shows (<see cref="HighlightSpans"/>) and makes bold.
    /// </summary>
    public sealed class QuestionHighlights
    {
        public QuestionHighlights(string questionId, IReadOnlyList<string> phrases, HighlightScope scope)
        {
            QuestionId = questionId ?? string.Empty;
            Phrases = phrases ?? Array.Empty<string>();
            Scope = scope;
        }

        /// <returns>No keywords for <paramref name="questionId"/> (a round or backend without them).</returns>
        public static QuestionHighlights Empty(string questionId) =>
            new QuestionHighlights(questionId, Array.Empty<string>(), HighlightScope.Context);

        public string QuestionId { get; }
        public IReadOnlyList<string> Phrases { get; }
        public HighlightScope Scope { get; }
        public bool IsEmpty => Phrases.Count == 0;
    }

    /// <summary>How a keyword stands out.</summary>
    public enum HighlightStyle
    {
        /// <summary>Bold: the default.</summary>
        Bold,

        /// <summary>A translucent gold overlay, for text that is bold already, where bold wouldn't show.</summary>
        Mark,
    }

    /// <summary>One match of a keyword in a text.</summary>
    public readonly struct HighlightSpan
    {
        public HighlightSpan(int start, int length)
        {
            Start = start;
            Length = length;
        }

        public int Start { get; }
        public int Length { get; }
        public int End => Start + Length;
    }

    /// <summary>
    /// Finds keywords in a text by the backend's rule (<c>api/text.py</c> <c>find_spans</c>): case-insensitive; a
    /// phrase's words match with any whitespace between them; a match starts and ends at a word boundary (no letter,
    /// digit or <c>_</c> just before or after it); longer phrases first, and a match overlapping one already taken is
    /// skipped.
    /// </summary>
    public static class HighlightSpans
    {
        static readonly Dictionary<string, Regex> Patterns = new Dictionary<string, Regex>();
        static readonly object PatternsLock = new object();

        /// <returns>The matches of <paramref name="phrases"/> in <paramref name="text"/>, in text order.</returns>
        public static IReadOnlyList<HighlightSpan> Find(string text, IEnumerable<string> phrases)
        {
            if (string.IsNullOrEmpty(text) || phrases == null)
                return Array.Empty<HighlightSpan>();
            var ordered = phrases
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(p => -p.Length)
                .ThenBy(p => p.ToLowerInvariant(), StringComparer.Ordinal)
                .ToList();
            if (ordered.Count == 0)
                return Array.Empty<HighlightSpan>();

            var taken = new List<HighlightSpan>();
            foreach (var phrase in ordered)
            {
                var pattern = PatternOf(phrase);
                if (pattern == null)
                    continue;
                for (var match = pattern.Match(text); match.Success; match = match.NextMatch())
                {
                    var span = new HighlightSpan(match.Index, match.Length);
                    if (span.Length == 0 || taken.Any(t => span.Start < t.End && t.Start < span.End))
                        continue;
                    taken.Add(span);
                }
            }
            taken.Sort((a, b) => a.Start.CompareTo(b.Start));
            return taken;
        }

        /// <returns>The pattern of one phrase by the rule, or null for a phrase without words.</returns>
        static Regex PatternOf(string phrase)
        {
            lock (PatternsLock)
            {
                if (Patterns.TryGetValue(phrase, out var cached))
                    return cached;
                var words = phrase.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                Regex pattern = null;
                if (words.Length > 0)
                {
                    var body = string.Join(@"\s+", words.Select(Regex.Escape));
                    pattern = new Regex($@"(?<!\w){body}(?!\w)",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                }
                // A board shows a few hundred questions of a dozen phrases each: the cache stays small.
                if (Patterns.Count > 4096)
                    Patterns.Clear();
                Patterns[phrase] = pattern;
                return pattern;
            }
        }
    }

    /// <summary>
    /// A text as UI Toolkit rich text with its keywords bold (or marked). The text itself stays literal, tags and all:
    /// every run is inside <c>&lt;noparse&gt;</c>, so exam text such as <c>&lt;example&gt;</c> shows as written.
    /// </summary>
    public static class HighlightMarkup
    {
        const string NoParse = "<noparse>";
        const string EndNoParse = "</noparse>";

        /// <summary>The overlay of <see cref="HighlightStyle.Mark"/>: the palette's gold, translucent so the text shows.</summary>
        public const string MarkColor = "#FDBE5080";

        /// <param name="visibleLength">
        /// How many characters of the text show (a typewriter's progress); the markup stays balanced wherever it cuts.
        /// </param>
        public static string Build(string text, IReadOnlyList<HighlightSpan> spans, int visibleLength = int.MaxValue,
            HighlightStyle style = HighlightStyle.Bold)
        {
            var (open, close) = style == HighlightStyle.Mark ? ($"<mark={MarkColor}>", "</mark>") : ("<b>", "</b>");
            if (string.IsNullOrEmpty(text))
                return string.Empty;
            var visible = Math.Max(0, Math.Min(visibleLength, text.Length));
            var builder = new StringBuilder(visible + 64);
            var position = 0;
            foreach (var span in spans ?? Array.Empty<HighlightSpan>())
            {
                if (span.Start < position || span.Start >= visible)
                    continue;
                Append(builder, text, position, span.Start, null, null);
                var end = Math.Min(span.End, visible);
                Append(builder, text, span.Start, end, open, close);
                position = end;
            }
            Append(builder, text, position, visible, null, null);
            return builder.ToString();
        }

        static void Append(StringBuilder builder, string text, int start, int end, string open, string close)
        {
            if (end <= start)
                return;
            builder.Append(open);
            builder.Append(NoParse);
            AppendLiteral(builder, text, start, end);
            builder.Append(EndNoParse);
            builder.Append(close);
        }

        /// <summary>
        /// The text between <paramref name="start"/> and <paramref name="end"/>, with any literal <c>&lt;/noparse&gt;</c>
        /// broken after its <c>&lt;</c> (the block is closed and reopened there), so it can't end the block early.
        /// </summary>
        static void AppendLiteral(StringBuilder builder, string text, int start, int end)
        {
            var at = start;
            while (at < end)
            {
                var found = text.IndexOf(EndNoParse, at, end - at, StringComparison.OrdinalIgnoreCase);
                if (found < 0)
                {
                    builder.Append(text, at, end - at);
                    return;
                }
                builder.Append(text, at, found + 1 - at);
                builder.Append(EndNoParse).Append(NoParse);
                at = found + 1;
            }
        }
    }
}
