using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ExamCards.Exam.Api
{
    /// <summary>The outcome of <see cref="BoardLoader.LoadAsync"/>.</summary>
    public sealed class BoardLoad
    {
        internal BoardLoad(BoardRun run, BoardRequest request, BoardProgress saved, bool expired)
        {
            Run = run;
            Request = request;
            Saved = saved;
            Expired = expired;
        }

        /// <summary>The board to show; null when the saved one belongs to another server.</summary>
        public BoardRun Run { get; }

        /// <summary>What the board holds.</summary>
        public BoardRequest Request { get; }

        /// <summary>What was saved of a resumed board; null for a new one.</summary>
        public BoardProgress Saved { get; }

        /// <summary>The new board replaces a saved one that was gone or couldn't be read back.</summary>
        public bool Expired { get; }
    }

    /// <summary>Reading the saved board back failed in a way that may pass, so it is kept.</summary>
    public sealed class ResumeFailedException : Exception
    {
        public ResumeFailedException(Exception inner) : base("Couldn't resume the saved board.", inner)
        {
        }
    }

    /// <summary>
    /// Decides which board to load: the saved one, read back from the server, or a new one. It remembers, until a
    /// board shows, that the player chose another one and that the saved one couldn't be resumed, so a Retry
    /// after a failed load still knows both.
    /// </summary>
    public sealed class BoardLoader
    {
        readonly BoardProgressStore _store;

        // The server the player chose a new board on, until one shows; null when none is waiting.
        string _newBoardServer;

        // The game the player picked from the list, until a board shows; null for the most recent.
        string _chosenRoundId;

        // The saved board was gone or unreadable and its replacement hasn't shown yet.
        bool _expired;

        // The server's saves were taken in (`RestoreAsync`).
        bool _restored;

        public BoardLoader(BoardProgressStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
        }

        /// <summary>
        /// The player chose a new board while on <paramref name="server"/>, so the save isn't resumed there. On
        /// another server it still is: choosing a board here says nothing about the one held there.
        /// </summary>
        public void ChooseNewBoard(string server)
        {
            _newBoardServer = server ?? string.Empty;
            _chosenRoundId = null;
            _expired = false;
        }

        /// <summary>
        /// The player asked for a saved board: a new board chosen before (whose load failed or was left) no longer
        /// keeps it from being resumed. With <paramref name="roundId"/>, that game; without, the most recent one
        /// worth resuming.
        /// </summary>
        public void ResumeSaved(string roundId = null)
        {
            _newBoardServer = null;
            _chosenRoundId = string.IsNullOrEmpty(roundId) ? null : roundId;
        }

        /// <summary>A loaded board is on screen, which settles whatever was waiting.</summary>
        public void BoardShown()
        {
            _newBoardServer = null;
            _chosenRoundId = null;
            _expired = false;
        }

        /// <summary>
        /// Takes in the player's saves the server keeps (<see cref="IRoundSaveSync"/>), once per loader, so a
        /// reinstalled game lists and resumes its boards. A failure only logs: the device's own saves still work.
        /// </summary>
        /// <returns>How many saves were written into the store.</returns>
        public async Task<int> RestoreAsync(IQuestionService service, CancellationToken cancellationToken = default)
        {
            if (_restored || service is not IRoundSaveSync sync || !sync.CanSyncSaves)
                return 0;
            try
            {
                var saves = await sync.LoadSavesAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                _restored = true;
                return _store.Merge(saves);
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                Debug.LogWarning($"Couldn't read the saved boards from the server: {e.Message}");
                return 0;
            }
        }

        /// <summary>A save with something left to play: a board not done, or any freeflow game.</summary>
        public static bool IsResumable(BoardProgress saved) =>
            saved != null && (!saved.done || BoardRequest.TryParse(saved.request) is { IsFreeflow: true });

        BoardProgress PickSave()
        {
            var chosen = _chosenRoundId == null ? null : _store.Load(_chosenRoundId);
            if (chosen != null)
                return chosen;
            var all = _store.LoadAll();
            return all.FirstOrDefault(IsResumable) ?? all.FirstOrDefault();
        }

        /// <summary>
        /// The saved board read back from the server, unless there is none or the player chose another; else a new
        /// one for <paramref name="request"/>. A saved board that is gone, or reads back inconsistent, is replaced by a
        /// new one of its kind.
        /// </summary>
        /// <param name="resuming">Called with the saved board's request before it is read back.</param>
        /// <param name="startingOver">Called when the saved board is given up, before its replacement is loaded.</param>
        /// <exception cref="ResumeFailedException">Reading the saved board back failed; it is kept.</exception>
        /// <exception cref="NoQuestionsException">A new board has no playable questions.</exception>
        public async Task<BoardLoad> LoadAsync(IQuestionService service, BoardRequest request,
            Action<BoardRequest> resuming = null, Action startingOver = null,
            CancellationToken cancellationToken = default)
        {
            if (service == null)
                throw new ArgumentNullException(nameof(service));
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            await RestoreAsync(service, cancellationToken);
            var resumer = service as IRoundResumer;
            var chosenAnother = _newBoardServer != null && IsSameServer(_newBoardServer, resumer?.Server);
            var saved = resumer == null || chosenAnother ? null : PickSave();
            if (saved != null)
            {
                request = BoardRequest.TryParse(saved.request);
                resuming?.Invoke(request);

                ResumedRound resumed = null;
                try
                {
                    resumed = await resumer.ResumeRoundAsync(saved.roundId, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                }
                catch (RoundNotFoundException e)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Debug.LogWarning($"The saved board can't be resumed: {e.Message}");
                    // Another server not knowing the round says nothing about the one that holds it.
                    if (!IsSameServer(saved.server, resumer.Server))
                        return new BoardLoad(null, request, saved, false);
                }
                catch (RoundUnreadableException e)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Debug.LogWarning($"The saved board can't be resumed: {e.Message}");
                }
                catch (Exception e) when (!(e is OperationCanceledException))
                {
                    throw new ResumeFailedException(e);
                }

                if (resumed != null)
                {
                    try
                    {
                        return new BoardLoad(
                            BoardRun.Restore(resumed, saved.questionIds, request.Mode, saved.tries, request.IsFreeflow,
                                request.IsStory, saved.settledOrder, saved.trail),
                            request, saved, false);
                    }
                    catch (RoundNotFoundException e)
                    {
                        // This server has the round, so whatever its address, the board's questions are gone.
                        Debug.LogWarning($"The saved board can't be resumed: {e.Message}");
                    }
                    catch (FormatException e)
                    {
                        // What was read back doesn't fit itself, and reading it again would bring the same.
                        Debug.LogWarning($"The saved board can't be resumed: {e.Message}");
                    }
                    catch (Exception e) when (!(e is OperationCanceledException))
                    {
                        throw new ResumeFailedException(e);
                    }
                }

                _store.Delete(saved.roundId);
                _expired = true;
                startingOver?.Invoke();
            }

            var round = await service.StartRoundAsync(request, cancellationToken);
            var run = request.IsFreeflow
                ? BoardRun.StartFreeflow(round, request.Mode)
                : await BoardRun.LoadAsync(round, request.Target, cancellationToken, request.Mode, request.IsStory);
            return new BoardLoad(run, request, null, _expired);
        }

        /// <summary>True when both addresses name the same server.</summary>
        public static bool IsSameServer(string a, string b) =>
            string.Equals(ApiEndpointStore.Normalize(a) ?? string.Empty, ApiEndpointStore.Normalize(b) ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
    }
}
