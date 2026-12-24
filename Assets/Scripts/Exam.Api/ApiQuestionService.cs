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
    /// With a player id (<see cref="PlayerIdStore"/>) the backend marks the questions the player learns, and "new
    /// only" boards and counts leave them out (<see cref="ILearnedQuestions"/>); without one nothing is learned.
    /// </summary>
    public sealed class ApiQuestionService : IQuestionService, IQuestionSearch, IRoundResumer, ILearnedQuestions, IQuestionFlags, IStorySource,
        ICapabilityMapSource, IRoundSaveSync
    {
        /// <summary>The API version the game speaks; a breaking backend change moves to a new prefix.</summary>
        public const string Prefix = "/v2";

        /// <summary>Seconds before the one retry of a transient failure (no response, 5xx).</summary>
        public const float DefaultRetryDelaySeconds = 0.5f;

        readonly GameApiClient _client;
        readonly int _questionCount;
        readonly int _searchLimit;
        readonly string _playerId;
        readonly LearnedSearchMarks _searchMarks = new LearnedSearchMarks();

        /// <param name="playerId">The device's player id; null or invalid for none.</param>
        /// <exception cref="ArgumentException">The base URL is not an absolute http(s) URL.</exception>
        public ApiQuestionService(string baseUrl, int questionCount, int timeoutSeconds, IHttpTransport transport = null,
            int searchLimit = ExamApiSettings.DefaultSearchLimit, float retryDelaySeconds = DefaultRetryDelaySeconds,
            string playerId = null)
        {
            _playerId = PlayerIdStore.IsValid(playerId) ? playerId : string.Empty;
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
                    hasMore: state.remaining > 0, nextBatch: state.batch_count,
                    secretIds: GameQuestionMapper.ToSecretIds(state.secret_ids, questions),
                    revealCharges: Math.Max(0, state.reveal_remaining),
                    walk: GameQuestionMapper.ToWalk(state.walk, questions),
                    campaign: GameQuestionMapper.ToCampaign(state.campaign));
                return new ResumedRound(round, reviews, eliminated, state.correct_streak, picks,
                    GameQuestionMapper.ToRevealed(state, questions));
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
                settings.QuestionCount, settings.TimeoutSeconds, null, settings.SearchLimit,
                playerId: PlayerIdStore.GetOrCreate());
        }

        /// <exception cref="NoQuestionsException">No playable question matches.</exception>
        /// <exception cref="ApiException">The request failed.</exception>
        /// <exception cref="FormatException">The round is inconsistent.</exception>
        public Task<IExamRound> StartRoundAsync(CancellationToken cancellationToken = default) =>
            StartRoundAsync(new GameRoundRequestDto { count = _questionCount, player_id = _playerId, guide = true }, _questionCount,
                cancellationToken);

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
            // The player id goes with every round, freeflow too: it is what marks a question learned.
            if (board.IsFreeflow)
                return StartRoundAsync(new GameRoundRequestDto
                {
                    count = 1, empty = true, player_id = _playerId, guide = true,
                }, 1, cancellationToken);
            var count = Mathf.Clamp(board.Target, 1, ExamApiSettings.MaxQuestionCount);
            var request = new GameRoundRequestDto
            {
                count = count,
                kind = ExamKinds.Key(board.Kind),
                player_id = _playerId,
                new_only = board.NewOnly && _playerId.Length > 0,
                // The secret crates are counted for the whole board, not the first request.
                board_size = Math.Min(board.Target, BoardRun.MaxQuestions),
                // What is going on and what to know, shown before answering, which hints at the answer.
                guide = true,
            };
            switch (board.Filter)
            {
                // One problem goes in the old field, which every backend knows.
                case BoardFilter.Problem: request.problem = board.Value; break;
                case BoardFilter.Problems: request.problems = board.ProblemKeys.ToArray(); break;
                case BoardFilter.Domain: request.domain = board.Value; break;
                case BoardFilter.Chapter: request.scenario = board.Value; break;
                case BoardFilter.Objective: request.objective = board.Value; break;
                case BoardFilter.Section: request.section = board.Value; break;
                case BoardFilter.Tag: request.tag = board.Value; break;
            }
            if (board.IsStory)
            {
                // Station by station along the story: the backend orders the round and names each card's station.
                request.ordered = true;
                request.walk = "route";
                // A domain may have a campaign, played whole or, with problems of it too, only their part; the
                // backend plays the plain walk when it has none. Never send problems with a domain without
                // `campaign`: they would add to the domain instead of narrowing it.
                if (board.Domain.Length > 0)
                    request.domain = board.Domain;
                request.campaign = request.domain.Length > 0;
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
                hasMore: round.total > questions.Count,
                // Not filtered against the first batch: a story walk's secrets can come in later ones.
                secretIds: GameQuestionMapper.ToSecretIds(round.secret_ids),
                walk: GameQuestionMapper.ToWalk(round.walk, questions),
                campaign: GameQuestionMapper.ToCampaign(round.campaign));
        }

        /// <summary>
        /// The problems, chapters, objectives, sections and tags a board can be filtered by. The five lists are
        /// requested at once and not retried, so an unreachable server fails within one timeout. A 404 (an older
        /// backend without the route) leaves that list empty; any other failure leaves it empty and names its
        /// filter in <see cref="BoardOptions.Unavailable"/>, so the screen can load the options again later.
        /// </summary>
        /// <exception cref="ApiException">Every request failed.</exception>
        /// <exception cref="FormatException">Every request failed, one with a bad body.</exception>
        public async Task<BoardOptions> GetBoardOptionsAsync(ExamKind kind, bool newOnly = false,
            CancellationToken cancellationToken = default)
        {
            var query = OptionsQuery(kind, newOnly ? _playerId : null);
            var problemsTask = Get<GameProblemListDto>("problems", query, cancellationToken);
            var storyTask = Get<GameStoryDto>("story", query, cancellationToken);
            var objectivesTask = Get<GameObjectiveListDto>("objectives", query, cancellationToken);
            var sectionsTask = Get<GameSectionListDto>("sections", query, cancellationToken);
            var tagsTask = Get<GameTagListDto>("tags", query, cancellationToken);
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

        /// <summary>
        /// The capability map with <c>GET /v2/game/capability-map</c>, counted like the board options. Reading changes
        /// nothing, so a transient failure is retried; a 404 (an older backend without the route) is an empty map.
        /// </summary>
        /// <exception cref="ApiException">The request failed.</exception>
        /// <exception cref="FormatException">The reply is not the expected JSON.</exception>
        public async Task<CapabilityMap> GetCapabilityMapAsync(ExamKind kind, bool newOnly = false,
            CancellationToken cancellationToken = default)
        {
            var url = Prefix + "/game/capability-map?" + OptionsQuery(kind, newOnly ? _playerId : null);
            try
            {
                var dto = await _client.GetAsync<GameCapabilityMapDto>(url, cancellationToken);
                return GameQuestionMapper.ToCapabilityMap(dto);
            }
            catch (ApiException e) when (e.StatusCode == 404)
            {
                return CapabilityMap.Empty;
            }
        }

        /// <summary>
        /// The story's chapters with <c>GET /v2/game/story</c>, for a story walk's lines. Reading changes nothing, so a
        /// transient failure is retried; a 404 (an older backend) is an empty catalog.
        /// </summary>
        /// <exception cref="ApiException">The request failed.</exception>
        public async Task<StoryCatalog> GetStoryAsync(ExamKind kind, CancellationToken cancellationToken = default)
        {
            try
            {
                var dto = await _client.GetAsync<GameStoryDto>(Prefix + "/game/story?" + OptionsQuery(kind),
                    cancellationToken);
                return GameQuestionMapper.ToStoryCatalog(dto);
            }
            catch (ApiException e) when (e.StatusCode == 404)
            {
                return StoryCatalog.Empty;
            }
        }

        /// <summary>One list of <see cref="GetBoardOptionsAsync"/>: its value, or why it has none.</summary>
        async Task<(T Value, Exception Error)> Get<T>(string path, string query, CancellationToken cancellationToken)
            where T : class
        {
            try
            {
                var url = Prefix + "/game/" + path + "?" + query;
                return (await _client.GetAsync<T>(url, cancellationToken, retry: false), null);
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                return (null, e);
            }
        }

        /// <summary>
        /// The query string of the option lists: <c>assessment_type</c>, <c>kind</c> and <c>max_answers</c>, so the
        /// counts match what a round of the exam serves (every assessment type, multi-select included, and no
        /// question with more answers than the game lays out); with a player, "new only" counts.
        /// </summary>
        internal static string OptionsQuery(ExamKind kind, string newOnlyPlayer = null)
        {
            var query = "assessment_type=" + GameAssessment.Any + "&kind=" + ExamKinds.Key(kind)
                + "&max_answers=" + Question.MaxAnswers;
            if (!string.IsNullOrEmpty(newOnlyPlayer))
                query += "&player_id=" + Uri.EscapeDataString(newOnlyPlayer) + "&new_only=true";
            return query;
        }

        /// <exception cref="ArgumentException">The text is too short.</exception>
        /// <exception cref="ApiException">The request failed.</exception>
        /// <exception cref="FormatException">The response is inconsistent.</exception>
        public async Task<IReadOnlyList<Question>> SearchAsync(string text, CancellationToken cancellationToken = default)
        {
            text = QuestionSearchText.Normalize(text)
                ?? throw new ArgumentException($"Search for at least {IQuestionSearch.MinTextLength} characters.", nameof(text));
            // A body, not a query string: a pasted question can be too long for a URL. Searching changes nothing,
            // so a transient failure is retried.
            var request = new GameSearchRequestDto { q = text, limit = _searchLimit, player_id = _playerId };
            var list = await _client.PostAsync<GameCardListDto>(Prefix + "/search/game-questions", request,
                true, cancellationToken);
            var results = GameQuestionMapper.ToSearchResults(list);
            _searchMarks.Replace(list?.learned_ids);
            return results;
        }

        // ---------- board saves kept on the server ----------

        public bool CanSyncSaves => _playerId.Length > 0;

        /// <summary><c>PUT /v2/game/rounds/{round_id}/device</c>; nothing without a player.</summary>
        /// <exception cref="ApiException">The request failed (404 <c>round_not_found</c> for a round gone).</exception>
        public async Task SaveAsync(string roundId, string progressJson, CancellationToken cancellationToken = default)
        {
            if (!CanSyncSaves || string.IsNullOrEmpty(roundId) || string.IsNullOrEmpty(progressJson))
                return;
            await _client.PutAsync<GameRoundSaveResultDto>(RoundPath(roundId) + "/device",
                new GameRoundSaveRequestDto { progress = progressJson }, cancellationToken);
        }

        /// <summary><c>DELETE /v2/game/rounds/{round_id}/device</c>; a round the server no longer has is fine.</summary>
        /// <exception cref="ApiException">The request failed.</exception>
        public async Task ForgetAsync(string roundId, CancellationToken cancellationToken = default)
        {
            if (!CanSyncSaves || string.IsNullOrEmpty(roundId))
                return;
            try
            {
                await _client.DeleteAsync(RoundPath(roundId) + "/device", cancellationToken);
            }
            catch (ApiException e) when (e.Code == ApiErrorCodes.RoundNotFound)
            {
                // Gone already (expired): nothing left to list.
            }
        }

        /// <summary><c>GET /v2/game/players/{player_id}/rounds</c>: the saves, most recently saved first.</summary>
        /// <exception cref="ApiException">The request failed.</exception>
        /// <exception cref="FormatException">The reply is not the expected JSON.</exception>
        public async Task<IReadOnlyList<string>> LoadSavesAsync(CancellationToken cancellationToken = default)
        {
            if (!CanSyncSaves)
                return Array.Empty<string>();
            var path = Prefix + "/game/players/" + Uri.EscapeDataString(_playerId) + "/rounds?limit="
                + BoardProgressStore.MaxSaves;
            var list = await _client.GetAsync<GameSavedRoundListDto>(path, cancellationToken);
            return (list?.items ?? Array.Empty<GameSavedRoundDto>())
                .Where(item => item != null && !string.IsNullOrEmpty(item.progress))
                .Select(item => item.progress)
                .ToList();
        }

        // ---------- marks on a question's texts ----------

        /// <summary>The longest note the server takes.</summary>
        public const int MaxFlagNote = 500;

        public bool CanFlag => _playerId.Length > 0;

        /// <summary><c>PUT /v2/game/questions/{question_id}/flag</c>.</summary>
        /// <exception cref="InvalidOperationException">The service has no player id.</exception>
        /// <exception cref="ApiException">The request failed; an older backend without the route is a plain 404.</exception>
        public async Task FlagAsync(string questionId, FlagState state, string note,
            CancellationToken cancellationToken = default)
        {
            if (!CanFlag)
                throw new InvalidOperationException("Marking a question needs a player id.");
            note = note?.Trim() ?? string.Empty;
            if (note.Length > MaxFlagNote)
                note = note.Substring(0, MaxFlagNote);
            await _client.PutAsync<GameFlagDto>(
                Prefix + "/game/questions/" + Uri.EscapeDataString(questionId) + "/flag",
                new GameFlagRequestDto
                {
                    player_id = _playerId,
                    state = state == FlagState.NeedsUpdate ? "needs_update" : "needs_review",
                    note = note,
                }, cancellationToken);
        }

        // ---------- learned questions ----------

        string LearnedPath => Prefix + "/game/players/" + Uri.EscapeDataString(_playerId) + "/learned";

        /// <exception cref="InvalidOperationException">The service has no player id.</exception>
        /// <exception cref="ApiException">The request failed (an older backend without the route is a 404).</exception>
        public async Task<LearnedCounts> GetCountsAsync(CancellationToken cancellationToken = default)
        {
            RequirePlayer();
            var counts = await _client.GetAsync<GameLearnedDto>(LearnedPath, cancellationToken);
            return ToCounts(counts);
        }

        /// <exception cref="InvalidOperationException">The service has no player id.</exception>
        /// <exception cref="ApiException">The request failed.</exception>
        public async Task<LearnedCounts> ResetAsync(ExamKind? kind, CancellationToken cancellationToken = default)
        {
            RequirePlayer();
            var body = new GameLearnedResetRequestDto { kind = kind == null ? string.Empty : ExamKinds.Key(kind.Value) };
            // Forgetting twice forgets the same, so a transient failure is retried.
            var counts = await _client.PostAsync<GameLearnedDto>(LearnedPath + "/reset", body, true, cancellationToken);
            _searchMarks.Clear();
            return ToCounts(counts);
        }

        public bool CanLearn => _playerId.Length > 0;

        public bool IsLearned(string questionId) => _searchMarks.Contains(questionId);

        void RequirePlayer()
        {
            if (_playerId.Length == 0)
                throw new InvalidOperationException("No player id: nothing is learned.");
        }

        static LearnedCounts ToCounts(GameLearnedDto dto) =>
            dto == null ? throw new FormatException("No learned counts.") : new LearnedCounts(dto.architect, dto.developer);
    }
}
