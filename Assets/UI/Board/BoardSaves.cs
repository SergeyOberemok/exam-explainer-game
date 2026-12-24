using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExamCards.Exam;
using ExamCards.Exam.Api;

namespace ExamCards.UI
{
    /// <summary>
    /// The games kept on this device, and the one being played among them: which round it is and how it was on screen
    /// (<see cref="BoardProgress"/>), so a game survives the app being closed. The server's round holds the answers;
    /// a server that keeps saves gets a copy, for a reinstall.
    /// </summary>
    sealed class BoardSaves
    {
        readonly GameContext _game;
        readonly BoardProgressStore _store;
        readonly BoardLoader _loader;

        SaveUploader _uploader;

        /// <summary>The question service <see cref="_uploader"/> sends to.</summary>
        IQuestionService _uploaderService;

        // The crates to save: the loaded run's, or a resumed save's, which also names those the server left out.
        string[] _questionIds;
        string _server;

        public BoardSaves(GameContext game, BoardProgressStore store)
        {
            _game = game;
            _store = store;
            _loader = new BoardLoader(store);
        }

        /// <summary>The loaded game's request, as saved with it; null without one.</summary>
        public BoardRequest Request { get; private set; }

        /// <summary>The shape the board was laid out for (width / height); 0 until it is.</summary>
        public float AreaAspect { get; set; }

        /// <summary>The games worth resuming (<see cref="BoardLoader.IsResumable"/>), most recently played first.</summary>
        public IReadOnlyList<BoardProgress> Resumable() => _store.LoadAll().Where(BoardLoader.IsResumable).ToList();

        /// <summary>A saved game, not the one on screen, is half-played.</summary>
        public bool HasOtherUnsettled() => _store.LoadAll().Any(saved => !saved.done && saved.roundId != _game.Run?.RoundId);

        /// <summary>
        /// Where the newest story walk of an exam stands: the loaded board's, else the newest resumable save's. Null
        /// when neither is a story walk.
        /// </summary>
        public StoryPlace StoryPlaceOf(ExamKind kind)
        {
            var run = _game.Run;
            if (run is { IsStory: true } && !_game.IsFinished && Request?.Kind == kind)
                return run.StoryPlace;
            if (run != null)
                return null;
            var walk = Resumable().FirstOrDefault(saved =>
                BoardRequest.TryParse(saved.request) is { IsStory: true } request && request.Kind == kind);
            return walk == null ? null : StoryPlace.From(walk);
        }

        /// <summary>The next load starts a new board instead of resuming a save.</summary>
        public void ChooseNewBoard() =>
            _loader.ChooseNewBoard((_game.Service as IRoundResumer)?.Server ?? GameContext.ServerUrl);

        /// <summary>The next load resumes this game; the newest without an id.</summary>
        public void ChooseSaved(string roundId = null) => _loader.ResumeSaved(roundId);

        /// <summary>The saved game chosen, resumed, or a new one of <paramref name="request"/>.</summary>
        public Task<BoardLoad> LoadAsync(BoardRequest request, Action<BoardRequest> resuming, Action startingOver,
            CancellationToken token) =>
            _loader.LoadAsync(_game.EnsureService(), request, resuming, startingOver, token);

        /// <summary>A loaded game shows: from now on it is the one saved.</summary>
        /// <param name="saved">What was saved of it, when it was resumed.</param>
        public void Track(BoardRun run, BoardRequest request, BoardProgress saved)
        {
            Request = request;
            // A question missing today (its card couldn't be composed, or it is held) keeps its place for later.
            _questionIds = saved?.questionIds ?? run.Questions.Select(question => question.Id).ToArray();
            _server = (_game.Service as IRoundResumer)?.Server;
            AreaAspect = saved?.areaAspect ?? 0f;
            _loader.BoardShown();
        }

        /// <summary>
        /// Saves the game on screen. Does nothing while none is loaded, so a save still waiting to be resumed is never
        /// overwritten. A finished board or an ended freeflow game isn't resumed, so its save goes.
        /// </summary>
        /// <param name="openQuestionId">The question on screen, or null on the board.</param>
        public void Save(int seconds, string openQuestionId)
        {
            var run = _game.Run;
            if (run == null || string.IsNullOrEmpty(run.RoundId))
                return;
            if (_game.IsFinished)
            {
                DeleteCurrent();
                return;
            }
            var progress = new BoardProgress
            {
                roundId = run.RoundId,
                server = _server,
                request = Request.Serialize(),
                // Freeflow's questions are the ones played so far, which grow as it goes.
                questionIds = run.IsFreeflow ? run.Questions.Select(question => question.Id).ToArray() : _questionIds,
                elapsedSeconds = seconds,
                areaAspect = AreaAspect,
                tries = run.SavedTries(),
                done = run.IsSettled,
                settledOrder = run.SavedSettledOrder(),
                trail = run.SavedTrail(),
                openQuestionId = openQuestionId ?? string.Empty,
            };
            // Where a story walk stands, for the capability map.
            run.StoryPlace?.WriteTo(progress);
            _store.Save(progress);
            // The server's copy is what a reinstalled game resumes from.
            if (IsOnCurrentServer(_server))
                Uploader()?.Save(progress);
        }

        public void Delete(string roundId) => Delete(roundId, _store.Load(roundId)?.server);

        /// <summary>Drops the save of the game on screen.</summary>
        public void DeleteCurrent() => Delete(_game.Run.RoundId, _server);

        /// <summary>Drops a save on the device and, when it is this server's, its copy there.</summary>
        void Delete(string roundId, string server)
        {
            _store.Delete(roundId);
            if (IsOnCurrentServer(server))
                Uploader()?.Forget(roundId);
        }

        bool IsOnCurrentServer(string server) =>
            BoardLoader.IsSameServer(server, (_game.Service as IRoundResumer)?.Server);

        /// <summary>The uploader for the service in use, or null when it doesn't keep saves.</summary>
        SaveUploader Uploader()
        {
            if (_game.Service is not IRoundSaveSync { CanSyncSaves: true } sync)
                return null;
            if (_uploader == null || !ReferenceEquals(_uploaderService, sync))
            {
                _uploader = new SaveUploader(sync);
                _uploaderService = _game.Service;
            }
            return _uploader;
        }
    }
}
