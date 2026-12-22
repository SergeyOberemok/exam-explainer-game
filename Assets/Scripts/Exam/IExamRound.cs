using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ExamCards.Exam
{
    /// <summary>
    /// One round of questions, owned by whoever holds the answer key (the backend, or
    /// <see cref="LocalExamRound"/>). Each question can be answered once, and the answer reveals the review.
    /// A round can grow: <see cref="FetchMoreAsync"/> brings questions it doesn't have yet, and
    /// <see cref="AddQuestionAsync"/> adds a chosen one, so no question repeats within a round.
    /// </summary>
    public interface IExamRound
    {
        /// <summary>The questions the round started with, in play order. Later questions are not listed here.</summary>
        IReadOnlyList<Question> Questions { get; }

        /// <summary>How many 50/50 uses the round allows.</summary>
        int FiftyFiftyCharges { get; }

        /// <summary>
        /// True while the round may still have questions it hasn't handed out. A hint: <see cref="FetchMoreAsync"/>
        /// returning nothing is the final word.
        /// </summary>
        bool HasMore { get; }

        /// <summary>
        /// Answers a question. If the round already recorded another answer for it (its response was lost), that
        /// recorded answer counts: the review says which in <see cref="AnswerReview.AnsweredIndex"/>.
        /// A multi-select question takes one pick per call: until the scoring pick the review is partial
        /// (<see cref="AnswerReview.IsScored"/> false), and <see cref="AnswerReview.Picked"/> is always the round's
        /// list of picks. The same pick again repeats its result.
        /// </summary>
        Task<AnswerReview> SubmitAnswerAsync(string questionId, int answerIndex, CancellationToken cancellationToken = default);

        /// <summary>Removes wrong answers from an unanswered question and uses one 50/50 charge.</summary>
        Task<FiftyFiftyResult> EliminateAsync(string questionId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Adds a question (for example a search result) to the round so it can be answered here. Adding one the
        /// round already has changes nothing and returns it again, so a retry is safe.
        /// </summary>
        /// <returns>The question as the player sees it, without its key.</returns>
        Task<Question> AddQuestionAsync(string questionId, CancellationToken cancellationToken = default);

        /// <summary>
        /// The round's next questions, none of which it has had before (search adds included). Empty once every
        /// question is used. A retry after a failure returns the same batch.
        /// </summary>
        Task<IReadOnlyList<Question>> FetchMoreAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// The ids of the round's secret crates: a correct answer on one (without a Reveal on it) earns a Reveal charge.
        /// Empty for a round without them (freeflow, an older backend).
        /// </summary>
        IReadOnlyCollection<string> SecretIds => Array.Empty<string>();

        /// <summary>How many Reveal charges the round holds at the start (0 for a new round).</summary>
        int RevealCharges => 0;

        /// <summary>
        /// A story walk's place of each question the round has served so far (its start and its batches), by id;
        /// empty for a round that isn't a walk or a backend that doesn't send one.
        /// </summary>
        IReadOnlyDictionary<string, WalkPlace> Walk => EmptyWalk;

        /// <summary>
        /// The campaign the round plays, as last read: its texts come as the acts are finished. Null for any other round.
        /// </summary>
        Campaign Campaign => null;

        /// <summary>Reads the campaign again, for the texts the last answers earned; null for a round without one.</summary>
        /// <param name="boardSize">
        /// How many of the round's first questions the board holds: they alone decide what is finished, whatever else
        /// the round has or could still serve.
        /// </param>
        Task<Campaign> LoadCampaignAsync(int boardSize, CancellationToken cancellationToken = default) =>
            Task.FromResult(Campaign);

        static readonly IReadOnlyDictionary<string, WalkPlace> EmptyWalk = new Dictionary<string, WalkPlace>();

        /// <summary>
        /// Shows one correct answer of a question not scored yet and uses a Reveal charge; once per question, and the
        /// same request again repeats the result. On a multi-select question it is a card not picked yet.
        /// </summary>
        /// <exception cref="AlreadyAnsweredException">The question was answered meanwhile (a lost response).</exception>
        /// <exception cref="NoRevealChargesException">The round has no Reveal charge left.</exception>
        Task<RevealResult> RevealAsync(string questionId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("This round has no Reveal.");
    }
}
