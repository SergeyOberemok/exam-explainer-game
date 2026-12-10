using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// Pans and zooms a canvas inside its viewport (the manipulator's target): drag to pan, the wheel zooms around the
    /// pointer, two fingers pinch, and <see cref="Fit"/> shows the whole canvas. The canvas is moved with inline
    /// <c>translate</c> and <c>scale</c> (data-driven, like a map box's position) from a top-left
    /// <c>transform-origin</c> set in USS; the maths is <see cref="MapView"/>.
    /// A press released having moved less than <see cref="DragThreshold"/> is a tap: <see cref="Tapped"/> names the
    /// element it pressed, so the map can pick a node without relying on a click that a drag's capture can swallow.
    /// A second finger down during a press turns it into a pinch, which never taps; lifting one finger goes on panning
    /// with the other.
    /// </summary>
    sealed class CapabilityMapPanZoom : PointerManipulator
    {
        public const float MaxScale = 2.5f;
        const float MinScale = 0.3f;
        const float WheelStep = 1.12f;
        const float DragThreshold = 4f;
        const float FitMargin = 0.95f;
        // Fingers closer than this don't measure a spread worth zooming by.
        const float MinPinchDistance = 16f;

        readonly VisualElement _canvas;
        Vector2 _contentSize;
        MapView _view = new(0f, 0f, 1f);
        float _fitScale = 1f;

        int _pointerId = -1;
        VisualElement _pressed;
        Vector2 _pressAt;
        Vector2 _pointerAt;
        MapView _viewAtPress;
        bool _dragging;

        // The second finger of a pinch, and where both were when it began.
        int _pinchId = -1;
        Vector2 _pinchAt;
        MapView _viewAtPinch;
        Vector2 _pinchStartMid;
        float _pinchStartDistance;

        public CapabilityMapPanZoom(VisualElement canvas)
        {
            _canvas = canvas;
            activators.Add(new ManipulatorActivationFilter { button = MouseButton.LeftMouse });
        }

        /// <summary>
        /// Whether the view is still as <see cref="Fit"/> left it: then a resized viewport fits again, instead of
        /// keeping a zoom the player never chose.
        /// </summary>
        public bool IsFitted { get; private set; } = true;

        /// <summary>A press released where it started (not a drag): the element it pressed, the deepest one.</summary>
        public event System.Action<VisualElement> Tapped;

        /// <summary>The canvas's size, unscaled; zero before a map is laid out.</summary>
        public void SetContentSize(Vector2 size) => _contentSize = size;

        /// <summary>The canvas point at the viewport's centre.</summary>
        public FlowPoint CentreOnCanvas
        {
            get
            {
                var view = ViewportSize;
                return _view.ToCanvas(new FlowPoint(view.x / 2f, view.y / 2f));
            }
        }

        /// <summary>Scales and centres the whole canvas into the viewport.</summary>
        public void Fit()
        {
            var view = ViewportSize;
            if (view.x <= 0f || view.y <= 0f || _contentSize.x <= 0f || _contentSize.y <= 0f)
                return;
            _fitScale = Mathf.Min(MaxScale, FitMargin * Mathf.Min(view.x / _contentSize.x, view.y / _contentSize.y));
            var offset = (view - _contentSize * _fitScale) / 2f;
            _view = new MapView(offset.x, offset.y, _fitScale);
            IsFitted = true;
            Apply();
        }

        /// <summary>Zooms by <paramref name="factor"/> around the viewport's centre.</summary>
        public void ZoomBy(float factor) => ZoomAround(ViewportSize / 2f, factor);

        /// <summary>
        /// Pans as little as it takes to show <paramref name="rect"/> (canvas units) whole, clear of the margins.
        /// </summary>
        public void Reveal(FlowRect rect, float sideMargin, float topMargin, float bottomMargin)
        {
            var view = ViewportSize;
            if (view.x <= 0f || view.y <= 0f)
                return;
            var revealed = _view.Revealing(rect, new FlowSize(view.x, view.y), sideMargin, topMargin, bottomMargin);
            if (Mathf.Approximately(revealed.OffsetX, _view.OffsetX) && Mathf.Approximately(revealed.OffsetY, _view.OffsetY))
                return;
            _view = revealed;
            IsFitted = false;
            Apply();
        }

        Vector2 ViewportSize
        {
            get
            {
                var size = target?.layout.size ?? Vector2.zero;
                return float.IsNaN(size.x) || float.IsNaN(size.y) ? Vector2.zero : size;
            }
        }

        /// <summary>The smallest zoom: enough to see the whole map, even when that is below <see cref="MinScale"/>.</summary>
        float Smallest => Mathf.Min(MinScale, _fitScale);

        void ZoomAround(Vector2 at, float factor)
        {
            var scale = Mathf.Clamp(_view.Scale * factor, Smallest, MaxScale);
            if (Mathf.Approximately(scale, _view.Scale))
                return;
            _view = _view.ZoomedAround(new FlowPoint(at.x, at.y), scale);
            IsFitted = false;
            Apply();
        }

        void Apply()
        {
            _canvas.style.translate = new StyleTranslate(new Translate(_view.OffsetX, _view.OffsetY));
            _canvas.style.scale = new StyleScale(new Scale(new Vector2(_view.Scale, _view.Scale)));
        }

        protected override void RegisterCallbacksOnTarget()
        {
            target.RegisterCallback<PointerDownEvent>(OnPointerDown);
            target.RegisterCallback<PointerMoveEvent>(OnPointerMove);
            target.RegisterCallback<PointerUpEvent>(OnPointerUp);
            target.RegisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
            target.RegisterCallback<PointerCancelEvent>(OnCancel);
            target.RegisterCallback<WheelEvent>(OnWheel);
            target.RegisterCallback<GeometryChangedEvent>(OnResized);
        }

        protected override void UnregisterCallbacksFromTarget()
        {
            target.UnregisterCallback<PointerDownEvent>(OnPointerDown);
            target.UnregisterCallback<PointerMoveEvent>(OnPointerMove);
            target.UnregisterCallback<PointerUpEvent>(OnPointerUp);
            target.UnregisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
            target.UnregisterCallback<PointerCancelEvent>(OnCancel);
            target.UnregisterCallback<WheelEvent>(OnWheel);
            target.UnregisterCallback<GeometryChangedEvent>(OnResized);
        }

        Vector2 Local(Vector3 panelPosition) => target.WorldToLocal(panelPosition);

        void OnPointerDown(PointerDownEvent evt)
        {
            // A press whose release was missed is over once the same pointer presses again.
            if (_pointerId == evt.pointerId && !_dragging)
                EndPress();
            if (_pointerId >= 0)
            {
                // A second finger: the press becomes a pinch.
                if (_pinchId < 0 && evt.pointerId != _pointerId && evt.pointerType == UnityEngine.UIElements.PointerType.touch)
                    StartPinch(evt.pointerId, Local(evt.position));
                return;
            }
            if (!CanStartManipulation(evt))
                return;
            _pointerId = evt.pointerId;
            _pressed = evt.target as VisualElement;
            _pressAt = _pointerAt = Local(evt.position);
            _viewAtPress = _view;
            _dragging = false;
        }

        void StartPinch(int pointerId, Vector2 at)
        {
            _pinchId = pointerId;
            _pinchAt = at;
            // Not a tap any more, and both fingers are the viewport's until they lift.
            _dragging = true;
            _pressed = null;
            if (!target.HasPointerCapture(_pointerId))
                target.CapturePointer(_pointerId);
            target.CapturePointer(_pinchId);
            BeginPinchFrom(_pointerAt, _pinchAt);
        }

        void BeginPinchFrom(Vector2 a, Vector2 b)
        {
            _viewAtPinch = _view;
            _pinchStartMid = (a + b) / 2f;
            _pinchStartDistance = Mathf.Max(MinPinchDistance, Vector2.Distance(a, b));
        }

        void OnPointerMove(PointerMoveEvent evt)
        {
            if (_pinchId >= 0 && (evt.pointerId == _pointerId || evt.pointerId == _pinchId))
            {
                if (evt.pointerId == _pointerId)
                    _pointerAt = Local(evt.position);
                else
                    _pinchAt = Local(evt.position);
                var mid = (_pointerAt + _pinchAt) / 2f;
                var distance = Mathf.Max(MinPinchDistance, Vector2.Distance(_pointerAt, _pinchAt));
                _view = MapView.Pinch(_viewAtPinch, new FlowPoint(_pinchStartMid.x, _pinchStartMid.y),
                    _pinchStartDistance, new FlowPoint(mid.x, mid.y), distance, Smallest, MaxScale);
                IsFitted = false;
                Apply();
                evt.StopPropagation();
                return;
            }
            if (evt.pointerId != _pointerId)
                return;
            // Released where the viewport didn't hear it (before the drag captured the pointer): the press is over,
            // and moving over the map mustn't pan it.
            if ((evt.pressedButtons & 1) == 0)
            {
                EndPress();
                return;
            }
            _pointerAt = Local(evt.position);
            var moved = _pointerAt - _pressAt;
            if (!_dragging)
            {
                if (moved.magnitude < DragThreshold)
                    return;
                _dragging = true;
                target.CapturePointer(_pointerId);
            }
            // The viewport's units: the canvas's scale doesn't apply to the drag.
            _view = _viewAtPress.PannedBy(moved.x, moved.y);
            IsFitted = false;
            Apply();
            evt.StopPropagation();
        }

        void OnPointerUp(PointerUpEvent evt)
        {
            if (_pinchId >= 0 && (evt.pointerId == _pointerId || evt.pointerId == _pinchId))
            {
                EndPinch(evt.pointerId);
                evt.StopPropagation();
                return;
            }
            if (evt.pointerId != _pointerId)
                return;
            var dragged = _dragging;
            var pressed = _pressed;
            EndPress();
            // A drag isn't also a click on the node it ended over.
            if (dragged)
                evt.StopPropagation();
            else if (pressed != null)
                Tapped?.Invoke(pressed);
        }

        /// <summary>One finger of a pinch lifted: the other goes on panning from where it is.</summary>
        void EndPinch(int lifted)
        {
            if (lifted == _pointerId)
            {
                _pointerId = _pinchId;
                _pointerAt = _pinchAt;
            }
            _pinchId = -1;
            _pressAt = _pointerAt;
            _viewAtPress = _view;
            _dragging = true;
            if (target.HasPointerCapture(lifted))
                target.ReleasePointer(lifted);
        }

        void OnCaptureOut(PointerCaptureOutEvent evt)
        {
            if (evt.pointerId == _pointerId || evt.pointerId == _pinchId)
                EndPress();
        }

        void OnCancel(PointerCancelEvent evt)
        {
            if (evt.pointerId == _pointerId || evt.pointerId == _pinchId)
                EndPress();
        }

        void EndPress()
        {
            // Forgotten first: releasing a capture sends PointerCaptureOutEvent back here.
            var pointer = _pointerId;
            var pinch = _pinchId;
            _pointerId = -1;
            _pinchId = -1;
            _pressed = null;
            _dragging = false;
            if (pointer >= 0 && target.HasPointerCapture(pointer))
                target.ReleasePointer(pointer);
            if (pinch >= 0 && target.HasPointerCapture(pinch))
                target.ReleasePointer(pinch);
        }

        void OnWheel(WheelEvent evt)
        {
            if (Mathf.Approximately(evt.delta.y, 0f))
                return;
            var at = target.WorldToLocal(evt.mousePosition);
            ZoomAround(at, evt.delta.y > 0f ? 1f / WheelStep : WheelStep);
            evt.StopPropagation();
        }

        void OnResized(GeometryChangedEvent evt)
        {
            if (IsFitted)
                Fit();
        }
    }
}
