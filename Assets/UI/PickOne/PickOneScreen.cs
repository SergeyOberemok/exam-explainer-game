using System;
using System.Collections.Generic;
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
    /// Drives the PickOne screen: starts a round from the question service and puts its questions on the board
    /// (see PickOneScreen.Board.cs). An opened crate shows its question (the story beat, the briefing item by item,
    /// then the ask), and the screen handles card picks (click or keys 1-4), 50/50 (click or F), Next, Play Again
    /// and Retry (click, Enter or Space) and the final score. The linear exam (lives, loading more as it goes) is
    /// still here for a session that isn't from the board, but nothing starts one now.
    /// Answers and 50/50 are checked by the round,
    /// so they run asynchronously; a failed request leaves the question as it was and shows a message.
    /// The search modal (header button or /) finds questions by text; choosing one plays it right away, adding it
    /// to the round if it isn't on the board. The map modal (MAP chip or M) draws the question's flow with its answers, and after
    /// answering the resolution's flow (←/→ switch).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed partial class PickOneScreen : MonoBehaviour
    {
        const string HiddenClass = "is-hidden";
        const string ActiveTabClass = "panel-tab--active";
        const string PracticeClass = "screen--practice";
        /// <summary>Icons shown for the question; the rest would crowd out the text.</summary>
        const int MaxQuestionEntities = 8;
        const string ResultsHiddenClass = "results--hidden";
        const string LoadingText = "Loading question…";
        const string LoadFailedText = "Could not load questions.";
        const string NoQuestionsText = "No questions are available.";
        const string AnswerFailedText = "Could not check that answer. Pick again to retry.";
        const string FiftyFiftyFailedText = "50/50 is unavailable right now. Try again.";
        const string RevealFailedText = "Reveal is unavailable right now. Try again.";
        const string NoRevealLeftText = "No Reveal left: earn one on a secret crate.";
        const string SkillEarnedText = "Skill unlocked: Reveal +1";
        const string SkillStatusClass = "status-text--skill";
        const string SearchHintText = "Type at least 2 characters to search all questions.";
        const string SearchingText = "Searching…";
        const string SearchFailedText = "Search failed. Check the connection and try again.";
        const string SearchUnavailableText = "Search is unavailable.";
        const string AddingText = "Adding the question to this round…";
        const string AddFailedText = "Could not add that question. Choose it again to retry.";
        const string QuestionChangedText =
            "That question was edited since this board started. Start a new board to play it.";
        const string RoundFullText =
            "This game holds 500 questions, the most it can. End it and start a new one to keep playing.";
        const string WithdrawnText = "That question was withdrawn, so it can't be played.";
        const string NoRoundText = "Wait for the round to load, then choose a question.";
        const string LoadingMoreText = "Loading more questions…";
        const string LoadMoreFailedText = "Could not load more questions. Press Next to retry.";
        const string RateLimitedText = "Too many requests. Wait a moment, then try again.";

        /// <summary>Time between one card turning over after an answer and the next.</summary>
        const long FlipStaggerMs = 90;

        /// <summary>
        /// The question's parts type like someone writing instructions: a little faster than one long text, each
        /// part capped on its own, with a short breath before the next.
        /// </summary>
        static readonly TypewriterOptions QuestionTyping = new(110f, 2.5f, 0.1f);
        const float QuestionStepGapSeconds = 0.25f;

        [SerializeField] VisualTreeAsset _answerCardTemplate;

        // One key per answer, up to Question.MaxAnswers.
        static readonly Key[] DigitKeys =
            { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6 };
        static readonly Key[] NumpadKeys =
            { Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4, Key.Numpad5, Key.Numpad6 };
        static readonly Key[] NextKeys = { Key.Enter, Key.NumpadEnter, Key.Space };

        readonly List<AnswerCardView> _cards = new();
        IQuestionService _questionService;
        ExamSession _session;

        // Cancels the round load and any answer, 50/50 or play-now request; replaced for every new round.
        CancellationTokenSource _roundCancellation;
        bool _loadFailed;

        // Cancels the running search; replaced for every search.
        CancellationTokenSource _searchCancellation;
        IReadOnlyList<Question> _searchResults = Array.Empty<Question>();
        string _playedFromSearchId;
        SearchPanelView _search;
        VisualElement _searchButton;

        // The server modal; its test request is cancelled by the next one, by closing and on disable.
        ServerSettingsView _server;
        CancellationTokenSource _serverCancellation;

        // The learned questions modal (Settings ▸ Learned questions…) and its request.
        LearnedResetView _learned;
        CancellationTokenSource _learnedCancellation;

        // The settings dropdown (font size, server); the font step is a class on the screen element.
        SettingsMenuView _settings;
        VisualElement _settingsButton;
        VisualElement _screen;
        SafeAreaView _safeArea;
        FontStep _fontStep;

        FlowMapView _map;
        VisualElement _mapButton;

        CriteriaView _criteria;
        AnswerInfoView _answerInfo;
        int _infoIndex;
        VisualElement _criteriaButton;

        /// <summary>Which map the modal shows; set when it opens and by its tabs.</summary>
        FlowMapKind _mapKind;

        /// <summary>The answer whose steps the modal shows while <see cref="_mapKind"/> is <see cref="FlowMapKind.Answer"/>.</summary>
        int _mapAnswer = -1;

        Label _categoryLabel;
        VisualElement _chapterChip;
        VisualElement _originalChip;
        VisualElement _devIdChip;
        Label _devIdLabel;
        Label _chapterLabel;
        Label _storyBeat;
        Label _storyOutcome;
        Label _resolutionRule;
        QuestionPartsView _questionParts;
        VisualElement _difficultyChip;
        Label _difficultyLabel;
        VisualElement _pickChip;
        Label _pickLabel;
        VisualElement _objectiveChip;
        Label _objectiveLabel;
        VisualElement _panelTabs;
        VisualElement _debriefTab;
        VisualElement _questionTab;
        VisualElement _misconceptionSection;
        Label _misconceptionText;
        VisualElement _analogySection;
        Label _analogySetup;
        Label _analogyPayoff;

        /// <summary>The player asked to see the scenario paragraph of the current question again.</summary>
        bool _showScenario;

        /// <summary>
        /// The answered question's panel shows the question instead of its debrief; reset per question, so an
        /// answer opens the debrief.
        /// </summary>
        bool _showQuestionAfterAnswer;

        /// <summary>Types a new question's beat, briefing rows and ask one after another.</summary>
        TypingSequence _typing;

        /// <summary>What the question panel showed at the last redraw; a change scrolls it back to the top.</summary>
        string _panelView;
        VisualElement _questionIcon;
        EntityStripView _questionEntities;
        ScrollView _questionScroll;
        Label _questionText;
        VisualElement _explanationSection;
        Label _explanationText;
        Label _progressLabel;
        Label _progressPercent;
        VisualElement _progressFill;
        VisualElement _progress;
        Label _scoreLabel;
        Label _scorePercent;
        Label _goldLabel;
        Label _timerLabel;
        VisualElement _cardsRow;

        /// <summary>The split between the question and the cards: which has the room.</summary>
        PlaySplitView _split;
        VisualElement _fiftyFiftyButton;
        Label _fiftyFiftyCount;
        VisualElement _revealButton;
        Label _revealCount;
        VisualElement _highlightButton;

        /// <summary>Classic: the player turned the keywords on (K); they stay on across the board's questions.</summary>
        bool _highlightsOn;
        Label _streakText;
        Label _statusText;
        Button _nextButton;
        Button _showAnswerButton;
        Button _endGameButton;
        Button _retryButton;
        VisualElement _resultsOverlay;
        Label _resultsTitle;
        Label _resultsScore;
        Button _playAgainButton;
        VisualElement _exitButton;
        List<VisualElement> _hearts;

        static void OnExitClicked(ClickEvent evt)
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        void OnEnable()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            _categoryLabel = root.Q<Label>("categoryLabel");
            _chapterChip = root.Q("chapterChip");
            _originalChip = root.Q("originalChip");
            _chapterLabel = root.Q<Label>("chapterLabel");
            _storyBeat = root.Q<Label>("storyBeat");
            _storyOutcome = root.Q<Label>("storyOutcome");
            _resolutionRule = root.Q<Label>("resolutionRule");
            _questionParts = new QuestionPartsView(root.Q("questionParts"));
            _questionParts.Toggled += OnBriefingGroupToggled;
            _difficultyChip = root.Q("difficultyChip");
            _difficultyLabel = root.Q<Label>("difficultyLabel");
            _pickChip = root.Q("pickChip");
            _pickLabel = root.Q<Label>("pickLabel");
            _objectiveChip = root.Q("objectiveChip");
            _objectiveLabel = root.Q<Label>("objectiveLabel");
            _panelTabs = root.Q("panelTabs");
            _debriefTab = root.Q("debriefTab");
            _questionTab = root.Q("questionTab");
            _debriefTab.RegisterCallback<ClickEvent>(OnDebriefTabClicked);
            _questionTab.RegisterCallback<ClickEvent>(OnQuestionTabClicked);
            _misconceptionSection = root.Q("misconceptionSection");
            _misconceptionText = root.Q<Label>("misconceptionText");
            _analogySection = root.Q("analogySection");
            _analogySetup = root.Q<Label>("analogySetup");
            _analogyPayoff = root.Q<Label>("analogyPayoff");
            _chapterChip.RegisterCallback<ClickEvent>(OnChapterClicked);
            _originalChip.RegisterCallback<ClickEvent>(OnChapterClicked);
            _devIdChip = root.Q("devIdChip");
            _devIdLabel = root.Q<Label>("devIdLabel");
            _devIdChip.RegisterCallback<ClickEvent>(OnDevIdClicked);
            _questionIcon = root.Q("questionIcon");
            _questionEntities = new EntityStripView(root.Q("questionEntities"), compact: false, maxShown: MaxQuestionEntities);
            _questionScroll = root.Q<ScrollView>("questionScroll");
            _questionText = root.Q<Label>("questionText");
            // The question's font is a Dynamic OS font: without the system's Verdana it draws no text at all.
            if (Array.IndexOf(Font.GetOSInstalledFontNames(), "Verdana") >= 0)
                _questionText.AddToClassList("question__text--verdana");
            _typing = new TypingSequence(_questionScroll, QuestionTyping, QuestionStepGapSeconds);
            _typing.StepStarted += OnTypingStepStarted;
            _questionScroll.RegisterCallback<ClickEvent>(OnQuestionPanelClicked);
            _explanationSection = root.Q("explanationSection");
            _explanationText = root.Q<Label>("explanationText");
            _progressLabel = root.Q<Label>("progressLabel");
            _progressPercent = root.Q<Label>("progressPercent");
            _progressFill = root.Q("progressFill");
            _progress = root.Q("progress");
            _scoreLabel = root.Q<Label>("scoreLabel");
            _scorePercent = root.Q<Label>("scorePercent");
            _goldLabel = root.Q<Label>("goldLabel");
            _timerLabel = root.Q<Label>("timerLabel");
            _cardsRow = root.Q("cardsRow");
            _split = new PlaySplitView(root.Q("playSplit"), root.Q("questionSection"), root.Q("splitDivider"), _cardsRow);
            _fiftyFiftyButton = root.Q("fiftyFiftyButton");
            _fiftyFiftyCount = root.Q<Label>("fiftyFiftyCount");
            _revealButton = root.Q("revealButton");
            _revealCount = root.Q<Label>("revealCount");
            _highlightButton = root.Q("highlightButton");
            _streakText = root.Q<Label>("streakText");
            _statusText = root.Q<Label>("statusText");
            _nextButton = root.Q<Button>("nextButton");
            _showAnswerButton = root.Q<Button>("showAnswerButton");
            _endGameButton = root.Q<Button>("endGameButton");
            _retryButton = root.Q<Button>("retryButton");
            _resultsOverlay = root.Q("resultsOverlay");
            _resultsTitle = root.Q<Label>("resultsTitle");
            _resultsScore = root.Q<Label>("resultsScore");
            _playAgainButton = root.Q<Button>("playAgainButton");

            _exitButton = root.Q("exitButton");
            _searchButton = root.Q("searchButton");
            _hearts = root.Q("hearts").Children().ToList();
            _search = new SearchPanelView(root);

            _exitButton.RegisterCallback<ClickEvent>(OnExitClicked);
            _searchButton.RegisterCallback<ClickEvent>(OnSearchClicked);
            _search.TextChanged += OnSearchTextChanged;
            _search.Chosen += OnSearchResultChosen;
            _search.CloseRequested += CloseSearch;
            _screen = root.Q("screen");
            _safeArea = new SafeAreaView(root);
            _fontStep = FontScaleStore.Load();
            ApplyFontStep(_fontStep);
            _settingsButton = root.Q("settingsButton");
            _settingsButton.RegisterCallback<ClickEvent>(OnSettingsClicked);
            _settings = new SettingsMenuView(root);
            _settings.FontStepChosen += OnFontStepChosen;
            _settings.ServerRequested += OnSettingsServerRequested;
            _settings.LearnedRequested += OnSettingsLearnedRequested;
            _settings.CloseRequested += CloseSettings;
            _learned = new LearnedResetView(root);
            _learned.ResetRequested += OnLearnedResetRequested;
            _learned.CloseRequested += CloseLearned;
            _server = new ServerSettingsView(root);
            _server.TestRequested += OnServerTestRequested;
            _server.Saved += OnServerSaved;
            _server.CloseRequested += CloseServer;
            _mapButton = root.Q("mapButton");
            _mapButton.RegisterCallback<ClickEvent>(OnMapClicked);
            _map = new FlowMapView(root);
            _map.CloseRequested += CloseMap;
            _map.KindRequested += ShowMapKind;
            _criteriaButton = root.Q("criteriaButton");
            _criteriaButton.RegisterCallback<ClickEvent>(OnCriteriaClicked);
            _criteria = new CriteriaView(root);
            _criteria.CloseRequested += CloseCriteria;
            _answerInfo = new AnswerInfoView(root);
            _answerInfo.CloseRequested += CloseAnswerInfo;
            _fiftyFiftyButton.RegisterCallback<ClickEvent>(OnFiftyFiftyClicked);
            _revealButton.RegisterCallback<ClickEvent>(OnRevealClicked);
            _highlightButton.RegisterCallback<ClickEvent>(OnHighlightClicked);
            _nextButton.clicked += OnNextPressed;
            _showAnswerButton.clicked += OnShowAnswerPressed;
            _endGameButton.clicked += EndFreeflow;
            _retryButton.clicked += LoadRound;
            _playAgainButton.clicked += OnPlayAgain;
            _cardsRow.Clear();
            _cards.Clear();
            _screen.AddToClassList(PracticeClass);
            EnableBoard(root);

            // Every launch starts on the capability map; a saved board is resumed from there.
            ShowCapabilityMap();

            // On a device nothing listens on the default loopback address, so ask for the server straight away.
            if (!Application.isEditor && ApiEndpointStore.Saved == null
                && ApiEndpointStore.IsLoopback(ExamApiSettings.Load().BaseUrl))
                OpenServer(ServerFirstRunText);
        }

        void OnDisable()
        {
            // Before anything is torn down: it needs the run and the question on screen.
            SaveProgress();
            CancelRound();
            CancelSearch();
            CancelServerTest();
            CancelLearned();
            DisableBoard();
            _settingsButton?.UnregisterCallback<ClickEvent>(OnSettingsClicked);
            if (_settings != null)
            {
                _settings.FontStepChosen -= OnFontStepChosen;
                _settings.ServerRequested -= OnSettingsServerRequested;
                _settings.LearnedRequested -= OnSettingsLearnedRequested;
                _settings.CloseRequested -= CloseSettings;
                _settings.Dispose();
                _settings = null;
            }
            if (_learned != null)
            {
                _learned.ResetRequested -= OnLearnedResetRequested;
                _learned.CloseRequested -= CloseLearned;
                _learned.Dispose();
                _learned = null;
            }
            if (_server != null)
            {
                _server.TestRequested -= OnServerTestRequested;
                _server.Saved -= OnServerSaved;
                _server.CloseRequested -= CloseServer;
                _server.Dispose();
                _server = null;
            }
            if (_typing != null)
            {
                _typing.Complete();
                _typing.StepStarted -= OnTypingStepStarted;
            }
            _questionScroll?.UnregisterCallback<ClickEvent>(OnQuestionPanelClicked);
            if (_questionParts != null)
                _questionParts.Toggled -= OnBriefingGroupToggled;
            _split?.Dispose();
            _split = null;
            _session = null;
            _exitButton?.UnregisterCallback<ClickEvent>(OnExitClicked);
            _chapterChip?.UnregisterCallback<ClickEvent>(OnChapterClicked);
            _originalChip?.UnregisterCallback<ClickEvent>(OnChapterClicked);
            _debriefTab?.UnregisterCallback<ClickEvent>(OnDebriefTabClicked);
            _questionTab?.UnregisterCallback<ClickEvent>(OnQuestionTabClicked);
            _devIdChip?.UnregisterCallback<ClickEvent>(OnDevIdClicked);
            _searchButton?.UnregisterCallback<ClickEvent>(OnSearchClicked);
            if (_search != null)
            {
                _search.TextChanged -= OnSearchTextChanged;
                _search.Chosen -= OnSearchResultChosen;
                _search.CloseRequested -= CloseSearch;
                _search.Dispose();
                _search = null;
            }
            _mapButton?.UnregisterCallback<ClickEvent>(OnMapClicked);
            if (_map != null)
            {
                _map.CloseRequested -= CloseMap;
                _map.KindRequested -= ShowMapKind;
                _map.Dispose();
                _map = null;
            }
            _criteriaButton?.UnregisterCallback<ClickEvent>(OnCriteriaClicked);
            if (_criteria != null)
            {
                _criteria.CloseRequested -= CloseCriteria;
                _criteria.Dispose();
                _criteria = null;
            }
            if (_answerInfo != null)
            {
                _answerInfo.CloseRequested -= CloseAnswerInfo;
                _answerInfo.Dispose();
                _answerInfo = null;
            }
            _fiftyFiftyButton?.UnregisterCallback<ClickEvent>(OnFiftyFiftyClicked);
            _revealButton?.UnregisterCallback<ClickEvent>(OnRevealClicked);
            _highlightButton?.UnregisterCallback<ClickEvent>(OnHighlightClicked);
            if (_nextButton != null)
                _nextButton.clicked -= OnNextPressed;
            if (_showAnswerButton != null)
                _showAnswerButton.clicked -= OnShowAnswerPressed;
            if (_endGameButton != null)
                _endGameButton.clicked -= EndFreeflow;
            if (_retryButton != null)
            {
                _retryButton.clicked -= LoadRound;
                _playAgainButton.clicked -= OnPlayAgain;
            }
        }

        void Update()
        {
            // Before the keyboard check: a phone may have none.
            _safeArea.Refresh();
            RenderTimer();

            var keyboard = Keyboard.current;
            if (keyboard == null)
                return;

            if (_settings.IsOpen)
            {
                if (keyboard[Key.Escape].wasPressedThisFrame)
                    CloseSettings();
                return;
            }

            if (_server.IsOpen)
            {
                if (keyboard[Key.Escape].wasPressedThisFrame)
                    CloseServer();
                return;
            }

            if (_learned.IsOpen)
            {
                if (keyboard[Key.Escape].wasPressedThisFrame)
                    CloseLearned();
                return;
            }

            if (_quests.IsOpen)
            {
                if (keyboard[Key.Escape].wasPressedThisFrame)
                    CloseQuests();
                else if (keyboard[Key.DownArrow].wasPressedThisFrame)
                    _quests.Move(1);
                else if (keyboard[Key.UpArrow].wasPressedThisFrame)
                    _quests.Move(-1);
                else if (keyboard[Key.Enter].wasPressedThisFrame || keyboard[Key.NumpadEnter].wasPressedThisFrame)
                    _quests.ResumeSelected();
                return;
            }

            if (_newBoard.IsOpen)
            {
                HandleNewBoardKeys(keyboard);
                return;
            }

            if (_legend.IsOpen)
            {
                if (keyboard[Key.Escape].wasPressedThisFrame)
                    CloseLegend();
                return;
            }

            if (_domainPanel.IsOpen)
            {
                if (keyboard[Key.Escape].wasPressedThisFrame)
                    CloseDomainPanel();
                return;
            }

            // While the modal is open, keys belong to it and to its text field, not to the question.
            if (_search.IsOpen)
            {
                HandleSearchKeys(keyboard);
                return;
            }

            // The map's keys come next, so M or Esc closes it before any shortcut of the question.
            if (_map.IsOpen)
            {
                HandleMapKeys(keyboard);
                return;
            }

            if (_answerInfo.IsOpen)
            {
                if (keyboard[Key.Escape].wasPressedThisFrame)
                    CloseAnswerInfo();
                return;
            }

            if (_criteria.IsOpen)
            {
                if (keyboard[Key.Escape].wasPressedThisFrame || keyboard[Key.C].wasPressedThisFrame)
                {
                    CloseCriteria();
                    CloseAnswerInfo();
                }
                return;
            }

            if (_view == ScreenView.CapabilityMap)
            {
                HandleCapabilityMapKeys(keyboard);
                return;
            }

            if (_view == ScreenView.Board)
            {
                HandleBoardKeys(keyboard);
                return;
            }

            // After the modals, so Esc (Back on Android) closes them first.
            if (keyboard[Key.Escape].wasPressedThisFrame)
            {
                BackToBoard();
                return;
            }

            if (keyboard[Key.M].wasPressedThisFrame && CanOpenMap)
            {
                OpenMap();
                return;
            }

            if (keyboard[Key.C].wasPressedThisFrame && CanOpenCriteria)
            {
                OpenCriteria();
                return;
            }

            if (keyboard[Key.Slash].wasPressedThisFrame && CanOpenSearch)
            {
                OpenSearch();
                return;
            }

            if (_session == null)
            {
                if (_loadFailed && WasNextKeyPressed(keyboard))
                    LoadRound();
                return;
            }

            if (_session.IsFinished)
            {
                if (WasNextKeyPressed(keyboard))
                    LoadRound();
                return;
            }

            // Enter or Space while the question is still typing shows it all at once.
            if (_typing.IsPlaying && WasNextKeyPressed(keyboard))
            {
                _typing.Complete();
                return;
            }

            if (keyboard[Key.F].wasPressedThisFrame)
            {
                OnFiftyFiftyPressed();
                return;
            }

            if (keyboard[Key.G].wasPressedThisFrame)
            {
                OnShowAnswerPressed();
                return;
            }

            if (keyboard[Key.H].wasPressedThisFrame)
            {
                OnRevealPressed();
                return;
            }

            if (keyboard[Key.K].wasPressedThisFrame)
            {
                OnHighlightPressed();
                return;
            }

            if (keyboard[Key.Q].wasPressedThisFrame)
            {
                ShowQuestionAfterAnswer(!_showQuestionAfterAnswer);
                return;
            }

            // Tab gives the room to the other side: the question to read, or the cards to choose from.
            if (keyboard[Key.Tab].wasPressedThisFrame)
            {
                _split.Toggle();
                return;
            }

            if (WasNextKeyPressed(keyboard))
            {
                OnNextPressed();
                return;
            }

            for (var i = 0; i < DigitKeys.Length && i < _cards.Count; i++)
            {
                if (keyboard[DigitKeys[i]].wasPressedThisFrame || keyboard[NumpadKeys[i]].wasPressedThisFrame)
                {
                    // A revealed, tried or picked card's key turns it over.
                    if (_session != null && (_session.IsRevealed || _session.IsTried(i) || _session.IsPicked(i)))
                        _cards[i].Toggle();
                    else
                        OnCardSelected(i);
                    return;
                }
            }
        }

        static bool WasNextKeyPressed(Keyboard keyboard)
        {
            foreach (var key in NextKeys)
            {
                if (keyboard[key].wasPressedThisFrame)
                    return true;
            }
            return false;
        }

        void CancelRound()
        {
            _roundCancellation?.Cancel();
            _roundCancellation?.Dispose();
            _roundCancellation = null;
        }

        /// <summary>
        /// Loads the board: the saved one, resumed, or a new round. A round's answers are recorded where it is
        /// held, so it can't be replayed.
        /// </summary>
        async void LoadRound()
        {
            // A board about to be replaced (a changed server) is resumed from here.
            SaveProgress();
            _session = null;
            _loadFailed = false;
            CloseSearch();
            CloseLegend();
            CloseMap();
            _map.Reset();
            _answerInfo.ResetDiagram();
            _mapButton.AddToClassList(HiddenClass);
            CloseCriteria();
            CloseAnswerInfo();
            _criteriaButton.AddToClassList(HiddenClass);
            ClearSearch();
            _resultsOverlay.AddToClassList(ResultsHiddenClass);
            _retryButton.AddToClassList(HiddenClass);
            _nextButton.AddToClassList(HiddenClass);
            _showAnswerButton.AddToClassList(HiddenClass);
            _endGameButton.AddToClassList(HiddenClass);
            _explanationSection.AddToClassList(HiddenClass);
            _fiftyFiftyButton.SetEnabled(false);
            _revealButton.SetEnabled(false);
            _typing.Stop();
            _questionParts.Bind(null);
            _storyBeat.AddToClassList(HiddenClass);
            _cardsRow.Clear();
            _cards.Clear();
            _panelView = null;
            ShowStatus(null);
            HighlightText.SetPlain(_questionText, LoadingText);
            _session = null;
            _resultsOverlay.AddToClassList(ResultsHiddenClass);
            ResetBoard();

            CancelRound();
            _roundCancellation = new CancellationTokenSource();
            var token = _roundCancellation.Token;

            BoardLoad loaded;
            try
            {
                // Created here rather than in OnEnable, so bad settings end in the Retry message too.
                EnsureQuestionService();
                loaded = await LoadRunAsync(token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ResumeFailedException e)
            {
                if (token.IsCancellationRequested)
                    return;
                Debug.LogException(e.InnerException, this);
                ShowLoadFailure(IsRateLimited(e.InnerException) ? RateLimitedText : ResumeFailedText);
                return;
            }
            catch (NoQuestionsException e)
            {
                if (token.IsCancellationRequested)
                    return;
                Debug.LogWarning(e.Message, this);
                ShowLoadFailure(_boardRequest.NewOnly
                    ? "You've learned every question this board could hold. Choose ALL [L] in New Game [N], " +
                      "or reset what you learned in Settings."
                    : _boardRequest.Filter == BoardFilter.All
                    ? NoQuestionsText
                    : $"No playable questions match {_boardRequest.Describe()}. Choose another board with New Game [N].");
                return;
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested)
                    return;
                Debug.LogException(e, this);
                ShowLoadFailure(IsRateLimited(e) ? RateLimitedText : LoadFailedText);
                return;
            }

            if (token.IsCancellationRequested)
                return;

            if (loaded.Run == null)
            {
                ShowLoadFailure(OtherServerText);
                return;
            }
            StartBoard(loaded.Run, loaded.Saved);
            if (loaded.Expired)
                _boardView.ShowBanner(ExpiredText);
        }

        /// <summary>The question service, created on first use (a new server drops it).</summary>
        void EnsureQuestionService()
        {
            if (_questionService != null)
                return;
#if !UNITY_EDITOR
            // In a player the API assembly always registers itself; mock questions there mean a broken build.
            if (QuestionServices.Factory == null)
                Debug.LogError("No question service is registered; the game is showing mock questions.", this);
#endif
            _questionService = QuestionServices.Create();
        }

        void ShowLoadFailure(string message)
        {
            _loadFailed = true;
            _typing.Stop();
            HighlightText.SetPlain(_questionText, message + ServerHintText);
            _boardView.ShowMessage(message + ServerHintText, canRetry: true);
        }

        void ShowStatus(string message)
        {
            _statusText.text = message ?? string.Empty;
            _statusText.EnableInClassList(HiddenClass, string.IsNullOrEmpty(message));
            _statusText.RemoveFromClassList(SkillStatusClass);
        }

        void ShowCurrentQuestion(bool type = true)
        {
            var question = _session.Current;
            _categoryLabel.text = question.Section?.ToUpperInvariant();

            ShowStatus(null);
            CloseMap();
            _showScenario = false;
            _showQuestionAfterAnswer = false;
            // What the player opened or closed in a briefing lasts for that question only.
            _questionParts.Reset();
            EnsureCardCount(question.Answers.Count);
            // A new question is read first; the cards wait in one row until the player wants them.
            _split.SetCardCount(question.Answers.Count);
            _split.SetFocus(PlayFocus.Question);
            // The cards are reused: clear a Reveal left from the last question, so this one's blinks as it shows.
            foreach (var card in _cards)
                card.SetRevealed(false);
            RenderPrompt(animateQuestion: type);
        }

        // Shows the question id, in every build, so it can be copied and looked up in the database.
        void RenderDevId(string id)
        {
            var show = !string.IsNullOrEmpty(id);
            if (show)
                _devIdLabel.text = $"ID {id}";
            _devIdChip.EnableInClassList(HiddenClass, !show);
        }

        void OnDevIdClicked(ClickEvent evt)
        {
            var id = _session?.Current?.Id;
            if (string.IsNullOrEmpty(id))
                return;
            GUIUtility.systemCopyBuffer = id;
            _devIdLabel.text = "COPIED";
            _devIdChip.schedule.Execute(() => _devIdLabel.text = $"ID {_session?.Current?.Id}").StartingIn(1200);
        }

        /// <summary>
        /// The original text normally shows without its scenario paragraph (the chapter stands for it); the
        /// chapter chip, or the ORIGINAL chip of a decomposed question, brings the whole text back for the
        /// current question.
        /// </summary>
        void OnChapterClicked(ClickEvent evt)
        {
            if (_session?.Current == null || _session.IsFinished)
                return;
            _showScenario = !_showScenario;
            // The text it changes is on the question tab.
            if (_session.IsRevealed)
                _showQuestionAfterAnswer = true;
            _split.SetFocus(PlayFocus.Question);
            RenderPrompt();
        }

        void OnDebriefTabClicked(ClickEvent evt) => ShowQuestionAfterAnswer(false);

        void OnQuestionTabClicked(ClickEvent evt) => ShowQuestionAfterAnswer(true);

        /// <summary>Switches an answered question's panel between its debrief and the question (Q).</summary>
        void ShowQuestionAfterAnswer(bool show)
        {
            if (_session?.Current == null || _session.IsFinished || !_session.IsRevealed)
                return;
            _showQuestionAfterAnswer = show;
            // Either tab is something to read.
            _split.SetFocus(PlayFocus.Question);
            RenderPrompt();
        }

        /// <summary>"dev-tools" and "incident" as "DEV TOOLS · INCIDENT".</summary>
        static string ChapterText(Question question)
        {
            var chapter = question.Scenario.Replace('-', ' ').ToUpperInvariant();
            return string.IsNullOrEmpty(question.Stage)
                ? chapter
                : $"{chapter} · {question.Stage.Replace('-', ' ').ToUpperInvariant()}";
        }

        /// <summary>
        /// Shows the current text and state. Used for a new question, an answer, a 50/50 and a scenario toggle.
        /// A new question shows its briefing item by item and then types its ask; the other redraws leave a
        /// running animation alone, except an answer or a different text, which show everything at once.
        /// </summary>
        void RenderPrompt(bool animateQuestion = false)
        {
            var question = _session.Current;
            var answered = _session.IsCurrentAnswered;
            // While exploring, the question is answered but its key stays hidden.
            var revealed = _session.IsRevealed;
            var review = revealed ? _session.CurrentReview.Review : null;

            RenderProgress();
            _boardBackButton.SetEnabled(!_session.IsBusy);

            // A decomposed question shows its briefing, fact by fact, and then its ask; otherwise the stem (the
            // chapter stands for the scenario paragraph). The chapter and ORIGINAL chips bring back the whole text.
            var ask = _showScenario ? null : question.Ask?.Text;
            var text = _showScenario ? question.Text : ask ?? question.OriginalText;
            // Once answered, the panel shows the debrief or, on the question tab, the question without it.
            var debrief = revealed && !_showQuestionAfterAnswer;
            var briefing = ask != null && !debrief ? question.Briefing : null;
            _questionText.EnableInClassList(HiddenClass, debrief);
            _panelTabs.EnableInClassList(HiddenClass, !revealed);
            _debriefTab.EnableInClassList(ActiveTabClass, debrief);
            _questionTab.EnableInClassList(ActiveTabClass, revealed && !debrief);
            var showBeat = !debrief && !string.IsNullOrEmpty(question.Beat);
            _storyBeat.EnableInClassList(HiddenClass, !showBeat);
            var phrases = HighlightPhrases();
            if (animateQuestion && !answered)
            {
                // Typed one after another, like someone writing the player instructions: the beat, each fact
                // of the briefing, then the ask.
                _questionParts.Bind(briefing, question.CastFor, forTyping: true, phrases: phrases);
                var steps = new List<TypingStep>();
                if (showBeat)
                    steps.Add(new TypingStep(_storyBeat, question.Beat));
                steps.AddRange(_questionParts.Steps);
                steps.Add(new TypingStep(_questionText, text));
                _typing.Play(steps, phrases);
            }
            else if (!answered && _typing.IsPlaying && _typing.FinalText == text)
            {
                // Still typing (a 50/50, keywords arriving or another redraw): leave it be, with the keywords as now.
                _typing.SetPhrases(phrases);
                _questionParts.SetPhrases(phrases);
            }
            else
            {
                // An answer or another text shows everything at once.
                _typing.Complete();
                _questionParts.Bind(briefing, question.CastFor, phrases: phrases);
                HighlightText.Set(_storyBeat, question.Beat, phrases);
                HighlightText.Set(_questionText, text, phrases);
            }
            HighlightText.Set(_explanationText, review?.Explanation, phrases);

            _chapterLabel.text = ChapterText(question);
            _chapterChip.EnableInClassList(HiddenClass, string.IsNullOrEmpty(question.Scenario));
            // Without a chapter there is no chapter chip, so a decomposed question has its own way back to the text.
            _originalChip.EnableInClassList(HiddenClass, question.Ask == null);
            _originalChip.EnableInClassList("original-chip--active", _showScenario && !debrief);
            RenderDevId(question.Id);
            _difficultyLabel.text = QuestionLabels.Difficulty(question.Difficulty);
            _difficultyChip.EnableInClassList(HiddenClass, string.IsNullOrEmpty(_difficultyLabel.text));
            _pickLabel.text = PickText(question);
            _pickChip.EnableInClassList(HiddenClass, !question.IsMultiSelect);
            // The objective can name the answer ("sessions"), so it is part of the debrief.
            _objectiveLabel.text = revealed && question.Objectives.Count > 0 ? QuestionLabels.Objective(question.Objectives[0]) : string.Empty;
            _objectiveChip.EnableInClassList(HiddenClass, string.IsNullOrEmpty(_objectiveLabel.text));
            var storyLine = revealed ? _session.CurrentReview.StoryLine : null;
            // The story line, the rule and the analogy's payoff are bold already: their keywords are marked instead.
            HighlightText.Set(_storyOutcome, storyLine, phrases, HighlightStyle.Mark);
            _storyOutcome.EnableInClassList(HiddenClass, string.IsNullOrEmpty(storyLine));
            var resolution = revealed ? _session.CurrentReview.Resolution : null;
            HighlightText.Set(_resolutionRule, resolution?.Rule, phrases, HighlightStyle.Mark);
            _resolutionRule.EnableInClassList(HiddenClass, string.IsNullOrEmpty(resolution?.Rule));
            _explanationSection.EnableInClassList(HiddenClass, !debrief);
            _explanationSection.EnableInClassList("explanation--alone", debrief);
            RenderAnalogy(question, revealed ? _session.CurrentReview : null, phrases);
            RenderDebrief(revealed ? _session.CurrentReview : null, phrases);

            // The large icons say what the question and each answer are about; the chips show the cast. The
            // question's strip has the scene's members; a card shows everything its answer is made of, the
            // members only it names first.
            EntityIcons.Show(_questionIcon, question.Icon);
            // The question's shapes lead its chips, in their own colour.
            _questionEntities.Bind(question.SceneCast, question.Patterns);

            for (var i = 0; i < _cards.Count; i++)
            {
                var feedbacks = review?.Feedbacks;
                _cards[i].Bind(question.Answers[i], feedbacks != null && i < feedbacks.Count ? feedbacks[i] : null,
                    question.Tools[i].Label, phrases);
                _cards[i].BindIcon(question.IconForAnswer(i));
                _cards[i].BindEntities(question.ToolComponents(i));
                _cards[i].BindSteps(!question.Tools[i].Steps.IsEmpty);
                // A multi-select pick before the score, or a card tried while exploring, shows a held-back outcome.
                _cards[i].BindResolution(_session.ShownOutcome(i), _session.IsExploring, phrases);
                _cards[i].SetState(GetCardState(i), FlipDelayMs(i));
                _cards[i].SetRevealed(_session.ShowsRevealed(i));
            }

            for (var i = 0; i < _hearts.Count; i++)
                _hearts[i].EnableInClassList("icon--heart-used", i >= _session.Lives);

            _fiftyFiftyCount.text = _session.FiftyFiftyRemaining.ToString();
            // A board's streak runs over all its crates, not just the open one.
            _streakText.text = $"Streak {_run?.CorrectStreak ?? _session.CorrectStreak}/{ExamSession.StreakForCharge}";
            _fiftyFiftyButton.SetEnabled(_session.CanEliminate);
            _revealCount.text = _session.RevealRemaining.ToString();
            _revealButton.SetEnabled(_session.CanReveal);
            // Exploration always shows the keywords, so there is nothing to turn on.
            _highlightButton.EnableInClassList(HiddenClass, _session.Mode == BoardMode.Explore);
            _highlightButton.EnableInClassList(HighlightActiveClass, _highlightsOn || _session.IsRevealed);

            _nextButton.text = IsFreeflow ? "Next Question"
                : _run != null ? "Back to Board"
                : _session.IsLastQuestion ? "See Results" : "Next Question";
            _nextButton.EnableInClassList(HiddenClass, !CanMoveOn);
            _showAnswerButton.EnableInClassList(HiddenClass, !_session.IsExploring);
            // Beside Next Question, once the question can be left: not next to Show Answer, where it would be a
            // mis-click away. The home's End Game is always there.
            _endGameButton.EnableInClassList(HiddenClass, !IsFreeflow || !CanMoveOn);

            _mapButton.EnableInClassList(HiddenClass, !HasMap(FlowMapKind.Question) && !HasMap(FlowMapKind.Resolution));
            // An answer or a 50/50 that lands while the map is open shows in it.
            if (_map.IsOpen)
                RefreshMap();

            _criteriaButton.EnableInClassList(HiddenClass, !CanOpenCriteria);
            // An answer that lands while the criteria are open ticks them; a new question closes them.
            if (_criteria.IsOpen)
                RefreshCriteria();
            if (_answerInfo.IsOpen)
                RefreshAnswerInfo(keepScroll: true);

            LoadHighlights(_session);

            // Back to the top for a new question, the debrief or the other text; not for a 50/50 or a busy state.
            var view = $"{_session.CurrentIndex}|{question.Id}|{debrief}|{_showScenario}";
            if (animateQuestion || view != _panelView)
            {
                _panelView = view;
                ScrollQuestionPanel();
            }
        }

        /// <summary>Keeps the part that starts typing in view, once its row has a layout.</summary>
        void OnTypingStepStarted(TypingStep step)
        {
            var target = (VisualElement)step.Row ?? step.Label;
            _questionScroll.schedule.Execute(() =>
            {
                if (_typing.IsPlaying && target.panel != null)
                    _questionScroll.ScrollTo(target);
            });
        }

        /// <summary>A click on the question finishes its typing and gives it the room to be read.</summary>
        void OnQuestionPanelClicked(ClickEvent evt)
        {
            if (_typing.IsPlaying)
                _typing.Complete();
            _split.SetFocus(PlayFocus.Question);
        }

        /// <summary>
        /// A briefing group was opened or closed, which is reading. Closing one also finishes the typing, so it
        /// never types into hidden rows.
        /// </summary>
        void OnBriefingGroupToggled(bool opened)
        {
            if (!opened && _typing.IsPlaying)
                _typing.Complete();
            _split.SetFocus(PlayFocus.Question);
        }

        /// <summary>A small card was clicked: the cards get the room, so they can be read and picked.</summary>
        void OnCardExpandRequested(int index) => _split.SetFocus(PlayFocus.Cards);

        /// <summary>"SELECT 2", and how many are picked while a multi-select question is being answered.</summary>
        string PickText(Question question)
        {
            if (!question.IsMultiSelect)
                return string.Empty;
            var picked = _session.IsCurrentAnswered ? 0 : _session.CurrentPicks.Count;
            return picked > 0 ? $"SELECT {question.PickCount} \u00b7 {picked} PICKED" : $"SELECT {question.PickCount}";
        }

        /// <summary>The answers that count for the current question: its scored picks, or the one answer.</summary>
        IReadOnlyList<int> CountedAnswers()
        {
            if (!_session.IsCurrentAnswered)
                return Array.Empty<int>();
            if (_session.Current.IsMultiSelect)
                return _session.CurrentReview.CountedPicks;
            return _session.AnsweredIndex is int answer ? new[] { answer } : Array.Empty<int>();
        }

        /// <summary>
        /// The briefing's analogy with the line that finishes it; the setup is repeated because the debrief hides
        /// the briefing. Hidden without that line, and with a null review.
        /// </summary>
        void RenderAnalogy(Question question, AnswerReview review, IReadOnlyList<string> phrases)
        {
            var payoff = review?.AnalogyPayoff;
            var setup = question.Briefing.FirstOrDefault(part => part.Role == PartRole.Analogy)?.Text;
            HighlightText.Set(_analogySetup, setup, phrases);
            _analogySetup.EnableInClassList(HiddenClass, string.IsNullOrEmpty(setup));
            HighlightText.Set(_analogyPayoff, payoff, phrases, HighlightStyle.Mark);
            _analogySection.EnableInClassList(HiddenClass, string.IsNullOrEmpty(payoff));
        }

        /// <summary>
        /// The debrief's list: why the answers that count were tempting (the wrong ones; with several, each under
        /// its letter). Each answer's feedback is on its own card and the criteria live in their own modal. A null
        /// review clears it.
        /// </summary>
        void RenderDebrief(AnswerReview review, IReadOnlyList<string> phrases)
        {
            var lines = new List<(int Index, string Text)>();
            if (review != null)
            {
                foreach (var index in CountedAnswers())
                {
                    var text = review.MisconceptionFor(index);
                    if (!string.IsNullOrEmpty(text))
                        lines.Add((index, text));
                }
            }
            var misconception = lines.Count == 1
                ? lines[0].Text
                : string.Join("\n\n", lines.Select(line => $"{(char)('A' + line.Index)}. {line.Text}"));
            HighlightText.Set(_misconceptionText, misconception, phrases);
            _misconceptionSection.EnableInClassList(HiddenClass, string.IsNullOrEmpty(misconception));
        }

        /// <summary>
        /// When a card turns over after an answer: the answer that counts first, then the others in order
        /// after it. Only used when a card becomes answered; a pick of a multi-select question turns at once.
        /// </summary>
        long FlipDelayMs(int index)
        {
            // While exploring, a card turns over as it is tried.
            if (!_session.IsRevealed)
                return 0;
            // The answer that counts goes first. On a multi-select question that is the scoring pick, the last
            // counted one: the earlier picks have turned over already.
            var counted = _session.Current.IsMultiSelect ? _session.CurrentReview?.CountedPicks : null;
            var first = counted is { Count: > 0 } ? counted[counted.Count - 1] : _session.AnsweredIndex ?? 0;
            var order = (index - first + _cards.Count) % _cards.Count;
            return order * FlipStaggerMs;
        }

        AnswerCardState GetCardState(int index)
        {
            if (!_session.IsCurrentAnswered)
            {
                // A pick of a multi-select question shows whether that card is a correct one.
                if (_session.IsPicked(index))
                    return _session.CurrentPickReview?.IsCorrectAnswer(index) == true
                        ? AnswerCardState.Correct
                        : AnswerCardState.Wrong;
                return _session.IsEliminated(index) ? AnswerCardState.Eliminated : AnswerCardState.Interactive;
            }

            var review = _session.CurrentReview;
            if (_session.IsExploring)
            {
                if (_session.IsTried(index))
                    return review.IsCorrectAnswer(index) ? AnswerCardState.Correct : AnswerCardState.Wrong;
                return _session.IsEliminated(index) ? AnswerCardState.Eliminated : AnswerCardState.Interactive;
            }
            var counted = CountedAnswers().Contains(index);
            if (review.IsCorrectAnswer(index))
            {
                var found = counted || !_session.Current.IsMultiSelect || _session.IsTried(index);
                return found ? AnswerCardState.Correct : AnswerCardState.Missed;
            }
            return counted || _session.IsTried(index) ? AnswerCardState.Wrong : AnswerCardState.Dimmed;
        }

        /// <summary>
        /// Scrolls the panel to its top: the question, or the debrief, which starts with the story's outcome.
        /// Runs on the next panel update, because the new text has to be laid out first.
        /// </summary>
        void ScrollQuestionPanel() =>
            _questionScroll.schedule.Execute(() => _questionScroll.scrollOffset = Vector2.zero);

        void EnsureCardCount(int count)
        {
            while (_cards.Count > count)
            {
                var last = _cards[_cards.Count - 1];
                last.Selected -= OnCardSelected;
                last.ExpandRequested -= OnCardExpandRequested;
                last.InfoRequested -= OpenAnswerInfo;
                last.StepsRequested -= OpenAnswerMap;
                last.Root.RemoveFromHierarchy();
                _cards.RemoveAt(_cards.Count - 1);
            }

            while (_cards.Count < count)
            {
                var instance = _answerCardTemplate.Instantiate();
                instance.AddToClassList("answer-card-slot");
                _cardsRow.Add(instance);

                var view = new AnswerCardView(instance, _cards.Count);
                view.Selected += OnCardSelected;
                view.ExpandRequested += OnCardExpandRequested;
                view.InfoRequested += OpenAnswerInfo;
                view.StepsRequested += OpenAnswerMap;
                _cards.Add(view);
            }
        }

        void OnCardSelected(int index)
        {
            var session = _session;
            if (session == null || session.IsBusy || session.IsFinished)
                return;
            if (session.IsCurrentAnswered)
            {
                // Exploring: another try needs no request.
                if (session.Try(index))
                    ShowExploration();
                return;
            }
            if (session.IsEliminated(index) || session.IsPicked(index))
                return;

            RunRoundRequest(session, token => session.AnswerAsync(index, token), AnswerFailedText);
        }

        void OnShowAnswerPressed()
        {
            if (_session != null && !_session.IsFinished && _session.GiveUp())
                ShowExploration();
        }

        /// <summary>Redraws after a try or a give-up, which only the device knows of, and keeps it.</summary>
        void ShowExploration()
        {
            ShowStatus(null);
            RenderPrompt();
            SaveProgress();
        }

        void OnFiftyFiftyClicked(ClickEvent evt) => OnFiftyFiftyPressed();

        void OnFiftyFiftyPressed()
        {
            var session = _session;
            if (session == null || !session.CanEliminate)
                return;

            // What the 50/50 removes is on the cards.
            _split.SetFocus(PlayFocus.Cards);
            RunRoundRequest(session, token => session.EliminateAsync(token), FiftyFiftyFailedText);
        }

        void OnRevealClicked(ClickEvent evt) => OnRevealPressed();

        // ---------- keywords ----------

        const string HighlightActiveClass = "powerup--active";

        /// <summary>
        /// The keywords show in exploration always, in classic once the question is scored and revealed, or while the
        /// player has them on (K).
        /// </summary>
        bool HighlightsVisible =>
            _session != null && (_session.Mode == BoardMode.Explore || _session.IsRevealed || _highlightsOn);

        /// <summary>The keywords to show bold now: the session's (context only until revealed), or none.</summary>
        IReadOnlyList<string> HighlightPhrases() =>
            HighlightsVisible ? _session.ShownHighlights.Phrases : Array.Empty<string>();

        void OnHighlightClicked(ClickEvent evt) => OnHighlightPressed();

        /// <summary>Classic's keyword power: turns the bold keywords on or off; unlimited, for the rest of the board.</summary>
        void OnHighlightPressed()
        {
            if (_session == null || _session.IsFinished || _session.Mode == BoardMode.Explore)
                return;
            _highlightsOn = !_highlightsOn;
            RenderPrompt();
        }

        /// <summary>
        /// Loads the session's keywords that are due (context, or every one once revealed), and redraws when they land
        /// on the question still shown. Asked on every redraw, so a failure is tried again on the next one.
        /// </summary>
        async void LoadHighlights(ExamSession session)
        {
            if (session == null || !session.NeedsHighlights || _roundCancellation == null)
                return;
            var token = _roundCancellation.Token;
            var questionId = session.Current.Id;
            bool changed;
            try
            {
                changed = await session.LoadHighlightsAsync(token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                if (!token.IsCancellationRequested)
                    Debug.LogWarning($"The keywords of question {questionId} could not be loaded: {e.Message}", this);
                return;
            }
            if (!changed)
                return;
            // On the next panel update: a round that answers at once (the mock) lands here inside RenderPrompt.
            _questionScroll.schedule.Execute(() =>
            {
                if (!token.IsCancellationRequested && session == _session && !session.IsFinished
                    && session.Current.Id == questionId && _view == ScreenView.Question)
                    RenderPrompt();
            });
        }

        void OnRevealPressed()
        {
            var session = _session;
            if (session == null || !session.CanReveal)
                return;

            // The card the Reveal points at is on the cards side.
            _split.SetFocus(PlayFocus.Cards);
            RunRoundRequest(session, token => session.RevealAsync(token), RevealFailedText);
        }

        /// <summary>Says once that the open crate's secret skill was earned: a Reveal charge.</summary>
        void AnnounceSkill(ExamSession session)
        {
            if (_run == null || !session.IsCurrentAnswered || !_run.AnnounceSkill(session.Current.Id))
                return;
            ShowStatus(SkillEarnedText);
            _statusText.AddToClassList(SkillStatusClass);
        }

        /// <summary>
        /// Runs an answer or 50/50 request and redraws when it ends. Results for a round that has since been
        /// replaced are dropped; a failure keeps the question as it was and shows <paramref name="failureText"/>.
        /// </summary>
        async void RunRoundRequest(ExamSession session, Func<CancellationToken, Task> request, string failureText)
        {
            // Null after OnDisable; a late input then has no round to act on.
            if (_roundCancellation == null)
                return;
            var token = _roundCancellation.Token;
            ShowStatus(null);

            Task pending;
            try
            {
                pending = request(token);
                RenderPrompt(); // The session is busy now, so 50/50 shows as unavailable.
                await pending;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested || session != _session)
                    return;
                Debug.LogException(e, this);
                ShowStatus(IsRateLimited(e) ? RateLimitedText : IsWithdrawn(e) ? WithdrawnText
                    : e is NoRevealChargesException ? NoRevealLeftText : failureText);
                RenderPrompt();
                return;
            }

            if (session == _session)
            {
                RenderPrompt();
                AnnounceSkill(session);
                // The last answer stops the board's clock.
                SaveProgress();
            }
        }

        static bool IsRateLimited(Exception e) => e is ApiException { IsRateLimited: true };

        static bool IsWithdrawn(Exception e) => e is ApiException { Code: ApiErrorCodes.QuestionNotPlayable };

        /// <summary>
        /// Next can leave the question: once answered, and in freeflow once revealed too, since a freeflow question
        /// left unsolved in exploration has no crate saying TRY AGAIN to come back through.
        /// </summary>
        bool CanMoveOn => _session != null && _session.IsCurrentAnswered && (!IsFreeflow || _session.IsRevealed);

        void OnNextPressed()
        {
            if (_session == null || _session.IsFinished || !CanMoveOn || _session.IsBusy)
                return;

            if (IsFreeflow)
            {
                NextFreeflowQuestion();
                return;
            }

            if (_run != null)
            {
                BackToBoard();
                return;
            }

            if (_session.NeedsMore)
            {
                LoadMoreAndAdvance(_session);
                return;
            }
            Advance();
        }

        void Advance()
        {
            if (_session.MoveNext())
                ShowCurrentQuestion();
            else
                ShowResults();
        }

        /// <summary>
        /// Loads the round's next questions, then moves on: to the first new one, or to the results when the round
        /// has none left. A failure keeps the answered question and shows a message; Next tries again.
        /// </summary>
        async void LoadMoreAndAdvance(ExamSession session)
        {
            if (_roundCancellation == null)
                return;
            var token = _roundCancellation.Token;
            ShowStatus(LoadingMoreText);

            try
            {
                var pending = session.LoadMoreAsync(token);
                RenderPrompt(); // Busy now, so 50/50 and Next stay inert.
                await pending;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested || session != _session)
                    return;
                Debug.LogException(e, this);
                ShowStatus(LoadMoreFailedText);
                RenderPrompt();
                return;
            }

            if (session != _session)
                return;
            ShowStatus(null);
            Advance();
        }

        // ---------- server ----------

        const string ServerFirstRunText = "Set the address of the question server. This device can't reach 127.0.0.1.";
        const string ServerHintText = "\nIf the server address is wrong, open Settings at the top, then API server, to change it.";
        const string ServerCheckingText = "Checking…";
        const string ServerReachableText = "Connected.";

        string CurrentServerUrl => ApiEndpointStore.Resolve(ExamApiSettings.Load());

        // ---------- settings ----------

        void OnSettingsClicked(ClickEvent evt)
        {
            if (_settings.IsOpen)
            {
                CloseSettings();
                return;
            }
            CloseSearch();
            CloseMap();
            CloseCriteria();
            CloseAnswerInfo();
            _settings.Open(_fontStep);
        }

        void CloseSettings() => _settings?.Close();

        void OnSettingsServerRequested()
        {
            CloseSettings();
            OpenServer();
        }

        // ---------- learned questions ----------

        void OnSettingsLearnedRequested()
        {
            CloseSettings();
            OpenLearned();
        }

        /// <summary>Opens the learned questions modal and loads the counts from the server in use.</summary>
        async void OpenLearned()
        {
            CloseSearch();
            CloseMap();
            CloseCriteria();
            CloseAnswerInfo();
            CancelLearned();
            _learned.Open();
            _learnedCancellation = new CancellationTokenSource();
            var token = _learnedCancellation.Token;
            try
            {
                EnsureQuestionService();
                if (!(_questionService is ILearnedQuestions { CanLearn: true } learned))
                {
                    _learned.ShowFailure(_questionService is ILearnedQuestions ? NoPlayerText : LearnedUnsupportedText);
                    return;
                }
                var counts = await learned.GetCountsAsync(token);
                if (!token.IsCancellationRequested)
                    _learned.ShowCounts(counts);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested)
                    return;
                Debug.LogException(e, this);
                _learned.ShowFailure(LearnedFailureText(e));
            }
        }

        /// <summary>The player confirmed a reset: the server forgets, and "new only" counts load afresh.</summary>
        async void OnLearnedResetRequested(ExamKind? kind)
        {
            if (!(_questionService is ILearnedQuestions learned))
                return;
            CancelLearned();
            _learnedCancellation = new CancellationTokenSource();
            var token = _learnedCancellation.Token;
            try
            {
                var counts = await learned.ResetAsync(kind, token);
                if (token.IsCancellationRequested)
                    return;
                // The new-board modal counts new-only boards afresh on each open, so it shows the reset by itself.
                _learned.ShowCounts(counts, "Reset. " + LearnedResetView.Describe(counts));
                RefreshMapMastery();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested)
                    return;
                Debug.LogException(e, this);
                _learned.ShowFailure(LearnedFailureText(e));
            }
        }

        static string LearnedFailureText(Exception e) =>
            IsRateLimited(e) ? RateLimitedText
            : e is ApiException { StatusCode: 404 } ? LearnedUnsupportedText
            : "Couldn't reach the server. Try again in a moment.";

        const string NoPlayerText =
            "This device couldn't keep a player id, so no question is marked learned.";

        const string LearnedUnsupportedText =
            "This server doesn't keep learned questions. Update the backend to use NEW ONLY boards.";

        void CloseLearned()
        {
            CancelLearned();
            _learned?.Close();
        }

        void CancelLearned()
        {
            _learnedCancellation?.Cancel();
            _learnedCancellation?.Dispose();
            _learnedCancellation = null;
        }

        void OnFontStepChosen(FontStep step)
        {
            _fontStep = step;
            FontScaleStore.Save(step);
            ApplyFontStep(step);
            _settings.ShowStep(step);
            // Boxes and labels were measured at the old size, so the map measures again when it next opens.
            _map.Reset();
            _answerInfo.ResetDiagram();
            _capabilityMap.Reset();
            if (_view == ScreenView.CapabilityMap)
                LoadCapabilityMap();
        }

        void ApplyFontStep(FontStep step)
        {
            foreach (var value in (FontStep[])Enum.GetValues(typeof(FontStep)))
            {
                var className = FontScaleStore.ClassFor(value);
                if (className != null)
                    _screen.EnableInClassList(className, value == step);
            }
        }

        void OpenServer(string message = null)
        {
            CloseLearned();
            CloseSearch();
            CloseMap();
            CloseCriteria();
            CloseAnswerInfo();
            _server.Open(CurrentServerUrl, message);
        }

        void CloseServer()
        {
            CancelServerTest();
            _server.Close();
        }

        void CancelServerTest()
        {
            _serverCancellation?.Cancel();
            _serverCancellation?.Dispose();
            _serverCancellation = null;
        }

        async void OnServerTestRequested(string url)
        {
            CancelServerTest();
            _serverCancellation = new CancellationTokenSource();
            var token = _serverCancellation.Token;
            _server.ShowMessage(ServerCheckingText);
            _server.SetBusy(true);
            string problem;
            try
            {
                problem = await ApiEndpointStore.CheckAsync(url, ExamApiSettings.Load().TimeoutSeconds, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (token.IsCancellationRequested)
                return;
            _server.SetBusy(false);
            _server.ShowMessage(problem ?? ServerReachableText);
        }

        /// <summary>
        /// A new address means a new service: the map loads from it, or with a board loaded, the board is started (or
        /// resumed) on it.
        /// </summary>
        void OnServerSaved()
        {
            CloseServer();
            _questionService = null;
            _newBoard.ResetOptions();
            ResetCapabilityMaps();
            if (_view == ScreenView.CapabilityMap && _run == null)
                LoadCapabilityMap();
            else
                LoadRound();
        }

        // ---------- search ----------

        /// <summary>
        /// Only in the freeflow game, where search is how questions are chosen: on a board a searched question
        /// would be played off it. Not over the results screen either.
        /// </summary>
        bool CanOpenSearch => IsFreeflow && !_boardFinished && (_session == null || !_session.IsFinished);

        void OnSearchClicked(ClickEvent evt)
        {
            if (CanOpenSearch)
                OpenSearch();
        }

        void OpenSearch()
        {
            // Once the question played from the last search is answered, that search is used up. Until then (left
            // unanswered, or still to be solved in exploration) it stays, so the player can find the question again.
            if (_run != null && _run.IsAnswered(_playedFromSearchId) && !_run.IsUnsolved(_playedFromSearchId))
                ClearSearch();
            // The exam may have moved on since the last search, so refresh the rows' state chips.
            _search.ShowResults(_searchResults, GetSearchResultState);
            _search.Open();
        }

        /// <summary>Empties the search modal's text and results.</summary>
        void ClearSearch()
        {
            _playedFromSearchId = null;
            _searchResults = Array.Empty<Question>();
            _search.Reset(SearchHintText);
        }

        void CloseSearch()
        {
            CancelSearch();
            _search.Close();
        }

        void CancelSearch()
        {
            _searchCancellation?.Cancel();
            _searchCancellation?.Dispose();
            _searchCancellation = null;
        }

        void HandleSearchKeys(Keyboard keyboard)
        {
            if (keyboard[Key.Escape].wasPressedThisFrame)
                CloseSearch();
            else if (keyboard[Key.UpArrow].wasPressedThisFrame)
                _search.MoveSelection(-1);
            else if (keyboard[Key.DownArrow].wasPressedThisFrame)
                _search.MoveSelection(1);
            else if (keyboard[Key.Enter].wasPressedThisFrame || keyboard[Key.NumpadEnter].wasPressedThisFrame)
                _search.ChooseSelected();
        }

        void OnSearchTextChanged(string text)
        {
            CancelSearch();
            if (text == null)
            {
                ShowSearchResults(Array.Empty<Question>());
                _search.ShowMessage(SearchHintText);
                return;
            }
            RunSearch(text);
        }

        async void RunSearch(string text)
        {
            if (_questionService is not IQuestionSearch search)
            {
                _search.ShowMessage(SearchUnavailableText);
                return;
            }

            _searchCancellation = new CancellationTokenSource();
            var token = _searchCancellation.Token;
            _search.ShowMessage(SearchingText);

            IReadOnlyList<Question> results;
            try
            {
                results = await search.SearchAsync(text, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested)
                    return;
                Debug.LogException(e, this);
                _search.ShowMessage(IsRateLimited(e) ? RateLimitedText : SearchFailedText);
                return;
            }

            if (token.IsCancellationRequested)
                return;
            ShowSearchResults(results);
            _search.ShowMessage(results.Count == 0
                ? $"No playable questions match \u201c{text}\u201d."
                : $"{results.Count} {(results.Count == 1 ? "question" : "questions")} found. Choose one to play it now.");
        }

        void ShowSearchResults(IReadOnlyList<Question> results)
        {
            _searchResults = results;
            _search.ShowResults(results, GetSearchResultState);
        }

        // ---------- map ----------

        /// <summary>A question is on screen and has a map to show; not over the results.</summary>
        bool CanOpenMap =>
            _session is { IsFinished: false, Current: not null }
            && (HasMap(FlowMapKind.Question) || HasMap(FlowMapKind.Resolution));

        /// <summary>The resolution's map is part of the key, so it only exists once the question is answered.</summary>
        bool HasMap(FlowMapKind kind)
        {
            var question = _session?.Current;
            if (question == null)
                return false;
            if (kind == FlowMapKind.Question)
                return !question.Flow.IsEmpty;
            // An answer's steps don't judge it, so they show whenever they exist.
            if (kind == FlowMapKind.Answer)
                return _mapAnswer >= 0 && _mapAnswer < question.Tools.Count && !question.Tools[_mapAnswer].Steps.IsEmpty;
            return _session.IsRevealed && _session.CurrentReview?.Resolution?.Flow.IsEmpty == false;
        }

        void OnMapClicked(ClickEvent evt)
        {
            if (CanOpenMap)
                OpenMap();
        }

        /// <summary>Opens on the resolution once there is one, otherwise on the question's map.</summary>
        void OpenMap()
        {
            // The map stands in for the question, so it shows the question whole.
            if (_typing.IsPlaying)
                _typing.Complete();
            _mapKind = HasMap(FlowMapKind.Resolution) ? FlowMapKind.Resolution : FlowMapKind.Question;
            _map.Open();
            RefreshMap();
        }

        /// <summary>
        /// The info button of an unanswered card: the map modal shows that answer's steps, which don't judge it,
        /// so they can show before answering.
        /// </summary>
        void OpenAnswerMap(int index)
        {
            if (_session is not { IsFinished: false, Current: not null })
                return;
            _mapAnswer = index;
            if (!HasMap(FlowMapKind.Answer))
                return;
            // Like the question's map, it stands in for the question, so the question shows whole.
            if (_typing.IsPlaying)
                _typing.Complete();
            _mapKind = FlowMapKind.Answer;
            _map.Open();
            RefreshMap();
        }

        void CloseMap() => _map?.Close();

        /// <summary>Switches between the question's map and the resolution; an answer's steps have no tabs.</summary>
        void ShowMapKind(FlowMapKind kind)
        {
            if (!_map.IsOpen || _mapKind == FlowMapKind.Answer || !HasMap(kind))
                return;
            _mapKind = kind;
            RefreshMap();
        }

        void HandleMapKeys(Keyboard keyboard)
        {
            if (keyboard[Key.Escape].wasPressedThisFrame || keyboard[Key.M].wasPressedThisFrame)
                CloseMap();
            else if (keyboard[Key.LeftArrow].wasPressedThisFrame)
                ShowMapKind(FlowMapKind.Question);
            else if (keyboard[Key.RightArrow].wasPressedThisFrame)
                ShowMapKind(FlowMapKind.Resolution);
        }

        /// <summary>Binds the map the modal should show; the view keeps its layout while the key is the same.</summary>
        void RefreshMap()
        {
            var question = _session?.Current;
            if (question == null)
            {
                CloseMap();
                return;
            }
            if (!HasMap(_mapKind))
                _mapKind = HasMap(FlowMapKind.Resolution) ? FlowMapKind.Resolution : FlowMapKind.Question;

            FlowMapModel model;
            string key;
            if (_mapKind == FlowMapKind.Answer)
            {
                model = FlowMapModel.ForAnswer(question, _mapAnswer);
                key = $"{question.Id}|answer|{_mapAnswer}";
            }
            else if (_mapKind == FlowMapKind.Resolution)
            {
                model = FlowMapModel.ForResolution(question, _session.CurrentReview);
                key = $"{question.Id}|resolution";
            }
            else
            {
                model = FlowMapModel.ForQuestion(question, _session.IsEliminated);
                // A 50/50 dims answers, so it is part of what the map shows.
                var eliminated = string.Concat(Enumerable.Range(0, question.Tools.Count).Select(i => _session.IsEliminated(i) ? '1' : '0'));
                key = $"{question.Id}|question|{eliminated}";
            }
            _map.SetTabs(HasMap(FlowMapKind.Resolution) && HasMap(FlowMapKind.Question), _mapKind);
            _map.SetTitle(_mapKind == FlowMapKind.Answer ? $"Answer {(char)('A' + _mapAnswer)}" : "Map");
            _map.Bind(model, key);
        }

        // ---------- criteria ----------

        /// <summary>What a correct answer has to achieve: sent with the question, else (an older document) with the key.</summary>
        IReadOnlyList<string> CurrentCriteria()
        {
            var question = _session?.Current;
            if (question == null)
                return Array.Empty<string>();
            if (question.Requirements.Count > 0)
                return question.Requirements;
            return _session.IsRevealed
                ? _session.CurrentReview?.Resolution?.AnswerRequirements ?? Array.Empty<string>()
                : Array.Empty<string>();
        }

        bool CanOpenCriteria => _session is { IsFinished: false, Current: not null } && CurrentCriteria().Count > 0;

        void OnCriteriaClicked(ClickEvent evt)
        {
            if (CanOpenCriteria)
                OpenCriteria();
        }

        void OpenCriteria()
        {
            // Like the map, it stands in for the question, so the question shows whole.
            if (_typing.IsPlaying)
                _typing.Complete();
            _criteria.Open();
            RefreshCriteria();
        }

        void CloseCriteria() => _criteria?.Close();

        /// <summary>Empty boxes before answering; afterwards the ones the answer that counts meets are ticked.</summary>
        void RefreshCriteria()
        {
            if (!CanOpenCriteria)
            {
                CloseCriteria();
                return;
            }
            var resolution = _session.IsRevealed ? _session.CurrentReview?.Resolution : null;
            IReadOnlyList<bool> met = null;
            var counted = CountedAnswers();
            if (resolution != null && resolution.HasRequirementMatches && counted.Count > 0)
                met = resolution.RequirementsMetBy(counted);
            // The ticks are matched by the key's own list, so use it when answered; the up-front list has the same texts.
            var criteria = met != null ? resolution.AnswerRequirements : CurrentCriteria();
            _criteria.Bind(criteria, met, HighlightPhrases());
        }

        // ---------- answer explanation ----------

        /// <summary>The review that explains a card: the key once answered, else a picked card's partial review.</summary>
        AnswerReview ReviewExplaining(int index)
        {
            if (_session == null)
                return null;
            if (_session.IsCurrentAnswered)
                return _session.IsRevealed ? _session.CurrentReview : null;
            return _session.IsPicked(index) ? _session.CurrentPickReview : null;
        }

        void OpenAnswerInfo(int index)
        {
            if (ReviewExplaining(index) == null)
                return;
            // Like the map and the criteria, it stands in for the question, so the question shows whole.
            if (_typing.IsPlaying)
                _typing.Complete();
            _infoIndex = index;
            _answerInfo.Open();
            RefreshAnswerInfo(keepScroll: false);
        }

        void CloseAnswerInfo() => _answerInfo?.Close();

        /// <summary>Fills the modal for the answer it was opened on; closes it when there is nothing to explain.</summary>
        void RefreshAnswerInfo(bool keepScroll)
        {
            var question = _session?.Current;
            var review = ReviewExplaining(_infoIndex);
            if (question == null || review == null || _infoIndex < 0 || _infoIndex >= question.Answers.Count)
            {
                CloseAnswerInfo();
                return;
            }

            var resolution = review.Resolution;
            var total = resolution != null && resolution.HasRequirementMatches ? resolution.AnswerRequirements.Count : 0;
            var feedbacks = review.Review?.Feedbacks;
            var feedback = feedbacks != null && _infoIndex < feedbacks.Count ? feedbacks[_infoIndex] : null;
            _answerInfo.Bind(
                new AnswerInfo(
                    _infoIndex,
                    question.Answers[_infoIndex],
                    resolution?.ForAnswer(_infoIndex),
                    feedback,
                    resolution?.MetCount(_infoIndex) ?? 0,
                    total,
                    review.MisconceptionFor(_infoIndex),
                    question.ToolComponents(_infoIndex),
                    // The steps don't judge the answer: the same diagram its card offered before answering.
                    FlowMapModel.ForAnswer(question, _infoIndex),
                    $"{question.Id}|answer|{_infoIndex}"),
                keepScroll, HighlightPhrases());
        }

        void ShowResults()
        {
            CloseCriteria();
            CloseAnswerInfo();
            CloseMap();
            var outOfLives = _session.Lives <= 0;
            _resultsTitle.text = "Exam Complete";
            // Out of answered questions: a round that keeps loading batches has no fixed total.
            _resultsScore.text = $"{(outOfLives ? "Out of lives! " : "")}You scored {_session.Score} / {_session.AnsweredCount}";
            _resultsOverlay.RemoveFromClassList(ResultsHiddenClass);
        }
    }
}
