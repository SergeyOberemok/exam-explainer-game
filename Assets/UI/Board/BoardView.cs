using System;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The screen's side of the board: the frame around the tile map's area, and over the tiles the cell names,
    /// the right/wrong badges of opened crates and the hover frame. It turns the pointer into crates, and shows
    /// the loading and failure messages. The tiles themselves are <see cref="CrateBoard"/>'s.
    /// </summary>
    sealed class BoardView : IDisposable
    {
        const string HiddenClass = "is-hidden";

        /// <summary>One empty cell in about this many has the design's small dot, at two places in the stretch.</summary>
        const int DotStride = 21;
        const int DotSecond = 11;

        readonly VisualElement _view;
        readonly VisualElement _safeArea;
        readonly VisualElement _area;
        readonly VisualElement _grid;
        readonly VisualElement _message;
        readonly Label _status;
        readonly Button _retry;
        readonly VisualElement _hover = new() { pickingMode = PickingMode.Ignore };

        CrateBoardLayout _layout;

        public BoardView(VisualElement root)
        {
            _view = root.Q("boardView");
            _area = root.Q("boardArea");
            _grid = root.Q("boardGrid");
            _message = root.Q("boardMessage");
            _status = root.Q<Label>("boardStatus");
            _retry = root.Q<Button>("boardRetryButton");
            _hover.AddToClassList("board__hover");

            // The safe area can move the whole UI without resizing it (a phone turned from one landscape side to
            // the other); the grid then keeps its layout, which is relative to its parent, and gets no event.
            _safeArea = root.Q("safeArea");
            _safeArea?.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            _grid.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            _grid.RegisterCallback<PointerMoveEvent>(OnPointerMove);
            _grid.RegisterCallback<PointerLeaveEvent>(OnPointerLeave);
            _grid.RegisterCallback<ClickEvent>(OnClick);
            _retry.clicked += OnRetry;
        }

        public event Action<int> CrateChosen;
        public event Action RetryRequested;

        /// <summary>The tile map's area got a size or a new one.</summary>
        public event Action AreaChanged;

        /// <summary>The tile map's area in panel units, empty while it has no layout.</summary>
        public Rect Area
        {
            get
            {
                var bounds = _grid.worldBound;
                return bounds.width > 0 && bounds.height > 0 ? bounds : Rect.zero;
            }
        }

        public Vector2 PanelSize => _grid.panel?.visualTree.layout.size ?? Vector2.zero;

        public void SetVisible(bool visible)
        {
            _view.EnableInClassList(HiddenClass, !visible);
            ClearHover();
        }

        /// <summary>A loading or failure message instead of the board.</summary>
        public void ShowMessage(string message, bool canRetry = false)
        {
            _layout = null;
            _grid.Clear();
            _area.AddToClassList("board__area--empty");
            _message.RemoveFromClassList(HiddenClass);
            _status.text = message;
            _retry.EnableInClassList(HiddenClass, !canRetry);
        }

        /// <summary>Puts the names, dots and badges over a board's cells.</summary>
        public void Bind(CrateBoardLayout layout, Func<int, CrateState> stateOf)
        {
            _layout = layout;
            _message.AddToClassList(HiddenClass);
            _area.RemoveFromClassList("board__area--empty");
            _grid.Clear();
            for (var row = 0; row < layout.Rows; row++)
            {
                for (var column = 0; column < layout.Columns; column++)
                {
                    var crate = layout.CrateAt(column, row);
                    if (crate < 0)
                        AddEmptyCell(column, row);
                    else if (stateOf(crate) != CrateState.Unopened)
                        AddBadge(column, row, stateOf(crate) == CrateState.Right);
                }
            }
            _grid.Add(_hover);
            ClearHover();
        }

        public void ClearHover() => _hover.AddToClassList(HiddenClass);

        public void Dispose()
        {
            _safeArea?.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            _grid.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            _grid.UnregisterCallback<PointerMoveEvent>(OnPointerMove);
            _grid.UnregisterCallback<PointerLeaveEvent>(OnPointerLeave);
            _grid.UnregisterCallback<ClickEvent>(OnClick);
            _retry.clicked -= OnRetry;
            _grid.Clear();
        }

        void AddEmptyCell(int column, int row)
        {
            var cell = MakeCell(column, row);
            var name = new Label(CrateBoardLayout.Coordinate(column, row)) { pickingMode = PickingMode.Ignore };
            name.AddToClassList("board__name");
            cell.Add(name);
            var place = (row * _layout.Columns + column) % DotStride;
            if (place == 0 || place == DotSecond)
            {
                var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                dot.AddToClassList("board__dot");
                cell.Add(dot);
            }
        }

        void AddBadge(int column, int row, bool right)
        {
            var badge = new Label(right ? "✓ RIGHT" : "✗ WRONG") { pickingMode = PickingMode.Ignore };
            badge.AddToClassList("board__badge");
            badge.AddToClassList(right ? "board__badge--right" : "board__badge--wrong");
            MakeCell(column, row).Add(badge);
        }

        VisualElement MakeCell(int column, int row)
        {
            var cell = new VisualElement { pickingMode = PickingMode.Ignore };
            cell.AddToClassList("board__cell");
            Place(cell, column, row);
            _grid.Add(cell);
            return cell;
        }

        // Percentages, so the overlay follows the area as the tiles do.
        void Place(VisualElement element, int column, int row)
        {
            element.style.left = Length.Percent(column * 100f / _layout.Columns);
            element.style.top = Length.Percent(row * 100f / _layout.Rows);
            element.style.width = Length.Percent(100f / _layout.Columns);
            element.style.height = Length.Percent(100f / _layout.Rows);
        }

        bool TryGetCrate(Vector2 position, out int crate, out int column, out int row)
        {
            crate = -1;
            column = row = -1;
            if (_layout == null
                || !_layout.TryGetCell(position.x, position.y, _grid.layout.width, _grid.layout.height,
                    out column, out row))
                return false;
            crate = _layout.CrateAt(column, row);
            return crate >= 0;
        }

        void OnPointerMove(PointerMoveEvent evt)
        {
            if (!TryGetCrate(evt.localPosition, out _, out var column, out var row))
            {
                ClearHover();
                return;
            }
            Place(_hover, column, row);
            _hover.RemoveFromClassList(HiddenClass);
        }

        void OnPointerLeave(PointerLeaveEvent evt) => ClearHover();

        void OnClick(ClickEvent evt)
        {
            if (TryGetCrate(evt.localPosition, out var crate, out _, out _))
                CrateChosen?.Invoke(crate);
        }

        void OnGeometryChanged(GeometryChangedEvent evt) => AreaChanged?.Invoke();

        void OnRetry() => RetryRequested?.Invoke();
    }
}
