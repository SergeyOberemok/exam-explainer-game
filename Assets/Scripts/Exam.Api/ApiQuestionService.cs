using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ExamCards.Exam.Api
{
    /// <summary>
    /// Starts rounds on the backend's <c>/v2/game</c> routes. One <c>POST /v2/game/rounds</c> brings the questions
    /// as composed cards, without the answer key; answers, 50/50 and later batches then go to that round. Search
    /// uses <c>POST /v2/search/game-questions</c>, which also leaves the key out.
    /// With the default transport, call it from the main thread (see <see cref="UnityWebRequestTransport"/>).
    /// </summary>
    public sealed class ApiQuestionService : IQuestionService, IQuestionSearch, IRoundResumer
    {
        /// <summary>The API version the game speaks; a breaking backend change moves to a new prefix.</summary>
        public const string Prefix = "/v2";

        /// <summary>Seconds before the one retry of a transient failure (no response, 5xx).</summary>
        public const float DefaultRetryDelaySeconds = 0.5f;

        readonly GameApiClient _client;
        readonly int _questionCount;
        readonly int _searchLimit;

        /// <exception cref="ArgumentException">The base URL is not an absolute http(s) URL.</exception>
        public ApiQuestionService(string baseUrl, int questionCount, int timeoutSeconds, IHttpTransport transport = null,
            int searchLimit = ExamApiSettings.DefaultSearchLimit, float retryDelaySeconds = DefaultRetryDelaySeconds)
        {
            if (!ExamApiSettings.TryValidateBaseUrl(baseUrl, out var error))
                throw new ArgumentException(error, nameof(baseUrl));

            _questionCount = Mathf.Clamp(questionCount, 1, ExamApiSettings.MaxQuestionCount);
            _searchLimit = Mathf.Clamp(searchLimit, 1, ExamApiSettings.MaxSearchLimit);
            Server = baseUrl.Trim().TrimEnd('/');
            _client = new GameApiClient(Server, Mathf.Max(1, timeoutSeconds),
                transport ?? new UnityWebRequestTransport(), retryDelaySeconds);
        }

        /// <summary>The backend's base URL, without a trailing slash.</summary>
        public string Server { get; }

        internal static string RoundPath(string roundId) => Prefix + "/game/rounds/" + Uri.EscapeDataString(roundId);

        /// <summary>
        /// Reads a round back with <c>GET /v2/game/rounds/{round_id}</c>; later batches continue where it was.
        /// </summary>
        /// <exception cref="RoundNotFoundException">The server has no such round (it expired, or never had it).</exception>
        /// <exception cref="ApiException">The request failed; an older backend without the route is a plain 404.</exception>
        /// <exception cref="FormatException">The reply is not the expected JSON (it may be another time).</exception>
        /// <exception cref="RoundUnreadableException">The round read back is inconsistent.</exception>
        public async Task<ResumedRound> ResumeRoundAsync(string roundId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(roundId))
                throw new ArgumentException("No round id.", nameof(roundId));
            GameRoundStateDto state;
            try
            {
                state = await _client.GetAsync<GameRoundStateDto>(RoundPath(roundId), cancellationToken);
            }
            catch (ApiException e) when (e.Code == ApiErrorCodes.RoundNotFound)
            {
                throw new RoundNotFoundException(e.Detail, e);
            }
            try
            {
                var (questions, reviews, eliminated, picks) = GameQuestionMapper.BuildRoundState(state, roundId);
                var round = new ApiExamRound(_client, roundId, questions, state.fifty_fifty_remaining, _questionCount,
                    hasMore: state.remaining > 0, nextBatch: state.batch_count);
                return new ResumedRound(round, reviews, eliminated, state.correct_streak, picks);
            }
            catch (FormatException e)
            {
                throw new RoundUnreadableException(e.Message, e);
            }
        }

        public ApiQuestionService(ExamApiSettings settings, IHttpTransport transport = null)
            : this(settings.BaseUrl, settings.QuestionCount, settings.TimeoutSeconds, transport, settings.SearchLimit)
        {
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            var settings = ExamApiSettings.Load();
            // Resolved on each call, so a URL the player saves on the device applies to the next round.
            QuestionServices.Factory = () => new ApiQuestionService(ApiEndpointStore.Resolve(settings),
                settings.QuestionCount, settings.TimeoutSeconds, null, settings.SearchLimit);
        }

        /// <exception cref="NoQuestionsException">No playable question matches.</exception>
        /// <exception cref="ApiException">The request failed.</exception>
        /// <exception cref="FormatException">The round is inconsistent.</exception>
        public Task<IExamRound> StartRoundAsync(CancellationToken cancellationToken = default) =>
            StartRoundAsync(new GameRoundRequestDto { count = _questionCount }, _questionCount, cancellationToken);

        /// <summary>
        /// A round of the board's questions. The first request and each later batch ask for as many as the board
        /// still needs, up to <see cref="ExamApiSettings.MaxQuestionCount"/>, since round routes are rate-limited.
        /// </summary>
        /// <exception cref="NoQuestionsException">No playable question matches.</exception>
        /// <exception cref="ApiException">The request failed.</exception>
        /// <exception cref="FormatException">The round is inconsistent.</exception>
        public Task<IExamRound> StartRoundAsync(BoardRequest board, CancellationToken cancellationToken = default)
        {
            if (board == null)
                throw new ArgumentNullException(nameof(board));
            // Freeflow: an empty round of either exam; the backend ignores the count.
            if (board.IsFreeflow)
                return StartRoundAsync(new GameRoundRequestDto { count = 1, empty = true }, 1, cancellationToken);
            var count = Mathf.Clamp(board.Target, 1, ExamApiSettings.MaxQuestionCount);
            var request = new GameRoundRequestDto { count = count, kind = ExamKinds.Key(board.Kind) };
            switch (board.Filter)
            {
                case BoardFilter.Problem: request.problem = board.Value; break;
                case BoardFilter.Chapter: request.scenario = board.Value; break;
                case BoardFilter.Objective: request.objective = board.Value; break;
                case BoardFilter.Section: request.section = board.Value; break;
                case BoardFilter.Tag: request.tag = board.Value; break;
            }
            return StartRoundAsync(request, count, cancellationToken);
        }

        async Task<IExamRound> StartRoundAsync(GameRoundRequestDto request, int batchSize,
            CancellationToken cancellationToken)
        {
            GameCardRoundDto round;
            try
            {
                // Not idempotent: a retry would start a second round, so a failure goes to the player's Retry.
                round = await _client.PostAsync<GameCardRoundDto>(Prefix + "/game/rounds", request, false, cancellationToken);
            }
            catch (ApiException e) when (e.Code == ApiErrorCodes.NoQuestions)
            {
                throw new NoQuestionsException(e.Detail, e);
            }
            var questions = GameQuestionMapper.BuildQuestions(round);
            // `total` counts every playable match, so more than the round holds means later batches can follow.
            return new ApiExamRound(_client, round.round_id, questions, round.fifty_fifty_charges, batchSize,
                hasMore: round.total > questions.Count);
        }

        /// <summary>
        /// The problems, chapters, objectives, sections and tags a board can be filtered by. The five lists are
        /// requested at once and not retried, so an unreachable server fails within one timeout. A 404 (an older
        /// backend without the route) leaves that list empty; any other failure leaves it empty and names its
        /// filter in <see cref="BoardOptions.Unavailable"/>, so the screen can load the options again later.
        /// </summary>
        /// <exception cref="ApiException">Every request failed.</exception>
        /// <exception cref="FormatException">Every request failed, one with a bad body.</exception>
        public async Task<BoardOptions> GetBoardOptionsAsync(ExamKind kind,
            CancellationToken cancellationToken = default)
        {
            var problemsTask = Get<GameProblemListDto>("problems", kind, cancellationToken);
            var storyTask = Get<GameStoryDto>("story", kind, cancellationToken);
            var objectivesTask = Get<GameObjectiveListDto>("objectives", kind, cancellationToken);
            var sectionsTask = Get<GameSectionListDto>("sections", kind, cancellationToken);
            var tagsTask = Get<GameTagListDto>("tags", kind, cancellationToken);
            await Task.WhenAll(problemsTask, storyTask, objectivesTask, sectionsTask, tagsTask);

            var results = new (BoardFilter Filter, Exception Error)[]
            {
                (BoardFilter.Problem, problemsTask.Result.Error),
                (BoardFilter.Chapter, storyTask.Result.Error),
                (BoardFilter.Objective, objectivesTask.Result.Error),
                (BoardFilter.Section, sectionsTask.Result.Error),
                (BoardFilter.Tag, tagsTask.Result.Error),
            };
            var errors = results.Where(r => r.Error != null).ToArray();
            if (errors.Length == results.Length)
                throw errors[0].Error;
            var unavailable = errors.Where(r => !(r.Error is ApiException { StatusCode: 404 })).Select(r => r.Filter);
            return GameQuestionMapper.ToBoardOptions(problemsTask.Result.Value, storyTask.Result.Value,
                objectivesTask.Result.Value, sectionsTask.Result.Value, tagsTask.Result.Value, unavailable);
        }

        /// <summary>One list of <see cref="GetBoardOptionsAsync"/>: its value, or why it has none.</summary>
        async Task<(T Value, Exception Error)> Get<T>(string path, ExamKind kind, CancellationToken cancellationToken)
            where T : class
        {
            try
            {
                // The counts match what a round of the exam serves: every assessment type, multi-select included,
                // and no question with more answers than the game lays out.
                var url = Prefix + "/game/" + path + "?" + OptionsQuery(kind);
                return (await _client.GetAsync<T>(url, cancellationToken, retry: false), null);
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                return (null, e);
            }
        }

        /// <summary>The query string of the option lists: <c>assessment_type</c>, <c>kind</c> and <c>max_answers</c>.</summary>
        internal static string OptionsQuery(ExamKind kind) =>
            "assessment_type=" + GameAssessment.Any + "&kind=" + ExamKinds.Key(kind) + "&max_answers=" + Question.MaxAnswers;

        /// <exception cref="ArgumentException">The text is too short.</exception>
        /// <exception cref="ApiException">The request failed.</exception>
        /// <exception cref="FormatException">The response is inconsistent.</exception>
        public async Task<IReadOnlyList<Question>> SearchAsync(string text, CancellationToken cancellationToken = default)
        {
            text = QuestionSearchText.Normalize(text)
                ?? throw new ArgumentException($"Search for at least {IQuestionSearch.MinTextLength} characters.", nameof(text));
            // A body, not a query string: a pasted question can be too long for a URL. Searching changes nothing,
            // so a transient failure is retried.
            var request = new GameSearchRequestDto { q = text, limit = _searchLimit };
            var list = await _client.PostAsync<GameCardListDto>(Prefix + "/search/game-questions", request,
                true, cancellationToken);
            return GameQuestionMapper.ToSearchResults(list);
        }
    }
}
