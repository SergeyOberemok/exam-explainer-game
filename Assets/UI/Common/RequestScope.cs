using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ExamCards.UI
{
    /// <summary>One request at a time: starting the next one, or <see cref="Cancel"/>, drops the one still running.</summary>
    sealed class RequestScope : IDisposable
    {
        CancellationTokenSource _source;

        /// <summary>True from <see cref="Restart"/> until <see cref="Cancel"/>.</summary>
        public bool IsActive => _source != null;

        /// <summary>The scope's token, for requests that share it. Only while <see cref="IsActive"/>.</summary>
        public CancellationToken Token => _source.Token;

        /// <summary>Cancels what runs and returns the token of a new request.</summary>
        public CancellationToken Restart()
        {
            Cancel();
            _source = new CancellationTokenSource();
            return _source.Token;
        }

        /// <summary>Restarts the scope and runs <paramref name="request"/> in it; see <see cref="RunShared{T}"/>.</summary>
        public void Run<T>(Func<CancellationToken, Task<T>> request, Action<T> done, Action<Exception> failed)
        {
            Restart();
            RunShared(request, done, failed);
        }

        /// <summary>
        /// Runs <paramref name="request"/> beside whatever else uses the scope. Neither callback is called once the
        /// scope is cancelled, so they can touch the screen. A failure is logged before <paramref name="failed"/>.
        /// </summary>
        public async void RunShared<T>(Func<CancellationToken, Task<T>> request, Action<T> done, Action<Exception> failed)
        {
            var token = Token;
            T result;
            try
            {
                result = await request(token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested)
                    return;
                Debug.LogException(e);
                failed(e);
                return;
            }
            if (!token.IsCancellationRequested)
                done(result);
        }

        public void Cancel()
        {
            // Cleared first: cancelling runs continuations that may ask for a new request.
            var source = _source;
            _source = null;
            source?.Cancel();
            source?.Dispose();
        }

        public void Dispose() => Cancel();
    }
}
