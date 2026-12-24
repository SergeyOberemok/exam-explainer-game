using System;
using ExamCards.Exam;
using UnityEngine;

namespace ExamCards.UI
{
    /// <summary>The header's time: wall time from a game showing up until its last crate is answered.</summary>
    sealed class GameTimer
    {
        readonly BoardClock _clock = new();
        double _now;

        /// <summary>
        /// The time the clock reads. It never goes back: while Play mode is being torn down Unity's time is already
        /// back at 0, and the last save must not lose the seconds played.
        /// </summary>
        double Now => _now = Math.Max(_now, Time.realtimeSinceStartupAsDouble);

        public int Seconds => _clock.Seconds(Now);

        /// <param name="playedSeconds">The seconds already played, for a resumed game.</param>
        public void Start(int playedSeconds = 0) => _clock.Resume(Now, playedSeconds);

        public void Stop() => _clock.Stop(Now);

        public void Reset() => _clock.Reset();
    }
}
