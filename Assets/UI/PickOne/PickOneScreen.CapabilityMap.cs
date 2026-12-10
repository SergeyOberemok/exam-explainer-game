using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The capability map page (<see cref="CapabilityMapView"/>): what the launch shows, and where New Game goes. It
    /// draws <c>GET /v2/game/capability-map</c> for one exam. From it the player resumes a saved board, goes back to
    /// the board loaded, or chooses a new one in the new-board modal.
    /// Capability titles name the fix, so they are hidden while a board is unfinished, loaded or saved
    /// (<see cref="CapabilityMapVisibility"/>).
    /// </summary>
    public sealed partial class PickOneScreen
    {
        const string CapabilityMapClass = "screen--capmap";
        const string CapabilityMapLoadingText = "Loading the capability map…";
        const string CapabilityMapFailedText = "Couldn't load the capability map from the server.";

        CapabilityMapView _capabilityMap;
        CapabilityMapTray _capabilityMapTray;
        CancellationTokenSource _capabilityMapCancellation;

        /// <summary>The problems picked on the map shown; a new exam drops them.</summary>
        readonly MapSelection _mapSelection = new();

        /// <summary>The maps loaded from the current question service, per exam; a new server drops them.</summary>
        readonly Dictionary<ExamKind, CapabilityMap> _capabilityMaps = new();

        ExamKind _capabilityMapKind;

        void EnableCapabilityMap(VisualElement root)
        {
            _capabilityMap = new CapabilityMapView(root);
            _capabilityMap.RetryRequested += LoadCapabilityMap;
            _capabilityMap.ChooseBoardRequested += OnChooseBoardRequested;
            _capabilityMap.ResumeRequested += OnResumeRequested;
            _capabilityMap.KindRequested += OnCapabilityMapKindRequested;
            _capabilityMap.ProblemTapped += OnMapProblemTapped;
            _capabilityMap.DomainTapped += OnMapDomainTapped;
            _capabilityMapTray = new CapabilityMapTray(root);
            _capabilityMapTray.StartRequested += StartMapBoard;
            _capabilityMapTray.ClearRequested += ClearMapSelection;
            _capabilityMapTray.Changed += RenderMapSelection;
            _capabilityMapKind = _boardRequest?.Kind ?? ExamKind.Architect;
        }

        void DisableCapabilityMap()
        {
            CancelCapabilityMap();
            if (_capabilityMap == null)
                return;
            _capabilityMap.RetryRequested -= LoadCapabilityMap;
            _capabilityMap.ChooseBoardRequested -= OnChooseBoardRequested;
            _capabilityMap.ResumeRequested -= OnResumeRequested;
            _capabilityMap.KindRequested -= OnCapabilityMapKindRequested;
            _capabilityMap.ProblemTapped -= OnMapProblemTapped;
            _capabilityMap.DomainTapped -= OnMapDomainTapped;
            _capabilityMap.Dispose();
            _capabilityMap = null;
            if (_capabilityMapTray != null)
            {
                _capabilityMapTray.StartRequested -= StartMapBoard;
                _capabilityMapTray.ClearRequested -= ClearMapSelection;
                _capabilityMapTray.Changed -= RenderMapSelection;
                _capabilityMapTray.Dispose();
                _capabilityMapTray = null;
            }
        }

        /// <summary>
        /// Shows the map page, from the board (an open question goes back to it first, so not while a request runs).
        /// </summary>
        void ShowCapabilityMap()
        {
            BackToBoard();
            if (_view == ScreenView.Question)
                return;
            // A board still loading is dropped: it would show over the map, or behind it with capabilities shown.
            // Resume, or choosing a board, loads one again.
            if (_run == null)
                CancelRound();
            CloseSearch();
            CloseLegend();
            _resultsOverlay.AddToClassList(ResultsHiddenClass);
            // The map opens on the exam of the board loaded or last chosen; freeflow has none of its own.
            if (_boardRequest is { IsFreeflow: false } && _boardRequest.Kind != _capabilityMapKind)
            {
                _capabilityMapKind = _boardRequest.Kind;
                _mapSelection.Clear();
            }
            // The tray starts from the last board's game type, count and questions.
            _capabilityMapTray.Init(_boardRequest, BoardChoiceStore.LoadNewOnly());
            _capabilityMapTray.SetCanLearn(CanLearn());
            SetView(ScreenView.CapabilityMap);
            RenderGameKind();
            RenderResume();
            LoadCapabilityMap();
        }

        /// <summary>Back from the map to the board loaded, as it was: its results if it is finished.</summary>
        void LeaveCapabilityMap()
        {
            if (_view != ScreenView.CapabilityMap || _run == null)
                return;
            CancelCapabilityMap();
            SetView(ScreenView.Board);
            UpdateBoard();
            if (_boardFinished)
                _resultsOverlay.RemoveFromClassList(ResultsHiddenClass);
        }

        /// <summary>The bar's resume button: back to the board loaded, or the saved one resumed.</summary>
        void RenderResume()
        {
            // While problems are picked, Enter starts their board and Esc drops the pick.
            var picking = _capabilityMapTray.IsVisible;
            _capabilityMap.SetResume(_run != null ? (picking ? "Back to board" : "Back to board [Esc]")
                : IsResumable(SavedBoard()) ? (picking ? "Resume board" : "Resume board [Enter]")
                : null);
        }

        /// <summary>The save waiting to be resumed, read once per use; null with a board loaded or none saved.</summary>
        BoardProgress SavedBoard() => _run == null ? _progressStore?.Load() : null;

        /// <summary>
        /// A save worth resuming: a board with something left to play (a finished one isn't), or any freeflow game,
        /// which only the player ends.
        /// </summary>
        static bool IsResumable(BoardProgress saved) =>
            saved != null && (!saved.done || BoardRequest.TryParse(saved.request) is { IsFreeflow: true });

        /// <summary>
        /// No board could still be played half-way: none loaded with something unanswered or unsolved, and none saved
        /// so. Loaded and saved games are judged alike (<see cref="BoardRun.IsSettled"/>).
        /// </summary>
        bool ShowsCapabilities()
        {
            var loadedUnsettled = _run != null && !_boardFinished && !_run.IsSettled;
            return CapabilityMapVisibility.ShowsCapabilities(loadedUnsettled, SavedBoard() is { done: false });
        }

        async void LoadCapabilityMap()
        {
            if (_capabilityMap == null)
                return;
            CancelCapabilityMap();
            var kind = _capabilityMapKind;
            _capabilityMap.SetKind(kind);
            var showCapabilities = ShowsCapabilities();
            if (_capabilityMaps.TryGetValue(kind, out var known))
            {
                BindCapabilityMap(known, showCapabilities);
                return;
            }

            _capabilityMapCancellation = new CancellationTokenSource();
            var token = _capabilityMapCancellation.Token;
            _capabilityMap.ShowLoading(CapabilityMapLoadingText);
            // Nothing to start from until the map is there; the pick waits (it is kept for the same exam).
            _capabilityMapTray.Show(null);
            if (_view == ScreenView.CapabilityMap)
                RenderResume();
            CapabilityMap map;
            try
            {
                // Created here, like a round's, so bad settings end in the Retry message too.
                EnsureQuestionService();
                map = _questionService is ICapabilityMapSource source
                    ? await source.GetCapabilityMapAsync(kind, cancellationToken: token)
                    : CapabilityMap.Empty;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested || _capabilityMap == null)
                    return;
                Debug.LogException(e, this);
                _capabilityMap.ShowFailure((IsRateLimited(e) ? RateLimitedText : CapabilityMapFailedText)
                    + ServerHintText);
                return;
            }
            if (token.IsCancellationRequested || _capabilityMap == null)
                return;
            // An empty map is the server's answer (no map pushed yet), so it is kept too.
            _capabilityMaps[kind] = map;
            if (kind == _capabilityMapKind)
                BindCapabilityMap(map, showCapabilities);
        }

        /// <summary>Draws the map with the pick on it; a problem the map no longer has drops out of the pick.</summary>
        void BindCapabilityMap(CapabilityMap map, bool showCapabilities)
        {
            _capabilityMap.Bind(map, showCapabilities);
            _mapSelection.Bind(map);
            RenderMapSelection();
        }

        void RenderMapSelection()
        {
            if (_capabilityMap == null)
                return;
            _capabilityMap.ShowSelection(_mapSelection);
            _capabilityMapTray.Show(_mapSelection);
            if (_view == ScreenView.CapabilityMap)
                RenderResume();
        }

        void OnMapProblemTapped(string key)
        {
            if (_mapSelection.ToggleProblem(key))
                RenderMapSelection();
        }

        void OnMapDomainTapped(string key)
        {
            if (_mapSelection.ToggleDomain(key))
                RenderMapSelection();
        }

        void ClearMapSelection()
        {
            _mapSelection.Clear();
            RenderMapSelection();
        }

        /// <summary>The tray's Start: the picked problems' board, started the way the new-board modal starts one.</summary>
        void StartMapBoard()
        {
            var request = _mapSelection.ToRequest(_capabilityMapTray.Count, _capabilityMapTray.Mode,
                _capabilityMapKind, _capabilityMapTray.NewOnly);
            if (request == null || _newBoard.IsOpen)
                return;
            _mapSelection.Clear();
            RenderMapSelection();
            StartNewBoard(request);
        }

        void CancelCapabilityMap()
        {
            _capabilityMapCancellation?.Cancel();
            _capabilityMapCancellation?.Dispose();
            _capabilityMapCancellation = null;
        }

        /// <summary>A new server or font size: the maps load and measure again.</summary>
        void ResetCapabilityMaps()
        {
            CancelCapabilityMap();
            _capabilityMaps.Clear();
            _capabilityMap?.Reset();
        }

        void OnCapabilityMapKindRequested(ExamKind kind)
        {
            if (kind == _capabilityMapKind)
                return;
            _capabilityMapKind = kind;
            // A board is one exam: the other exam's problems aren't on this map.
            _mapSelection.Clear();
            LoadCapabilityMap();
        }

        void ToggleCapabilityMapKind() =>
            OnCapabilityMapKindRequested(_capabilityMapKind == ExamKind.Architect ? ExamKind.Developer : ExamKind.Architect);

        void OnChooseBoardRequested() => OpenNewBoard();

        void OnResumeRequested()
        {
            if (_run != null)
                LeaveCapabilityMap();
            else if (IsResumable(SavedBoard()))
            {
                // A board chosen before (one whose load failed or was left) no longer stands in the save's way.
                _loader.ResumeSaved();
                LoadRound();
            }
        }

        void HandleCapabilityMapKeys(Keyboard keyboard)
        {
            if (keyboard[Key.Escape].wasPressedThisFrame)
            {
                // A pick on show goes first; then back to the board.
                if (_capabilityMapTray.IsVisible)
                    ClearMapSelection();
                else
                    LeaveCapabilityMap();
                return;
            }
            if (_capabilityMapTray.IsVisible)
            {
                if (keyboard[Key.T].wasPressedThisFrame)
                    _capabilityMapTray.ToggleMode();
                if (keyboard[Key.L].wasPressedThisFrame)
                    _capabilityMapTray.ToggleNewOnly();
                if (WasNextKeyPressed(keyboard))
                {
                    StartMapBoard();
                    return;
                }
            }
            if (keyboard[Key.N].wasPressedThisFrame)
            {
                OpenNewBoard();
                return;
            }
            if (keyboard[Key.E].wasPressedThisFrame)
            {
                ToggleCapabilityMapKind();
                return;
            }
            if (keyboard[Key.Equals].wasPressedThisFrame || keyboard[Key.NumpadPlus].wasPressedThisFrame)
                _capabilityMap.ZoomIn();
            else if (keyboard[Key.Minus].wasPressedThisFrame || keyboard[Key.NumpadMinus].wasPressedThisFrame)
                _capabilityMap.ZoomOut();
            else if (keyboard[Key.Digit0].wasPressedThisFrame || keyboard[Key.Numpad0].wasPressedThisFrame)
                _capabilityMap.Fit();
            else if (WasNextKeyPressed(keyboard))
            {
                if (_capabilityMap.CanRetry)
                    LoadCapabilityMap();
                else if (_capabilityMap.CanResume)
                    OnResumeRequested();
                else
                    OpenNewBoard();
            }
        }
    }
}
