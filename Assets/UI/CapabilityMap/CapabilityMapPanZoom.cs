using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// Pans and zooms a canvas inside its viewport (the manipulator's target): drag to pan, the wheel zooms around the
    /// pointer, and <see cref="Fit"/> shows the whole canvas. The canvas is moved with inline <c>translate</c> and
    /// <c>scale</c> (data-driven, like a map box's position) from a top-left <c>transform-origin</c> set in USS.
    /// A press released having moved less than <see cref="DragThreshold"/> is a tap: <see cref="Tapped"/> names the
    /// element it pressed, so the map can pick a node without relying on a click that a drag's capture can swallow.
    /// </summary>
    sealed class CapabilityMapPanZoom : PointerManipulator
    {
        public const float MaxScale = 2.5f;
        const float MinScale = 0.3f;
        const float WheelStep = 1.12f;
        const float DragThreshold = 4f;
        const float FitMargin = 0.95f;

        readonly VisualElement _canvas;
        Vector2 _contentSize;
        Vector2 _offset;
        float _scale = 1f;
        float _fitScale = 1f;

        int _pointerId = -1;
        VisualElement _pressed;
        Vector2 _pressAt;
        Vector2 _offsetAtPress;
        bool _dragging;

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

        /// <summary>Scales and centres the whole canvas into the viewport.</summary>
        public void Fit()
        {
            var view = ViewportSize;
            if (view.x <= 0f || view.y <= 0f || _contentSize.x <= 0f || _contentSize.y <= 0f)
                return;
            _fitScale = Mathf.Min(MaxScale, FitMargin * Mathf.Min(view.x / _contentSize.x, view.y / _contentSize.y));
            _scale = _fitScale;
            _offset = (view - _contentSize * _scale) / 2f;
            IsFitted = true;
            Apply();
        }

        /// <summary>Zooms by <paramref name="factor"/> around the viewport's centre.</summary>
        public void ZoomBy(float factor) => ZoomAround(ViewportSize / 2f, factor);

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
            var scale = Mathf.Clamp(_scale * factor, Smallest, MaxScale);
            if (Mathf.Approximately(scale, _scale))
                return;
            // The canvas point under `at` stays under it.
            _offset = at - (at - _offset) * (scale / _scale);
            _scale = scale;
            IsFitted = false;
            Apply();
        }

        void Apply()
        {
            _canvas.style.translate = new StyleTranslate(new Translate(_offset.x, _offset.y));
            _canvas.style.scale = new StyleScale(new Scale(new Vector2(_scale, _scale)));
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

        void OnPointerDown(PointerDownEvent evt)
        {
            // A press whose release was missed is over once the same pointer presses again.
            if (_pointerId == evt.pointerId && !_dragging)
                EndPress();
            if (_pointerId >= 0 || !CanStartManipulation(evt))
                return;
            _pointerId = evt.pointerId;
            _pressed = evt.target as VisualElement;
            _pressAt = evt.position;
            _offsetAtPress = _offset;
            _dragging = false;
        }

        void OnPointerMove(PointerMoveEvent evt)
        {
            if (evt.pointerId != _pointerId)
                return;
            // Released where the viewport didn't hear it (before the drag captured the pointer): the press is over,
            // and moving over the map mustn't pan it.
            if ((evt.pressedButtons & 1) == 0)
            {
                EndPress();
                return;
            }
            var moved = (Vector2)evt.position - _pressAt;
            if (!_dragging)
            {
                if (moved.magnitude < DragThreshold)
                    return;
                _dragging = true;
                target.CapturePointer(_pointerId);
            }
            // The panel's units are the viewport's: the canvas's scale doesn't apply to the drag.
            _offset = _offsetAtPress + moved;
            IsFitted = false;
            Apply();
            evt.StopPropagation();
        }

        void OnPointerUp(PointerUpEvent evt)
        {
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

        void OnCaptureOut(PointerCaptureOutEvent evt) => EndPress();

        void OnCancel(PointerCancelEvent evt)
        {
            if (evt.pointerId == _pointerId)
                EndPress();
        }

        void EndPress()
        {
            if (_pointerId >= 0 && target.HasPointerCapture(_pointerId))
                target.ReleasePointer(_pointerId);
            _pointerId = -1;
            _pressed = null;
            _dragging = false;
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
