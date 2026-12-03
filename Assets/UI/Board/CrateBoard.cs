using ExamCards.Exam;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace ExamCards.UI
{
    /// <summary>
    /// The board's 2D tile map in the scene: a checkered floor tilemap over a backing that shows through the gaps
    /// as grid lines. The camera draws it behind the screen's transparent board area, and <see cref="Fit"/> makes
    /// the grid fill exactly that area, whatever its size and number of cells. The crates are UI Toolkit elements
    /// over it (<see cref="BoardView"/>), since they show the question's icon, title and colours.
    /// </summary>
    public sealed class CrateBoard : MonoBehaviour
    {
        /// <summary>The grid lines, in design pixels: the 1 px borders of two neighbouring cells.</summary>
        const float LineWidth = 2f;

        [SerializeField] Camera _camera;
        [SerializeField] Grid _grid;
        [SerializeField] SpriteRenderer _backing;
        [SerializeField] Tilemap _floor;

        [SerializeField] TileBase _floorLight;
        [SerializeField] TileBase _floorDark;

        CrateBoardLayout _layout;
        TilemapRenderer _floorRenderer;

        /// <summary>True if the scene setup has wired everything the board draws with.</summary>
        public bool IsReady =>
            _camera != null && _grid != null && _backing != null && _floor != null
            && _floorLight != null && _floorDark != null;

        public void SetVisible(bool visible)
        {
            if (!IsReady)
                return;
            _backing.enabled = visible;
            if (_floorRenderer == null)
                _floorRenderer = _floor.GetComponent<TilemapRenderer>();
            _floorRenderer.enabled = visible;
        }

        /// <summary>Lays the tiles of a new board. Call <see cref="Fit"/> afterwards.</summary>
        public void Show(CrateBoardLayout layout)
        {
            if (!IsReady)
                return;
            _layout = layout;
            _floor.ClearAllTiles();
            for (var row = 0; row < layout.Rows; row++)
            {
                for (var column = 0; column < layout.Columns; column++)
                    _floor.SetTile(Cell(column, row), (column + row) % 2 == 0 ? _floorLight : _floorDark);
            }
        }

        /// <summary>
        /// Makes the grid fill an area of the UI panel, which covers the whole screen. Positions are in panel
        /// units from the top left, which are the design's pixels.
        /// </summary>
        public void Fit(Rect area, Vector2 panelSize)
        {
            if (!IsReady || _layout == null || !(area.width > 0 && area.height > 0 && panelSize.y > 0))
                return;

            var unit = 2f * _camera.orthographicSize / panelSize.y; // World units per panel unit.
            var eye = _camera.transform.position;
            var left = eye.x + (area.xMin - panelSize.x / 2) * unit;
            var bottom = eye.y - (area.yMax - panelSize.y / 2) * unit;
            var width = area.width * unit;
            var height = area.height * unit;

            var line = LineWidth * unit;
            var cell = new Vector2(width / _layout.Columns - line, height / _layout.Rows - line);
            _grid.cellSize = new Vector3(cell.x, cell.y, 0);
            _grid.cellGap = new Vector3(line, line, 0);
            _grid.transform.position = new Vector3(left + line / 2, bottom + line / 2, 0);

            _backing.transform.position = new Vector3(left + width / 2, bottom + height / 2, 0);
            _backing.transform.localScale = new Vector3(width, height, 1);

            // The floor tile's sprite is one unit square: it stretches to its cell.
            _floor.orientation = Tilemap.Orientation.Custom;
            _floor.orientationMatrix = Matrix4x4.Scale(new Vector3(cell.x, cell.y, 1));
        }

        // The layout counts rows from the top, a tilemap from the bottom.
        Vector3Int Cell(int column, int row) => new(column, _layout.Rows - 1 - row, 0);
    }
}
