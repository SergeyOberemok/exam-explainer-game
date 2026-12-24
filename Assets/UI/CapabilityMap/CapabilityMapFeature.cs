using System;
using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The capability map page, the screen the game opens on: loads a map per exam, keeps the pick a board is started
    /// from, the layers and what was learned. Capabilities and principles name fixes, so they stay hidden while a
    /// game is half-played (<see cref="CapabilityMapVisibility"/>).
    /// </summary>
    sealed class CapabilityMapFeature : IDisposable
    {
        const string LoadingText = "Loading the capability map…";
        const string FailedText = "Couldn't load the capability map from the server.";
        const string LayersPrefsKey = "examcards.mapLayers";

        static readonly (Key Key, MapDirection Direction)[] CursorKeys =
        {
            (Key.LeftArrow, MapDirection.Left),
            (Key.RightArrow, MapDirection.Right),
            (Key.UpArrow, MapDirection.Up),
            (Key.DownArrow, MapDirection.Down),
        };

        readonly GameContext _game;
        readonly BoardSaves _saves;
        readonly CapabilityMapView _view;
        readonly CapabilityMapTray _tray;
        readonly DomainPanelFeature _domainPanel;
        readonly RequestScope _mapRequest = new();
        readonly RequestScope _masteryRequest = new();

        /// <summary>The problems picked on the map shown; another exam drops them.</summary>
        readonly MapSelection _selection = new();

        /// <summary>The maps loaded from the question service in use, per exam; a new server drops them.</summary>
        readonly Dictionary<ExamKind, CapabilityMap> _maps = new();

        /// <summary>What the player has learned on <see cref="_masteryMap"/>; fetched afresh each time a map shows.</summary>
        MapMastery _mastery = MapMastery.None;
        CapabilityMap _masteryMap;

        /// <summary>The layers the player turned on, kept between launches; relations by default.</summary>
        MapLayers _layers;
        ExamKind _kind;

        public CapabilityMapFeature(VisualElement root, GameContext game, BoardSaves saves, ExamKind kind)
        {
            _game = game;
            _saves = saves;
            _kind = kind;
            _view = new CapabilityMapView(root);
            _view.RetryRequested += Load;
            _view.KindRequested += SetKind;
            _view.ProblemTapped += key => Pick(_selection.ToggleProblem(key));
            _view.DomainTapped += key => Pick(_selection.ToggleDomain(key));
            _view.LayerRequested += ToggleLayer;
            _tray = new CapabilityMapTray(root);
            _tray.StartRequested += Start;
            _tray.ClearRequested += ClearSelection;
            _tray.Changed += RenderSelection;
            _domainPanel = new DomainPanelFeature(root, game, DetailsOf);
            _view.DomainInfoRequested += _domainPanel.Open;
            _layers = (MapLayers)PlayerPrefs.GetInt(LayersPrefsKey, (int)MapLayers.Relations)
                      & (MapLayers.Relations | MapLayers.Shared | MapLayers.Principles);
            _view.SetLayers(_layers);
        }

        /// <summary>The player started the board they picked.</summary>
        public event Action<BoardRequest> StartRequested;

        /// <summary>Back to the board loaded.</summary>
        public event Action LeaveRequested;

        /// <summary>Resume the newest saved game.</summary>
        public event Action ResumeRequested;

        /// <summary>Choose a board by what the map doesn't have, in the new-board modal.</summary>
        public event Action NewBoardRequested;

        /// <summary>The domain panel, which is a modal of its own.</summary>
        public IModal DomainPanel => _domainPanel;

        bool IsShown => _game.View == ScreenView.CapabilityMap;

        public void SetVisible(bool visible) => _view.SetVisible(visible);

        /// <summary>Fills the page, on the exam and with the choices of the board loaded or last chosen.</summary>
        public void Open(BoardRequest last)
        {
            // Freeflow has no exam of its own.
            if (last is { IsFreeflow: false } && last.Kind != _kind)
            {
                _kind = last.Kind;
                _selection.Clear();
            }
            _tray.Init(last, BoardChoiceStore.LoadNewOnly(), BoardChoiceStore.LoadStory());
            _tray.SetCanLearn(_game.CanLearn);
            Load();
        }

        /// <summary>The page is left: what it was loading no longer matters.</summary>
        public void Leave()
        {
            _mapRequest.Cancel();
            _masteryRequest.Cancel();
            _domainPanel.Close();
        }

        /// <summary>Draws the map again if it shows, because what may show on it changed.</summary>
        public void Refresh()
        {
            if (IsShown)
                Load();
        }

        /// <summary>Another font size: the map measures its boxes again.</summary>
        public void ResetLayout()
        {
            _view.Reset();
            Refresh();
        }

        /// <summary>A new server: its maps are loaded afresh.</summary>
        public void ResetMaps()
        {
            Leave();
            _maps.Clear();
            _view.Reset();
        }

        /// <summary>After a learned reset: the map on show counts again.</summary>
        public void RefreshMastery()
        {
            if (IsShown && _view.Map != null)
                LoadMastery(_view.Map);
        }

        public void Dispose()
        {
            _mapRequest.Dispose();
            _masteryRequest.Dispose();
            _domainPanel.Dispose();
            _tray.Dispose();
            _view.Dispose();
        }

        // ---------- the map ----------

        void Load()
        {
            _mapRequest.Cancel();
            var kind = _kind;
            _view.SetKind(kind);
            var showCapabilities = ShowsCapabilities();
            if (_maps.TryGetValue(kind, out var known))
            {
                Bind(known, showCapabilities);
                return;
            }
            _view.ShowLoading(LoadingText);
            // Nothing to start from until the map is there; the pick waits (it is kept for the same exam).
            _tray.Show(null);
            _mapRequest.Run(
                token => _game.EnsureService() is ICapabilityMapSource source
                    ? source.GetCapabilityMapAsync(kind, cancellationToken: token)
                    : System.Threading.Tasks.Task.FromResult(CapabilityMap.Empty),
                map =>
                {
                    // An empty map is the server's answer (no map pushed yet), so it is kept too.
                    _maps[kind] = map;
                    Bind(map, showCapabilities);
                },
                e => _view.ShowFailure(RequestErrors.Describe(e, FailedText) + RequestErrors.ServerHint));
        }

        /// <summary>
        /// No game could still be played half-way: none loaded with something unanswered or unsolved, and none saved
        /// so. Every saved game counts, not only the newest: any one half-played could still be answered.
        /// </summary>
        bool ShowsCapabilities()
        {
            var loadedUnsettled = _game.Run != null && !_game.IsFinished && !_game.Run.IsSettled;
            return CapabilityMapVisibility.ShowsCapabilities(loadedUnsettled, _saves.HasOtherUnsettled());
        }

        /// <summary>Draws the map with the pick on it; a problem the map no longer has drops out of the pick.</summary>
        void Bind(CapabilityMap map, bool showCapabilities)
        {
            // What was learned on another map means nothing on this one; this map's is fetched afresh below.
            _view.ShowMastery(MasteryOf(map));
            _view.ShowStory(MapStoryMark.From(_saves.StoryPlaceOf(_kind), map));
            _view.Bind(map, showCapabilities);
            _selection.Bind(map);
            RenderSelection();
            LoadMastery(map);
        }

        void SetKind(ExamKind kind)
        {
            if (kind == _kind)
                return;
            _kind = kind;
            _domainPanel.Close();
            // A board is one exam: the other exam's problems aren't on this map.
            _selection.Clear();
            Load();
        }

        void ToggleLayer(MapLayers layer)
        {
            // A layer that names fixes can't be turned on while play is unsettled.
            if (!CapabilityMapLayers.Allows(layer, _view.ShowsCapabilities))
                return;
            _layers ^= layer;
            PlayerPrefs.SetInt(LayersPrefsKey, (int)_layers);
            PlayerPrefs.Save();
            _view.SetLayers(_layers);
        }

        // ---------- what was learned ----------

        /// <summary>
        /// Fetches what the player has learned on <paramref name="map"/>: the same map counted new-only
        /// (<see cref="MapMastery"/>). Every time the map shows, since each answer and reset changes it. Without a
        /// player (nothing can be learned) or on a failure, the bars stay hidden; the map itself stands.
        /// </summary>
        void LoadMastery(CapabilityMap map)
        {
            _masteryRequest.Cancel();
            if (map == null || map.IsEmpty || !_game.CanLearn || _game.Service is not ICapabilityMapSource source)
            {
                SetMastery(null, MapMastery.None);
                return;
            }
            var kind = _kind;
            _masteryRequest.Run(
                async token =>
                {
                    try
                    {
                        return MapMastery.From(map, await source.GetCapabilityMapAsync(kind, newOnly: true, token));
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        if (!token.IsCancellationRequested)
                            Debug.LogWarning("Couldn't count what was learned on the capability map: " + e.Message);
                        return MapMastery.None;
                    }
                },
                mastery =>
                {
                    if (ReferenceEquals(_view.Map, map))
                        SetMastery(mastery.IsKnown ? map : null, mastery);
                },
                _ => { });
        }

        void SetMastery(CapabilityMap map, MapMastery mastery)
        {
            _masteryMap = map;
            _mastery = mastery;
            _view.ShowMastery(mastery);
            _domainPanel.Refresh();
        }

        MapMastery MasteryOf(CapabilityMap map) => ReferenceEquals(map, _masteryMap) ? _mastery : MapMastery.None;

        DomainDetails DetailsOf(string domainKey) =>
            DomainDetails.For(_view.Map, domainKey, MasteryOf(_view.Map), _view.ShowsCapabilities);

        // ---------- picking a board ----------

        void Pick(bool changed)
        {
            if (changed)
                RenderSelection();
        }

        void RenderSelection()
        {
            _view.ShowSelection(_selection);
            _tray.Show(_selection);
        }

        void ClearSelection()
        {
            _selection.Clear();
            RenderSelection();
        }

        /// <summary>The tray's Start: the picked problems' board.</summary>
        void Start()
        {
            var request = _selection.ToRequest(BoardRequest.AllQuestions, _tray.Mode, _kind, _tray.NewOnly, _tray.Story);
            if (request == null || _game.Modals.IsAnyOpen)
                return;
            ClearSelection();
            StartRequested?.Invoke(request);
        }

        // ---------- keys ----------

        /// <summary>The page's keys, while no modal is open.</summary>
        public void HandleKeys()
        {
            if (Keys.Escape)
            {
                // A pick on show goes first, then a highlighted principle, then the cursor; then back to the board.
                if (_tray.IsVisible)
                    ClearSelection();
                else if (_view.HasFocus)
                    _view.FocusPrinciple(null);
                else if (!_view.HideCursor())
                    LeaveRequested?.Invoke();
                return;
            }
            if (HandleCursorKeys())
                return;
            if (Keys.Pressed(Key.R))
                ToggleLayer(MapLayers.Relations);
            if (Keys.Pressed(Key.S))
                ToggleLayer(MapLayers.Shared);
            if (Keys.Pressed(Key.P))
                ToggleLayer(MapLayers.Principles);
            if (_tray.IsVisible && HandleTrayKeys())
                return;
            if (Keys.Pressed(Key.N))
                NewBoardRequested?.Invoke();
            else if (Keys.Pressed(Key.E))
                SetKind(_kind == ExamKind.Architect ? ExamKind.Developer : ExamKind.Architect);
            else if (Keys.Pressed(Key.Equals) || Keys.Pressed(Key.NumpadPlus))
                _view.ZoomIn();
            else if (Keys.Pressed(Key.Minus) || Keys.Pressed(Key.NumpadMinus))
                _view.ZoomOut();
            else if (Keys.Pressed(Key.Digit0) || Keys.Pressed(Key.Numpad0))
                _view.Fit();
            else if (Keys.Next)
                GoOn();
        }

        /// <summary>The arrows move a cursor over the domains and problems; Space picks under it, I opens its domain.</summary>
        bool HandleCursorKeys()
        {
            foreach (var (key, direction) in CursorKeys)
            {
                if (!Keys.Pressed(key))
                    continue;
                _view.MoveCursor(direction);
                return true;
            }
            if (Keys.Pressed(Key.Space) && _view.ToggleCursor())
                return true;
            if (!Keys.Pressed(Key.I))
                return false;
            _view.OpenCursorInfo();
            return true;
        }

        /// <summary>The tray's choices and Start; true when the board was started.</summary>
        bool HandleTrayKeys()
        {
            if (Keys.Pressed(Key.T))
                _tray.ToggleMode();
            if (Keys.Pressed(Key.L))
                _tray.ToggleNewOnly();
            if (Keys.Pressed(Key.W))
                _tray.ToggleStory();
            if (!Keys.Next)
                return false;
            Start();
            return true;
        }

        /// <summary>Enter with nothing picked: retry, back to the board loaded, resume the saved one, or choose one.</summary>
        void GoOn()
        {
            if (_view.CanRetry)
                Load();
            else if (_game.Run != null)
                LeaveRequested?.Invoke();
            else if (_saves.Resumable().Count > 0)
                ResumeRequested?.Invoke();
            else
                NewBoardRequested?.Invoke();
        }
    }
}
