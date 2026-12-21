using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam
{
    /// <summary>
    /// Where a story walk stands: the station being played (a problem key) and its chapter, the station's index and
    /// the walk's number of stations, and the stations already played. Keys and counts only.
    /// </summary>
    public sealed class StoryPlace
    {
        public StoryPlace(string chapter, string station, int step, int steps, IReadOnlyList<string> walked)
        {
            Chapter = chapter ?? string.Empty;
            Station = station ?? string.Empty;
            Step = step;
            Steps = steps;
            Walked = walked ?? Array.Empty<string>();
        }

        public string Chapter { get; }

        /// <summary>The current station's key; empty once every station is played.</summary>
        public string Station { get; }

        public int Step { get; }
        public int Steps { get; }
        public IReadOnlyList<string> Walked { get; }

        /// <summary>Writes it into a save.</summary>
        public void WriteTo(BoardProgress progress)
        {
            progress.storyChapter = Chapter;
            progress.storyStation = Station;
            progress.storyStep = Step;
            progress.storySteps = Steps;
            progress.storyWalked = Walked.ToArray();
        }

        /// <summary>The place a save holds, or null for one with no walk (a free board, or a save from before).</summary>
        public static StoryPlace From(BoardProgress progress)
        {
            if (progress == null || progress.storySteps <= 0)
                return null;
            return new StoryPlace(progress.storyChapter, progress.storyStation, progress.storyStep,
                progress.storySteps, progress.storyWalked);
        }
    }

    /// <summary>
    /// What the capability map marks of a story walk (pure): the problem box of the station being played, and those
    /// of the stations already played. Only problems on the map count; a station the map hasn't got is skipped.
    /// Problem keys and titles already show on the map, so this names no fix.
    /// </summary>
    public sealed class MapStoryMark
    {
        public static readonly MapStoryMark None = new MapStoryMark(string.Empty, Array.Empty<string>(), 0, 0);

        MapStoryMark(string station, IReadOnlyCollection<string> walked, int step, int steps)
        {
            Station = station;
            Walked = new HashSet<string>(walked);
            Step = step;
            Steps = steps;
        }

        /// <summary>The current station's problem key; empty when the map hasn't got it or the walk is played.</summary>
        public string Station { get; }

        /// <summary>The played stations' problem keys on the map, the current one left out.</summary>
        public IReadOnlyCollection<string> Walked { get; }

        public int Step { get; }
        public int Steps { get; }

        public bool IsEmpty => string.IsNullOrEmpty(Station) && Walked.Count == 0;

        public bool IsStation(string problemKey) => !string.IsNullOrEmpty(problemKey) && problemKey == Station;

        public bool IsWalked(string problemKey) => problemKey != null && Walked.Contains(problemKey);

        /// <summary>The marks of <paramref name="place"/> on <paramref name="map"/>; <see cref="None"/> without either.</summary>
        public static MapStoryMark From(StoryPlace place, CapabilityMap map)
        {
            if (place == null || map == null)
                return None;
            var onMap = new HashSet<string>(map.Domains.SelectMany(d => d.Capabilities).SelectMany(c => c.Problems)
                .Select(p => p.Key));
            var station = onMap.Contains(place.Station) ? place.Station : string.Empty;
            // A problem walked in an earlier chapter and played again now is the station, not walked.
            var walked = place.Walked.Where(k => k != null && onMap.Contains(k) && k != place.Station).Distinct()
                .ToArray();
            return new MapStoryMark(station, walked, place.Step, place.Steps);
        }
    }
}
