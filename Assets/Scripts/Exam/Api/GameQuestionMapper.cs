using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam.Api
{
    /// <summary>
    /// Turns backend <c>/v2/game</c> responses into the game's models. What decides play (ids, answers, the key) is
    /// checked strictly and a bad response fails; what only describes a question (cast, briefing, icons, flows,
    /// outcomes) is cleaned leniently, dropping the bad pieces, so it never fails a round.
    /// </summary>
    public static partial class GameQuestionMapper
    {
        /// <summary>The <see cref="Question.Source"/> of every question that came from the API.</summary>
        public const string Source = "api";

        /// <returns>The round's questions in play order.</returns>
        /// <exception cref="FormatException">The round is inconsistent; the message names the question id.</exception>
        public static IReadOnlyList<Question> BuildQuestions(GameCardRoundDto round)
        {
            if (round == null)
                throw new FormatException("The round response is empty.");
            if (string.IsNullOrEmpty(round.round_id))
                throw new FormatException("The round has no id.");
            return ToQuestions(round.items, "returned");
        }

        /// <returns>The batch's questions in order.</returns>
        /// <exception cref="FormatException">The batch is for another index, or inconsistent.</exception>
        public static IReadOnlyList<Question> BuildBatch(GameCardBatchDto batch, int batchIndex)
        {
            if (batch == null)
                throw new FormatException($"Batch {batchIndex}: the response is empty.");
            if (batch.batch_index != batchIndex)
                throw new FormatException($"Batch {batchIndex}: the response is for batch {batch.batch_index}.");
            return ToQuestions(batch.items, "returned");
        }

        /// <returns>
        /// A read-back round's questions, the reviews of the answered ones, what 50/50 removed, and the partial
        /// reviews of the multi-select questions picked but not scored yet.
        /// </returns>
        /// <exception cref="FormatException">The state is for another round, or inconsistent.</exception>
        public static (IReadOnlyList<Question> Questions, IReadOnlyDictionary<string, AnswerReview> Reviews,
            IReadOnlyDictionary<string, IReadOnlyList<int>> Eliminated, IReadOnlyDictionary<string, AnswerReview> Picks)
            BuildRoundState(GameRoundStateDto state, string roundId)
        {
            if (state == null || state.round_id != roundId)
                throw new FormatException($"Round {roundId}: the response is for round {state?.round_id}.");
            // Every round has its first batch; JsonUtility would read a response without the field as 0.
            if (state.batch_count < 1)
                throw new FormatException($"Round {roundId}: the response has no batches.");

            var questions = ToQuestions(state.items, "returned");
            var ids = new HashSet<string>(questions.Select(question => question.Id));

            var reviews = new Dictionary<string, AnswerReview>();
            foreach (var answer in state.answers ?? Array.Empty<GameCardAnswerResultDto>())
            {
                var id = answer?.question_id;
                if (id == null || !ids.Contains(id) || reviews.ContainsKey(id))
                    throw new FormatException($"Round {roundId}: an answer for question {id} doesn't fit the round.");
                var review = ToReview(answer, id, null);
                if (!review.IsScored)
                    throw new FormatException($"Round {roundId}: the answer for question {id} isn't scored.");
                reviews.Add(id, review);
            }

            var picks = new Dictionary<string, AnswerReview>();
            foreach (var pick in state.picks ?? Array.Empty<GameCardAnswerResultDto>())
            {
                var id = pick?.question_id;
                if (id == null || !ids.Contains(id) || reviews.ContainsKey(id) || picks.ContainsKey(id))
                    throw new FormatException($"Round {roundId}: a pick for question {id} doesn't fit the round.");
                var review = ToReview(pick, id, null);
                if (review.IsScored)
                    throw new FormatException($"Round {roundId}: the pick for question {id} is scored.");
                picks.Add(id, review);
            }

            var eliminated = new Dictionary<string, IReadOnlyList<int>>();
            foreach (var removed in state.eliminated ?? Array.Empty<GameRoundEliminatedDto>())
            {
                var id = removed?.question_id;
                if (id == null || !ids.Contains(id) || eliminated.ContainsKey(id))
                    throw new FormatException($"Round {roundId}: a 50/50 for question {id} doesn't fit the round.");
                eliminated.Add(id, removed.eliminated_indices ?? Array.Empty<int>());
            }
            return (questions, reviews, eliminated, picks);
        }

        /// <returns>The search results in their order.</returns>
        /// <exception cref="FormatException">A result is inconsistent, or listed twice.</exception>
        public static IReadOnlyList<Question> ToSearchResults(GameCardListDto list)
        {
            if (list == null)
                throw new FormatException("The search response is empty.");
            return ToQuestions(list.items, "found");
        }

        /// <exception cref="FormatException">The response is for another question, or inconsistent.</exception>
        public static Question ToAddedQuestion(GameCardRoundQuestionDto result, string questionId)
        {
            if (result?.item == null)
                throw new FormatException($"Question {questionId}: the add-question response is empty.");
            if (result.item.id != questionId)
                throw new FormatException($"Question {questionId}: the add-question response is for question {result.item.id}.");
            return ToQuestion(result.item);
        }

        static IReadOnlyList<Question> ToQuestions(GameCardDto[] items, string verb)
        {
            var ids = new HashSet<string>();
            return (items ?? Array.Empty<GameCardDto>()).Select(item =>
            {
                var question = ToQuestion(item);
                if (!ids.Add(question.Id))
                    throw new FormatException($"Question {question.Id}: {verb} more than once.");
                return question;
            }).ToList();
        }

        static string[] ToLines(string[] lines) => (lines ?? Array.Empty<string>())
            .Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Trim()).ToArray();

        static string Trimmed(string text) => text?.Trim() ?? string.Empty;

        /// <summary>
        /// A new round's secret crates, every id it sends: a story walk spreads them over the whole board, so most
        /// can be in batches not loaded yet (and batches carry none). Only empty ids and repeats are dropped.
        /// </summary>
        public static IReadOnlyList<string> ToSecretIds(string[] ids) =>
            (ids ?? Array.Empty<string>()).Where(id => !string.IsNullOrEmpty(id)).Distinct().ToArray();

        /// <summary>A read-back round's secret crates: only those among its questions, which are all of them.</summary>
        public static IReadOnlyList<string> ToSecretIds(string[] ids, IReadOnlyList<Question> questions)
        {
            var known = new HashSet<string>((questions ?? Array.Empty<Question>()).Select(question => question.Id));
            return (ids ?? Array.Empty<string>()).Where(known.Contains).Distinct().ToArray();
        }

        /// <returns>
        /// The answer a Reveal showed, by question id, of a read-back round. An id the round doesn't have, or a second
        /// entry for one, is dropped; <see cref="ExamSession.Restore"/> checks the index against the question.
        /// </returns>
        public static IReadOnlyDictionary<string, int> ToRevealed(GameRoundStateDto state,
            IReadOnlyList<Question> questions)
        {
            var known = new HashSet<string>((questions ?? Array.Empty<Question>()).Select(question => question.Id));
            var revealed = new Dictionary<string, int>();
            foreach (var entry in state?.revealed ?? Array.Empty<GameRoundRevealedDto>())
            {
                if (entry?.question_id != null && known.Contains(entry.question_id))
                    revealed.TryAdd(entry.question_id, entry.revealed_index);
            }
            return revealed;
        }

        /// <exception cref="FormatException">The response is empty, for another question, or names no answer.</exception>
        public static RevealResult ToReveal(GameRevealResultDto result, string questionId)
        {
            if (result == null)
                throw new FormatException($"Question {questionId}: the Reveal response is empty.");
            if (result.question_id != questionId)
                throw new FormatException($"Question {questionId}: the Reveal response is for question {result.question_id}.");
            if (result.revealed_index < 0)
                throw new FormatException($"Question {questionId}: the Reveal response names no answer.");
            if (result.reveal_remaining < 0)
                throw new FormatException($"Question {questionId}: the Reveal left {result.reveal_remaining} charges.");
            // QuestionValidator.ValidateReveal checks the index against the question.
            return new RevealResult(result.revealed_index, result.reveal_remaining);
        }

        /// <exception cref="FormatException">The response is for another question.</exception>
        public static FiftyFiftyResult ToFiftyFifty(GameFiftyFiftyResultDto result, string questionId)
        {
            if (result == null)
                throw new FormatException($"Question {questionId}: the 50/50 response is empty.");
            if (result.question_id != questionId)
                throw new FormatException($"Question {questionId}: the 50/50 response is for question {result.question_id}.");
            // QuestionValidator.ValidateFiftyFifty checks the indices and the count against the question.
            return new FiftyFiftyResult(result.eliminated_indices ?? Array.Empty<int>(), result.fifty_fifty_remaining);
        }

        static string KnownRef(string value, HashSet<string> refs)
        {
            var reference = value?.Trim();
            return !string.IsNullOrEmpty(reference) && refs.Contains(reference) ? reference : string.Empty;
        }

        static IReadOnlyList<string> KnownRefs(string[] values, HashSet<string> refs) =>
            CleanList(values).Where(refs.Contains).Distinct().ToArray();

        static IReadOnlyList<string> CleanList(string[] values) =>
            (values ?? Array.Empty<string>())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.Trim())
                .ToArray();
    }
}
