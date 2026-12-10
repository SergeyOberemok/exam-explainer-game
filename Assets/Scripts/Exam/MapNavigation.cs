using System.Collections.Generic;

namespace ExamCards.Exam
{
    public enum MapDirection
    {
        Left,
        Right,
        Up,
        Down,
    }

    /// <summary>
    /// Moving a keyboard cursor over a laid-out map (<see cref="RadialMapLayout"/>): an arrow goes to the nearest box
    /// that way on screen. On a radial map that reads better than walking the tree: the boxes are where they look.
    /// Only domains and problems take the cursor (<see cref="IsNavigable"/>), the boxes a tap picks.
    /// </summary>
    public static class MapNavigation
    {
        /// <summary>A box that takes the cursor: a domain's or a problem's.</summary>
        public static bool IsNavigable(string id) =>
            id != null && (id.StartsWith("d:", System.StringComparison.Ordinal)
                           || id.StartsWith("p:", System.StringComparison.Ordinal));

        /// <summary>
        /// The box an arrow goes to from <paramref name="current"/>: of the navigable boxes whose centre is that way,
        /// the one nearest, sideways distance weighing double, so a box straight ahead wins over one closer but off to
        /// the side. Boxes within 45° of the arrow come first. Null when nothing is that way (the cursor stays).
        /// </summary>
        public static string Next(IReadOnlyDictionary<string, FlowRect> nodes, string current, MapDirection direction)
        {
            if (nodes == null || current == null || !nodes.TryGetValue(current, out var from))
                return null;
            var (ux, uy) = Unit(direction);
            string best = null;
            var bestInCone = false;
            var bestScore = float.MaxValue;
            foreach (var (id, rect) in nodes)
            {
                if (id == current || !IsNavigable(id))
                    continue;
                var dx = CenterX(rect) - CenterX(from);
                var dy = CenterY(rect) - CenterY(from);
                var along = dx * ux + dy * uy;
                if (along <= 0.5f)
                    continue;
                var across = System.Math.Abs(dx * uy - dy * ux);
                var inCone = across <= along;
                var score = along + 2f * across;
                if (bestInCone && !inCone)
                    continue;
                if (inCone && !bestInCone || score < bestScore)
                {
                    best = id;
                    bestScore = score;
                    bestInCone = inCone;
                }
            }
            return best;
        }

        /// <summary>The navigable box whose centre is nearest <paramref name="point"/>; null without one.</summary>
        public static string Nearest(IReadOnlyDictionary<string, FlowRect> nodes, FlowPoint point)
        {
            if (nodes == null)
                return null;
            string best = null;
            var bestDistance = float.MaxValue;
            foreach (var (id, rect) in nodes)
            {
                if (!IsNavigable(id))
                    continue;
                var dx = CenterX(rect) - point.X;
                var dy = CenterY(rect) - point.Y;
                var distance = dx * dx + dy * dy;
                if (distance < bestDistance)
                {
                    best = id;
                    bestDistance = distance;
                }
            }
            return best;
        }

        static float CenterX(FlowRect rect) => rect.X + rect.Width / 2f;
        static float CenterY(FlowRect rect) => rect.Y + rect.Height / 2f;

        static (float X, float Y) Unit(MapDirection direction) => direction switch
        {
            MapDirection.Left => (-1f, 0f),
            MapDirection.Right => (1f, 0f),
            MapDirection.Up => (0f, -1f),
            _ => (0f, 1f),
        };
    }
}
