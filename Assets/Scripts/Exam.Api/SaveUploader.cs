using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace ExamCards.Exam.Api
{
    /// <summary>
    /// Sends the device's board saves to the server (<see cref="IRoundSaveSync"/>) in the background, one request at a
    /// time: a save made while one is on its way replaces the round's earlier pending one, so only the latest state
    /// goes, and dropping a save (a finished or deleted game) wins over a pending upload of it. A failure only logs:
    /// the device's own save is what resumes the game here; the server's copy is for a reinstall. Use it from the
    /// main thread.
    /// </summary>
    public sealed class SaveUploader
    {
        readonly IRoundSaveSync _sync;

        // Round id -> the save to upload, or null to drop the round's save; in the order first asked.
        readonly Dictionary<string, string> _pending = new Dictionary<string, string>();
        readonly List<string> _order = new List<string>();
        Task _draining = Task.CompletedTask;

        /// <param name="sync">The server; null (or one without a player) makes every call do nothing.</param>
        public SaveUploader(IRoundSaveSync sync) => _sync = sync;

        /// <summary>True while something is waiting or on its way.</summary>
        public bool IsBusy => !_draining.IsCompleted;

        /// <summary>Uploads <paramref name="progress"/> as its round's save.</summary>
        public void Save(BoardProgress progress)
        {
            if (progress == null || string.IsNullOrEmpty(progress.roundId))
                return;
            Enqueue(progress.roundId, BoardProgressStore.ToJson(progress));
        }

        /// <summary>Drops the round's save on the server.</summary>
        public void Forget(string roundId)
        {
            if (!string.IsNullOrEmpty(roundId))
                Enqueue(roundId, null);
        }

        /// <summary>Completes once nothing is waiting (for tests, and for leaving the app).</summary>
        public Task WhenIdle() => _draining;

        void Enqueue(string roundId, string json)
        {
            if (_sync == null || !_sync.CanSyncSaves)
                return;
            if (!_pending.ContainsKey(roundId))
                _order.Add(roundId);
            _pending[roundId] = json;
            if (_draining.IsCompleted)
                _draining = DrainAsync();
        }

        async Task DrainAsync()
        {
            while (_order.Count > 0)
            {
                var roundId = _order[0];
                _order.RemoveAt(0);
                var json = _pending[roundId];
                _pending.Remove(roundId);
                try
                {
                    if (json == null)
                        await _sync.ForgetAsync(roundId);
                    else
                        await _sync.SaveAsync(roundId, json);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"Couldn't keep the board's save on the server: {e.Message}");
                }
            }
        }

        /// <summary>The rounds waiting, in order (for tests).</summary>
        internal IReadOnlyList<string> Waiting => _order.ToList();
    }
}
