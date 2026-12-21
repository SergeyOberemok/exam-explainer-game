using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam
{
    /// <summary>
    /// Where a question of a story walk stands, as the backend's route walk placed it (<c>walk</c> on a round, its
    /// batches and its state): its chapter (a scenario key, empty for none) and the station (a problem key) it is
    /// walked under, with the station's title.
    /// </summary>
    public sealed class WalkPlace
    {
        public WalkPlace(string chapter, string station, string stationTitle = null)
        {
            Chapter = chapter?.Trim() ?? string.Empty;
            Station = station?.Trim() ?? string.Empty;
            StationTitle = string.IsNullOrWhiteSpace(stationTitle) ? Station : stationTitle.Trim();
        }

        public string Chapter { get; }
        public string Station { get; }
        public string StationTitle { get; }
    }

    /// <summary>One station of a story walk: consecutive crates of one problem in one chapter.</summary>
    public sealed class WalkStep
    {
        public WalkStep(int index, string chapter, string station, string stationTitle, int first, int count)
        {
            Index = index;
            Chapter = chapter ?? string.Empty;
            Station = station ?? string.Empty;
            StationTitle = string.IsNullOrWhiteSpace(stationTitle) ? Station : stationTitle;
            First = first;
            Count = count;
        }

        /// <summary>The step's place in the walk, from 0.</summary>
        public int Index { get; }

        /// <summary>The chapter's scenario key; empty for questions without a chapter.</summary>
        public string Chapter { get; }

        /// <summary>The problem key; empty for questions in no problem.</summary>
        public string Station { get; }

        /// <summary>The problem's title (its key when the backend sent none); empty without a problem.</summary>
        public string StationTitle { get; }

        /// <summary>The board index of the step's first crate.</summary>
        public int First { get; }

        /// <summary>How many crates the step has.</summary>
        public int Count { get; }

        public bool Contains(int crate) => crate >= First && crate < First + Count;
    }

    /// <summary>
    /// A story walk over a board: the crates in story order, grouped into stations (<see cref="WalkStep"/>). Only the
    /// current station and those before it are open; a later one is sealed until every crate of the current one is
    /// settled (scored, and in exploration solved or given up). Pure: what is settled comes from the caller.
    /// </summary>
    public sealed class StoryWalk
    {
        readonly int[] _stepOf;

        StoryWalk(IReadOnlyList<WalkStep> steps, int[] stepOf)
        {
            Steps = steps;
            _stepOf = stepOf;
        }

        public IReadOnlyList<WalkStep> Steps { get; }

        public int StepCount => Steps.Count;

        /// <summary>
        /// The walk of <paramref name="questions"/>, in board order. Each question goes under the place
        /// <paramref name="places"/> gives it, or else (an older backend, the mock) its chapter and main problem.
        /// Consecutive questions of the same chapter and station make one step.
        /// </summary>
        public static StoryWalk Build(IReadOnlyList<Question> questions, IReadOnlyDictionary<string, WalkPlace> places)
        {
            if (questions == null)
                throw new ArgumentNullException(nameof(questions));
            var steps = new List<WalkStep>();
            var stepOf = new int[questions.Count];
            var start = 0;
            (string Chapter, string Station, string Title) current = default;
            for (var i = 0; i <= questions.Count; i++)
            {
                var place = i < questions.Count ? PlaceOf(questions[i], places) : default;
                var sameStep = i > start && i < questions.Count
                    && place.Chapter == current.Chapter && place.Station == current.Station;
                if (sameStep)
                    continue;
                if (i > start)
                {
                    steps.Add(new WalkStep(steps.Count, current.Chapter, current.Station, current.Title, start,
                        i - start));
                    for (var j = start; j < i; j++)
                        stepOf[j] = steps.Count - 1;
                }
                start = i;
                current = place;
            }
            return new StoryWalk(steps, stepOf);
        }

        static (string Chapter, string Station, string Title) PlaceOf(Question question,
            IReadOnlyDictionary<string, WalkPlace> places)
        {
            if (places != null && places.TryGetValue(question.Id, out var place) && place != null)
                return (place.Chapter, place.Station, place.StationTitle);
            var main = question.MainProblem;
            return (question.Scenario ?? string.Empty, main?.Key ?? string.Empty, main?.Title ?? string.Empty);
        }

        /// <summary>The step a crate belongs to.</summary>
        public int StepOf(int crate) => _stepOf[crate];

        /// <summary>
        /// The first step with a crate not settled yet: the one being played. <see cref="StepCount"/> when every
        /// crate is settled.
        /// </summary>
        public int CurrentStep(Func<int, bool> isSettled)
        {
            if (isSettled == null)
                throw new ArgumentNullException(nameof(isSettled));
            foreach (var step in Steps)
            {
                for (var crate = step.First; crate < step.First + step.Count; crate++)
                {
                    if (!isSettled(crate))
                        return step.Index;
                }
            }
            return StepCount;
        }

        /// <summary>True for a crate of a station after the current one.</summary>
        public bool IsSealed(int crate, int currentStep) => StepOf(crate) > currentStep;

        /// <summary>True when a step opens a chapter: the walk's first step, or one whose chapter differs from the one before.</summary>
        public bool IsChapterStart(int step) =>
            step >= 0 && step < StepCount && (step == 0 || Steps[step].Chapter != Steps[step - 1].Chapter);

        /// <summary>True when a step closes a chapter: the walk's last step, or one whose chapter differs from the next.</summary>
        public bool IsChapterEnd(int step) =>
            step >= 0 && step < StepCount && (step == StepCount - 1 || Steps[step].Chapter != Steps[step + 1].Chapter);

        /// <summary>The steps of one chapter's part of the walk, for "station k of n".</summary>
        public (int Position, int Count) PlaceInChapter(int step)
        {
            if (step < 0 || step >= StepCount)
                return (0, 0);
            var chapter = Steps[step].Chapter;
            var first = step;
            while (first > 0 && Steps[first - 1].Chapter == chapter)
                first--;
            var last = step;
            while (last < StepCount - 1 && Steps[last + 1].Chapter == chapter)
                last++;
            return (step - first + 1, last - first + 1);
        }

        /// <summary>How many chapters the walk passes through.</summary>
        public int ChapterCount => Steps.Where((_, i) => IsChapterStart(i)).Count();
    }
}
