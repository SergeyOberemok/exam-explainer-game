using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExamCards.Exam;
using ExamCards.Exam.Api;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The board, the screen's first view: one crate per question over a tile floor (<see cref="CrateBoard"/> draws
    /// the floor, <see cref="BoardView"/> the crates over it). Which questions it holds is the player's choice
    /// (<see cref="BoardRequest"/>, from the new-board modal), kept between launches. The header's info button opens
    /// the legend of the crates (<see cref="LegendView"/>).
    /// A crate opens its question in the question view; once answered, Next goes back to the board, and Esc or the
    /// board button leave it at any time no request is running.
    /// A board survives the app being closed: the device keeps which round it is and how it was on screen
    /// (<see cref="BoardProgress"/>), and the next launch reads the round back from the server.
    /// The freeflow game (<see cref="BoardRun.IsFreeflow"/>) has no crates: the board view is its home, with Search
    /// and End Game. Search is how its questions are chosen (it is off on boards), Next goes back to search, and only
    /// End Game ends it.
    /// </summary>
    public sealed partial class PickOneScreen
    {
        const string BoardLoadingText = "Loading questions…";
        const string BoardMissingText =
            "The board is not set up. In the Editor, run Tools ▸ ExamCards ▸ Setup PickOne Scene.";
        const string BoardClass = "screen--board";
        const string OptionsFailedText = "Couldn't load the problems, chapters and tags from the server.";
        const string ResumingText = "Resuming your board…";
        const string ResumeFailedText =
            "Couldn't resume your saved board. It is kept: retry, or start another with New Game [N].";
        const string OtherServerText = "Your saved board isn't on this server. Switch back to the server it was " +
            "played on to resume it, or start another with New Game [N].";
        const string ExpiredText = "Your saved board couldn't be resumed, so a new one was started.";
        const string FreeflowStartText = "Freeflow: search for any question of either exam [/], answer it, then " +
            "search for the next. End the game whenever you like.";

        enum ScreenView
        {
            Board,
            Question,

            /// <summary>The capability map page: the launch's view, and where New Game goes.</summary>
            CapabilityMap,
        }

        [SerializeField] CrateBoard _board;

        BoardView _boardView;
        NewBoardView _newBoard;
        BoardRun _run;

        /// <summary>The header's time: from the board showing up until its last crate is answered.</summary>
        readonly BoardClock _clock = new BoardClock();

        int _shownSeconds = -1;

        double _clockNow;

        /// <summary>
        /// The time the board's clock reads. It never goes back: while Play mode is being torn down Unity's time
        /// is already back at 0, and the last save must not lose the seconds played.
        /// </summary>
        double ClockNow() => _clockNow = Math.Max(_clockNow, Time.realtimeSinceStartupAsDouble);

        /// <summary>Which questions the board gets; the player's last choice.</summary>
        BoardRequest _boardRequest;

        CancellationTokenSource _optionsCancellation;

        /// <summary>Where the board being played is remembered between launches.</summary>
        BoardProgressStore _progressStore;

        /// <summary>Resumes the saved board or loads a new one.</summary>
        BoardLoader _loader;

        /// <summary>Keeps the saves on the server for a reinstall; made for the question service it sends to.</summary>
        SaveUploader _uploader;

        IQuestionService _uploaderService;

        // The crates to save: the loaded run's, or a resumed save's, which also names those the server left out.
        string[] _savedIds;

        // The loaded run's request, server and layout shape, as saved with it.
        BoardRequest _runRequest;
        string _runServer;
        float _areaAspect;

        /// <summary>
        /// The question that was on screen when the app was closed, still to be reopened: the new-board modal was
        /// opened while the board was resuming. Null when none waits.
        /// </summary>
        string _questionToReopen;

        /// <summary>Where the run's crates are; made once the run is loaded and the board's area has a size.</summary>
        CrateBoardLayout _layout;

        ScreenView _view;

        /// <summary>The results of a finished board are on screen.</summary>
        bool _boardFinished;

        VisualElement _main;
        Button _boardBackButton;
        VisualElement _newGameButton;
        VisualElement _legendButton;
        LegendView _legend;
        VisualElement _questsButton;
        QuestsView _quests;

        void EnableBoard(VisualElement root)
        {
            _main = root.Q("main");
            _boardBackButton = root.Q<Button>("boardBackButton");
            _boardBackButton.clicked += BackToBoard;
            _boardView = new BoardView(root);
            _boardView.CrateChosen += OpenCrate;
            _boardView.RetryRequested += LoadRound;
            _boardView.AreaChanged += UpdateBoard;
            _boardView.SearchRequested += OnFreeflowSearch;
            _boardView.EndRequested += EndFreeflow;
            _newGameButton = root.Q("newGameButton");
            _newGameButton.RegisterCallback<ClickEvent>(OnNewGameClicked);
            _legendButton = root.Q("legendButton");
            _legendButton.RegisterCallback<ClickEvent>(OnLegendClicked);
            _legend = new LegendView(root);
            _legend.CloseRequested += CloseLegend;
            _questsButton = root.Q("questsButton");
            _questsButton.RegisterCallback<ClickEvent>(OnQuestsClicked);
            _quests = new QuestsView(root);
            _quests.ResumeRequested += OnQuestResumeRequested;
            _quests.DeleteRequested += OnQuestDeleteRequested;
            _quests.CloseRequested += CloseQuests;
            _newBoard = new NewBoardView(root, BoardChoiceStore.LoadNewOnly());
            _newBoard.StartRequested += StartNewBoard;
            _newBoard.CloseRequested += CloseNewBoard;
            _newBoard.RetryRequested += LoadBoardOptions;
            _newBoard.KindChanged += OnNewBoardKindChanged;
            _boardRequest = BoardChoiceStore.Load()
                ?? BoardRequest.All(Mathf.Clamp(ExamApiSettings.Load().BoardQuestionCount, 1, BoardRun.MaxQuestions));
            _progressStore = BoardProgressStore.Default();
            _loader = new BoardLoader(_progressStore);
            EnableCampaign(root);
            EnableCapabilityMap(root);
        }

        void DisableBoard()
        {
            if (_boardBackButton != null)
                _boardBackButton.clicked -= BackToBoard;
            if (_boardView != null)
            {
                _boardView.CrateChosen -= OpenCrate;
                _boardView.RetryRequested -= LoadRound;
                _boardView.AreaChanged -= UpdateBoard;
                _boardView.SearchRequested -= OnFreeflowSearch;
                _boardView.EndRequested -= EndFreeflow;
                _boardView.Dispose();
                _boardView = null;
            }
            _newGameButton?.UnregisterCallback<ClickEvent>(OnNewGameClicked);
            _legendButton?.UnregisterCallback<ClickEvent>(OnLegendClicked);
            if (_legend != null)
            {
                _legend.CloseRequested -= CloseLegend;
                _legend.Dispose();
                _legend = null;
            }
            _questsButton?.UnregisterCallback<ClickEvent>(OnQuestsClicked);
            if (_quests != null)
            {
                _quests.ResumeRequested -= OnQuestResumeRequested;
                _quests.DeleteRequested -= OnQuestDeleteRequested;
                _quests.CloseRequested -= CloseQuests;
                _quests.Dispose();
                _quests = null;
            }
            CancelBoardOptions();
            DisableCampaign();
            DisableCapabilityMap();
            _capabilityMaps.Clear();
            if (_newBoard != null)
            {
                _newBoard.StartRequested -= StartNewBoard;
                _newBoard.CloseRequested -= CloseNewBoard;
                _newBoard.RetryRequested -= LoadBoardOptions;
                _newBoard.KindChanged -= OnNewBoardKindChanged;
                _newBoard.Dispose();
                _newBoard = null;
            }
            if (_board != null)
                _board.SetVisible(false);
            _run = null;
            _layout = null;
            _questionToReopen = null;
            _clock.Reset();
            _shownSeconds = -1;
        }

        /// <summary>Clears the board for a new round and shows it loading.</summary>
        void ResetBoard()
        {
            _run = null;
            _layout = null;
            _questionToReopen = null;
            _boardFinished = false;
            CloseCampaign();
            _clock.Reset();
            RenderTimer();
            if (_board != null)
                _board.SetVisible(false);
            _boardView.ShowBanner(null);
            _boardView.ShowMessage(BoardLoadingText);
            SetView(ScreenView.Board);
            RenderProgress();
            RenderGameKind();
            RenderStoryProgress();
        }

        /// <summary>The freeflow game is loaded: no board, questions chosen with search.</summary>
        bool IsFreeflow => _run is { IsFreeflow: true };

        /// <summary>What differs between boards and freeflow outside the question: search and the back button.</summary>
        void RenderGameKind()
        {
            _searchButton.EnableInClassList(HiddenClass, !IsFreeflow);
            // Freeflow has no crates, so no secret skills to earn a Reveal with.
            _revealButton.EnableInClassList(HiddenClass, IsFreeflow);
            _boardBackButton.text = IsFreeflow ? "← Back [Esc]" : "← Board [Esc]";
        }

        /// <summary>Shows a loaded run, new or, with what was <paramref name="saved"/> of it, resumed.</summary>
        void StartBoard(BoardRun run, BoardProgress saved = null)
        {
            _run = run;
            _runRequest = _boardRequest;
            // A question missing today (its card couldn't be composed, or it is held) keeps its place for later.
            _savedIds = saved?.questionIds ?? run.Questions.Select(question => question.Id).ToArray();
            _runServer = (_questionService as IRoundResumer)?.Server;
            _areaAspect = saved?.areaAspect ?? 0f;
            _loader.BoardShown();
            if (run.LoadError != null)
                Debug.LogWarning($"The board has {run.Count} questions; loading more failed: {run.LoadError.Message}", this);
            if (saved != null && run.Count < saved.questionIds.Length)
                Debug.LogWarning($"{saved.questionIds.Length - run.Count} of the saved board's questions are no longer served.", this);
            RenderGameKind();
            RenderStoryProgress();
            LoadStoryCatalog(run, _boardRequest.Kind);
            if (run.IsFreeflow)
            {
                StartFreeflow(saved);
                return;
            }
            if (_board == null || !_board.IsReady)
            {
                Debug.LogError(BoardMissingText, this);
                _boardView.ShowMessage(BoardMissingText);
                return;
            }
            if (saved == null)
                _clock.Start(ClockNow());
            else
                _clock.Resume(ClockNow(), saved.elapsedSeconds);
            RenderProgress();
            UpdateBoard();
            if (saved != null)
                ShowWhereLeft(saved.openQuestionId);
            SaveProgress();
        }

        /// <summary>Shows a loaded freeflow game: its home, or the question that was on screen when resumed.</summary>
        void StartFreeflow(BoardProgress saved)
        {
            if (saved == null)
                _clock.Start(ClockNow());
            else
                _clock.Resume(ClockNow(), saved.elapsedSeconds);
            RenderProgress();
            ShowFreeflowHome();
            if (saved != null)
                ShowWhereLeft(saved.openQuestionId);
            // A new game starts with the search it is played through.
            else if (!_newBoard.IsOpen)
                OpenSearch();
            SaveProgress();
        }

        /// <summary>The freeflow home, in place of a board: the score so far, Search and End Game.</summary>
        void ShowFreeflowHome()
        {
            var answered = _run.AnsweredCount;
            _boardView.ShowFreeflow(answered == 0
                ? FreeflowStartText
                : $"Answered {answered} · Score {_run.Score}. Search for the next question [/], or end the game.");
        }

        /// <summary>Next on an answered freeflow question: back home and on to search for the next one.</summary>
        void NextFreeflowQuestion()
        {
            BackToBoard();
            if (_view == ScreenView.Board && CanOpenSearch)
                OpenSearch();
        }

        void OnFreeflowSearch()
        {
            if (_view == ScreenView.Board && CanOpenSearch && !_newBoard.IsOpen)
                OpenSearch();
        }

        /// <summary>
        /// Ends the freeflow game: the clock stops, the save goes (an ended game isn't resumed) and the results show.
        /// Not while a request runs.
        /// </summary>
        void EndFreeflow()
        {
            if (!IsFreeflow || _boardFinished || _run.IsBusy || _session is { IsBusy: true })
                return;
            BackToBoard();
            if (_view != ScreenView.Board)
                return;
            CloseSearch();
            CloseLegend();
            _clock.Stop(ClockNow());
            RenderTimer();
            _boardFinished = true;
            DeleteSave(_run.RoundId, _runServer);
            var answered = _run.AnsweredCount;
            _resultsTitle.text = "Game Over";
            RenderCampaignEnding();
            _resultsScore.text = answered == 0
                ? "No questions answered."
                : $"You scored {_run.Score} / {answered} · {_run.Gold} gold in {BoardClock.Format(_clock.Seconds(ClockNow()))}";
            _resultsOverlay.RemoveFromClassList(ResultsHiddenClass);
        }

        /// <summary>Back to the question that was on screen, as it was; else the board, with its results if done.</summary>
        void ShowWhereLeft(string openQuestionId)
        {
            // The new-board modal, opened while resuming, belongs to the board: the question waits for it to close.
            // The search modal works over either view, so the question opens underneath it.
            if (_run.TryOpen(openQuestionId, out var session))
            {
                if (_newBoard.IsOpen)
                    _questionToReopen = openQuestionId;
                else
                    PlayQuestion(session, type: false);
            }
            else if (_run.IsDone)
            {
                if (_newBoard.IsOpen)
                    _boardFinished = true;
                else
                    ShowBoardResults();
            }
        }

        // ---------- saving ----------

        /// <summary>
        /// The uploader for the current question service, when it keeps saves (<see cref="IRoundSaveSync"/>); null
        /// otherwise. A changed service (another server) gets a new one.
        /// </summary>
        SaveUploader Uploader()
        {
            if (_questionService is not IRoundSaveSync sync || !sync.CanSyncSaves)
                return null;
            if (_uploader == null || !ReferenceEquals(_uploaderService, _questionService))
            {
                _uploader = new SaveUploader(sync);
                _uploaderService = _questionService;
            }
            return _uploader;
        }

        /// <summary>True when the round was made on the server the question service talks to now.</summary>
        bool OnCurrentServer(string server) =>
            BoardLoader.IsSameServer(server, (_questionService as IRoundResumer)?.Server);

        /// <summary>Drops a save on the device and, when it is this server's, its copy there.</summary>
        void DeleteSave(string roundId, string server)
        {
            _progressStore?.Delete(roundId);
            if (OnCurrentServer(server))
                Uploader()?.Forget(roundId);
        }

        /// <summary>
        /// Remembers the board on screen. Does nothing while none is loaded, so a save still waiting to be resumed
        /// is never overwritten.
        /// </summary>
        void SaveProgress()
        {
            if (_run == null || _progressStore == null || string.IsNullOrEmpty(_run.RoundId))
                return;
            // A finished board or an ended freeflow game isn't resumed, so it leaves the Quests list.
            if (_boardFinished)
            {
                DeleteSave(_run.RoundId, _runServer);
                return;
            }
            var progress = new BoardProgress
            {
                roundId = _run.RoundId,
                server = _runServer,
                request = _runRequest.Serialize(),
                // Freeflow's questions are the ones played so far, which grow as it goes.
                questionIds = _run.IsFreeflow ? _run.Questions.Select(question => question.Id).ToArray() : _savedIds,
                elapsedSeconds = _clock.Seconds(ClockNow()),
                areaAspect = _areaAspect,
                tries = _run.SavedTries(),
                done = _run.IsSettled,
                settledOrder = _run.SavedSettledOrder(),
                trail = _run.SavedTrail(),
                openQuestionId = (_view == ScreenView.Question ? _session?.Current.Id : _questionToReopen)
                    ?? string.Empty,
            };
            // Where a story walk stands, for the capability map.
            _run.StoryPlace?.WriteTo(progress);
            _progressStore.Save(progress);
            // The server's copy is what a reinstalled game resumes from.
            if (OnCurrentServer(_runServer))
                Uploader()?.Save(progress);
        }

        // Android may kill a backgrounded app without calling anything else, so leaving it is the time to save.
        void OnApplicationPause(bool paused)
        {
            if (paused)
                SaveProgress();
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused)
                SaveProgress();
        }

        /// <summary>The saved board resumed, or a new one for the current request.</summary>
        Task<BoardLoad> LoadRunAsync(CancellationToken token) =>
            _loader.LoadAsync(_questionService, _boardRequest,
                resuming: request =>
                {
                    _boardRequest = request;
                    _boardView.ShowMessage(ResumingText);
                },
                startingOver: () => _boardView.ShowMessage(BoardLoadingText),
                cancellationToken: token);

        /// <summary>
        /// Draws the run's board into the area it has now. The first time, the area's shape sizes the grid; later
        /// only the tiles are refitted, so the crates never move around.
        /// </summary>
        void UpdateBoard()
        {
            if (_run == null || _run.IsFreeflow || _board == null || !_board.IsReady || _view != ScreenView.Board)
                return;
            var area = _boardView.Area;
            if (area == Rect.zero)
                return;

            var first = _layout == null;
            if (first)
            {
                // A resumed board keeps the shape it was laid out for, so its crates are where they were.
                if (!(_areaAspect > 0f))
                    _areaAspect = area.width / area.height;
                _layout = CrateBoardLayout.Compute(_run.Questions, _areaAspect);
                _board.Show(_layout);
                BindBoard();
                AnnounceStoryStep();
            }
            _board.Fit(area, _boardView.PanelSize);
            _board.SetVisible(true);
            if (first)
                SaveProgress();
        }

        /// <summary>Draws the crates, with which have been opened and how that went.</summary>
        void BindBoard()
        {
            _boardView.Bind(_layout, _run.Questions, _run.StateOf, _run.IsUnsolved, _run.IsSecret, _run.IsSkillEarned,
                IsCurrentCrate());
            ShowCampaignPaths();
        }

        void ShowCampaignPaths()
        {
            if (IsCampaign)
                _boardView.ShowPaths(_run.NextCrate, _run.OpenDoors());
        }

        /// <summary>
        /// Which crates are of the story walk's station being played and still to answer (framed on the board), or a
        /// campaign's next one; none without a walk. The station is worked out once per call.
        /// </summary>
        Func<int, bool> IsCurrentCrate()
        {
            if (_run is not { IsStory: true })
                return null;
            if (IsCampaign)
            {
                var next = _run.NextCrate;
                return crate => crate == next;
            }
            var step = _run.CurrentStep;
            return crate => _run.Walk.StepOf(crate) == step && !_run.IsCrateSettled(crate);
        }

        // ---------- story walk ----------

        // The story's chapters for the walk's lines, per question service and exam; empty until loaded.
        StoryCatalog _storyCatalog = StoryCatalog.Empty;
        (IQuestionService Service, ExamKind Kind) _storyFor;

        /// <summary>
        /// Says which station the walk has just opened, once each: the chapter's lines as it enters one. Also sets the
        /// header's chapter and station.
        /// </summary>
        void AnnounceStoryStep()
        {
            RenderStoryProgress();
            if (_run is not { IsStory: true } || _view != ScreenView.Board)
                return;
            var step = _run.TakeOpenedStep();
            // An act whose intro came after it was announced is announced again, with it.
            if (step < 0)
                step = _run.TakeLateIntro();
            if (step < 0)
                return;
            // A campaign opens with its own page; later acts with a line on the board.
            if (IsCampaign && _run.AnsweredCount == 0)
                OpenCampaign();
            else
                _boardView.ShowBanner(IsCampaign
                    ? CampaignLines.Opened(_run.Campaign, _run.Walk, step)
                    : StoryLines.Opened(_run.Walk, step, _storyCatalog), story: true);
        }

        void RenderStoryProgress()
        {
            var line = IsCampaign ? CampaignLines.Progress(_run.Campaign, _run.Walk, _run.CurrentStep)
                : _run is { IsStory: true } ? StoryLines.Progress(_run.Walk, _run.CurrentStep, _storyCatalog) : null;
            _storyLabel.text = line ?? string.Empty;
            _storyLabel.EnableInClassList(HiddenClass, string.IsNullOrEmpty(line));
        }

        /// <summary>
        /// Loads the story's chapters for a story walk's lines, once per question service and exam. Without them the
        /// lines name chapters by key; a failure only leaves them so.
        /// </summary>
        async void LoadStoryCatalog(BoardRun run, ExamKind kind)
        {
            if (!run.IsStory || run.Campaign != null || _questionService is not IStorySource source)
                return;
            if (ReferenceEquals(_storyFor.Service, _questionService) && _storyFor.Kind == kind && _storyCatalog.Count > 0)
                return;
            var service = _questionService;
            try
            {
                var catalog = await source.GetStoryAsync(kind, _roundCancellation?.Token ?? CancellationToken.None);
                if (!ReferenceEquals(service, _questionService))
                    return;
                _storyCatalog = catalog;
                _storyFor = (service, kind);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Couldn't load the story's chapters: {e.Message}", this);
                return;
            }
            // The run still on screen gets the chapter's title, and the opening line it showed without one again.
            if (ReferenceEquals(run, _run))
            {
                RenderStoryProgress();
                var step = _run.CurrentStep;
                // A notice such as an expired save's stays: the walk's opening line is only shown again.
                if (_view == ScreenView.Board && step == 0 && _run.Walk.IsChapterStart(step) && _run.AnsweredCount == 0
                    && !_boardView.ShowsNotice)
                    _boardView.ShowBanner(StoryLines.Opened(_run.Walk, step, _storyCatalog), story: true);
            }
        }

        void SetView(ScreenView view)
        {
            _view = view;
            var board = view == ScreenView.Board;
            var capabilityMap = view == ScreenView.CapabilityMap;
            _main.EnableInClassList(HiddenClass, view != ScreenView.Question);
            // Only the board's tiles show through the screen; the map page keeps its background.
            _screen.EnableInClassList(BoardClass, board);
            _screen.EnableInClassList(CapabilityMapClass, capabilityMap);
            _boardView.SetVisible(board);
            _capabilityMap.SetVisible(capabilityMap);
            // Shown by UpdateBoard once fitted: until the board view has a layout again, the tiles' fit may be old.
            if (_board != null && !board)
                _board.SetVisible(false);
        }

        void OpenCrate(int index)
        {
            if (_view != ScreenView.Board || _run == null || _boardFinished)
                return;
            // A later station of the story walk: say which one comes first.
            if (_run.StateOf(index) == CrateState.Sealed)
            {
                _boardView.ShowBanner(IsCampaign ? CampaignLines.Sealed : StoryLines.Sealed(_run.CurrentWalkStep), story: true);
                return;
            }
            _run.ClearTrail();
            PlayQuestion(_run.Open(index));
        }

        /// <summary>Shows a session's question, a crate's or one found by search, in the question view.</summary>
        /// <param name="type">False to show an unanswered question whole at once, such as one being returned to.</param>
        void PlayQuestion(ExamSession session, bool type = true)
        {
            _questionToReopen = null;
            _boardView.ShowBanner(null);
            _typing.Stop();
            CloseAnswerInfo();
            // A card keeps its face while its text is the same, so another question starts with new cards.
            EnsureCardCount(0);
            _panelView = null;
            _session = session;
            SetView(ScreenView.Question);
            ShowCurrentQuestion(type);
            SaveProgress();
        }

        /// <summary>Not while a request runs: its result belongs to the question on screen.</summary>
        void BackToBoard()
        {
            if (_view != ScreenView.Question || _session is { IsBusy: true })
                return;

            _typing.Stop();
            CloseMap();
            CloseAnswerInfo();
            ShowStatus(null);
            _session = null;
            SetView(ScreenView.Board);
            RenderProgress();
            if (_run == null)
                return;
            _run.ClearTrail();
            // The grid stays built; only the crates just played, and what they opened, change.
            if (_layout != null
                && !_boardView.Refresh(_layout, _run.StateOf, _run.IsUnsolved, _run.IsSkillEarned, IsCurrentCrate()))
                BindBoard();
            else if (_layout != null)
                ShowCampaignPaths();
            UpdateBoard();
            LoadCampaignTexts();
            AnnounceStoryStep();
            if (_run.IsFreeflow)
                ShowFreeflowHome();
            if (_run.IsDone)
                ShowBoardResults();
            SaveProgress();
        }

        void ShowBoardResults()
        {
            // A finished board takes no new questions, and a result chosen here would open under the results.
            CloseSearch();
            _boardFinished = true;
            _resultsTitle.text = "Board Complete";
            _resultsScore.text = $"You scored {_run.Score} / {_run.Count}";
            RenderCampaignEnding();
            LoadCampaignTexts();
            _resultsOverlay.RemoveFromClassList(ResultsHiddenClass);
        }

        /// <summary>The header's progress: how much of the board is answered, the score, and the gold.</summary>
        void RenderProgress()
        {
            RenderCampaignMeter();
            if (_run is { IsComplete: true })
            {
                _clock.Stop(ClockNow());
                RenderTimer();
            }
            var answered = _run?.AnsweredCount ?? 0;
            var count = _run?.Count ?? 0;
            var score = _run?.Score ?? 0;
            // Freeflow has no fixed total, so no share answered and no bar: only the score's.
            _progress.EnableInClassList("progress--freeflow", _run != null && IsFreeflow);
            _progressLabel.text = _run == null ? string.Empty
                : IsFreeflow ? $"Answered {answered}"
                : $"Answered {answered}/{count}";
            var percent = count == 0 ? 0 : Mathf.RoundToInt(100f * answered / count);
            _progressPercent.text = $"{percent}%";
            _progressFill.style.width = Length.Percent(percent);
            _scoreLabel.text = _run == null ? string.Empty : $"Score {score}/{answered}";
            _scorePercent.text = _run == null ? string.Empty : $"{ExamPass.Percent(score, answered)}%";
            var passing = ExamPass.IsPassing(score, answered);
            _scorePercent.EnableInClassList("progress__percent--passing", passing);
            _scorePercent.EnableInClassList("progress__percent--failing", answered > 0 && !passing);
            _goldLabel.text = (_run?.Gold ?? 0).ToString("N0", CultureInfo.InvariantCulture);
        }

        /// <summary>Called every frame; the label changes once a second.</summary>
        void RenderTimer()
        {
            var seconds = _clock.Seconds(ClockNow());
            if (seconds == _shownSeconds)
                return;
            _shownSeconds = seconds;
            _timerLabel.text = BoardClock.Format(seconds);
        }

        void HandleBoardKeys(Keyboard keyboard)
        {
            if (!_boardFinished && HandleCampaignKeys(keyboard))
                return;
            if (keyboard[Key.Slash].wasPressedThisFrame && CanOpenSearch)
            {
                OpenSearch();
                return;
            }
            if (keyboard[Key.N].wasPressedThisFrame || _boardFinished && WasNextKeyPressed(keyboard))
            {
                ShowCapabilityMap();
                return;
            }
            // The freeflow home's Search.
            if (IsFreeflow && CanOpenSearch && WasNextKeyPressed(keyboard))
            {
                OpenSearch();
                return;
            }
            if (_loadFailed && WasNextKeyPressed(keyboard))
                LoadRound();
        }

        // ---------- choosing a board ----------

        /// <summary>
        /// The header's New Game button, there in every view: the capability map, from which the next board is chosen.
        /// It leaves an open question for the board first, so not while a request runs. On the map it chooses a board.
        /// </summary>
        void OnNewGameClicked(ClickEvent evt)
        {
            if (_view == ScreenView.CapabilityMap)
                OpenNewBoard();
            else
                ShowCapabilityMap();
        }

        /// <summary>The new-board modal, over the board or the capability map.</summary>
        void OpenNewBoard()
        {
            if (_view == ScreenView.Question || _newBoard.IsOpen)
                return;
            CloseSearch();
            CloseSettings();
            // The modal takes the finished board's results' place; closing it brings them back.
            _resultsOverlay.AddToClassList(ResultsHiddenClass);
            _newBoard.SetCanLearn(CanLearn());
            _newBoard.Open(_boardRequest, BoardChoiceStore.LoadStory());
            // Freeflow needs no lists; an exam's load when it is chosen.
            if (!_newBoard.HasOptions && !_newBoard.IsFreeflow)
                LoadBoardOptions();
        }

        /// <summary>
        /// The question service keeps learned questions, so new-only boards work. A service that fails to start
        /// counts as one that can: the options load then shows why.
        /// </summary>
        bool CanLearn()
        {
            try
            {
                EnsureQuestionService();
            }
            catch (Exception)
            {
                return true;
            }
            return _questionService is ILearnedQuestions { CanLearn: true };
        }

        /// <summary>The player dismissed the modal: back to what it covered.</summary>
        void CloseNewBoard()
        {
            HideNewBoard();
            if (_run != null && _run.TryOpen(_questionToReopen, out var session))
                PlayQuestion(session, type: false);
            else if (_boardFinished && _view == ScreenView.Board)
                _resultsOverlay.RemoveFromClassList(ResultsHiddenClass);
        }

        void HideNewBoard()
        {
            CancelBoardOptions();
            _newBoard.Close();
        }

        void HandleNewBoardKeys(Keyboard keyboard)
        {
            if (keyboard[Key.Escape].wasPressedThisFrame || keyboard[Key.N].wasPressedThisFrame)
            {
                CloseNewBoard();
                return;
            }
            if (keyboard[Key.T].wasPressedThisFrame)
                _newBoard.ToggleMode();
            if (keyboard[Key.E].wasPressedThisFrame)
                _newBoard.ToggleKind();
            if (keyboard[Key.L].wasPressedThisFrame)
                _newBoard.ToggleNewOnly();
            if (keyboard[Key.W].wasPressedThisFrame)
                _newBoard.ToggleStory();
            _newBoard.HandleKeys(keyboard[Key.LeftArrow].wasPressedThisFrame, keyboard[Key.RightArrow].wasPressedThisFrame,
                keyboard[Key.UpArrow].wasPressedThisFrame, keyboard[Key.DownArrow].wasPressedThisFrame,
                WasNextKeyPressed(keyboard));
        }

        void CancelBoardOptions()
        {
            _optionsCancellation?.Cancel();
            _optionsCancellation?.Dispose();
            _optionsCancellation = null;
        }

        /// <summary>
        /// The new-board modal switched exams, or between every question and the new ones: load those lists unless it
        /// has them.
        /// </summary>
        void OnNewBoardKindChanged()
        {
            if (_newBoard.IsOpen && !_newBoard.HasOptions)
                LoadBoardOptions();
        }

        /// <summary>
        /// Loads the problems, chapters, objectives, sections and tags of the modal's exam, once per question
        /// service and exam.
        /// </summary>
        async void LoadBoardOptions()
        {
            CancelBoardOptions();
            _optionsCancellation = new CancellationTokenSource();
            var token = _optionsCancellation.Token;
            var kind = _newBoard.Kind;
            var newOnly = _newBoard.NewOnly;
            _newBoard.ShowLoading(_newBoard.LoadingText);
            BoardOptions options;
            try
            {
                EnsureQuestionService();
                options = await _questionService.GetBoardOptionsAsync(kind, newOnly, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested || _newBoard == null)
                    return;
                Debug.LogException(e, this);
                // The player switched back to an exam that has its lists: this failure isn't what the modal shows.
                // The failed exam loads again when it is chosen, since it has no options.
                if (_newBoard.Kind != kind || _newBoard.NewOnly != newOnly)
                    return;
                _newBoard.ShowFailure(OptionsFailedText);
                return;
            }
            if (token.IsCancellationRequested || _newBoard == null)
                return;
            if (options.Unavailable.Count > 0)
                Debug.LogWarning($"Couldn't load the board lists for: {string.Join(", ", options.Unavailable)}.", this);
            WarnIfProblemColoursRepeat(options);
            _newBoard.ShowOptions(kind, newOnly, options);
        }

        /// <summary>
        /// Crates have <see cref="BoardPalette.ProblemColours"/> colours, and the backend gives each problem a slot of
        /// its own; a slot past them shares a colour with another problem, so the palette needs more slots.
        /// </summary>
        void WarnIfProblemColoursRepeat(BoardOptions options)
        {
            var past = options.For(BoardFilter.Problem).Count(option => BoardPalette.RepeatsAColour(option.Colour, option.Order));
            if (past > 0)
                Debug.LogWarning($"{past} problem(s) have a colour slot past {BoardPalette.ProblemColours - 1} and " +
                    "share a crate colour with another problem. Raise BoardPalette.ProblemColours and run " +
                    "Tools > ExamCards > Generate Problem Palette.", this);
        }

        /// <summary>Remembers the choice and starts its board.</summary>
        void StartNewBoard(BoardRequest request)
        {
            if (request == null)
                return;
            // The board on screen is saved before the request changes; the new one overwrites it once loaded.
            SaveProgress();
            _boardRequest = request;
            BoardChoiceStore.Save(request);
            _loader.ChooseNewBoard((_questionService as IRoundResumer)?.Server ?? CurrentServerUrl);
            HideNewBoard();
            LoadRound();
        }

        /// <summary>After a board, the player chooses the next one on the map; after an exam, a new round starts.</summary>
        void OnPlayAgain()
        {
            if (_run != null)
                ShowCapabilityMap();
            else
                LoadRound();
        }

        // ---------- legend ----------

        /// <summary>The header's info button, there in both views: what the board's crates stand for.</summary>
        void OnLegendClicked(ClickEvent evt)
        {
            CloseSearch();
            CloseSettings();
            CloseMap();
            CloseAnswerInfo();
            _legend.Open(_run);
        }

        void CloseLegend() => _legend?.Close();

        // ---------- quests: unfinished games to resume ----------

        /// <summary>The header's Quests link: lists every unfinished game saved on this device.</summary>
        void OnQuestsClicked(ClickEvent evt) => OpenQuests();

        void OpenQuests()
        {
            // An answer or 50/50 in flight belongs to the question on screen; leaving it for another game waits.
            if (_quests == null || _quests.IsOpen || _session is { IsBusy: true } || (_run?.IsBusy ?? false))
                return;
            CloseSearch();
            CloseSettings();
            CloseLegend();
            CloseMap();
            CloseAnswerInfo();
            CloseDomainPanel();
            if (_newBoard.IsOpen)
                CloseNewBoard();
            // The board on screen is saved first, so it is in the list too.
            SaveProgress();
            _quests.Open(QuestEntries(), _run?.RoundId);
        }

        void CloseQuests() => _quests?.Close();

        /// <summary>The resumable saves, most recently played first, as rows.</summary>
        IReadOnlyList<QuestEntry> QuestEntries()
        {
            var now = DateTime.UtcNow;
            return (_progressStore?.LoadAll() ?? new List<BoardProgress>())
                .Where(BoardLoader.IsResumable)
                .Select(saved => QuestEntry.From(saved, now))
                .Where(entry => entry != null)
                .ToList();
        }

        void OnQuestResumeRequested(string roundId)
        {
            CloseQuests();
            // The game on screen: back to it, from the map or the board.
            if (_run != null && _run.RoundId == roundId)
            {
                if (_view == ScreenView.CapabilityMap)
                    LeaveCapabilityMap();
                return;
            }
            _loader.ResumeSaved(roundId);
            LoadRound();
        }

        void OnQuestDeleteRequested(string roundId)
        {
            // Deleting the game on screen would only be written again by the next save, so it ends here too.
            if (_run != null && _run.RoundId == roundId)
                return;
            DeleteSave(roundId, _progressStore?.Load(roundId)?.server);
            _quests.Refresh(QuestEntries());
            // The list shrank, so a map hiding its capabilities for that game may show them now.
            if (_view == ScreenView.CapabilityMap)
                LoadCapabilityMap();
        }

        // ---------- search ----------

        static string AddFailureText(Exception e) => e switch
        {
            ApiException { IsRateLimited: true } => RateLimitedText,
            ApiException { Code: ApiErrorCodes.QuestionChanged } => QuestionChangedText,
            // Retrying can never work: the round has no room left.
            ApiException { Code: ApiErrorCodes.RoundFull } => RoundFullText,
            _ => AddFailedText,
        };

        SearchResultState GetSearchResultState(Question question)
        {
            if (_run == null)
                return SearchResultState.New;
            // Before Current: the question on screen can be unsolved too, and this says more.
            if (_run.IsUnsolved(question.Id))
                return SearchResultState.Unsolved;
            if (_run.IsAnswered(question.Id))
                return SearchResultState.Answered;
            if (_session?.Current.Id == question.Id)
                return SearchResultState.Current;
            // A question found by search and opened before is in the round too, though not on the board.
            if (_run.IndexOf(question.Id) >= 0 || _run.Has(question.Id))
                return SearchResultState.InRound;
            return _questionService is ILearnedQuestions learned && learned.IsLearned(question.Id)
                ? SearchResultState.Learned
                : SearchResultState.New;
        }

        /// <summary>
        /// Plays the chosen question: its crate's, or one added to the round off the board. A failure keeps the
        /// modal open, so the player can choose again.
        /// </summary>
        async void OnSearchResultChosen(Question question)
        {
            var run = _run;
            if (run == null || _roundCancellation == null)
            {
                _search.ShowMessage(NoRoundText);
                return;
            }
            if (_boardFinished || run.IsBusy || _session is { IsBusy: true })
                return;
            if (_session?.Current.Id == question.Id)
            {
                _playedFromSearchId = question.Id;
                CloseSearch();
                return;
            }

            // One the run has opens at once; any other is added to the round first.
            if (run.TryOpen(question.Id, out var known))
            {
                _playedFromSearchId = question.Id;
                CloseSearch();
                PlayQuestion(known);
                return;
            }

            var token = _roundCancellation.Token;
            _search.ShowMessage(AddingText);

            try
            {
                await run.AddQuestionAsync(question.Id, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested || run != _run)
                    return;
                Debug.LogException(e, this);
                _search.ShowMessage(AddFailureText(e));
                return;
            }

            // Closed while the question was being added, or a request started meanwhile: stay where the player is.
            // The question waits in the round unopened, so in freeflow it doesn't count as played.
            if (token.IsCancellationRequested || run != _run || !_search.IsOpen || _session is { IsBusy: true })
                return;
            if (!run.TryOpen(question.Id, out var session))
                return;
            _playedFromSearchId = question.Id;
            CloseSearch();
            PlayQuestion(session);
        }
    }
}
