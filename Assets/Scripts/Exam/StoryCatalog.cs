using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ExamCards.Exam
{
    /// <summary>One chapter of the story (<c>GET /v2/game/story</c>): its title, district and opening and closing lines.</summary>
    public sealed class StoryChapter
    {
        public StoryChapter(string key, string title, string district = null, string intro = null, string outro = null)
        {
            Key = key ?? string.Empty;
            Title = string.IsNullOrWhiteSpace(title) ? Key : title.Trim();
            District = district?.Trim() ?? string.Empty;
            Intro = intro?.Trim() ?? string.Empty;
            Outro = outro?.Trim() ?? string.Empty;
        }

        public string Key { get; }
        public string Title { get; }
        public string District { get; }
        public string Intro { get; }
        public string Outro { get; }
    }

    /// <summary>The story's chapters by key, for a story walk's lines. Key-free: written before any question.</summary>
    public sealed class StoryCatalog
    {
        public static readonly StoryCatalog Empty = new StoryCatalog(null);

        readonly Dictionary<string, StoryChapter> _chapters;

        /// <param name="intro">The main story's opening: the company and the player's place in it.</param>
        public StoryCatalog(IEnumerable<StoryChapter> chapters, string intro = null)
        {
            Intro = intro?.Trim() ?? string.Empty;
            _chapters = new Dictionary<string, StoryChapter>(StringComparer.Ordinal);
            foreach (var chapter in chapters ?? Enumerable.Empty<StoryChapter>())
            {
                if (chapter != null && chapter.Key.Length > 0 && !_chapters.ContainsKey(chapter.Key))
                    _chapters.Add(chapter.Key, chapter);
            }
        }

        public int Count => _chapters.Count;

        /// <summary>The main story's opening line, told once as a walk begins; empty when the server has none.</summary>
        public string Intro { get; }

        /// <summary>The chapter of a key, or null when the catalog doesn't have it.</summary>
        public StoryChapter Chapter(string key) =>
            key != null && _chapters.TryGetValue(key, out var chapter) ? chapter : null;
    }

    /// <summary>A question service that can tell the story (the API's and the mock's).</summary>
    public interface IStorySource
    {
        /// <summary>The chapters of one exam's story.</summary>
        Task<StoryCatalog> GetStoryAsync(ExamKind kind, CancellationToken cancellationToken = default);
    }

    /// <summary>What the board says as a story walk opens a station (pure, tested in <c>StoryWalkTests</c>).</summary>
    public static class StoryLines
    {
        /// <summary>
        /// The line for a step that has just opened: entering a chapter, the previous chapter's closing line, the new
        /// chapter's title and opening line, then the station; otherwise the station and its place in the chapter. The
        /// walk's first step starts with the main story's opening.
        /// </summary>
        public static string Opened(StoryWalk walk, int step, StoryCatalog catalog)
        {
            if (walk == null || step < 0 || step >= walk.StepCount)
                return null;
            catalog ??= StoryCatalog.Empty;
            var current = walk.Steps[step];
            var (position, count) = walk.PlaceInChapter(step);
            var station = StationLine(current, position, count);
            if (!walk.IsChapterStart(step))
                return "Unsealed · " + station;

            var text = new StringBuilder();
            if (step > 0)
            {
                var outro = catalog.Chapter(walk.Steps[step - 1].Chapter)?.Outro;
                if (!string.IsNullOrEmpty(outro))
                    text.Append(outro).Append('\n');
            }
            else if (catalog.Intro.Length > 0)
            {
                text.Append(catalog.Intro).Append('\n');
            }
            var chapter = catalog.Chapter(current.Chapter);
            text.Append("Chapter: ").Append(ChapterTitle(current.Chapter, catalog));
            if (!string.IsNullOrEmpty(chapter?.Intro))
                text.Append(" \u2014 ").Append(chapter.Intro);
            text.Append('\n').Append(station);
            return text.ToString();
        }

        /// <summary>"Station 2/5: Output the code cannot parse", or the station alone when its chapter has one.</summary>
        public static string StationLine(WalkStep step, int position, int count)
        {
            var title = StationTitle(step);
            return count > 1 ? $"Station {position}/{count}: {title}" : $"Station: {title}";
        }

        static string StationTitle(WalkStep step) =>
            step.StationTitle.Length > 0 ? step.StationTitle : "Questions in no problem";

        /// <summary>The chapter's title from the catalog; its key, readable, when the catalog lacks it; "Off the story" without one.</summary>
        public static string ChapterTitle(string key, StoryCatalog catalog)
        {
            if (string.IsNullOrEmpty(key))
                return "Off the story";
            var title = catalog?.Chapter(key)?.Title;
            if (!string.IsNullOrEmpty(title))
                return title;
            var words = key.Replace('-', ' ');
            return char.ToUpperInvariant(words[0]) + words.Substring(1);
        }

        /// <summary>The header's line for the walk: "Read the Paperwork · Station 2/5", or null without a station in play.</summary>
        public static string Progress(StoryWalk walk, int step, StoryCatalog catalog)
        {
            if (walk == null || step < 0 || step >= walk.StepCount)
                return null;
            var (position, count) = walk.PlaceInChapter(step);
            return $"{ChapterTitle(walk.Steps[step].Chapter, catalog)} \u00b7 Station {position}/{count}";
        }

        /// <summary>What a click on a sealed crate says.</summary>
        public static string Sealed(WalkStep current) =>
            current == null ? "Sealed." : $"Sealed \u00b7 finish \u201c{StationTitle(current)}\u201d first.";
    }
}
