using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ExamCards.Exam
{
    /// <summary>
    /// One question's crate on the board. Row 0 is the top row. How it looks comes from its question
    /// (<see cref="BoardPalette"/>, <see cref="QuestionLead"/>), never from the answer.
    /// </summary>
    public readonly struct BoardCrate
    {
        public BoardCrate(int column, int row)
        {
            Column = column;
            Row = row;
        }

        public int Column { get; }
        public int Row { get; }
    }

    /// <summary>
    /// Where the questions' crates sit on the board. The board always fills its area, so the grid is sized from the
    /// area's shape and has more cells the more crates there are. Crates are scattered in reading order, kept apart
    /// where there is room, and the same questions always give the same board.
    /// </summary>
    public sealed class CrateBoardLayout
    {
        /// <summary>The design's cell: 75.75 × 115.75.</summary>
        public const float CellAspect = 75.75f / 115.75f;

        /// <summary>The design's board area, 16 × 8 cells; used when the area's shape isn't known.</summary>
        public const float DefaultAreaAspect = 16 * CellAspect / 8;

        /// <summary>The design's board: 16 × 8 cells for <see cref="DesignCrates"/> crates.</summary>
        public const int MinCells = 128;

        /// <summary>The crates the design's board holds; a smaller board shrinks its grid in proportion.</summary>
        public const int DesignCrates = 24;

        /// <summary>The fewest cells a board has, so even one crate sits on a floor.</summary>
        public const int FloorCells = 12;

        /// <summary>Cells per crate on a board with more crates than the smallest one holds comfortably.</summary>
        public const int CellsPerCrate = 4;

        readonly int[] _crateByCell;

        CrateBoardLayout(int columns, int rows, IReadOnlyList<BoardCrate> crates)
        {
            Columns = columns;
            Rows = rows;
            Crates = crates;
            _crateByCell = Enumerable.Repeat(-1, columns * rows).ToArray();
            for (var i = 0; i < crates.Count; i++)
                _crateByCell[crates[i].Row * columns + crates[i].Column] = i;
        }

        public int Columns { get; }
        public int Rows { get; }

        /// <summary>One crate per question, in the questions' order, which is also reading order on the board.</summary>
        public IReadOnlyList<BoardCrate> Crates { get; }

        /// <summary>The index of the crate in a cell, or -1 for an empty cell or one outside the board.</summary>
        public int CrateAt(int column, int row) =>
            column < 0 || column >= Columns || row < 0 || row >= Rows ? -1 : _crateByCell[row * Columns + column];

        /// <summary>The cell under a point of an area the board fills, measured from its top left corner.</summary>
        public bool TryGetCell(float x, float y, float width, float height, out int column, out int row)
        {
            column = row = -1;
            if (!(width > 0 && height > 0 && x >= 0 && y >= 0 && x < width && y < height))
                return false;
            column = Math.Min(Columns - 1, (int)(x / width * Columns));
            row = Math.Min(Rows - 1, (int)(y / height * Rows));
            return true;
        }

        /// <summary>A cell's name: the column's letters (A … Z, AA …) and the row from 1.</summary>
        public static string Coordinate(int column, int row)
        {
            if (column < 0)
                throw new ArgumentOutOfRangeException(nameof(column));
            if (row < 0)
                throw new ArgumentOutOfRangeException(nameof(row));
            var letters = new StringBuilder();
            for (var n = column; n >= 0; n = n / 26 - 1)
                letters.Insert(0, (char)('A' + n % 26));
            return letters.Append(row + 1).ToString();
        }

        /// <summary>The grid for a number of crates in an area of the given width / height.</summary>
        public static (int Columns, int Rows) GridSize(int crateCount, float areaAspect)
        {
            if (!(areaAspect > 0) || float.IsInfinity(areaAspect))
                areaAspect = DefaultAreaAspect;
            // As roomy as the design's board for up to its crates, 4 cells per crate beyond.
            var cells = crateCount >= DesignCrates
                ? Math.Max(MinCells, crateCount * CellsPerCrate)
                : Math.Max(FloorCells, (crateCount * MinCells + DesignCrates - 1) / DesignCrates);
            var rows = Math.Max(1, (int)Math.Round(Math.Sqrt(cells * CellAspect / areaAspect)));
            var columns = Math.Max(1, (int)Math.Round(rows * areaAspect / CellAspect));
            // Rounding, or a very wide or tall area, must not leave crates without a cell.
            while (columns * rows < crateCount)
            {
                if (columns * CellAspect / rows <= areaAspect)
                    columns++;
                else
                    rows++;
            }
            return (columns, rows);
        }

        public static CrateBoardLayout Compute(IReadOnlyList<Question> questions, float areaAspect)
        {
            if (questions == null)
                throw new ArgumentNullException(nameof(questions));

            var (columns, rows) = GridSize(questions.Count, areaAspect);
            var seed = questions.Aggregate(FnvOffset, (hash, question) => Hash(question.Id, hash));
            var random = new Sequence(seed);
            var taken = new bool[columns * rows];
            var crates = new List<BoardCrate>(questions.Count);
            var free = new List<int>();

            for (var row = 0; row < rows; row++)
            {
                // This row's share of the crates, so they spread from top to bottom.
                var first = row * questions.Count / rows;
                var count = (row + 1) * questions.Count / rows - first;
                for (var n = 0; n < count; n++)
                {
                    // One crate per stretch of the row, so they spread from left to right.
                    var from = n * columns / count;
                    var to = (n + 1) * columns / count;
                    free.Clear();
                    for (var column = from; column < to; column++)
                    {
                        if (!HasNeighbour(taken, columns, column, row))
                            free.Add(column);
                    }
                    if (free.Count == 0)
                        free.AddRange(Enumerable.Range(from, to - from));

                    var chosen = free[random.Next(free.Count)];
                    taken[row * columns + chosen] = true;
                    crates.Add(new BoardCrate(chosen, row));
                }
            }

            return new CrateBoardLayout(columns, rows, crates);
        }

        /// <summary>True if a crate already sits left of the cell or in the three cells above it.</summary>
        static bool HasNeighbour(bool[] taken, int columns, int column, int row)
        {
            if (column > 0 && taken[row * columns + column - 1])
                return true;
            if (row == 0)
                return false;
            for (var c = Math.Max(0, column - 1); c <= Math.Min(columns - 1, column + 1); c++)
            {
                if (taken[(row - 1) * columns + c])
                    return true;
            }
            return false;
        }

        const uint FnvOffset = 2166136261;

        // FNV-1a: unlike string.GetHashCode, the same on every run and platform.
        static uint Hash(string text, uint hash)
        {
            unchecked
            {
                foreach (var c in text)
                    hash = (hash ^ c) * 16777619;
                // A separator, so ["ab", "c"] and ["a", "bc"] differ.
                return (hash ^ 0x1f) * 16777619;
            }
        }

        /// <summary>A small xorshift generator, so a board doesn't depend on the runtime's Random.</summary>
        struct Sequence
        {
            uint _state;

            public Sequence(uint seed) => _state = seed == 0 ? 1 : seed;

            public int Next(int count)
            {
                _state ^= _state << 13;
                _state ^= _state >> 17;
                _state ^= _state << 5;
                return (int)(_state % (uint)count);
            }
        }
    }
}
