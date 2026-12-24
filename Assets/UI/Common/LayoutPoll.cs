using System;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The second pass of a two-pass layout (the maps): the content is built hidden, and is placed once every element
    /// has a size. It asks on a timer, since a hidden element gets no layout, and not forever: past the limit it is
    /// placed with stand-in sizes, so it still shows.
    /// </summary>
    public sealed class LayoutPoll
    {
        const long IntervalMs = 16;
        const int MaxAttempts = 30;

        readonly VisualElement _scheduler;
        readonly Func<bool> _isShown;
        readonly Func<bool> _isMeasured;
        readonly Action _place;
        IVisualElementScheduledItem _pending;
        int _attempts;

        /// <param name="isShown">Whether the content is on screen; until then the poll waits, without using attempts.</param>
        /// <param name="isMeasured">Whether everything has a size.</param>
        /// <param name="place">Places the content; called once per <see cref="Start"/>.</param>
        public LayoutPoll(VisualElement scheduler, Func<bool> isShown, Func<bool> isMeasured, Action place)
        {
            _scheduler = scheduler;
            _isShown = isShown;
            _isMeasured = isMeasured;
            _place = place;
        }

        public void Start()
        {
            Stop();
            _attempts = 0;
            _pending = _scheduler.schedule.Execute(Tick).Every(IntervalMs);
        }

        public void Stop()
        {
            _pending?.Pause();
            _pending = null;
        }

        void Tick()
        {
            if (!_isShown() || !_isMeasured() && ++_attempts < MaxAttempts)
                return;
            Stop();
            _place();
        }
    }
}
