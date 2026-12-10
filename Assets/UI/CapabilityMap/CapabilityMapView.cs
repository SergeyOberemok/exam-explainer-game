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
    /// a size, and then placed. The bar has the exam chips, Choose board… (the new-board modal) and Resume board.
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
        readonly Label _summary;
        readonly VisualElement _message;
        readonly Label _status;
        readonly Button _retryButton;
        readonly Button _chooseButton;
        readonly Button _resumeButton;
        readonly VisualElement _zoomInButton;
        readonly VisualElement _zoomOutButton;
        readonly VisualElement _fitButton;
        readonly Dictionary<ExamKind, VisualElement> _kindChips = new();
        readonly Dictionary<string, VisualElement> _nodes = new();
        // The nodes a tap picks: a domain's or a problem's box, by its key.
        readonly Dictionary<VisualElement, string> _domainKeys = new();
        readonly Dictionary<VisualElement, string> _problemKeys = new();

        const string PickingClass = "capmap__canvas--picking";
        const string SelectedClass = "capmap__node--selected";
        const string PartialClass = "capmap__node--partial";

        CapabilityMap _map;
        MapSelection _selection;
        bool _showCapabilities;
        bool _laidOut;
        int _layoutAttempts;
        IVisualElementScheduledItem _pendingLayout;

        public CapabilityMapView(VisualElement root)
        {
            _root = root.Q("capabilityMapView");
            _viewport = root.Q("capabilityMapViewport");
            _canvas = root.Q("capabilityMapCanvas");
            _summary = root.Q<Label>("capabilityMapSummary");
            _message = root.Q("capabilityMapMessage");
            _status = root.Q<Label>("capabilityMapStatus");
            _retryButton = root.Q<Button>("capabilityMapRetryButton");
            _chooseButton = root.Q<Button>("capabilityMapChooseButton");
            _resumeButton = root.Q<Button>("capabilityMapResumeButton");
            _zoomInButton = root.Q("capabilityMapZoomIn");
            _zoomOutButton = root.Q("capabilityMapZoomOut");
            _fitButton = root.Q("capabilityMapFit");

            _panZoom = new CapabilityMapPanZoom(_canvas);
            _panZoom.Tapped += OnTapped;
            _viewport.AddManipulator(_panZoom);
            _retryButton.clicked += OnRetry;
            _chooseButton.clicked += OnChoose;
            _resumeButton.clicked += OnResume;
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
        }

        public event Action RetryRequested;
        public event Action ChooseBoardRequested;
        public event Action ResumeRequested;
        public event Action<ExamKind> KindRequested;

        /// <summary>A problem's box was tapped (its key).</summary>
        public event Action<string> ProblemTapped;

        /// <summary>A domain's box was tapped (its key).</summary>
        public event Action<string> DomainTapped;

        public bool IsVisible { get; private set; }

        /// <summary>A load failed and Retry is offered.</summary>
        public bool CanRetry => !_retryButton.ClassListContains(HiddenClass) && !_message.ClassListContains(HiddenClass);

        /// <summary>Resume board (or Back to board) is offered.</summary>
        public bool CanResume => !_resumeButton.ClassListContains(HiddenClass);

        public void SetVisible(bool visible)
        {
            IsVisible = visible;
            _root.EnableInClassList(HiddenClass, !visible);
            if (visible && _map != null && !_laidOut)
                ScheduleLayout();
        }

        public void SetKind(ExamKind kind)
        {
            foreach (var (chipKind, chip) in _kindChips)
                chip.EnableInClassList(ActiveChipClass, chipKind == kind);
        }

        /// <summary>Shows the resume button with <paramref name="text"/>, or hides it with null.</summary>
        public void SetResume(string text)
        {
            _resumeButton.EnableInClassList(HiddenClass, text == null);
            if (text != null)
                _resumeButton.text = text;
        }

        public void ShowLoading(string text)
        {
            _summary.text = string.Empty;
            ShowMessage(text, canRetry: false);
            _canvas.AddToClassList(HiddenClass);
        }

        public void ShowFailure(string text, bool canRetry = true)
        {
            _summary.text = string.Empty;
            ShowMessage(text, canRetry);
            _canvas.AddToClassList(HiddenClass);
        }

        void ShowMessage(string text, bool canRetry)
        {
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
            _summary.text = Summary(map, showCapabilities);
            if (map.IsEmpty)
            {
                Clear();
                ShowFailure(EmptyText, canRetry: false);
                return;
            }
            _message.AddToClassList(HiddenClass);
            _canvas.RemoveFromClassList(HiddenClass);
            if (ReferenceEquals(map, _map) && showCapabilities == _showCapabilities)
                return;

            Clear();
            _map = map;
            _showCapabilities = showCapabilities;
            _canvas.Add(_edges);
            _canvas.AddToClassList(MeasuringClass);
            _nodes[RadialMapLayout.RootId] = AddNode(RootNode(map.Root));
            foreach (var domain in map.Domains)
            {
                var domainNode = AddNode(DomainNode(domain));
                _nodes[RadialMapLayout.DomainId(domain.Key)] = domainNode;
                _domainKeys[domainNode] = domain.Key;
                for (var c = 0; c < domain.Capabilities.Count; c++)
                {
                    var capability = domain.Capabilities[c];
                    _nodes[RadialMapLayout.CapabilityId(domain.Key, c)] =
                        AddNode(showCapabilities ? CapabilityNode(capability) : BranchNode());
                    foreach (var problem in capability.Problems)
                    {
                        var problemNode = AddNode(ProblemNode(problem));
                        _nodes[RadialMapLayout.ProblemId(problem.Key)] = problemNode;
                        _problemKeys[problemNode] = problem.Key;
                    }
                }
            }
            ShowSelection(_selection);
            if (IsVisible)
                ScheduleLayout();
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
                node.EnableInClassList(SelectedClass, picking && selection.IsSelected(key));
            foreach (var (node, key) in _domainKeys)
            {
                node.EnableInClassList(SelectedClass, picking && selection.IsDomainSelected(key));
                node.EnableInClassList(PartialClass, picking && selection.IsDomainPartlySelected(key));
            }
        }

        /// <summary>Forgets the map, so the next bind measures again (a new font size, a new server).</summary>
        public void Reset()
        {
            Clear();
        }

        public void ZoomIn() => _panZoom.ZoomBy(1.25f);
        public void ZoomOut() => _panZoom.ZoomBy(1f / 1.25f);
        public void Fit() => _panZoom.Fit();

        static string Summary(CapabilityMap map, bool showCapabilities)
        {
            if (map.IsEmpty)
                return string.Empty;
            var text = $"{map.Domains.Count} domains · {map.ProblemCount} problems · click problems or a domain " +
                "to play them · drag to move, wheel or +/− to zoom";
            return showCapabilities ? text : text + " · capabilities show once your board is finished";
        }

        void Clear()
        {
            _pendingLayout?.Pause();
            _pendingLayout = null;
            _canvas.Clear();
            _nodes.Clear();
            _domainKeys.Clear();
            _problemKeys.Clear();
            _edges.SetEdges(null);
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

        static VisualElement DomainNode(CapabilityDomain domain)
        {
            var node = new VisualElement();
            node.AddToClassList("capmap__node--domain");
            node.Add(TextLabel(domain.Title, "capmap__domain-title"));
            var questions = domain.QuestionCount > 0
                ? " · " + domain.QuestionCount.ToString(CultureInfo.InvariantCulture) + " questions"
                : string.Empty;
            node.Add(TextLabel(Plural(domain.ProblemCount, "problem") + questions, "capmap__domain-counts"));
            return node;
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

        static VisualElement ProblemNode(MapProblem problem)
        {
            var node = new VisualElement();
            node.AddToClassList("capmap__node--problem");
            node.AddToClassList(BoardPalette.ClassOf(problem.Colour, problem.Order));
            node.Add(TextLabel(problem.Title, "capmap__problem-title"));
            node.Add(TextLabel(problem.Count.ToString(CultureInfo.InvariantCulture), "capmap__problem-count"));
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
            _panZoom.SetContentSize(new Vector2(layout.Width, layout.Height));
            _panZoom.Fit();

            _laidOut = true;
            _pendingLayout?.Pause();
            _canvas.RemoveFromClassList(MeasuringClass);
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
                if (_problemKeys.TryGetValue(element, out var problem))
                {
                    ProblemTapped?.Invoke(problem);
                    return;
                }
                if (_domainKeys.TryGetValue(element, out var domain))
                {
                    DomainTapped?.Invoke(domain);
                    return;
                }
            }
        }

        void OnRetry() => RetryRequested?.Invoke();
        void OnChoose() => ChooseBoardRequested?.Invoke();
        void OnResume() => ResumeRequested?.Invoke();
        void OnZoomIn(ClickEvent evt) => ZoomIn();
        void OnZoomOut(ClickEvent evt) => ZoomOut();
        void OnFit(ClickEvent evt) => Fit();

        public void Dispose()
        {
            _pendingLayout?.Pause();
            _panZoom.Tapped -= OnTapped;
            _viewport.RemoveManipulator(_panZoom);
            _retryButton.clicked -= OnRetry;
            _chooseButton.clicked -= OnChoose;
            _resumeButton.clicked -= OnResume;
            _zoomInButton.UnregisterCallback<ClickEvent>(OnZoomIn);
            _zoomOutButton.UnregisterCallback<ClickEvent>(OnZoomOut);
            _fitButton.UnregisterCallback<ClickEvent>(OnFit);
        }
    }
}
