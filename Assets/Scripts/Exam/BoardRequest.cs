using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam
{
    /// <summary>What a board's questions have in common.</summary>
    public enum BoardFilter
    {
        /// <summary>Any playable question.</summary>
        All,

        /// <summary>The questions a problem of the vault lists (a problem key).</summary>
        Problem,

        /// <summary>One story chapter (a scenario key).</summary>
        Chapter,

        /// <summary>One learning objective (an objective key).</summary>
        Objective,

        /// <summary>One exam section (its exact name).</summary>
        Section,

        /// <summary>One vault tag.</summary>
        Tag,

        // Saved boards keep the filter as its number: new filters go at the end.

        /// <summary>
        /// The questions of any of several problems (their keys, comma-separated in <see cref="BoardRequest.Value"/>),
        /// as picked on the capability map. One problem is <see cref="Problem"/>.
        /// </summary>
        Problems,

        /// <summary>The questions of a capability-map domain's problems (a domain key; not the exam's "Domain N").</summary>
        Domain,
    }

    /// <summary>How a board's questions are played.</summary>
    public enum BoardMode
    {
        /// <summary>One answer: right or wrong, and the whole key.</summary>
        Classic,

        /// <summary>
        /// After a wrong answer the player keeps trying cards; the key shows once the question is solved or given up.
        /// Only the first answer scores.
        /// </summary>
        Explore,
    }

    /// <summary>Which exam a board's questions come from (the backend's <c>kind</c>).</summary>
    public enum ExamKind
    {
        /// <summary>Claude Certified Architect: questions with a scenario paragraph and a story chapter.</summary>
        Architect,

        /// <summary>Claude Certified Developer: bare stems without a chapter, some with five answers.</summary>
        Developer,
    }

    /// <summary>The wire keys and names of <see cref="ExamKind"/>.</summary>
    public static class ExamKinds
    {
        public static string Key(ExamKind kind) => kind == ExamKind.Developer ? "developer" : "architect";

        public static string Label(ExamKind kind) => kind == ExamKind.Developer ? "Developer" : "Architect";

        /// <summary>The kind a key names; anything else (empty, unknown) is <see cref="ExamKind.Architect"/>.</summary>
        public static ExamKind Parse(string key) =>
            string.Equals(key?.Trim(), "developer", StringComparison.OrdinalIgnoreCase)
                ? ExamKind.Developer
                : ExamKind.Architect;
    }

    /// <summary>
    /// Which questions a new board gets, how many, and how they are played. A <see cref="IsFreeflow"/> request is
    /// the third game: no board, each question found with search (either exam) until the player ends the game.
    /// </summary>
    [Serializable]
    public sealed class BoardRequest
    {
        /// <summary>A <see cref="Count"/> that asks for every matching question (up to <see cref="BoardRun.MaxQuestions"/>).</summary>
        public const int AllQuestions = 0;

        public BoardRequest(BoardFilter filter, string value, int count, string title = null,
            BoardMode mode = BoardMode.Classic, ExamKind kind = ExamKind.Architect, bool freeflow = false,
            bool newOnly = false, bool story = false, string domain = null)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count));
            Filter = filter;
            Value = filter switch
            {
                BoardFilter.All => string.Empty,
                // Each key once, in the order given, so the same pick makes the same request.
                BoardFilter.Problems => string.Join(KeySeparator.ToString(), SplitKeys(value)),
                _ => value?.Trim() ?? string.Empty,
            };
            if (filter != BoardFilter.All && Value.Length == 0)
                throw new ArgumentException($"A {filter} board needs a value.", nameof(value));
            Count = count;
            Title = string.IsNullOrWhiteSpace(title) ? Value : title.Trim();
            Mode = mode;
            Kind = kind;
            IsFreeflow = freeflow;
            // Freeflow has no board to fill: the player picks each question.
            NewOnly = newOnly && !freeflow;
            // A story walk needs questions that have a place in the story: a chapter's, or problems'.
            IsStory = story && !freeflow && CanWalk(filter);
            // Only a story walk narrows the domain to the problems; elsewhere the backend adds them to all of it.
            Domain = IsStory && filter is (BoardFilter.Problem or BoardFilter.Problems)
                ? domain?.Trim() ?? string.Empty
                : string.Empty;
            if (freeflow && (filter != BoardFilter.All || count != AllQuestions))
                throw new ArgumentException("A freeflow game has no filter or count.", nameof(freeflow));
        }

        public BoardFilter Filter { get; }

        /// <summary>
        /// The key (or section name) to filter by; the problem keys joined by <see cref="KeySeparator"/> for
        /// <see cref="BoardFilter.Problems"/>; empty for <see cref="BoardFilter.All"/>.
        /// </summary>
        public string Value { get; }

        /// <summary>Joins the keys of a <see cref="BoardFilter.Problems"/> request; problem keys are kebab-case.</summary>
        public const char KeySeparator = ',';

        /// <summary>
        /// The problem keys a request names: <see cref="BoardFilter.Problems"/>' keys, a <see cref="BoardFilter.Problem"/>
        /// request's one; none for other filters.
        /// </summary>
        public IReadOnlyList<string> ProblemKeys => Filter switch
        {
            BoardFilter.Problems => SplitKeys(Value),
            BoardFilter.Problem => new[] { Value },
            _ => Array.Empty<string>(),
        };

        static string[] SplitKeys(string value) =>
            (value ?? string.Empty).Split(KeySeparator).Select(key => key.Trim()).Where(key => key.Length > 0)
                .Distinct(StringComparer.Ordinal).ToArray();

        /// <summary>How many crates; <see cref="AllQuestions"/> for every matching question.</summary>
        public int Count { get; }

        /// <summary>What to call the value on screen (a problem's title, a chapter's…).</summary>
        public string Title { get; }

        public BoardMode Mode { get; }

        /// <summary>The exam the board's questions come from.</summary>
        public ExamKind Kind { get; }

        /// <summary>
        /// The freeflow game: no crates; the player plays the search results they choose, from either exam, until
        /// they end it. <see cref="Filter"/> is All, <see cref="Count"/> <see cref="AllQuestions"/>, and
        /// <see cref="Kind"/> means nothing.
        /// </summary>
        public bool IsFreeflow { get; }

        /// <summary>
        /// Only questions the player hasn't learned (see <see cref="ILearnedQuestions"/>); false for freeflow.
        /// </summary>
        public bool NewOnly { get; }

        /// <summary>
        /// A story walk: the crates come in story order (chapters in play order, each along its route) and open
        /// station by station (<see cref="StoryWalk"/>); otherwise every crate is open. Only for the filters
        /// <see cref="CanWalk"/> allows; false for freeflow.
        /// </summary>
        public bool IsStory { get; }

        /// <summary>
        /// The capability-map domain all the problems of a story board belong to, so the board can play that part of
        /// the domain's campaign. Only for <see cref="BoardFilter.Problem"/> and <see cref="BoardFilter.Problems"/>;
        /// empty for a free board, problems of several domains, or when it isn't known.
        /// </summary>
        public string Domain { get; }

        /// <summary>True for the filters whose questions a story walk can order: a chapter, problems, a map domain.</summary>
        public static bool CanWalk(BoardFilter filter) =>
            filter is BoardFilter.Chapter or BoardFilter.Problem or BoardFilter.Problems or BoardFilter.Domain;

        public const string StoryLabel = "Story";

        /// <summary>The path a board that can walk takes before the player has chosen one: the story walk.</summary>
        public const bool StoryByDefault = true;

        public const string FreeLabel = "Free";

        /// <summary>The questions a board is filled up to: <see cref="Count"/>, or the board's maximum for all.</summary>
        public int Target => Count == AllQuestions ? BoardRun.MaxQuestions : Math.Min(Count, BoardRun.MaxQuestions);

        public static BoardRequest All(int count = AllQuestions, BoardMode mode = BoardMode.Classic,
            ExamKind kind = ExamKind.Architect, bool newOnly = false) =>
            new BoardRequest(BoardFilter.All, null, count, null, mode, kind, newOnly: newOnly);

        /// <summary>The freeflow game (see <see cref="IsFreeflow"/>).</summary>
        public static BoardRequest Freeflow(BoardMode mode = BoardMode.Classic) =>
            new BoardRequest(BoardFilter.All, null, AllQuestions, null, mode, ExamKind.Architect, freeflow: true);

        /// <summary>The same questions, another count; a freeflow request has none and stays as it is.</summary>
        public BoardRequest WithCount(int count) =>
            IsFreeflow ? this : new BoardRequest(Filter, Value, count, Title, Mode, Kind, newOnly: NewOnly, story: IsStory,
                domain: Domain);

        /// <summary>The board's name for the header: "All questions", "Problem: …".</summary>
        public string Describe()
        {
            var questions = IsFreeflow ? FreeflowLabel
                : Filter == BoardFilter.All ? "All questions" : $"{Label(Filter)}: {Title}";
            // The architect exam is the default and isn't named; freeflow plays both.
            if (Kind == ExamKind.Developer && !IsFreeflow)
                questions = $"{ExamKinds.Label(Kind)} \u00b7 {questions}";
            if (NewOnly)
                questions = $"{questions} \u00b7 {NewOnlyLabel}";
            if (IsStory)
                questions = $"{questions} \u00b7 {StoryLabel}";
            return Mode == BoardMode.Explore ? $"{questions} \u00b7 Exploration" : questions;
        }

        public const string FreeflowLabel = "Freeflow";

        public const string NewOnlyLabel = "New only";

        public static string ModeLabel(BoardMode mode) => mode == BoardMode.Explore ? "Exploration" : "Classic";

        public static string Label(BoardFilter filter) => filter switch
        {
            BoardFilter.All => "All",
            BoardFilter.Problem => "Problem",
            BoardFilter.Chapter => "Chapter",
            BoardFilter.Objective => "Objective",
            BoardFilter.Section => "Section",
            BoardFilter.Tag => "Tag",
            BoardFilter.Problems => "Problems",
            BoardFilter.Domain => "Domain",
            _ => filter.ToString(),
        };

        /// <summary>A line to keep the request between launches; see <see cref="TryParse"/>.</summary>
        public string Serialize() =>
            string.Join("\u001f", (int)Filter, Count, Value, Title, (int)Mode, (int)Kind, IsFreeflow ? 1 : 0,
                NewOnly ? 1 : 0, IsStory ? 1 : 0) + (Domain.Length > 0 ? "\u001f" + Domain : string.Empty);

        /// <returns>The request <paramref name="text"/> holds, or null when it doesn't hold a valid one.</returns>
        public static BoardRequest TryParse(string text)
        {
            if (string.IsNullOrEmpty(text))
                return null;
            var parts = text.Split('\u001f');
            // Four parts: saved before boards had a mode, so a classic one. Five: before they had an exam, so an
            // architect one. Six: before the freeflow game, so a board. Seven: before "new only", so every question.
            // Eight: before story walks, so a free board. A tenth part is there only for a board with a Domain.
            // The Problems and Domain filters came with no part of their own: an older line never has them.
            if (parts.Length is not (4 or 5 or 6 or 7 or 8 or 9 or 10) || !int.TryParse(parts[0], out var filter)
                || !int.TryParse(parts[1], out var count) || !Enum.IsDefined(typeof(BoardFilter), filter) || count < 0)
                return null;
            var mode = (int)BoardMode.Classic;
            if (parts.Length >= 5 && (!int.TryParse(parts[4], out mode) || !Enum.IsDefined(typeof(BoardMode), mode)))
                return null;
            var kind = (int)ExamKind.Architect;
            if (parts.Length >= 6 && (!int.TryParse(parts[5], out kind) || !Enum.IsDefined(typeof(ExamKind), kind)))
                return null;
            var freeflow = 0;
            if (parts.Length >= 7 && (!int.TryParse(parts[6], out freeflow) || freeflow is not (0 or 1)))
                return null;
            var newOnly = 0;
            if (parts.Length >= 8 && (!int.TryParse(parts[7], out newOnly) || newOnly is not (0 or 1)))
                return null;
            var story = 0;
            if (parts.Length >= 9 && (!int.TryParse(parts[8], out story) || story is not (0 or 1)))
                return null;
            try
            {
                return new BoardRequest((BoardFilter)filter, parts[2], count, parts[3], (BoardMode)mode,
                    (ExamKind)kind, freeflow == 1, newOnly == 1, story == 1,
                    parts.Length == 10 ? parts[9] : null);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }

    /// <summary>One value a board can be filtered by, with how many playable questions have it.</summary>
    public sealed class BoardOption
    {
        /// <param name="order">A problem's place in the vault's list; -1 for other filters.</param>
        /// <param name="colour">A problem's colour slot; -1 for other filters, or when the backend sends none.</param>
        /// <param name="domain">The capability-map domain that has a problem; empty for other filters.</param>
        public BoardOption(BoardFilter filter, string value, string title, int count, string detail = null,
            int order = -1, int colour = -1, string domain = null)
        {
            Filter = filter;
            Value = value ?? string.Empty;
            Title = string.IsNullOrWhiteSpace(title) ? Value : title.Trim();
            Count = count;
            Detail = detail ?? string.Empty;
            Order = order;
            Colour = colour;
            Domain = domain ?? string.Empty;
        }

        public BoardFilter Filter { get; }
        public string Value { get; }
        public string Title { get; }

        /// <summary>Playable questions with this value; -1 when the backend doesn't count them.</summary>
        public int Count { get; }

        /// <summary>A second line, such as an objective's section; empty when there is none.</summary>
        public string Detail { get; }

        /// <summary>A problem's place in the vault's list; -1 for other filters.</summary>
        public int Order { get; }

        /// <summary>A problem's permanent colour slot (see <see cref="ProblemRef.Colour"/>); -1 when there is none.</summary>
        public int Colour { get; }

        /// <summary>
        /// The capability-map domain that has a problem, for its part of the domain's campaign; empty for other
        /// filters, or when the backend sends none.
        /// </summary>
        public string Domain { get; }

        public BoardRequest ToRequest(int count, BoardMode mode = BoardMode.Classic,
            ExamKind kind = ExamKind.Architect, bool newOnly = false, bool story = false) =>
            new BoardRequest(Filter, Value, count, Title, mode, kind, newOnly: newOnly, story: story,
                domain: Domain);
    }

    /// <summary>Everything a board can be filtered by, per filter, in the backend's order.</summary>
    public sealed class BoardOptions
    {
        readonly Dictionary<BoardFilter, IReadOnlyList<BoardOption>> _byFilter;

        /// <param name="unavailable">Filters whose list couldn't be loaded (not ones the backend has no list for).</param>
        public BoardOptions(IEnumerable<BoardOption> options, int total = -1,
            IEnumerable<BoardFilter> unavailable = null)
        {
            _byFilter = (options ?? Enumerable.Empty<BoardOption>())
                .Where(option => option != null && option.Filter != BoardFilter.All && option.Value.Length > 0)
                .GroupBy(option => option.Filter)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<BoardOption>)group.ToArray());
            Total = total;
            Unavailable = (unavailable ?? Enumerable.Empty<BoardFilter>()).Distinct().ToArray();
        }

        /// <summary>Every playable question; -1 when unknown.</summary>
        public int Total { get; }

        /// <summary>
        /// Filters whose list failed to load (a timeout, a server error), so their empty list isn't the server's
        /// answer. Options with any are worth loading again.
        /// </summary>
        public IReadOnlyList<BoardFilter> Unavailable { get; }

        /// <summary>True when every list loaded (or the backend has none for it).</summary>
        public bool IsComplete => Unavailable.Count == 0;

        public bool IsUnavailable(BoardFilter filter) => Unavailable.Contains(filter);

        public IReadOnlyList<BoardOption> For(BoardFilter filter) =>
            _byFilter.TryGetValue(filter, out var options) ? options : Array.Empty<BoardOption>();
    }
}
