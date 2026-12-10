using System.Collections.Generic;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    /// <summary>The capability map's pan and zoom maths, and moving the keyboard cursor over its boxes.</summary>
    public class MapViewTests
    {
        const float Tolerance = 0.001f;

        static void AssertPoint(float x, float y, FlowPoint point)
        {
            Assert.AreEqual(x, point.X, Tolerance, "x");
            Assert.AreEqual(y, point.Y, Tolerance, "y");
        }

        [Test]
        public void ZoomingAroundAPoint_KeepsTheCanvasPointUnderIt()
        {
            var view = new MapView(30f, -20f, 0.8f);
            var at = new FlowPoint(200f, 150f);
            var under = view.ToCanvas(at);

            var zoomed = view.ZoomedAround(at, 2f);

            Assert.AreEqual(2f, zoomed.Scale, Tolerance);
            AssertPoint(at.X, at.Y, zoomed.ToView(under));
        }

        [Test]
        public void APinch_ZoomsByTheFingersSpread_AndKeepsTheirMidpointsCanvasPointBetweenThem()
        {
            var start = new MapView(10f, 10f, 1f);
            var startMid = new FlowPoint(100f, 100f);
            var anchor = start.ToCanvas(startMid);

            // The fingers spread to twice the distance and both moved 40 right.
            var pinched = MapView.Pinch(start, startMid, 50f, new FlowPoint(140f, 100f), 100f, 0.3f, 2.5f);

            Assert.AreEqual(2f, pinched.Scale, Tolerance);
            AssertPoint(140f, 100f, pinched.ToView(anchor));
        }

        [Test]
        public void APinch_IsClamped_AndIgnoresFingersOnTopOfEachOther()
        {
            var start = new MapView(0f, 0f, 2f);
            var mid = new FlowPoint(50f, 50f);

            Assert.AreEqual(2.5f, MapView.Pinch(start, mid, 10f, mid, 100f, 0.3f, 2.5f).Scale, Tolerance);
            Assert.AreEqual(0.3f, MapView.Pinch(start, mid, 100f, mid, 1f, 0.3f, 2.5f).Scale, Tolerance);
            Assert.AreEqual(2f, MapView.Pinch(start, mid, 0f, mid, 40f, 0.3f, 2.5f).Scale, Tolerance);
        }

        [Test]
        public void Revealing_PansAsLittleAsItTakes_AndNotAtAllForABoxInView()
        {
            var view = new MapView(0f, 0f, 1f);
            var viewport = new FlowSize(400f, 300f);

            var inView = view.Revealing(new FlowRect(100f, 100f, 50f, 20f), viewport, 10f);
            AssertPoint(0f, 0f, new FlowPoint(inView.OffsetX, inView.OffsetY));

            // Past the right edge: its right side lands 10 inside; above the top: its top lands 10 inside.
            var moved = view.Revealing(new FlowRect(420f, -40f, 50f, 20f), viewport, 10f);
            var shown = moved.ToView(new FlowPoint(470f, -40f));
            AssertPoint(390f, 10f, shown);
            Assert.AreEqual(1f, moved.Scale, Tolerance);
        }

        [Test]
        public void Revealing_KeepsClearOfWhatFloatsAtTheTopAndBottom()
        {
            var view = new MapView(0f, 0f, 1f);
            var viewport = new FlowSize(400f, 300f);

            var down = view.Revealing(new FlowRect(100f, 260f, 50f, 20f), viewport, 10f, 60f, 110f);
            Assert.AreEqual(190f, down.ToView(new FlowPoint(100f, 280f)).Y, Tolerance);

            var up = view.Revealing(new FlowRect(100f, 20f, 50f, 20f), viewport, 10f, 60f, 110f);
            Assert.AreEqual(60f, up.ToView(new FlowPoint(100f, 20f)).Y, Tolerance);
        }

        [Test]
        public void Revealing_CentresABoxTooBigForTheView()
        {
            var view = new MapView(0f, 0f, 2f);
            var revealed = view.Revealing(new FlowRect(0f, 0f, 300f, 10f), new FlowSize(400f, 300f), 10f);

            // 600 wide on screen in a 400 view: centred, 100 out on each side.
            Assert.AreEqual(-100f, revealed.ToView(new FlowPoint(0f, 0f)).X, Tolerance);
        }

        //        d:a
        //  p:w   [root]   p:e
        //        d:b       p:se
        static Dictionary<string, FlowRect> Boxes() => new()
        {
            [RadialMapLayout.RootId] = new FlowRect(90f, 90f, 20f, 20f),
            ["d:a"] = new FlowRect(90f, 0f, 20f, 20f),
            ["d:b"] = new FlowRect(90f, 180f, 20f, 20f),
            ["p:w"] = new FlowRect(0f, 90f, 20f, 20f),
            ["p:e"] = new FlowRect(180f, 90f, 20f, 20f),
            ["p:se"] = new FlowRect(150f, 170f, 20f, 20f),
            ["c:a:0"] = new FlowRect(120f, 20f, 10f, 10f),
        };

        [Test]
        public void AnArrow_GoesToTheNearestBoxThatWay_SkippingTheRootAndCapabilities()
        {
            var boxes = Boxes();

            Assert.AreEqual("p:e", MapNavigation.Next(boxes, "p:w", MapDirection.Right));
            Assert.AreEqual("d:b", MapNavigation.Next(boxes, "d:a", MapDirection.Down));
            Assert.AreEqual("p:w", MapNavigation.Next(boxes, "d:a", MapDirection.Left));
            Assert.AreEqual("p:e", MapNavigation.Next(boxes, "d:a", MapDirection.Right));
        }

        [Test]
        public void AnArrow_PrefersABoxStraightAhead_OverACloserOneToTheSide()
        {
            var boxes = Boxes();

            // From d:b, right: p:se is close and nearly level; p:e is as far up as it is right, on the cone's edge.
            Assert.AreEqual("p:se", MapNavigation.Next(boxes, "d:b", MapDirection.Right));
            Assert.AreEqual("d:b", MapNavigation.Next(boxes, "p:se", MapDirection.Left));
        }

        [Test]
        public void NothingThatWay_KeepsTheCursor()
        {
            var boxes = Boxes();

            Assert.IsNull(MapNavigation.Next(boxes, "d:a", MapDirection.Up));
            Assert.IsNull(MapNavigation.Next(boxes, "missing", MapDirection.Up));
        }

        [Test]
        public void TheFirstArrow_StartsFromTheBoxNearestThePoint()
        {
            Assert.AreEqual("p:e", MapNavigation.Nearest(Boxes(), new FlowPoint(170f, 95f)));
            // The root is nearest the centre, but it takes no cursor.
            Assert.AreNotEqual(RadialMapLayout.RootId, MapNavigation.Nearest(Boxes(), new FlowPoint(100f, 100f)));
        }
    }
}
