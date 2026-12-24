using System;
using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// A campaign's lines under the board's crates (Painter2D): the main path from crate to crate, solid as far as it
    /// is played and dashed ahead, and a thin arc from each answered crate to those its answer has led to. The colours
    /// are USS custom properties on <c>.board__paths</c>.
    /// </summary>
    sealed class CampaignPathLayer : VisualElement
    {
        static readonly CustomStyleProperty<Color> PlayedProperty = new("--path-played-color");
        static readonly CustomStyleProperty<Color> AheadProperty = new("--path-ahead-color");
        static readonly CustomStyleProperty<Color> DoorProperty = new("--path-door-color");

        CrateBoardLayout _layout;
        int _next;
        IReadOnlyList<(int From, int To)> _doors = Array.Empty<(int, int)>();
        Color _played = Color.black;
        Color _ahead = Color.gray;
        Color _door = Color.blue;

        public CampaignPathLayer()
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("board__paths");
            generateVisualContent += OnGenerateVisualContent;
            RegisterCallback<CustomStyleResolvedEvent>(OnCustomStyleResolved);
        }

        /// <param name="next">The path's next crate; -1 once every crate is played.</param>
        public void Show(CrateBoardLayout layout, int next, IReadOnlyList<(int From, int To)> doors)
        {
            _layout = layout;
            _next = next < 0 ? layout.Crates.Count : next;
            _doors = doors;
            MarkDirtyRepaint();
        }

        void OnCustomStyleResolved(CustomStyleResolvedEvent evt)
        {
            if (evt.customStyle.TryGetValue(PlayedProperty, out var played))
                _played = played;
            if (evt.customStyle.TryGetValue(AheadProperty, out var ahead))
                _ahead = ahead;
            if (evt.customStyle.TryGetValue(DoorProperty, out var door))
                _door = door;
            MarkDirtyRepaint();
        }

        Vector2 Centre(int crate) => new(
            (_layout.Crates[crate].Column + 0.5f) * contentRect.width / _layout.Columns,
            (_layout.Crates[crate].Row + 0.5f) * contentRect.height / _layout.Rows);

        void OnGenerateVisualContent(MeshGenerationContext context)
        {
            if (_layout == null || !(contentRect.width > 0f && contentRect.height > 0f))
                return;
            var painter = context.painter2D;
            painter.lineJoin = LineJoin.Round;
            painter.lineCap = LineCap.Round;

            var last = _layout.Crates.Count - 1;
            // Up to the next crate the path is played, unless a crate past it was reached through a door.
            StrokePath(painter, _next, last, _ahead, 2f, dashed: true);
            StrokePath(painter, 0, Math.Min(_next, last), _played, 4f, dashed: false);

            painter.strokeColor = _door;
            painter.lineWidth = 2f;
            foreach (var (from, to) in _doors)
            {
                var start = Centre(from);
                var end = Centre(to);
                // Bowed towards the board's centre, so a door along the path doesn't lie on its line, and kept inside
                // the board: a curve never leaves the triangle of its points.
                var middle = (start + end) * 0.5f;
                var bow = new Vector2(end.y - start.y, start.x - end.x) * 0.18f;
                if (Vector2.Dot(bow, contentRect.size * 0.5f - middle) < 0f)
                    bow = -bow;
                var control = Vector2.Max(Vector2.zero, Vector2.Min(contentRect.size, middle + bow));
                painter.BeginPath();
                painter.MoveTo(start);
                painter.QuadraticCurveTo(control, end);
                painter.Stroke();
            }
        }

        void StrokePath(Painter2D painter, int from, int to, Color colour, float width, bool dashed)
        {
            if (from >= to)
                return;
            painter.strokeColor = colour;
            painter.lineWidth = width;
            if (dashed)
                painter.SetDashPattern(5f, 6f);
            painter.BeginPath();
            painter.MoveTo(Centre(from));
            for (var crate = from + 1; crate <= to; crate++)
                painter.LineTo(Centre(crate));
            painter.Stroke();
            painter.SetDashPattern(ReadOnlySpan<float>.Empty);
        }
    }
}
