using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ExamCards.Exam
{
    /// <summary>A round held somewhere that outlives the game, so it can be taken up again by its id.</summary>
    public interface IResumableRound : IExamRound
    {
        string RoundId { get; }
    }

    /// <summary>A question service whose rounds can be resumed after the game was closed.</summary>
    public interface IRoundResumer
    {
        /// <summary>Where the rounds are held (the server's address).</summary>
        string Server { get; }

        /// <summary>Reads a round back, with what has been answered in it.</summary>
        /// <exception cref="RoundNotFoundException">There is no such round (any more).</exception>
        /// <exception cref="RoundUnreadableException">The round read back is inconsistent.</exception>
        Task<ResumedRound> ResumeRoundAsync(string roundId, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// A question service that keeps the device's board saves on the server too, under the player, so a reinstalled
    /// game (same player id) finds its boards again. The saves are the <see cref="BoardProgress"/> JSON the device
    /// writes; the server stores them as they come.
    /// </summary>
    public interface IRoundSaveSync
    {
        /// <summary>True if there is a player to keep saves for; without one the other members do nothing.</summary>
        bool CanSyncSaves { get; }

        /// <summary>Keeps <paramref name="progressJson"/> as the round's save, replacing the last one.</summary>
        Task SaveAsync(string roundId, string progressJson, CancellationToken cancellationToken = default);

        /// <summary>Drops the round's save (a finished or deleted game); the round itself stays.</summary>
        Task ForgetAsync(string roundId, CancellationToken cancellationToken = default);

        /// <summary>The player's saves, most recently saved first (none without a player).</summary>
        Task<IReadOnlyList<string>> LoadSavesAsync(CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// A round read back. <see cref="IExamRound.Questions"/> are all the questions it has, in the order they were
    /// added, and its charges are the ones left. Only answered questions come with a review, so still no key of an
    /// open question; a multi-select question picked but not scored comes with its partial review in
    /// <see cref="Picks"/>.
    /// </summary>
    public sealed class ResumedRound
    {
        public ResumedRound(IResumableRound round, IReadOnlyDictionary<string, AnswerReview> reviews,
            IReadOnlyDictionary<string, IReadOnlyList<int>> eliminated, int correctStreak,
            IReadOnlyDictionary<string, AnswerReview> picks = null, IReadOnlyDictionary<string, int> revealed = null)
        {
            Round = round ?? throw new ArgumentNullException(nameof(round));
            Reviews = reviews ?? new Dictionary<string, AnswerReview>();
            Picks = picks ?? new Dictionary<string, AnswerReview>();
            Revealed = revealed ?? new Dictionary<string, int>();
            Eliminated = eliminated ?? new Dictionary<string, IReadOnlyList<int>>();
            CorrectStreak = Math.Max(0, correctStreak);
        }

        public IResumableRound Round { get; }

        /// <summary>The review of each answered question, by its id.</summary>
        public IReadOnlyDictionary<string, AnswerReview> Reviews { get; }

        /// <summary>The partial review of each multi-select question picked but not scored yet, by its id.</summary>
        public IReadOnlyDictionary<string, AnswerReview> Picks { get; }

        /// <summary>The answers 50/50 removed, by question id.</summary>
        public IReadOnlyDictionary<string, IReadOnlyList<int>> Eliminated { get; }

        /// <summary>The correct answer a Reveal showed, by question id. The round's secret crates and Reveal charges
        /// are on <see cref="Round"/> (<see cref="IExamRound.SecretIds"/>, <see cref="IExamRound.RevealCharges"/>).</summary>
        public IReadOnlyDictionary<string, int> Revealed { get; }

        public int CorrectStreak { get; }
    }

    /// <summary>The round was read back but what came doesn't hold together, so asking again would not help.</summary>
    public sealed class RoundUnreadableException : Exception
    {
        public RoundUnreadableException(string message, Exception inner = null) : base(message, inner)
        {
        }
    }

    /// <summary>The round to resume doesn't exist: it expired, or its server never had it.</summary>
    public sealed class RoundNotFoundException : Exception
    {
        public RoundNotFoundException(string message, Exception inner = null) : base(message, inner)
        {
        }
    }
}
