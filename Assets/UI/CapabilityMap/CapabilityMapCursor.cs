using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The capability map's keyboard cursor: the box it is on, and its ring. A tap moves it quietly, so the arrows go
    /// on from the box last tapped, but a pointer shows no ring.
    /// </summary>
    /// <remarks>
    /// The ring is one element, the canvas's last child, placed around the box from the layout (a data-driven position,
    /// like the box's). Not inside the box: it would fade with an unpicked one, and the boxes after it would cover its
    /// halo.
    /// </remarks>
    sealed class CapabilityMapCursor
    {
        // How far inside the viewport the keyboard cursor's box is kept: clear of the layer bar at the top and the
        // tray at the bottom, which float over it.
        const float CursorSideMargin = 40f;
        const float CursorTopMargin = 60f;
        const float CursorBottomMargin = 120f;
        // How far the cursor's ring stands out around its box.
        const float CursorRingOutset = 9f;

        readonly VisualElement _canvas;
        readonly CapabilityMapPanZoom _panZoom;
        RadialMapLayoutResult _layout;
        string _id;
        bool _shown;

        public CapabilityMapCursor(VisualElement canvas, CapabilityMapPanZoom panZoom)
        {
            _canvas = canvas;
            _panZoom = panZoom;
            Ring = new VisualElement { pickingMode = PickingMode.Ignore };
            Ring.AddToClassList("capmap__cursor");
        }

        public VisualElement Ring { get; }

        /// <summary>The node id of the box whose ring shows; null while none does.</summary>
        public string Id => _shown ? _id : null;

        /// <summary>The boxes to move over; null forgets the cursor with them.</summary>
        public void SetLayout(RadialMapLayoutResult layout)
        {
            _layout = layout;
            if (layout == null)
            {
                _id = null;
                _shown = false;
            }
            Place();
        }

        /// <summary>
        /// An arrow key: the first shows the cursor (on the box last tapped, or the one nearest the view's centre); the
        /// next move it to the nearest box that way (<see cref="MapNavigation"/>). The view pans to keep it in sight.
        /// </summary>
        public void Move(MapDirection direction)
        {
            if (_layout == null)
                return;
            string next;
            if (_id == null || !_layout.Nodes.ContainsKey(_id))
                next = MapNavigation.Nearest(_layout.Nodes, _panZoom.CentreOnCanvas);
            else if (!_shown)
                next = _id;
            else
                next = MapNavigation.Next(_layout.Nodes, _id, direction) ?? _id;
            if (next == null)
                return;
            _id = next;
            _shown = true;
            Place();
            _panZoom.Reveal(_layout.Nodes[next], CursorSideMargin, CursorTopMargin, CursorBottomMargin);
        }

        /// <summary>Hides the ring; false when it wasn't showing.</summary>
        public bool Hide()
        {
            if (Id == null)
                return false;
            MoveQuietly(_id);
            return true;
        }

        /// <summary>Puts the cursor on a box without showing it.</summary>
        public void MoveQuietly(string id)
        {
            _id = id;
            _shown = false;
            Place();
        }

        /// <summary>A box was brought to the front: the ring goes back above it.</summary>
        public void KeepOnTop()
        {
            if (Ring.parent == _canvas)
                Ring.BringToFront();
        }

        void Place()
        {
            if (Id == null || _layout == null || !_layout.Nodes.TryGetValue(_id, out var rect))
            {
                Ring.RemoveFromHierarchy();
                return;
            }
            Ring.style.left = rect.X - CursorRingOutset;
            Ring.style.top = rect.Y - CursorRingOutset;
            Ring.style.width = rect.Width + 2f * CursorRingOutset;
            Ring.style.height = rect.Height + 2f * CursorRingOutset;
            if (Ring.parent != _canvas)
                _canvas.Add(Ring);
            Ring.BringToFront();
        }
    }
}
