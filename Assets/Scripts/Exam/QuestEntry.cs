using System;
using System.Globalization;

namespace ExamCards.Exam
{
    /// <summary>
    /// One row of the Quests list: an unfinished game, described from what the device saved of it. Nothing here
    /// comes from the answer key, so the list can show it at any time.
    /// </summary>
    public sealed class QuestEntry
    {
        QuestEntry(string roundId, string title, string detail, bool isFreeflow)
        {
            RoundId = roundId;
            Title = title;
            Detail = detail;
            IsFreeflow = isFreeflow;
        }

        public string RoundId { get; }

        /// <summary>What the game holds, such as "Developer · Problem: Retries · Exploration".</summary>
        public string Title { get; }

        /// <summary>Crates or questions played, time and when it was last played.</summary>
        public string Detail { get; }

        public bool IsFreeflow { get; }

        /// <returns>The entry for a save, or null when it can't be read.</returns>
        public static QuestEntry From(BoardProgress saved, DateTime nowUtc)
        {
            if (saved == null || string.IsNullOrEmpty(saved.roundId) || BoardRequest.TryParse(saved.request) is not { } request)
                return null;

            var count = saved.questionIds?.Length ?? 0;
            var parts = new System.Collections.Generic.List<string>();
            if (request.IsFreeflow)
                parts.Add(count == 0 ? "No question played yet" : count == 1 ? "1 question played" : $"{count} questions played");
            else
                parts.Add(count == 1 ? "1 crate" : $"{count} crates");
            parts.Add(BoardClock.Format(saved.elapsedSeconds));
            var ago = Ago(saved.savedAtUtc, nowUtc);
            if (ago != null)
                parts.Add(ago);
            return new QuestEntry(saved.roundId, request.Describe(), string.Join(" · ", parts), request.IsFreeflow);
        }

        /// <summary>"just now", "5 min ago", "3 h ago", "2 days ago"; null without a time.</summary>
        public static string Ago(string savedAtUtc, DateTime nowUtc)
        {
            if (string.IsNullOrEmpty(savedAtUtc)
                || !DateTime.TryParse(savedAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at))
                return null;
            var span = nowUtc - at.ToUniversalTime();
            if (span < TimeSpan.FromMinutes(1))
                return "just now";
            if (span < TimeSpan.FromHours(1))
                return $"{(int)span.TotalMinutes} min ago";
            if (span < TimeSpan.FromDays(1))
                return $"{(int)span.TotalHours} h ago";
            var days = (int)span.TotalDays;
            return days == 1 ? "1 day ago" : $"{days} days ago";
        }
    }
}
