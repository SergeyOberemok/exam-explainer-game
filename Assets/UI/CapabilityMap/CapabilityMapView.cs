using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The capability map page (<c>capabilityMapView</c>), the screen's first view: what the exam tests as a radial
    /// tree, "Claude" in the centre, the domains around it, their capabilities and then their problems in crate colours
    /// (<see cref="RadialMapLayout"/>). Drag pans it, the wheel or + / − zooms and Fit shows it whole
    /// (<see cref="CapabilityMapPanZoom"/>). Capability titles name the fix, so the screen hides them while a board is
    /// unfinished (<see cref="CapabilityMapVisibility"/>): their nodes are then plain branch points.
    /// Laying out takes two passes, like <see cref="FlowMapView"/>: the boxes are built hidden, measured once they have
    /// a size, and then placed. The exam chips and zoom buttons sit in the screen's header, shown only on this view.
    /// It opens with its rings growing in from the centre, a box just picked pops, and the arrow keys move a cursor
    /// over the domains and problems (<see cref="MapNavigation"/>).
    /// </summary>
    sealed class CapabilityMapView : IDisposable
    {
        const string HiddenClass = "is-hidden";
        const string MeasuringClass = "capmap__canvas--measuring";
        const string ActiveChipClass = "chip--sand";
        const long LayoutPollMs = 16;
        const int MaxLayoutAttempts = 30;
        static readonly FlowSize FallbackSize = new(200f, 40f);

        public const string EmptyText =
            "This server has no capability map yet. Choose a board instead [N].";

        readonly VisualElement _root;
        readonly VisualElement _viewport;
        readonly VisualElement _canvas;
        readonly CapabilityMapEdgeLayer _edges = new();
        readonly CapabilityMapPanZoom _panZoom;
        readonly VisualElement _message;
        readonly Label _status;
        readonly Button _retryButton;
        readonly VisualElement _zoomInButton;
        readonly VisualElement _zoomOutButton;
        readonly VisualElement _fitButton;
        readonly Dictionary<ExamKind, VisualElement> _kindChips = new();
        readonly Dictionary<string, VisualElement> _nodes = new();
        // The nodes a tap picks: a domain's or a problem's box, by its key.
        readonly Dictionary<VisualElement, string> _domainKeys = new();
        readonly Dictionary<VisualElement, string> _problemKeys = new();
        // A domain box's "i", which opens its panel instead of picking it.
        readonly Dictionary<VisualElement, string> _infoButtons = new();
        // Each box's mastery bar fill, by problem or domain key.
        readonly Dictionary<string, VisualElement> _problemMastery = new();
        readonly Dictionary<string, VisualElement> _domainMastery = new();
        readonly CapabilityMapLayerOverlay _layers = new();
        readonly Dictionary<MapLayers, VisualElement> _layerChips = new();
        readonly VisualElement _principlesPanel;
        readonly VisualElement _principleList;
        readonly Dictionary<string, VisualElement> _principleRows = new();

        const string PickingClass = "capmap__canvas--picking";
        const string SelectedClass = "capmap__node--selected";
        const string PartialClass = "capmap__node--partial";
        const string FocusingClass = "capmap__canvas--focusing";
        const string FocusClass = "capmap__node--focus";
        const string MasteredClass = "capmap__node--mastered";
        const string StationClass = "capmap__node--station";
        const string WalkedClass = "capmap__node--walked";
        const string LockedChipClass = "capmap__layer-chip--locked";
        const string ActiveRowClass = "capmap__principle--active";
        const string IntroClass = "capmap__intro";
        const string IntroFadeClass = "capmap__intro-fade";
        const string PopClass = "capmap__node--pop";

        // The opening: the layers fade in first, then each ring after the one inside it.
        const long IntroLayersMs = 30;
        const long IntroFirstRingMs = 40;
        const long IntroRingStepMs = 70;
        const long PopMs = 110;
        // How far inside the viewport the keyboard cursor's box is kept: clear of the layer bar at the top and the
        // tray at the bottom, which float over it.
        const float CursorSideMargin = 40f;
        const float CursorTopMargin = 60f;
        const float CursorBottomMargin = 120f;
        // How far the cursor's ring stands out around its box.
        const float CursorRingOutset = 9f;

        static readonly (MapLayers Layer, string Text)[] LayerChoices =
        {
            (MapLayers.Relations, "RELATIONS [R]"),
            (MapLayers.Shared, "SHARED [S]"),
            (MapLayers.Principles, "PRINCIPLES [P]"),
        };

        CapabilityMap _map;
        MapSelection _selection;
        MapMastery _mastery = MapMastery.None;
        MapStoryMark _story = MapStoryMark.None;
        RadialMapLayoutResult _layout;
        MapLayers _wantedLayers;
        IReadOnlyList<MapPrinciple> _principles = Array.Empty<MapPrinciple>();
        string _focusedPrinciple;
        bool _showCapabilities;
        bool _laidOut;
        int _layoutAttempts;
        IVisualElementScheduledItem _pendingLayout;

        // The keyboard cursor: the box it is on (a node id), and whether its ring shows. A tap moves it quietly, so
        // the arrows go on from the box last tapped.
        readonly VisualElement _cursorRing = new() { pickingMode = PickingMode.Ignore };
        readonly Dictionary<string, string> _problemDomains = new();
        string _cursor;
        bool _cursorShown;

        // Bumped by each opening, so a later one drops the earlier one's steps.
        int _introGeneration;

        public CapabilityMapView(VisualElement root)
        {
            _root = root.Q("capabilityMapView");
            _viewport = root.Q("capabilityMapViewport");
            _canvas = root.Q("capabilityMapCanvas");
            _message = root.Q("capabilityMapMessage");
            _status = root.Q<Label>("capabilityMapStatus");
            _retryButton = root.Q<Button>("capabilityMapRetryButton");
            _zoomInButton = root.Q("capabilityMapZoomIn");
            _zoomOutButton = root.Q("capabilityMapZoomOut");
            _fitButton = root.Q("capabilityMapFit");

            _panZoom = new CapabilityMapPanZoom(_canvas);
            _panZoom.Tapped += OnTapped;
            _viewport.AddManipulator(_panZoom);
            _retryButton.clicked += OnRetry;
            _zoomInButton.RegisterCallback<ClickEvent>(OnZoomIn);
            _zoomOutButton.RegisterCallback<ClickEvent>(OnZoomOut);
            _fitButton.RegisterCallback<ClickEvent>(OnFit);

            var kinds = root.Q("capabilityMapKinds");
            foreach (var kind in new[] { ExamKind.Architect, ExamKind.Developer })
            {
                var chip = new VisualElement();
                chip.AddToClassList("chip");
                chip.AddToClassList("chip--raised");
                chip.AddToClassList("capmap__kind");
                var text = new Label(ExamKinds.Label(kind).ToUpperInvariant()) { pickingMode = PickingMode.Ignore };
                text.AddToClassList("chip__text");
                chip.Add(text);
                chip.RegisterCallback<ClickEvent>(_ => KindRequested?.Invoke(kind));
                kinds.Add(chip);
                _kindChips[kind] = chip;
            }

            var layers = root.Q("capabilityMapLayers");
            foreach (var (layer, text) in LayerChoices)
            {
                var chip = new VisualElement();
                chip.AddToClassList("chip");
                chip.AddToClassList("chip--raised");
                var label = new Label(text) { pickingMode = PickingMode.Ignore };
                label.AddToClassList("chip__text");
                chip.Add(label);
                chip.RegisterCallback<ClickEvent>(_ => LayerRequested?.Invoke(layer));
                layers.Add(chip);
                _layerChips[layer] = chip;
            }
            _principlesPanel = root.Q("capabilityMapPrinciples");
            _principleList = root.Q("capabilityMapPrincipleList");
            _cursorRing.AddToClassList("capmap__cursor");
        }

        public event Action RetryRequested;
        public event Action<ExamKind> KindRequested;

        /// <summary>A problem's box was tapped (its key).</summary>
        public event Action<string> ProblemTapped;

        /// <summary>A domain's box was tapped (its key).</summary>
        public event Action<string> DomainTapped;

        /// <summary>A domain box's "i" was tapped (its key): open its panel.</summary>
        public event Action<string> DomainInfoRequested;

        /// <summary>A layer's chip was clicked.</summary>
        public event Action<MapLayers> LayerRequested;

        /// <summary>A principle is highlighted in the principles layer.</summary>
        public bool HasFocus => _focusedPrinciple != null;

        /// <summary>The map on show (null while none is).</summary>
        public CapabilityMap Map => _map;

        /// <summary>Whether the map on show has its capabilities (and with them principles and relation labels).</summary>
        public bool ShowsCapabilities => _showCapabilities;

        public bool IsVisible { get; private set; }

        /// <summary>A load failed and Retry is offered.</summary>
        public bool CanRetry => !_retryButton.ClassListContains(HiddenClass) && !_message.ClassListContains(HiddenClass);

        public void SetVisible(bool visible)
        {
            var opening = visible && !IsVisible;
            IsVisible = visible;
            _root.EnableInClassList(HiddenClass, !visible);
            if (visible && _map != null && !_laidOut)
                ScheduleLayout();
            // A map already laid out opens as a new one does.
            else if (opening && _laidOut)
                PlayIntro();
        }

        public void SetKind(ExamKind kind)
        {
            foreach (var (chipKind, chip) in _kindChips)
                chip.EnableInClassList(ActiveChipClass, chipKind == kind);
        }

        public void ShowLoading(string text)
        {
            ShowMessage(text, canRetry: false);
            _canvas.AddToClassList(HiddenClass);
        }

        public void ShowFailure(string text, bool canRetry = true)
        {
            ShowMessage(text, canRetry);
            _canvas.AddToClassList(HiddenClass);
        }

        void ShowMessage(string text, bool canRetry)
        {
            _principlesPanel.AddToClassList(HiddenClass);
            _status.text = text;
            _retryButton.EnableInClassList(HiddenClass, !canRetry);
            _message.RemoveFromClassList(HiddenClass);
        }

        /// <summary>
        /// Draws <paramref name="map"/>. The same map with the same capabilities keeps its layout and zoom; anything
        /// else is built and measured afresh.
        /// </summary>
        public void Bind(CapabilityMap map, bool showCapabilities)
        {
            if (map == null)
                throw new ArgumentNullException(nameof(map));
            if (map.IsEmpty)
            {
                Clear();
                ShowFailure(EmptyText, canRetry: false);
                return;
            }
            _message.AddToClassList(HiddenClass);
            _canvas.RemoveFromClassList(HiddenClass);
            if (ReferenceEquals(map, _map) && showCapabilities == _showCapabilities)
            {
                RenderLayers();
                return;
            }

            Clear();
            _map = map;
            _showCapabilities = showCapabilities;
            _canvas.Add(_edges);
            _canvas.Add(_layers);
            _canvas.AddToClassList(MeasuringClass);
            _nodes[RadialMapLayout.RootId] = AddNode(RootNode(map.Root));
            foreach (var domain in map.Domains)
            {
                var domainNode = AddNode(DomainNode(domain, out var info, out var domainFill));
                _nodes[RadialMapLayout.DomainId(domain.Key)] = domainNode;
                _domainKeys[domainNode] = domain.Key;
                _infoButtons[info] = domain.Key;
                _domainMastery[domain.Key] = domainFill;
                for (var c = 0; c < domain.Capabilities.Count; c++)
                {
                    var capability = domain.Capabilities[c];
                    _nodes[RadialMapLayout.CapabilityId(domain.Key, c)] =
                        AddNode(showCapabilities ? CapabilityNode(capability) : BranchNode());
                    foreach (var problem in capability.Problems)
                    {
                        var problemNode = AddNode(ProblemNode(problem, out var problemFill));
                        _nodes[RadialMapLayout.ProblemId(problem.Key)] = problemNode;
                        _problemKeys[problemNode] = problem.Key;
                        _problemMastery[problem.Key] = problemFill;
                        _problemDomains[problem.Key] = domain.Key;
                    }
                }
            }
            // A principle names the fix: the list is built only when capabilities show.
            _principles = showCapabilities ? CapabilityMapLayers.Principles(map) : Array.Empty<MapPrinciple>();
            BuildPrinciples();
            ShowSelection(_selection);
            ShowMastery(_mastery);
            ShowStory(_story);
            RenderLayers();
            if (IsVisible)
                ScheduleLayout();
        }

        /// <summary>
        /// Fills each box's mastery bar from <paramref name="mastery"/>, or hides the bars when it isn't known. The bars
        /// are in the boxes from the start, absolute, so nothing is measured again.
        /// </summary>
        public void ShowMastery(MapMastery mastery)
        {
            _mastery = mastery ?? MapMastery.None;
            if (_map == null)
                return;
            foreach (var domain in _map.Domains)
            {
                if (_domainMastery.TryGetValue(domain.Key, out var fill))
                    SetFill(fill, _mastery.IsKnown, _mastery.ShareOf(domain));
                foreach (var problem in domain.Capabilities.SelectMany(c => c.Problems))
                {
                    if (!_problemMastery.TryGetValue(problem.Key, out var problemFill))
                        continue;
                    SetFill(problemFill, _mastery.IsKnown, _mastery.ShareOf(problem));
                    problemFill.parent.parent.EnableInClassList(MasteredClass, _mastery.IsMastered(problem));
                }
            }
        }

        /// <summary>
        /// Marks a story walk on the problem boxes: the station being played (a ring and a NEXT tag) and those already
        /// played (a tick). Classes only, on children the boxes have from the start, so nothing is measured again.
        /// </summary>
        public void ShowStory(MapStoryMark story)
        {
            _story = story ?? MapStoryMark.None;
            foreach (var (node, key) in _problemKeys)
            {
                node.EnableInClassList(StationClass, _story.IsStation(key));
                node.EnableInClassList(WalkedClass, _story.IsWalked(key));
            }
        }

        static void SetFill(VisualElement fill, bool known, float share)
        {
            fill.parent.EnableInClassList(HiddenClass, !known);
            // A data-driven width, like the progress bar's.
            fill.style.width = Length.Percent(Mathf.Clamp01(share) * 100f);
        }

        /// <summary>
        /// The layers asked for (<paramref name="wanted"/>); those the answer-key rule doesn't allow now stay off, and
        /// their chips locked, until capabilities show.
        /// </summary>
        public void SetLayers(MapLayers wanted)
        {
            _wantedLayers = wanted;
            RenderLayers();
        }

        /// <summary>Highlights the problems resting on <paramref name="principle"/>, or none with null.</summary>
        public void FocusPrinciple(string principle)
        {
            _focusedPrinciple = principle != null && _principles.Any(p => p.Title == principle) ? principle : null;
            var keys = _focusedPrinciple == null
                ? null
                : new HashSet<string>(_principles.First(p => p.Title == _focusedPrinciple).ProblemKeys);
            _canvas.EnableInClassList(FocusingClass, keys != null);
            foreach (var (node, key) in _problemKeys)
                node.EnableInClassList(FocusClass, keys != null && keys.Contains(key));
            foreach (var (title, row) in _principleRows)
                row.EnableInClassList(ActiveRowClass, title == _focusedPrinciple);
        }

        void RenderLayers()
        {
            var shown = CapabilityMapLayers.Shown(_wantedLayers, _showCapabilities);
            foreach (var (layer, chip) in _layerChips)
            {
                chip.EnableInClassList(ActiveChipClass, (shown & layer) != 0);
                chip.EnableInClassList(LockedChipClass, !CapabilityMapLayers.Allows(layer, _showCapabilities));
            }
            var principles = (shown & MapLayers.Principles) != 0 && _map != null && _principles.Count > 0;
            _principlesPanel.EnableInClassList(HiddenClass, !principles);
            if (!principles && _focusedPrinciple != null)
                FocusPrinciple(null);
            if (_map == null || _layout == null)
            {
                _layers.SetLinks(null);
                return;
            }
            var links = new List<MapLink>();
            if ((shown & MapLayers.Relations) != 0)
                links.AddRange(CapabilityMapLayers.Relations(_map, _layout, showLabels: _showCapabilities));
            if ((shown & MapLayers.Shared) != 0)
                links.AddRange(CapabilityMapLayers.Shared(_map, _layout));
            _layers.SetLinks(links);
        }

        void BuildPrinciples()
        {
            _principleList.Clear();
            _principleRows.Clear();
            foreach (var principle in _principles)
            {
                var row = new VisualElement();
                row.AddToClassList("capmap__principle");
                row.Add(TextLabel(principle.Title, "capmap__principle-title"));
                row.Add(TextLabel(principle.ProblemKeys.Count.ToString(CultureInfo.InvariantCulture),
                    "capmap__principle-count"));
                var title = principle.Title;
                row.RegisterCallback<ClickEvent>(_ => FocusPrinciple(_focusedPrinciple == title ? null : title));
                _principleList.Add(row);
                _principleRows[title] = row;
            }
        }

        /// <summary>
        /// Marks the picked problems and domains (<c>capmap__node--selected</c>, a domain partly picked
        /// <c>--partial</c>) and dims the rest while anything is picked. Only colours change, so the layout stays.
        /// </summary>
        public void ShowSelection(MapSelection selection)
        {
            _selection = selection;
            var picking = selection is { IsEmpty: false };
            _canvas.EnableInClassList(PickingClass, picking);
            foreach (var (node, key) in _problemKeys)
                Select(node, picking && selection.IsSelected(key));
            foreach (var (node, key) in _domainKeys)
            {
                Select(node, picking && selection.IsDomainSelected(key));
                node.EnableInClassList(PartialClass, picking && selection.IsDomainPartlySelected(key));
            }
        }

        /// <summary>Marks a box picked or not; a box just picked pops (grows a moment, then eases back).</summary>
        void Select(VisualElement node, bool selected)
        {
            var was = node.ClassListContains(SelectedClass);
            node.EnableInClassList(SelectedClass, selected);
            if (!selected || was || !_laidOut || !IsVisible)
                return;
            // Above its neighbours while it grows; the cursor's ring stays on top.
            node.BringToFront();
            if (_cursorRing.parent == _canvas)
                _cursorRing.BringToFront();
            node.AddToClassList(PopClass);
            node.schedule.Execute(() => node.RemoveFromClassList(PopClass)).StartingIn(PopMs);
        }

        /// <summary>Forgets the map, so the next bind measures again (a new font size, a new server).</summary>
        public void Reset()
        {
            Clear();
        }

        public void ZoomIn() => _panZoom.ZoomBy(1.25f);
        public void ZoomOut() => _panZoom.ZoomBy(1f / 1.25f);
        public void Fit() => _panZoom.Fit();

        void Clear()
        {
            _pendingLayout?.Pause();
            _pendingLayout = null;
            _canvas.Clear();
            _nodes.Clear();
            _domainKeys.Clear();
            _problemKeys.Clear();
            _infoButtons.Clear();
            _problemMastery.Clear();
            _domainMastery.Clear();
            _problemDomains.Clear();
            _cursor = null;
            _cursorShown = false;
            _cursorRing.RemoveFromHierarchy();
            _introGeneration++;
            _edges.SetEdges(null);
            _layers.SetLinks(null);
            _layout = null;
            _principles = Array.Empty<MapPrinciple>();
            _focusedPrinciple = null;
            _canvas.RemoveFromClassList(FocusingClass);
            _principleList.Clear();
            _principleRows.Clear();
            _principlesPanel.AddToClassList(HiddenClass);
            _map = null;
            _laidOut = false;
            _panZoom.SetContentSize(Vector2.zero);
        }

        VisualElement AddNode(VisualElement node)
        {
            node.AddToClassList("capmap__node");
            _canvas.Add(node);
            return node;
        }

        static VisualElement RootNode(string root)
        {
            var node = new VisualElement();
            node.AddToClassList("capmap__node--root");
            node.Add(TextLabel(root, "capmap__root-title"));
            return node;
        }

        static VisualElement DomainNode(CapabilityDomain domain, out VisualElement info, out VisualElement masteryFill)
        {
            var node = new VisualElement();
            node.AddToClassList("capmap__node--domain");
            node.Add(TextLabel(domain.Title, "capmap__domain-title"));
            var questions = domain.QuestionCount > 0
                ? " · " + domain.QuestionCount.ToString(CultureInfo.InvariantCulture) + " questions"
                : string.Empty;
            node.Add(TextLabel(Plural(domain.ProblemCount, "problem") + questions, "capmap__domain-counts"));
            // In the box's padding, so it changes nothing measured; a tap on it opens the panel, not the pick.
            info = new VisualElement();
            info.AddToClassList("capmap__info");
            var mark = TextLabel("i", "capmap__info-text");
            mark.pickingMode = PickingMode.Ignore;
            info.Add(mark);
            node.Add(info);
            node.Add(MasteryBar(out masteryFill));
            return node;
        }

        /// <summary>A box's mastery bar: absolute along its bottom edge, hidden until mastery is known.</summary>
        static VisualElement MasteryBar(out VisualElement fill)
        {
            var bar = new VisualElement { pickingMode = PickingMode.Ignore };
            bar.AddToClassList("capmap__mastery");
            bar.AddToClassList(HiddenClass);
            fill = new VisualElement { pickingMode = PickingMode.Ignore };
            fill.AddToClassList("capmap__mastery-fill");
            bar.Add(fill);
            return bar;
        }

        static VisualElement CapabilityNode(MapCapability capability)
        {
            var node = TextLabel(capability.Title, "capmap__node--capability");
            return node;
        }

        /// <summary>A capability whose title can't be shown: a point where its problems branch off.</summary>
        static VisualElement BranchNode()
        {
            var node = new VisualElement();
            node.AddToClassList("capmap__node--branch");
            return node;
        }

        static VisualElement ProblemNode(MapProblem problem, out VisualElement masteryFill)
        {
            var node = new VisualElement();
            node.AddToClassList("capmap__node--problem");
            node.AddToClassList(BoardPalette.ClassOf(problem.Colour, problem.Order));
            node.Add(TextLabel(problem.Title, "capmap__problem-title"));
            node.Add(TextLabel(problem.Count.ToString(CultureInfo.InvariantCulture), "capmap__problem-count"));
            node.Add(MasteryBar(out masteryFill));
            // A story walk's marks (ShowStory): absolute, shown only by the box's class.
            var ring = new VisualElement { pickingMode = PickingMode.Ignore };
            ring.AddToClassList("capmap__station-ring");
            node.Add(ring);
            var tag = TextLabel("NEXT", "capmap__station-tag");
            tag.pickingMode = PickingMode.Ignore;
            node.Add(tag);
            var tick = TextLabel("\u2713", "capmap__walked-tick");
            tick.pickingMode = PickingMode.Ignore;
            node.Add(tick);
            node.tooltip = Plural(problem.Count, "question");
            return node;
        }

        static Label TextLabel(string text, string className)
        {
            var label = new Label(text) { enableRichText = false };
            label.AddToClassList(className);
            return label;
        }

        static string Plural(int count, string noun) =>
            count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? string.Empty : "s");

        // ---------- layout ----------

        void ScheduleLayout()
        {
            _pendingLayout?.Pause();
            _layoutAttempts = 0;
            _pendingLayout = _canvas.schedule.Execute(TryLayout).Every(LayoutPollMs);
        }

        /// <summary>Places the boxes once every one of them has a size, then fits the map into the view.</summary>
        void TryLayout()
        {
            if (_map == null || _laidOut)
            {
                _pendingLayout?.Pause();
                return;
            }
            if (!IsVisible)
                return;
            var measured = _nodes.Values.All(HasSize) && HasSize(_viewport);
            if (!measured && ++_layoutAttempts < MaxLayoutAttempts)
                return;

            // Shaped to the view, so a fit fills it.
            var view = _viewport.layout.size;
            var aspect = HasSize(_viewport) ? view.x / view.y : 1.6f;
            var layout = RadialMapLayout.Compute(_map,
                id => _nodes.TryGetValue(id, out var node) ? SizeOf(node) : new FlowSize(1f, 1f), _showCapabilities,
                aspect);

            // The positions come from the data, like the flow map's: the inline styles here.
            foreach (var (id, rect) in layout.Nodes)
            {
                var node = _nodes[id];
                node.style.left = rect.X;
                node.style.top = rect.Y;
            }
            _canvas.style.width = layout.Width;
            _canvas.style.height = layout.Height;
            _edges.SetEdges(layout.Edges);
            _layout = layout;
            RenderLayers();
            _panZoom.SetContentSize(new Vector2(layout.Width, layout.Height));
            _panZoom.Fit();

            _laidOut = true;
            _pendingLayout?.Pause();
            PlayIntro();
            _canvas.RemoveFromClassList(MeasuringClass);
        }

        // ---------- animation ----------

        /// <summary>
        /// The map opening: every box and layer drops out of sight at once (the intro classes have no transition), then
        /// the branches fade in and the boxes grow in ring by ring, from the centre outwards, as each class comes off and
        /// the boxes' own transition runs (<c>PickOne.uss</c>). Only opacity and scale change, so nothing moves.
        /// </summary>
        void PlayIntro()
        {
            var generation = ++_introGeneration;
            _edges.AddToClassList(IntroFadeClass);
            _layers.AddToClassList(IntroFadeClass);
            _cursorRing.AddToClassList(IntroFadeClass);
            var rings = new List<VisualElement>[4];
            for (var r = 0; r < rings.Length; r++)
                rings[r] = new List<VisualElement>();
            foreach (var (id, node) in _nodes)
            {
                node.AddToClassList(IntroClass);
                rings[RingOf(id)].Add(node);
            }
            _canvas.schedule.Execute(() =>
            {
                if (generation != _introGeneration)
                    return;
                _edges.RemoveFromClassList(IntroFadeClass);
                _layers.RemoveFromClassList(IntroFadeClass);
                _cursorRing.RemoveFromClassList(IntroFadeClass);
            }).StartingIn(IntroLayersMs);
            for (var r = 0; r < rings.Length; r++)
            {
                var ring = rings[r];
                _canvas.schedule.Execute(() =>
                {
                    if (generation != _introGeneration)
                        return;
                    foreach (var node in ring)
                        node.RemoveFromClassList(IntroClass);
                }).StartingIn(IntroFirstRingMs + r * IntroRingStepMs);
            }
        }

        /// <summary>0 for the root, then domains, capabilities and problems.</summary>
        static int RingOf(string id) =>
            id == RadialMapLayout.RootId ? 0
            : id.StartsWith("d:", StringComparison.Ordinal) ? 1
            : id.StartsWith("c:", StringComparison.Ordinal) ? 2
            : 3;

        // ---------- keyboard cursor ----------

        /// <summary>Whether the keyboard cursor's ring is on a box.</summary>
        public bool HasCursor => _cursorShown && _cursor != null;

        /// <summary>
        /// An arrow key: the first shows the cursor (on the box last tapped, or the one nearest the view's centre); the
        /// next move it to the nearest box that way (<see cref="MapNavigation"/>). The view pans to keep it in sight.
        /// </summary>
        public void MoveCursor(MapDirection direction)
        {
            if (!_laidOut || _layout == null)
                return;
            string next;
            if (_cursor == null || !_layout.Nodes.ContainsKey(_cursor))
                next = MapNavigation.Nearest(_layout.Nodes, _panZoom.CentreOnCanvas);
            else if (!_cursorShown)
                next = _cursor;
            else
                next = MapNavigation.Next(_layout.Nodes, _cursor, direction) ?? _cursor;
            if (next == null)
                return;
            _cursor = next;
            _cursorShown = true;
            ShowCursor();
            _panZoom.Reveal(_layout.Nodes[next], CursorSideMargin, CursorTopMargin, CursorBottomMargin);
        }

        /// <summary>Hides the cursor's ring; false when it wasn't showing.</summary>
        public bool HideCursor()
        {
            if (!HasCursor)
                return false;
            _cursorShown = false;
            ShowCursor();
            return true;
        }

        /// <summary>Space on the cursor: picks or drops its box, as a tap does. False without a cursor.</summary>
        public bool ToggleCursor()
        {
            if (!HasCursor)
                return false;
            if (_cursor.StartsWith("p:", StringComparison.Ordinal))
                ProblemTapped?.Invoke(_cursor.Substring(2));
            else
                DomainTapped?.Invoke(_cursor.Substring(2));
            return true;
        }

        /// <summary>I on the cursor: its domain's panel (a problem's opens the domain it is under).</summary>
        public bool OpenCursorInfo()
        {
            if (!HasCursor)
                return false;
            var key = _cursor.Substring(2);
            if (_cursor.StartsWith("p:", StringComparison.Ordinal) && !_problemDomains.TryGetValue(key, out key))
                return false;
            DomainInfoRequested?.Invoke(key);
            return true;
        }

        /// <summary>
        /// The ring is one element, the canvas's last child, placed around the cursor's box from the layout (a
        /// data-driven position, like the box's). Not inside the box: it would fade with an unpicked one, and the
        /// boxes after it would cover its halo.
        /// </summary>
        void ShowCursor()
        {
            if (!_cursorShown || _cursor == null || _layout == null || !_layout.Nodes.TryGetValue(_cursor, out var rect))
            {
                _cursorRing.RemoveFromHierarchy();
                return;
            }
            _cursorRing.style.left = rect.X - CursorRingOutset;
            _cursorRing.style.top = rect.Y - CursorRingOutset;
            _cursorRing.style.width = rect.Width + 2f * CursorRingOutset;
            _cursorRing.style.height = rect.Height + 2f * CursorRingOutset;
            if (_cursorRing.parent != _canvas)
                _canvas.Add(_cursorRing);
            _cursorRing.BringToFront();
        }

        static bool HasSize(VisualElement element)
        {
            var size = element.layout.size;
            return !float.IsNaN(size.x) && !float.IsNaN(size.y) && size.x > 0f && size.y > 0f;
        }

        static FlowSize SizeOf(VisualElement element) =>
            HasSize(element) ? new FlowSize(element.layout.width, element.layout.height) : FallbackSize;

        // ---------- input ----------

        /// <summary>A tap on a box, or on a label in it, picks the domain or problem the box is.</summary>
        void OnTapped(VisualElement pressed)
        {
            if (!_laidOut)
                return;
            for (var element = pressed; element != null && element != _canvas; element = element.parent)
            {
                if (_infoButtons.TryGetValue(element, out var info))
                {
                    DomainInfoRequested?.Invoke(info);
                    return;
                }
                if (_problemKeys.TryGetValue(element, out var problem))
                {
                    MoveCursorQuietly(RadialMapLayout.ProblemId(problem));
                    ProblemTapped?.Invoke(problem);
                    return;
                }
                if (_domainKeys.TryGetValue(element, out var domain))
                {
                    MoveCursorQuietly(RadialMapLayout.DomainId(domain));
                    DomainTapped?.Invoke(domain);
                    return;
                }
            }
        }

        /// <summary>A tap: the arrows go on from the box tapped, but a pointer shows no ring.</summary>
        void MoveCursorQuietly(string id)
        {
            _cursor = id;
            _cursorShown = false;
            ShowCursor();
        }

        void OnRetry() => RetryRequested?.Invoke();
        void OnZoomIn(ClickEvent evt) => ZoomIn();
        void OnZoomOut(ClickEvent evt) => ZoomOut();
        void OnFit(ClickEvent evt) => Fit();

        public void Dispose()
        {
            _pendingLayout?.Pause();
            _panZoom.Tapped -= OnTapped;
            _viewport.RemoveManipulator(_panZoom);
            _retryButton.clicked -= OnRetry;
            _zoomInButton.UnregisterCallback<ClickEvent>(OnZoomIn);
            _zoomOutButton.UnregisterCallback<ClickEvent>(OnZoomOut);
            _fitButton.UnregisterCallback<ClickEvent>(OnFit);
        }
    }
}
