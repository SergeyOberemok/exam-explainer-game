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
    /// draws <c>GET /v2/game/capability-map</c> for one exam. From it the player resumes a saved board (Enter), goes
    /// back to the board loaded (Enter or Esc), or chooses a new one: on the map, or in the new-board modal.
    /// Capability titles name the fix, so they are hidden while a board is unfinished, loaded or saved
    /// (<see cref="CapabilityMapVisibility"/>).
    /// </summary>
    public sealed partial class PickOneScreen
    {
        const string CapabilityMapClass = "screen--capmap";
        const string CapabilityMapLoadingText = "Loading the capability map…";
        const string CapabilityMapFailedText = "Couldn't load the capability map from the server.";

        const string MapLayersPrefsKey = "examcards.mapLayers";

        static readonly (Key Key, MapDirection Direction)[] CursorKeys =
        {
            (Key.LeftArrow, MapDirection.Left),
            (Key.RightArrow, MapDirection.Right),
            (Key.UpArrow, MapDirection.Up),
            (Key.DownArrow, MapDirection.Down),
        };

        CapabilityMapView _capabilityMap;
        CapabilityMapTray _capabilityMapTray;
        CapabilityMapDomainView _domainPanel;
        CancellationTokenSource _capabilityMapCancellation;
        CancellationTokenSource _masteryCancellation;

        /// <summary>What the player has learned on <see cref="_masteryMap"/>; fetched afresh each time a map shows.</summary>
        MapMastery _mapMastery = MapMastery.None;

        CapabilityMap _masteryMap;

        /// <summary>The layers the player turned on, kept between launches; relations by default.</summary>
        MapLayers _mapLayers;

        /// <summary>The problems picked on the map shown; a new exam drops them.</summary>
        readonly MapSelection _mapSelection = new();

        /// <summary>The maps loaded from the current question service, per exam; a new server drops them.</summary>
        readonly Dictionary<ExamKind, CapabilityMap> _capabilityMaps = new();

        ExamKind _capabilityMapKind;

        void EnableCapabilityMap(VisualElement root)
        {
            _capabilityMap = new CapabilityMapView(root);
            _capabilityMap.RetryRequested += LoadCapabilityMap;
            _capabilityMap.KindRequested += OnCapabilityMapKindRequested;
            _capabilityMap.ProblemTapped += OnMapProblemTapped;
            _capabilityMap.DomainTapped += OnMapDomainTapped;
            _capabilityMap.DomainInfoRequested += OpenDomainPanel;
            _capabilityMap.LayerRequested += ToggleMapLayer;
            _capabilityMapTray = new CapabilityMapTray(root);
            _capabilityMapTray.StartRequested += StartMapBoard;
            _capabilityMapTray.ClearRequested += ClearMapSelection;
            _capabilityMapTray.Changed += RenderMapSelection;
            _domainPanel = new CapabilityMapDomainView(root);
            _domainPanel.CloseRequested += CloseDomainPanel;
            _capabilityMapKind = _boardRequest?.Kind ?? ExamKind.Architect;
            _mapLayers = (MapLayers)PlayerPrefs.GetInt(MapLayersPrefsKey, (int)MapLayers.Relations)
                         & (MapLayers.Relations | MapLayers.Shared | MapLayers.Principles);
            _capabilityMap.SetLayers(_mapLayers);
        }

        void DisableCapabilityMap()
        {
            CancelCapabilityMap();
            CancelMapMastery();
            if (_domainPanel != null)
            {
                _domainPanel.CloseRequested -= CloseDomainPanel;
                _domainPanel.Dispose();
                _domainPanel = null;
            }
            if (_capabilityMap == null)
                return;
            _capabilityMap.DomainInfoRequested -= OpenDomainPanel;
            _capabilityMap.LayerRequested -= ToggleMapLayer;
            _capabilityMap.RetryRequested -= LoadCapabilityMap;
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
            _capabilityMapTray.Init(_boardRequest, BoardChoiceStore.LoadNewOnly(), BoardChoiceStore.LoadStory());
            _capabilityMapTray.SetCanLearn(CanLearn());
            SetView(ScreenView.CapabilityMap);
            RenderGameKind();
            LoadCapabilityMap();
        }

        /// <summary>Back from the map to the board loaded, as it was: its results if it is finished.</summary>
        void LeaveCapabilityMap()
        {
            if (_view != ScreenView.CapabilityMap || _run == null)
                return;
            CancelCapabilityMap();
            CancelMapMastery();
            CloseDomainPanel();
            SetView(ScreenView.Board);
            UpdateBoard();
            if (_boardFinished)
                _resultsOverlay.RemoveFromClassList(ResultsHiddenClass);
        }

        /// <summary>
        /// Some saved game is worth resuming (<see cref="BoardLoader.IsResumable"/>): a board with something left to
        /// play, or any freeflow game. False with a board loaded, since Enter then goes back to it.
        /// </summary>
        bool HasResumableSave() => _run == null && _progressStore != null && _progressStore.LoadAll().Any(ExamCards.Exam.Api.BoardLoader.IsResumable);

        /// <summary>
        /// The story walk the map marks, of the map's exam: the loaded board's, else the newest resumable save's.
        /// Null when neither is a story walk.
        /// </summary>
        StoryPlace StoryPlaceOnMap()
        {
            if (_run is { IsStory: true } && !_boardFinished && _runRequest?.Kind == _capabilityMapKind)
                return _run.StoryPlace;
            if (_run != null || _progressStore == null)
                return null;
            foreach (var saved in _progressStore.LoadAll())
            {
                if (!ExamCards.Exam.Api.BoardLoader.IsResumable(saved)
                    || BoardRequest.TryParse(saved.request) is not { IsStory: true } request
                    || request.Kind != _capabilityMapKind)
                    continue;
                return StoryPlace.From(saved);
            }
            return null;
        }

        /// <summary>Another saved game, not the one on screen, is half-played.</summary>
        bool HasOtherUnsettledSave() =>
            _progressStore != null && _progressStore.LoadAll().Any(saved => !saved.done && saved.roundId != _run?.RoundId);

        /// <summary>
        /// No board could still be played half-way: none loaded with something unanswered or unsolved, and none saved
        /// so. Loaded and saved games are judged alike (<see cref="BoardRun.IsSettled"/>).
        /// </summary>
        bool ShowsCapabilities()
        {
            var loadedUnsettled = _run != null && !_boardFinished && !_run.IsSettled;
            // Every saved game counts, not only the newest: any one half-played could still be answered.
            return CapabilityMapVisibility.ShowsCapabilities(loadedUnsettled, HasOtherUnsettledSave());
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
            // What was learned on another map means nothing on this one; this map's is fetched afresh below.
            _capabilityMap.ShowMastery(ReferenceEquals(map, _masteryMap) ? _mapMastery : MapMastery.None);
            _capabilityMap.ShowStory(MapStoryMark.From(StoryPlaceOnMap(), map));
            _capabilityMap.Bind(map, showCapabilities);
            _mapSelection.Bind(map);
            RenderMapSelection();
            LoadMapMastery(_capabilityMapKind, map);
        }

        /// <summary>
        /// Fetches what the player has learned on <paramref name="map"/>: the same map counted new-only
        /// (<see cref="MapMastery"/>). Every time the map shows, since each answer and reset changes it. Without a
        /// player (nothing can be learned) or on a failure, the bars stay hidden; the map itself stands.
        /// </summary>
        async void LoadMapMastery(ExamKind kind, CapabilityMap map)
        {
            CancelMapMastery();
            if (_capabilityMap == null || map == null || map.IsEmpty || !CanLearn()
                || !(_questionService is ICapabilityMapSource source))
            {
                SetMapMastery(null, MapMastery.None);
                return;
            }
            _masteryCancellation = new CancellationTokenSource();
            var token = _masteryCancellation.Token;
            MapMastery mastery;
            try
            {
                mastery = MapMastery.From(map, await source.GetCapabilityMapAsync(kind, newOnly: true, token));
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested)
                    return;
                Debug.LogWarning("Couldn't count what was learned on the capability map: " + e.Message, this);
                mastery = MapMastery.None;
            }
            if (token.IsCancellationRequested || _capabilityMap == null || !ReferenceEquals(_capabilityMap.Map, map))
                return;
            SetMapMastery(mastery.IsKnown ? map : null, mastery);
        }

        void SetMapMastery(CapabilityMap map, MapMastery mastery)
        {
            _masteryMap = map;
            _mapMastery = mastery;
            _capabilityMap?.ShowMastery(mastery);
            if (_domainPanel is { IsOpen: true })
                _domainPanel.Refresh(DomainDetailsFor(_domainPanel.DomainKey));
        }

        void CancelMapMastery()
        {
            _masteryCancellation?.Cancel();
            _masteryCancellation?.Dispose();
            _masteryCancellation = null;
        }

        /// <summary>After a learned reset: the map on show counts again.</summary>
        void RefreshMapMastery()
        {
            if (_view == ScreenView.CapabilityMap && _capabilityMap?.Map != null)
                LoadMapMastery(_capabilityMapKind, _capabilityMap.Map);
        }

        DomainDetails DomainDetailsFor(string domainKey)
        {
            var map = _capabilityMap?.Map;
            return DomainDetails.For(map, domainKey, ReferenceEquals(map, _masteryMap) ? _mapMastery : MapMastery.None,
                _capabilityMap?.ShowsCapabilities ?? false);
        }

        void OpenDomainPanel(string domainKey)
        {
            if (_view == ScreenView.CapabilityMap)
                _domainPanel.Open(DomainDetailsFor(domainKey));
        }

        void CloseDomainPanel() => _domainPanel?.Close();

        void ToggleMapLayer(MapLayers layer)
        {
            // A layer that names fixes can't be turned on while play is unsettled.
            if (_capabilityMap == null || !CapabilityMapLayers.Allows(layer, _capabilityMap.ShowsCapabilities))
                return;
            _mapLayers ^= layer;
            PlayerPrefs.SetInt(MapLayersPrefsKey, (int)_mapLayers);
            PlayerPrefs.Save();
            _capabilityMap.SetLayers(_mapLayers);
        }

        void RenderMapSelection()
        {
            if (_capabilityMap == null)
                return;
            _capabilityMap.ShowSelection(_mapSelection);
            _capabilityMapTray.Show(_mapSelection);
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
            var request = _mapSelection.ToRequest(BoardRequest.AllQuestions, _capabilityMapTray.Mode,
                _capabilityMapKind, _capabilityMapTray.NewOnly, _capabilityMapTray.Story);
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
            CancelMapMastery();
            CloseDomainPanel();
            _capabilityMaps.Clear();
            _capabilityMap?.Reset();
        }

        void OnCapabilityMapKindRequested(ExamKind kind)
        {
            if (kind == _capabilityMapKind)
                return;
            _capabilityMapKind = kind;
            CloseDomainPanel();
            // A board is one exam: the other exam's problems aren't on this map.
            _mapSelection.Clear();
            LoadCapabilityMap();
        }

        void ToggleCapabilityMapKind() =>
            OnCapabilityMapKindRequested(_capabilityMapKind == ExamKind.Architect ? ExamKind.Developer : ExamKind.Architect);

        /// <summary>Enter with nothing picked: back to the board loaded, or the saved one resumed.</summary>
        void ResumeBoard()
        {
            if (_run != null)
                LeaveCapabilityMap();
            else if (HasResumableSave())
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
                // A pick on show goes first, then a highlighted principle, then the cursor; then back to the board.
                if (_capabilityMapTray.IsVisible)
                    ClearMapSelection();
                else if (_capabilityMap.HasFocus)
                    _capabilityMap.FocusPrinciple(null);
                else if (!_capabilityMap.HideCursor())
                    LeaveCapabilityMap();
                return;
            }
            // The arrows move a cursor over the domains and problems; Space picks under it, I opens its domain.
            foreach (var (key, direction) in CursorKeys)
            {
                if (keyboard[key].wasPressedThisFrame)
                {
                    _capabilityMap.MoveCursor(direction);
                    return;
                }
            }
            if (keyboard[Key.Space].wasPressedThisFrame && _capabilityMap.ToggleCursor())
                return;
            if (keyboard[Key.I].wasPressedThisFrame)
            {
                _capabilityMap.OpenCursorInfo();
                return;
            }
            if (keyboard[Key.R].wasPressedThisFrame)
                ToggleMapLayer(MapLayers.Relations);
            if (keyboard[Key.S].wasPressedThisFrame)
                ToggleMapLayer(MapLayers.Shared);
            if (keyboard[Key.P].wasPressedThisFrame)
                ToggleMapLayer(MapLayers.Principles);
            if (_capabilityMapTray.IsVisible)
            {
                if (keyboard[Key.T].wasPressedThisFrame)
                    _capabilityMapTray.ToggleMode();
                if (keyboard[Key.L].wasPressedThisFrame)
                    _capabilityMapTray.ToggleNewOnly();
                if (keyboard[Key.W].wasPressedThisFrame)
                    _capabilityMapTray.ToggleStory();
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
                else if (_run != null || HasResumableSave())
                    ResumeBoard();
                else
                    OpenNewBoard();
            }
        }
    }
}
