using System;
using System.Globalization;

namespace ExamCards.Exam
{
    /// <summary>
    /// How long a board has been played, counting up from <see cref="Start"/> to <see cref="Stop"/>. The caller
    /// gives the time, in seconds from any fixed point.
    /// </summary>
    public sealed class BoardClock
    {
        double _startedAt;
        double _stoppedAt;
        bool _started;

        public bool IsRunning { get; private set; }

        /// <summary>Starts counting from zero.</summary>
        public void Start(double now)
        {
            _startedAt = now;
            _started = true;
            IsRunning = true;
        }

        /// <summary>Counts on from the seconds a saved board had reached.</summary>
        public void Resume(double now, int seconds) => Start(now - Math.Max(0, seconds));

        /// <summary>Keeps the time reached; does nothing unless running.</summary>
        public void Stop(double now)
        {
            if (!IsRunning)
                return;
            _stoppedAt = now;
            IsRunning = false;
        }

        /// <summary>Back to zero, not running.</summary>
        public void Reset()
        {
            _started = false;
            IsRunning = false;
        }

        /// <returns>The whole seconds played; 0 before the first start.</returns>
        public int Seconds(double now) =>
            _started ? (int)Math.Max(0, (IsRunning ? now : _stoppedAt) - _startedAt) : 0;

        /// <summary>"0:07", "12:30", or "1:02:03" from an hour on.</summary>
        public static string Format(int seconds)
        {
            var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
            return time.TotalHours >= 1
                ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", (int)time.TotalHours, time.Minutes, time.Seconds)
                : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", time.Minutes, time.Seconds);
        }
    }
}
