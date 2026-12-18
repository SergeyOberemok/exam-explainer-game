using System;
using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// Writes exam text into a label with its keywords bold (<see cref="HighlightMarkup"/>). The only way a label
    /// showing exam data gets rich text: every run is inside <c>&lt;noparse&gt;</c>, so the text stays literal. Without a
    /// keyword in it the label shows the plain text with rich text off, as before.
    /// </summary>
    public static class HighlightText
    {
        /// <summary>Plain text, rich text off: what the label shows when it isn't exam text with keywords.</summary>
        public static void SetPlain(Label label, string text) =>
            Set(label, text, Array.Empty<HighlightSpan>());

        /// <param name="style">
        /// <see cref="HighlightStyle.Mark"/> for a label whose USS makes it bold already, where bold wouldn't show.
        /// </param>
        public static void Set(Label label, string text, IReadOnlyList<string> phrases,
            HighlightStyle style = HighlightStyle.Bold) =>
            Set(label, text, Spans(text, phrases), style: style);

        /// <param name="visibleLength">How much of the text shows: a typewriter's progress.</param>
        public static void Set(Label label, string text, IReadOnlyList<HighlightSpan> spans,
            int visibleLength = int.MaxValue, HighlightStyle style = HighlightStyle.Bold)
        {
            text ??= string.Empty;
            if (spans == null || spans.Count == 0)
            {
                label.enableRichText = false;
                label.text = visibleLength >= text.Length ? text : text.Substring(0, Math.Max(0, visibleLength));
                return;
            }
            label.enableRichText = true;
            label.text = HighlightMarkup.Build(text, spans, visibleLength, style);
        }

        /// <returns>Where <paramref name="phrases"/> occur in <paramref name="text"/>; none without phrases.</returns>
        public static IReadOnlyList<HighlightSpan> Spans(string text, IReadOnlyList<string> phrases) =>
            phrases == null || phrases.Count == 0
                ? Array.Empty<HighlightSpan>()
                : HighlightSpans.Find(text, phrases);
    }
}
