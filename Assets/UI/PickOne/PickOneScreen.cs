using System;
using ExamCards.Exam;
using ExamCards.Exam.Api;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The screen's coordinator. It makes the features, wires what one asks of another, loads and saves games, and
    /// switches between the three views: the capability map (where every launch starts), the board and a question.
    /// Everything a feature shows or handles by itself is in its own folder under <c>Assets/UI</c>.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class PickOneScreen : MonoBehaviour
    {
        const string PracticeClass = "screen--practice";
        const string BoardClass = "screen--board";
        const string CapabilityMapClass = "screen--capmap";

        const string LoadFailedText = "Could not load questions.";
        const string NoQuestionsText = "No questions are available.";
        const string AllLearnedText = "You've learned every question this board could hold. Choose ALL [L] in New Game " +
            "[N], or reset what you learned in Settings.";
        const string ResumeFailedText =
            "Couldn't resume your saved board. It is kept: retry, or start another with New Game [N].";
        const string OtherServerText = "Your saved board isn't on this server. Switch back to the server it was " +
            "played on to resume it, or start another with New Game [N].";
        const string ExpiredText = "Your saved board couldn't be resumed, so a new one was started.";

        [SerializeField] VisualTreeAsset _answerCardTemplate;
        [SerializeField] CrateBoard _board;

        GameContext _game;
        BoardSaves _saves;
        GameTimer _timer;
        Subscriptions _subscriptions;

        VisualElement _screen;
        VisualElement _main;
        SafeAreaView _safeArea;
        HeaderView _header;
        ResultsView _results;

        BoardFeature _boardView;
        StoryWalkFeature _story;
        CampaignFeature _campaign;
        QuestionFeature _question;
        QuestionMapFeature _map;
        AnswerInfoFeature _answerInfo;
        CapabilityMapFeature _capabilityMap;
        SearchFeature _search;
        NewBoardFeature _newBoard;

        /// <summary>Which questions the next board gets; the player's last choice.</summary>
        BoardRequest _request;

        bool _loadFailed;

        /// <summary>
        /// The question that was on screen when the app was closed, still to be reopened: the new-board modal was
        /// opened while the board was resuming. Null when none waits.
        /// </summary>
        string _questionToReopen;

        // ---------- lifecycle ----------

        void OnEnable()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            _screen = root.Q("screen");
            _screen.AddToClassList(PracticeClass);
            _main = root.Q("main");
            _subscriptions = new Subscriptions();
            _game = new GameContext();
            _saves = new BoardSaves(_game, BoardProgressStore.Default());
            _timer = new GameTimer();
            _request = BoardChoiceStore.Load() ?? BoardRequest.All();
            _safeArea = new SafeAreaView(root);
            _header = new HeaderView(root);
            _subscriptions.Click(root.Q("exitButton"), Quit);
            _subscriptions.Click(root.Q("newGameButton"), OnNewGamePressed);

            MakeGame(root);
            var server = MakeModals(root);

            ShowCapabilityMap();
            if (!Application.isEditor)
                server.OpenOnFirstRun();
        }

        /// <summary>The three views and what belongs to them.</summary>
        void MakeGame(VisualElement root)
        {
            _results = _subscriptions.Own(new ResultsView(root));
            _results.PlayAgainRequested += ShowCapabilityMap;

            _campaign = _subscriptions.Own(new CampaignFeature(root, _game));
            _campaign.QuestionChosen += PlayQuestion;
            _campaign.TextsLoaded += OnCampaignTextsLoaded;

            _boardView = _subscriptions.Own(new BoardFeature(root, _game, _saves, _board));
            _boardView.View.CrateChosen += OpenCrate;
            _boardView.View.RetryRequested += LoadGame;
            _boardView.View.SearchRequested += OpenSearchFromHome;
            _boardView.View.EndRequested += EndFreeflow;
            _boardView.LaidOut += OnBoardLaidOut;
            _story = new StoryWalkFeature(_game, _header, _boardView.View, _campaign);

            _map = _subscriptions.Own(new QuestionMapFeature(root, _game));
            _answerInfo = _subscriptions.Own(new AnswerInfoFeature(root, _game));
            _question = _subscriptions.Own(
                new QuestionFeature(root, _game, _campaign, _map, _answerInfo, _answerCardTemplate));
            _question.Rendered += OnQuestionRendered;
            _question.Played += OnQuestionPlayed;
            _question.LeaveRequested += BackToBoard;
            _question.NextQuestionRequested += SearchNextQuestion;
            _question.EndGameRequested += EndFreeflow;

            _capabilityMap = _subscriptions.Own(new CapabilityMapFeature(root, _game, _saves, _request.Kind));
            _capabilityMap.StartRequested += StartBoard;
            _capabilityMap.LeaveRequested += LeaveCapabilityMap;
            _capabilityMap.ResumeRequested += () => ResumeSaved();
            _capabilityMap.NewBoardRequested += OpenNewBoard;
        }

        /// <summary>The modals over the views.</summary>
        /// <returns>The server modal, which a first launch may open with.</returns>
        ServerFeature MakeModals(VisualElement root)
        {
            var server = _subscriptions.Own(new ServerFeature(root, _game));
            server.Changed += OnServerChanged;
            var learned = _subscriptions.Own(new LearnedFeature(root, _game));
            learned.WasReset += _capabilityMap.RefreshMastery;
            var settings = _subscriptions.Own(new SettingsFeature(root, _game, server, learned));
            settings.FontStepChanged += OnFontStepChanged;
            var flag = _subscriptions.Own(new FlagFeature(root, _game));
            var legend = _subscriptions.Own(new LegendFeature(root, _game));
            var quests = _subscriptions.Own(new QuestsFeature(root, _game, _saves));
            quests.Opening += SaveProgress;
            quests.ResumeRequested += ResumeQuest;
            // The list shrank, so a map hiding its capabilities for that game may show them now.
            quests.Deleted += _capabilityMap.Refresh;
            _newBoard = _subscriptions.Own(new NewBoardFeature(root, _game));
            _newBoard.StartRequested += StartBoard;
            _newBoard.Dismissed += OnNewBoardDismissed;
            _search = _subscriptions.Own(new SearchFeature(root, _game));
            _search.QuestionChosen += session => PlayQuestion(session, type: true);

            // The first open one gets the keys, so whatever can lie over another comes before it.
            foreach (var modal in new IModal[]
                     {
                         settings, server, flag, learned, quests, _newBoard, legend, _campaign,
                         _capabilityMap.DomainPanel, _search, _map, _answerInfo,
                     })
                _game.Modals.Add(modal);

            return server;
        }

        void OnDisable()
        {
            // Before anything is torn down: it needs the run and the question on screen.
            SaveProgress();
            _game.Round.Dispose();
            _subscriptions.Dispose();
            _game.Modals.Clear();
            _game.Run = null;
            _game.Session = null;
        }

        void Update()
        {
            // Before the keyboard check: a phone may have none.
            _safeArea.Refresh();
            _header.ShowTime(_timer.Seconds);
            if (Keyboard.current != null)
                HandleKeys();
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

        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // ---------- keys ----------

        /// <summary>An open modal has the keys to itself; otherwise they go to the view on screen.</summary>
        void HandleKeys()
        {
            if (_game.Modals.HandleKeys())
                return;
            switch (_game.View)
            {
                case ScreenView.CapabilityMap:
                    _capabilityMap.HandleKeys();
                    break;
                case ScreenView.Board:
                    HandleBoardKeys();
                    break;
                default:
                    HandleQuestionKeys();
                    break;
            }
        }

        void HandleBoardKeys()
        {
            if (!_game.IsFinished && _campaign.HandleGameKeys())
                return;
            if (Keys.Pressed(Key.Slash) && _search.CanOpen)
                _search.Open();
            else if (Keys.Pressed(Key.N) || _game.IsFinished && Keys.Next)
                ShowCapabilityMap();
            // The freeflow home's Search.
            else if (_search.CanOpen && Keys.Next)
                _search.Open();
            else if (_loadFailed && Keys.Next)
                LoadGame();
        }

        void HandleQuestionKeys()
        {
            if (Keys.Escape)
                BackToBoard();
            else if (Keys.Pressed(Key.M) && _map.CanOpen)
                _map.Open();
            else if (Keys.Pressed(Key.Slash) && _search.CanOpen)
                _search.Open();
            else
                _question.HandleKeys();
        }

        // ---------- views ----------

        void SetView(ScreenView view)
        {
            _game.View = view;
            var board = view == ScreenView.Board;
            var capabilityMap = view == ScreenView.CapabilityMap;
            _main.SetVisible(view == ScreenView.Question);
            // Only the board's tiles show through the screen; the map page keeps its background.
            _screen.EnableInClassList(BoardClass, board);
            _screen.EnableInClassList(CapabilityMapClass, capabilityMap);
            _boardView.SetVisible(board);
            _capabilityMap.SetVisible(capabilityMap);
        }

        /// <summary>
        /// Shows the map page, from the board (an open question goes back to it first, so not while a request runs).
        /// </summary>
        void ShowCapabilityMap()
        {
            BackToBoard();
            if (_game.View == ScreenView.Question)
                return;
            // A board still loading is dropped: it would show over the map, or behind it with capabilities shown.
            // Resume, or choosing a board, loads one again.
            if (_game.Run == null)
                _game.Round.Cancel();
            _game.Modals.CloseAll();
            _results.SetVisible(false);
            SetView(ScreenView.CapabilityMap);
            ShowGameKind();
            _capabilityMap.Open(_request);
        }

        /// <summary>Back from the map to the board loaded, as it was: its results if it is finished.</summary>
        void LeaveCapabilityMap()
        {
            if (_game.View != ScreenView.CapabilityMap || _game.Run == null)
                return;
            _capabilityMap.Leave();
            SetView(ScreenView.Board);
            _boardView.Fit();
            _results.SetVisible(_game.IsFinished);
        }

        void OpenCrate(int index)
        {
            var run = _game.Run;
            if (_game.View != ScreenView.Board || run == null || _game.IsFinished)
                return;
            // A later station of the story walk: say which one comes first.
            if (run.StateOf(index) == CrateState.Sealed)
            {
                _story.ExplainSealed();
                return;
            }
            run.ClearTrail();
            PlayQuestion(run.Open(index), type: true);
        }

        /// <summary>Shows a session's question, a crate's or one found by search, in the question view.</summary>
        /// <param name="type">False to show an unanswered question whole at once, such as one being returned to.</param>
        void PlayQuestion(ExamSession session, bool type)
        {
            _questionToReopen = null;
            _boardView.View.ShowBanner(null);
            _game.Session = session;
            SetView(ScreenView.Question);
            _question.Show(type);
            SaveProgress();
        }

        /// <summary>Not while a request runs: its result belongs to the question on screen.</summary>
        void BackToBoard()
        {
            if (_game.View != ScreenView.Question || _game.Session is { IsBusy: true })
                return;
            _question.Hide();
            _game.Session = null;
            SetView(ScreenView.Board);
            RenderHeader();
            var run = _game.Run;
            if (run == null)
                return;
            run.ClearTrail();
            _boardView.Refresh();
            _campaign.LoadTexts();
            _story.Announce();
            if (run.IsDone)
                ShowBoardResults();
            SaveProgress();
        }

        // ---------- loading a game ----------

        /// <summary>
        /// Loads a game: the saved one, resumed, or a new round of the board chosen. A round's answers are recorded
        /// where it is held, so it can't be replayed.
        /// </summary>
        async void LoadGame()
        {
            // A board about to be replaced (a changed server) is resumed from here.
            SaveProgress();
            Reset();
            var token = _game.Round.Restart();
            BoardLoad loaded;
            try
            {
                loaded = await _saves.LoadAsync(_request,
                    resuming: request =>
                    {
                        _request = request;
                        _boardView.ShowLoading(resuming: true);
                    },
                    startingOver: () => _boardView.ShowLoading(resuming: false),
                    token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                if (!token.IsCancellationRequested)
                    ShowLoadFailure(e);
                return;
            }
            if (token.IsCancellationRequested)
                return;
            if (loaded.Run == null)
            {
                ShowLoadFailure(OtherServerText);
                return;
            }
            StartGame(loaded.Run, loaded.Saved);
            if (loaded.Expired)
                _boardView.View.ShowBanner(ExpiredText);
        }

        /// <summary>Clears everything of the last game and shows the board loading.</summary>
        void Reset()
        {
            _loadFailed = false;
            _questionToReopen = null;
            _game.Run = null;
            _game.Session = null;
            _game.IsFinished = false;
            _search.Close();
            _search.Clear();
            _campaign.Close();
            _question.Reset();
            _results.SetVisible(false);
            _timer.Reset();
            _boardView.Reset();
            SetView(ScreenView.Board);
            RenderHeader();
            ShowGameKind();
        }

        void ShowLoadFailure(Exception e)
        {
            switch (e)
            {
                case ResumeFailedException { InnerException: { } inner }:
                    Debug.LogException(inner, this);
                    ShowLoadFailure(RequestErrors.Describe(inner, ResumeFailedText));
                    break;
                case NoQuestionsException:
                    Debug.LogWarning(e.Message, this);
                    ShowLoadFailure(_request.NewOnly ? AllLearnedText
                        : _request.Filter == BoardFilter.All ? NoQuestionsText
                        : $"No playable questions match {_request.Describe()}. Choose another board with New Game [N].");
                    break;
                default:
                    Debug.LogException(e, this);
                    ShowLoadFailure(RequestErrors.Describe(e, LoadFailedText));
                    break;
            }
        }

        void ShowLoadFailure(string message)
        {
            _loadFailed = true;
            _question.ShowMessage(message + RequestErrors.ServerHint);
            _boardView.View.ShowMessage(message + RequestErrors.ServerHint, canRetry: true);
        }

        /// <summary>Shows a loaded game, new or, with what was <paramref name="saved"/> of it, resumed.</summary>
        void StartGame(BoardRun run, BoardProgress saved)
        {
            _game.Run = run;
            _saves.Track(run, _request, saved);
            if (run.LoadError != null)
                Debug.LogWarning($"The board has {run.Count} questions; loading more failed: {run.LoadError.Message}", this);
            if (saved != null && run.Count < saved.questionIds.Length)
                Debug.LogWarning($"{saved.questionIds.Length - run.Count} of the saved board's questions are no longer served.", this);
            ShowGameKind();
            _story.LoadCatalog(_request.Kind);
            // Before the board shows, which saves the game with its time.
            _timer.Start(saved?.elapsedSeconds ?? 0);
            if (!_boardView.Show())
            {
                _timer.Reset();
                return;
            }
            RenderHeader();
            if (saved != null)
                ShowWhereLeft(saved.openQuestionId);
            // A new freeflow game starts with the search it is played through.
            else if (!_newBoard.IsOpen)
                _search.Open();
            SaveProgress();
        }

        /// <summary>Back to the question that was on screen, as it was; else the board, with its results if done.</summary>
        void ShowWhereLeft(string openQuestionId)
        {
            // The new-board modal, opened while resuming, belongs to the board: the question waits for it to close.
            // The search modal works over either view, so the question opens underneath it.
            if (_game.Run.TryOpen(openQuestionId, out var session))
            {
                if (_newBoard.IsOpen)
                    _questionToReopen = openQuestionId;
                else
                    PlayQuestion(session, type: false);
            }
            else if (_game.Run.IsDone)
            {
                if (_newBoard.IsOpen)
                    _game.IsFinished = true;
                else
                    ShowBoardResults();
            }
        }

        void SaveProgress() => _saves.Save(_timer.Seconds,
            _game.View == ScreenView.Question ? _game.Session?.Current.Id : _questionToReopen);

        // ---------- choosing a game ----------

        /// <summary>
        /// The header's New Game, there in every view: the capability map, from which the next board is chosen. On the
        /// map itself it chooses a board by what the map doesn't have.
        /// </summary>
        void OnNewGamePressed()
        {
            if (_game.View == ScreenView.CapabilityMap)
                OpenNewBoard();
            else
                ShowCapabilityMap();
        }

        void OpenNewBoard()
        {
            if (_game.View == ScreenView.Question)
                return;
            // The modal takes the finished board's results' place; closing it brings them back.
            _results.SetVisible(false);
            _newBoard.Open(_request);
        }

        /// <summary>The new-board modal was dismissed: back to what it covered.</summary>
        void OnNewBoardDismissed()
        {
            if (_game.Run != null && _game.Run.TryOpen(_questionToReopen, out var session))
                PlayQuestion(session, type: false);
            else if (_game.IsFinished && _game.View == ScreenView.Board)
                _results.SetVisible(true);
        }

        /// <summary>Remembers the choice and starts its board.</summary>
        void StartBoard(BoardRequest request)
        {
            if (request == null)
                return;
            // The board on screen is saved before the request changes.
            SaveProgress();
            _request = request;
            BoardChoiceStore.Save(request);
            _saves.ChooseNewBoard();
            _newBoard.Hide();
            LoadGame();
        }

        /// <summary>Resumes a saved game, the newest without an id, also after a chosen board failed to load.</summary>
        void ResumeSaved(string roundId = null)
        {
            _saves.ChooseSaved(roundId);
            LoadGame();
        }

        void ResumeQuest(string roundId)
        {
            // The game on screen: back to it, from the map or the board.
            if (_game.Run?.RoundId == roundId)
                LeaveCapabilityMap();
            else
                ResumeSaved(roundId);
        }

        // ---------- what features report ----------

        void OnBoardLaidOut()
        {
            _story.Announce();
            SaveProgress();
        }

        void OnQuestionRendered()
        {
            RenderNumbers();
            // Going on from question to question never passes the board, which sets the line otherwise.
            if (_campaign.IsActive)
                _story.RenderProgress();
        }

        void OnQuestionPlayed()
        {
            _campaign.LoadTexts();
            SaveProgress();
        }

        void OnCampaignTextsLoaded()
        {
            if (_game.View == ScreenView.Question)
                _question.Render();
            if (_game.IsFinished)
                _results.ShowStory(_campaign.EndingText);
            else if (_game.View == ScreenView.Board && !_boardView.View.ShowsNotice)
                _story.Announce();
        }

        void OnServerChanged()
        {
            _newBoard.ResetOptions();
            _capabilityMap.ResetMaps();
            if (_game.View == ScreenView.CapabilityMap && _game.Run == null)
                _capabilityMap.Refresh();
            else
                LoadGame();
        }

        void OnFontStepChanged()
        {
            // Boxes and labels were measured at the old size.
            _map.Reset();
            _answerInfo.Reset();
            _capabilityMap.ResetLayout();
        }

        void ShowGameKind()
        {
            _search.RenderButton();
            _question.ShowGameKind();
        }

        void RenderHeader()
        {
            RenderNumbers();
            _story.RenderProgress();
        }

        /// <summary>The header's numbers and the campaign's meter. The last answer stops the time.</summary>
        void RenderNumbers()
        {
            if (_game.Run is { IsComplete: true })
                _timer.Stop();
            _header.ShowProgress(_game.Run);
            _campaign.RenderMeter();
        }

        // ---------- the end of a game ----------

        void ShowBoardResults()
        {
            // A finished board takes no new questions, and a result chosen here would open under the results.
            _search.Close();
            _game.IsFinished = true;
            _results.ShowStory(_campaign.EndingText);
            _results.Show("Board Complete", $"You scored {_game.Run.Score} / {_game.Run.Count}");
            _campaign.LoadTexts();
        }

        // ---------- freeflow ----------

        void OpenSearchFromHome()
        {
            if (_game.View == ScreenView.Board && !_newBoard.IsOpen)
                _search.Open();
        }

        /// <summary>Next on an answered freeflow question: back home and on to search for the next one.</summary>
        void SearchNextQuestion()
        {
            BackToBoard();
            if (_game.View == ScreenView.Board)
                _search.Open();
        }

        /// <summary>
        /// Ends the freeflow game: the clock stops, the save goes (an ended game isn't resumed) and the results show.
        /// Not while a request runs.
        /// </summary>
        void EndFreeflow()
        {
            if (!_game.IsFreeflow || _game.IsFinished || _game.IsBusy)
                return;
            BackToBoard();
            if (_game.View != ScreenView.Board)
                return;
            _game.Modals.CloseAll();
            _timer.Stop();
            _game.IsFinished = true;
            _saves.DeleteCurrent();
            var run = _game.Run;
            _results.ShowStory(null);
            _results.Show("Game Over", run.AnsweredCount == 0
                ? "No questions answered."
                : $"You scored {run.Score} / {run.AnsweredCount} · {run.Gold} gold in {BoardClock.Format(_timer.Seconds)}");
        }
    }
}
