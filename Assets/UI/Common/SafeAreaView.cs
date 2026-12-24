using System;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// Keeps the whole UI (<c>safeArea</c>, the screen's only child) inside the device's safe area, while the
    /// screen's background and the camera still fill the display. The safe area is polled, because turning a
    /// phone from one landscape side to the other moves its cutout without resizing anything.
    /// </summary>
    sealed class SafeAreaView
    {
        readonly VisualElement _element;
        readonly Func<Rect> _source = () => Screen.safeArea;

        (Rect safe, Vector2 screen, Vector2 panel)? _applied;

        public SafeAreaView(VisualElement root) => _element = root.Q("safeArea");

        /// <summary>Moves the UI's edges in when the safe area, the screen or the panel has changed.</summary>
        public void Refresh()
        {
            var panel = _element.panel?.visualTree.layout.size ?? Vector2.zero;
            if (!(panel.x > 0 && panel.y > 0))
                return;

            var now = (safe: _source(), screen: new Vector2(Screen.width, Screen.height), panel);
            if (_applied == now)
                return;
            _applied = now;

            var insets = SafeAreaInsets.Compute(now.safe.x, now.safe.y, now.safe.width, now.safe.height,
                now.screen.x, now.screen.y, panel.x, panel.y);
            _element.style.left = insets.Left;
            _element.style.top = insets.Top;
            _element.style.right = insets.Right;
            _element.style.bottom = insets.Bottom;
        }
    }
}
