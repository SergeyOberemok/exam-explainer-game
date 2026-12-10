using System;

namespace ExamCards.Exam
{
    /// <summary>
    /// How a pannable, zoomable canvas sits in its viewport: a canvas point <c>p</c> shows at
    /// <c>Offset + p × Scale</c>, in the viewport's units. The capability map's pan and zoom keep one; the maths is here,
    /// pure, so the wheel, a pinch and keyboard navigation move it alike.
    /// </summary>
    public readonly struct MapView
    {
        public MapView(float offsetX, float offsetY, float scale)
        {
            OffsetX = offsetX;
            OffsetY = offsetY;
            Scale = scale;
        }

        public float OffsetX { get; }
        public float OffsetY { get; }
        public float Scale { get; }

        /// <summary>Where a canvas point shows in the viewport.</summary>
        public FlowPoint ToView(FlowPoint canvas) =>
            new(OffsetX + canvas.X * Scale, OffsetY + canvas.Y * Scale);

        /// <summary>The canvas point under a viewport point.</summary>
        public FlowPoint ToCanvas(FlowPoint view) =>
            Scale <= 0f ? new FlowPoint(0f, 0f) : new FlowPoint((view.X - OffsetX) / Scale, (view.Y - OffsetY) / Scale);

        /// <summary>The view moved by a viewport delta.</summary>
        public MapView PannedBy(float dx, float dy) => new(OffsetX + dx, OffsetY + dy, Scale);

        /// <summary>The view at <paramref name="scale"/>, keeping the canvas point under <paramref name="at"/> there.</summary>
        public MapView ZoomedAround(FlowPoint at, float scale)
        {
            if (Scale <= 0f || scale <= 0f)
                return this;
            var ratio = scale / Scale;
            return new MapView(at.X - (at.X - OffsetX) * ratio, at.Y - (at.Y - OffsetY) * ratio, scale);
        }

        /// <summary>
        /// A two-finger pinch: from <paramref name="start"/>, when the fingers were <paramref name="startDistance"/>
        /// apart around <paramref name="startMid"/>, to <paramref name="distance"/> around <paramref name="mid"/>. The
        /// zoom follows the fingers' spread (clamped to <paramref name="minScale"/>..<paramref name="maxScale"/>) and
        /// the canvas point first between them stays between them, so the pinch pans too.
        /// </summary>
        public static MapView Pinch(MapView start, FlowPoint startMid, float startDistance, FlowPoint mid,
            float distance, float minScale, float maxScale)
        {
            var ratio = startDistance > 0f && distance > 0f ? distance / startDistance : 1f;
            var scale = Math.Clamp(start.Scale * ratio, minScale, maxScale);
            var anchor = start.ToCanvas(startMid);
            return new MapView(mid.X - anchor.X * scale, mid.Y - anchor.Y * scale, scale);
        }

        /// <summary>
        /// The view panned as little as it takes to show <paramref name="rect"/> (canvas units) whole, at least
        /// <paramref name="margin"/> inside a viewport of <paramref name="viewport"/>; centred on an axis it can't fit.
        /// The zoom stays.
        /// </summary>
        public MapView Revealing(FlowRect rect, FlowSize viewport, float margin) =>
            Revealing(rect, viewport, margin, margin, margin);

        /// <summary>
        /// As <see cref="Revealing(FlowRect, FlowSize, float)"/>, with their own margins at the top and bottom, where
        /// something floats over the viewport (the map's layer bar, its tray).
        /// </summary>
        public MapView Revealing(FlowRect rect, FlowSize viewport, float sideMargin, float topMargin,
            float bottomMargin)
        {
            var left = OffsetX + rect.X * Scale;
            var top = OffsetY + rect.Y * Scale;
            var dx = Shift(left, rect.Width * Scale, viewport.Width, sideMargin, sideMargin);
            var dy = Shift(top, rect.Height * Scale, viewport.Height, topMargin, bottomMargin);
            return PannedBy(dx, dy);
        }

        static float Shift(float start, float length, float view, float before, float after)
        {
            if (length + before + after > view)
                return before + (view - before - after - length) / 2f - start;
            if (start < before)
                return before - start;
            var end = start + length;
            return end > view - after ? view - after - end : 0f;
        }
    }
}
