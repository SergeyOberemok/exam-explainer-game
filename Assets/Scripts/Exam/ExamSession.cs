using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ExamCards.Exam
{
    public readonly struct AnswerResult
    {
        public AnswerResult(bool isCorrect, int correctIndex, int answeredIndex, bool isScored = true)
        {
            IsCorrect = isCorrect;
            CorrectIndex = correctIndex;
            AnsweredIndex = answeredIndex;
            IsScored = isScored;
        }

        /// <summary>
        /// Once scored, whether the question was answered correctly. Before the scoring pick of a multi-select
        /// question, whether the card just picked is one of the correct ones.
        /// </summary>
        public bool IsCorrect { get; }

        /// <summary>The first correct answer; -1 before a multi-select question is scored.</summary>
        public int CorrectIndex { get; }

        /// <summary>False after a pick that didn't score a multi-select question yet.</summary>
        public bool IsScored { get; }

        /// <summary>The answer that counted: the one picked, or an earlier one the round had already recorded.</summary>
        public int AnsweredIndex { get; }
    }

    /// <summary>What <see cref="ExamSession.PlayNowAsync"/> did.</summary>
    public enum PlayNowOutcome
    {
        /// <summary>The question is now the current one.</summary>
        Moved,

        /// <summary>The question was already the current one; nothing changed.</summary>
        AlreadyCurrent,

        /// <summary>The question was already answered in this exam; nothing changed.</summary>
        AlreadyAnswered,
    }

    /// <summary>
    /// Walks through a round's questions one by one and keeps the score. Answers and 50/50 go through
    /// the <see cref="IExamRound"/>, which holds the answer key; only one such request runs at a time.
    /// When the loaded questions run out, <see cref="LoadMoreAsync"/> continues the same round with questions it
    /// hasn't had, so nothing repeats, until the round has no more or the lives are gone.
    /// </summary>
    public sealed class ExamSession
    {
        /// <summary>How many wrong answers a 50/50 removes from a single-answer question.</summary>
        public const int EliminatedPerUse = 2;

        /// <returns>
        /// How many wrong answers a 50/50 removes from <paramref name="question"/>, as the round does it:
        /// <see cref="EliminatedPerUse"/> from a single-answer question with that many wrong ones, half the wrong ones
        /// (rounded down) from a multi-select question, so the correct ones are never all that is left; 0 when none.
        /// </returns>
        public static int EliminatesFor(Question question)
        {
            var wrong = question.Answers.Count - question.PickCount;
            if (!question.IsMultiSelect)
                return wrong >= EliminatedPerUse ? EliminatedPerUse : 0;
            return Math.Max(0, wrong / 2);
        }

        /// <summary>How many 50/50 uses a round starts with, and the most it holds.</summary>
        public const int DefaultFiftyFiftyCharges = 3;

        /// <summary>How many correct answers in a row give one spent 50/50 charge back.</summary>
        public const int StreakForCharge = 3;

        /// <summary>How many lives an exam starts with. Each wrong answer costs one.</summary>
        public const int MaxLives = 3;

        readonly IExamRound _round;
        readonly List<Question> _questions;

        // By question id, because a question skipped by PlayNowAsync keeps what 50/50 removed from it.
        readonly Dictionary<string, HashSet<int>> _eliminated = new Dictionary<string, HashSet<int>>();

        // The latest partial review of each multi-select question picked but not scored yet, by question id.
        readonly Dictionary<string, AnswerReview> _pickReviews = new Dictionary<string, AnswerReview>();

        // Exploration: the cards tried after the scored answer, in order, and the questions given up, by question id.
        readonly Dictionary<string, List<int>> _tries = new Dictionary<string, List<int>>();
        readonly HashSet<string> _givenUp = new HashSet<string>();

        // The correct answer a Reveal showed, by question id.
        readonly Dictionary<string, int> _revealed = new Dictionary<string, int>();

        // The keywords of each question, by question id: what may show before the key (context) and after (full).
        readonly Dictionary<string, QuestionHighlights> _contextHighlights = new Dictionary<string, QuestionHighlights>();
        readonly Dictionary<string, QuestionHighlights> _fullHighlights = new Dictionary<string, QuestionHighlights>();
        readonly HashSet<string> _highlightsLoading = new HashSet<string>();

        // Set once the round returned no new questions.
        bool _exhausted;

        public ExamSession(IExamRound round, BoardMode mode = BoardMode.Classic)
        {
            Mode = mode;
            _round = round ?? throw new ArgumentNullException(nameof(round));
            _questions = new List<Question>(
                round.Questions ?? throw new ArgumentException("The round has no question list.", nameof(round)));
            if (_questions.Count == 0)
                throw new ArgumentException("An exam needs at least one question.", nameof(round));
            FiftyFiftyRemaining = Math.Max(0, round.FiftyFiftyCharges);
            RevealRemaining = Math.Max(0, round.RevealCharges);
        }

        /// <summary>How answered questions are shown: at once, or tried until solved.</summary>
        public BoardMode Mode { get; }

        /// <summary>
        /// True once the current question's whole key may be shown: it is answered and, in
        /// <see cref="BoardMode.Explore"/>, every correct answer has been found or the player gave up.
        /// </summary>
        public bool IsRevealed =>
            IsCurrentAnswered && (Mode == BoardMode.Classic || HasGivenUp || FoundEveryAnswer());

        /// <summary>Answered, but the player is still trying cards: the key stays hidden.</summary>
        public bool IsExploring => IsCurrentAnswered && !IsRevealed;

        public bool HasGivenUp => _givenUp.Contains(Current.Id);

        /// <summary>The cards tried on the current question after it was scored, in order.</summary>
        public IReadOnlyList<int> Tries =>
            _tries.TryGetValue(Current.Id, out var tries) ? tries : (IReadOnlyList<int>)Array.Empty<int>();

        /// <summary>True if a card of the answered question was picked for the score or tried afterwards.</summary>
        public bool IsTried(int optionIndex)
        {
            if (!IsCurrentAnswered)
                return false;
            var picked = Current.IsMultiSelect ? IsPicked(optionIndex) : AnsweredIndex == optionIndex;
            if (picked)
                return true;
            foreach (var tried in Tries)
            {
                if (tried == optionIndex)
                    return true;
            }
            return false;
        }

        bool FoundEveryAnswer()
        {
            foreach (var index in CurrentReview.CorrectIndices)
            {
                if (!IsTried(index))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Tries another card while exploring. The round isn't asked: the answer already brought every outcome, and
        /// score, lives and streak stay as the first answer left them.
        /// </summary>
        /// <returns>False if the card can't be tried: not exploring, already tried, removed by 50/50 or no such card.</returns>
        public bool Try(int optionIndex)
        {
            if (IsBusy || !IsExploring || optionIndex < 0 || optionIndex >= Current.Answers.Count
                || IsTried(optionIndex) || IsEliminated(optionIndex))
                return false;
            if (!_tries.TryGetValue(Current.Id, out var tries))
                _tries[Current.Id] = tries = new List<int>();
            tries.Add(optionIndex);
            return true;
        }

        /// <summary>Stops exploring and shows the key. False when there is nothing to give up.</summary>
        public bool GiveUp()
        {
            if (IsBusy || !IsExploring)
                return false;
            _givenUp.Add(Current.Id);
            return true;
        }

        /// <summary>
        /// Puts back the tries kept on the device, on an answered question restored from its round. Cards that can't
        /// be tried any more are skipped, and a classic or unanswered question takes none.
        /// </summary>
        public void RestoreTries(IReadOnlyList<int> tries, bool gaveUp)
        {
            foreach (var index in tries ?? Array.Empty<int>())
                Try(index);
            if (gaveUp)
                GiveUp();
        }

        /// <returns>
        /// What may be shown of answer <paramref name="optionIndex"/>'s outcome now: all of it once revealed; while
        /// exploring, a tried card's play-out without the reasons; before a multi-select question is scored, what its
        /// partial review holds. Null when nothing may be.
        /// </returns>
        public AnswerOutcome ShownOutcome(int optionIndex)
        {
            if (!IsCurrentAnswered)
                return CurrentPickReview?.Resolution?.ForAnswer(optionIndex);
            var outcome = CurrentReview.Resolution?.ForAnswer(optionIndex);
            if (outcome == null || IsRevealed)
                return outcome;
            if (!IsTried(optionIndex))
                return null;
            return new AnswerOutcome
            {
                Index = outcome.Index,
                IsCorrect = outcome.IsCorrect,
                Impact = outcome.Impact,
                // One correct card of a multi-select question may name another in its story.
                Consequence = outcome.IsCorrect ? string.Empty : outcome.Consequence,
                Beats = outcome.Beats,
                Finding = outcome.Finding,
                NextMove = outcome.NextMove,
            };
        }

        /// <summary>True while an answer, 50/50 or play-now request is running.</summary>
        public bool IsBusy { get; private set; }

        /// <summary>How many 50/50 uses are left in this exam.</summary>
        public int FiftyFiftyRemaining { get; private set; }

        /// <summary>Correct answers in a row towards the next 50/50 charge, as the round counts them.</summary>
        public int CorrectStreak { get; private set; }

        /// <summary>How many Reveal charges are left in the round (secret crates earn them).</summary>
        public int RevealRemaining { get; private set; }

        /// <summary>The correct answer a Reveal showed on the current question; null when none was used.</summary>
        public int? RevealedIndex => _revealed.TryGetValue(Current.Id, out var index) ? index : (int?)null;

        /// <summary>True if a Reveal can be used on the current question now: not scored, not revealed, a charge left.</summary>
        public bool CanReveal =>
            !IsBusy && !IsFinished && !IsCurrentAnswered && RevealedIndex == null && RevealRemaining > 0;

        /// <summary>
        /// True while card <paramref name="optionIndex"/> is the one a Reveal points at: the question isn't scored and
        /// the card isn't picked yet.
        /// </summary>
        public bool ShowsRevealed(int optionIndex) =>
            !IsCurrentAnswered && RevealedIndex == optionIndex && !IsPicked(optionIndex);

        /// <summary>True while the round may have questions this exam hasn't loaded yet.</summary>
        public bool HasMoreQuestions => !_exhausted && _round.HasMore;

        /// <summary>
        /// True when the current question is answered, it is the last one loaded, a life is left and the round
        /// may have more: call <see cref="LoadMoreAsync"/> before <see cref="MoveNext"/>.
        /// </summary>
        public bool NeedsMore =>
            !IsFinished && IsCurrentAnswered && Lives > 0 && CurrentIndex + 1 >= _questions.Count && HasMoreQuestions;

        /// <summary>True if the current question is the exam's last: no lives left, or nothing more to load.</summary>
        public bool IsLastQuestion => Lives <= 0 || (CurrentIndex + 1 >= _questions.Count && !HasMoreQuestions);

        /// <summary>True if the current question has had its wrong answers removed.</summary>
        public bool IsCurrentEliminated => _eliminated.ContainsKey(Current.Id);

        public bool IsEliminated(int optionIndex) =>
            _eliminated.TryGetValue(Current.Id, out var eliminated) && eliminated.Contains(optionIndex);

        /// <summary>True if 50/50 can be used on the current question right now (never once a card is picked).</summary>
        public bool CanEliminate =>
            !IsBusy && !IsFinished && !IsCurrentAnswered && !IsCurrentEliminated && FiftyFiftyRemaining > 0
            && CurrentPickReview == null && EliminatesFor(Current) >= 1;

        /// <summary>
        /// The latest partial review of the current multi-select question while it has picks but isn't scored; null
        /// otherwise. It says which picked cards are correct and carries their held-back outcomes.
        /// </summary>
        public AnswerReview CurrentPickReview =>
            !IsCurrentAnswered && _pickReviews.TryGetValue(Current.Id, out var review) ? review : null;

        /// <summary>The cards picked for the current question, in order: the round's list.</summary>
        public IReadOnlyList<int> CurrentPicks =>
            CurrentReview?.Picked ?? CurrentPickReview?.Picked ?? (IReadOnlyList<int>)Array.Empty<int>();

        public bool IsPicked(int optionIndex)
        {
            foreach (var pick in CurrentPicks)
            {
                if (pick == optionIndex)
                    return true;
            }
            return false;
        }

        /// <summary>How many more cards the current question takes before it is scored (0 once answered).</summary>
        public int PicksLeft => IsCurrentAnswered ? 0 : Math.Max(0, Current.PickCount - CurrentPicks.Count);

        /// <summary>
        /// True if the current question is answered correctly: every counted pick is a correct answer (a single
        /// answer: the one that counts is the correct one). False while unanswered.
        /// </summary>
        public bool IsCurrentCorrect { get; private set; }

        /// <summary>Lives left. The exam ends after the current question when this reaches 0.</summary>
        public int Lives { get; private set; } = MaxLives;

        public int CurrentIndex { get; private set; }
        public int Total => _questions.Count;
        public int Score { get; private set; }
        public Question Current => _questions[CurrentIndex];

        /// <summary>The option picked for the current question, or null if it hasn't been answered.</summary>
        public int? AnsweredIndex { get; private set; }

        /// <summary>The correct answer and feedback for the current question; null until it is answered.</summary>
        public AnswerReview CurrentReview { get; private set; }

        public bool IsCurrentAnswered => AnsweredIndex.HasValue;

        /// <summary>True once <see cref="MoveNext"/> has been called on the last question.</summary>
        public bool IsFinished { get; private set; }

        /// <summary>How many questions have been answered so far, including the current one.</summary>
        public int AnsweredCount => CurrentIndex + (IsCurrentAnswered ? 1 : 0);

        /// <summary>
        /// Answers the current question, or picks one card of a multi-select one: until the picks reach
        /// <see cref="Question.PickCount"/> the result is not scored (<see cref="AnswerResult.IsScored"/> false) and the
        /// question stays unanswered, with the pick in <see cref="CurrentPicks"/>. The round's list of picks always
        /// wins, so a pick whose response was lost still shows. If the request fails, nothing changes and the player
        /// can answer again.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">No such option.</exception>
        /// <exception cref="InvalidOperationException">Already answered or picked, eliminated, finished, or busy.</exception>
        /// <exception cref="FormatException">The round returned a review that doesn't fit the question.</exception>
        public async Task<AnswerResult> AnswerAsync(int optionIndex, CancellationToken cancellationToken = default)
        {
            var question = Current;
            if (optionIndex < 0 || optionIndex >= question.Answers.Count)
                throw new ArgumentOutOfRangeException(nameof(optionIndex));
            if (IsFinished)
                throw new InvalidOperationException("The exam is finished.");
            if (IsCurrentAnswered)
                throw new InvalidOperationException("The current question has already been answered.");
            if (IsPicked(optionIndex))
                throw new InvalidOperationException("That card has already been picked.");
            if (IsEliminated(optionIndex))
                throw new InvalidOperationException("That answer was eliminated by 50/50.");
            if (IsBusy)
                throw new InvalidOperationException("A request for the current question is still running.");

            AnswerReview review;
            IsBusy = true;
            try
            {
                review = await _round.SubmitAnswerAsync(question.Id, optionIndex, cancellationToken);
            }
            finally
            {
                IsBusy = false;
            }
            QuestionValidator.ValidateReview(question, review);

            // The round counts the streak and gives charges back; its numbers win.
            TakeCharges(review);
            if (!review.IsScored)
            {
                Pick(question, review);
                return new AnswerResult(review.IsCorrectAnswer(optionIndex), -1, optionIndex, isScored: false);
            }

            // Normally the pick; after a lost response, the answer the round recorded first. On a multi-select
            // question, the first counted pick.
            var answered = Counted(question, review, optionIndex);
            var isCorrect = Record(review, answered);
            return new AnswerResult(isCorrect, review.CorrectIndex, answered);
        }

        static int Counted(Question question, AnswerReview review, int sent) =>
            question.IsMultiSelect ? review.CountedPicks[0] : review.AnsweredIndex ?? sent;

        /// <summary>Takes over what the round recorded for the current question, without a pick of the player's.</summary>
        void CatchUp(Question question, AnswerReview review)
        {
            QuestionValidator.ValidateReview(question, review);
            TakeCharges(review);
            if (!review.IsScored)
            {
                Pick(question, review);
                return;
            }
            if (!question.IsMultiSelect && review.AnsweredIndex == null)
                throw new FormatException($"Question {question.Id}: the recorded answer names no answer.");
            Record(review, Counted(question, review, review.AnsweredIndex ?? -1));
        }

        /// <summary>Takes over the round's 50/50 and Reveal charges from a review, when it says them.</summary>
        void TakeCharges(AnswerReview review)
        {
            if (review.FiftyFiftyRemaining is int charges)
                FiftyFiftyRemaining = Math.Max(0, charges);
            if (review.RevealRemaining is int reveals)
                RevealRemaining = Math.Max(0, reveals);
        }

        /// <summary>Keeps a partial review of a multi-select question: its picks so far.</summary>
        void Pick(Question question, AnswerReview review)
        {
            _pickReviews[question.Id] = review;
            if (review.CorrectStreak is int streak)
                CorrectStreak = Math.Max(0, streak);
        }

        /// <summary>Makes the current question answered; true if the answer that counts is the correct one.</summary>
        bool Record(AnswerReview review, int answered)
        {
            _pickReviews.Remove(Current.Id);
            AnsweredIndex = answered;
            CurrentReview = review;
            if (review.CorrectStreak is int streak)
                CorrectStreak = Math.Max(0, streak);
            var isCorrect = Current.IsMultiSelect ? review.IsCorrect : review.IsCorrectAnswer(answered);
            IsCurrentCorrect = isCorrect;
            if (isCorrect)
                Score++;
            else
                Lives--;
            return isCorrect;
        }

        /// <summary>
        /// Puts a session that nothing has happened in yet where its round already is: what 50/50 removed from the
        /// current question and, if it was answered or picked, the review (a partial one for a multi-select question
        /// picked but not scored). The round is not asked, and the charges stay as they are (they are the round's,
        /// not this question's).
        /// </summary>
        /// <exception cref="InvalidOperationException">The session has been played.</exception>
        /// <exception cref="FormatException">The review or the removed answers don't fit the question.</exception>
        public void Restore(AnswerReview review, IReadOnlyList<int> eliminated, int? revealed = null)
        {
            if (IsBusy || IsCurrentAnswered || _eliminated.Count > 0 || _pickReviews.Count > 0 || _revealed.Count > 0
                || CurrentIndex > 0)
                throw new InvalidOperationException("Only a new session can be restored.");
            var question = Current;
            if (eliminated != null)
                QuestionValidator.ValidateEliminated(question, eliminated);
            if (revealed is int shown)
            {
                QuestionValidator.ValidateRevealed(question, shown, eliminated);
                _revealed[question.Id] = shown;
            }
            if (review != null)
            {
                QuestionValidator.ValidateReview(question, review);
                if (review.AnsweredIndex == null)
                    throw new FormatException($"Question {question.Id}: the recorded review doesn't say what was answered.");
            }

            if (eliminated != null)
                _eliminated[question.Id] = new HashSet<int>(eliminated);
            if (review == null)
                return;
            if (review.IsScored)
                Record(review, Counted(question, review, review.AnsweredIndex.Value));
            else
                Pick(question, review);
        }

        /// <summary>
        /// Removes wrong answers from the current question and uses up one charge. Returns false if 50/50
        /// can't be used now. The correct answer is never removed.
        /// </summary>
        /// <exception cref="FormatException">The round returned answers that don't fit the question.</exception>
        public async Task<bool> EliminateAsync(CancellationToken cancellationToken = default)
        {
            if (!CanEliminate)
                return false;

            var question = Current;
            FiftyFiftyResult result;
            AnswerReview recorded = null;
            IsBusy = true;
            try
            {
                result = await _round.EliminateAsync(question.Id, cancellationToken);
            }
            catch (AlreadyAnsweredException e) when (e.QuestionId == question.Id)
            {
                result = null;
                recorded = e.Recorded;
            }
            finally
            {
                IsBusy = false;
            }
            if (recorded != null)
            {
                // A pick or answer reached the round but its response was lost: show it instead of failing again.
                CatchUp(question, recorded);
                return false;
            }
            QuestionValidator.ValidateFiftyFifty(question, result);

            _eliminated[question.Id] = new HashSet<int>(result.Eliminated);
            // The round counts the charges; its number wins, so the two can't drift apart.
            FiftyFiftyRemaining = result.Remaining;
            return true;
        }

        /// <summary>
        /// Takes over the 50/50 charges left in a round that other sessions also use (see <see cref="BoardRun"/>).
        /// </summary>
        public void SyncFiftyFiftyCharges(int remaining) => FiftyFiftyRemaining = Math.Max(0, remaining);

        /// <summary>Takes over the Reveal charges left in a round that other sessions also use.</summary>
        public void SyncRevealCharges(int remaining) => RevealRemaining = Math.Max(0, remaining);

        /// <summary>
        /// Asks the round to show one correct answer of the current question (a card not picked yet on a multi-select
        /// question) and uses a Reveal charge. Returns false if a Reveal can't be used now, or if the question turned
        /// out to be answered already (its result then shows).
        /// </summary>
        /// <exception cref="FormatException">The round named an answer that doesn't fit the question.</exception>
        /// <exception cref="NoRevealChargesException">The round has no charge left; the count is then 0.</exception>
        public async Task<bool> RevealAsync(CancellationToken cancellationToken = default)
        {
            if (!CanReveal)
                return false;

            var question = Current;
            RevealResult result;
            AnswerReview recorded = null;
            IsBusy = true;
            try
            {
                result = await _round.RevealAsync(question.Id, cancellationToken);
            }
            catch (AlreadyAnsweredException e) when (e.QuestionId == question.Id)
            {
                result = null;
                recorded = e.Recorded;
            }
            catch (NoRevealChargesException)
            {
                // The round has none left (a lost response spent the last): stop offering it.
                RevealRemaining = 0;
                throw;
            }
            finally
            {
                IsBusy = false;
            }
            if (recorded != null)
            {
                CatchUp(question, recorded);
                return false;
            }
            QuestionValidator.ValidateReveal(question, result,
                _eliminated.TryGetValue(question.Id, out var eliminated) ? eliminated : null, CurrentPicks);

            _revealed[question.Id] = result.Index;
            RevealRemaining = result.Remaining;
            return true;
        }

        /// <summary>
        /// The current question's keywords as they may show now: every keyword once <see cref="IsRevealed"/> (and
        /// loaded), otherwise only the context ones, which never point at the answer. Empty until loaded.
        /// </summary>
        public QuestionHighlights ShownHighlights
        {
            get
            {
                var id = Current.Id;
                if (IsRevealed && _fullHighlights.TryGetValue(id, out var full))
                    return full;
                return _contextHighlights.TryGetValue(id, out var context) ? context : QuestionHighlights.Empty(id);
            }
        }

        /// <summary>True when the keywords due now (full once revealed, else context) haven't been loaded yet.</summary>
        public bool NeedsHighlights =>
            !(IsRevealed ? _fullHighlights : _contextHighlights).ContainsKey(Current.Id);

        /// <summary>
        /// Loads the current question's keywords that are due: the full list once <see cref="IsRevealed"/>, else the
        /// context ones. A full list that comes back for a context request (the round scored the question meanwhile,
        /// and in exploration the key may still be hidden) is never shown: the context then counts as none. Doesn't
        /// make the session busy, and a request already running isn't repeated.
        /// </summary>
        /// <returns>True when <see cref="ShownHighlights"/> may have changed.</returns>
        /// <exception cref="Exception">The round's failure; nothing is stored, so a later call tries again.</exception>
        public async Task<bool> LoadHighlightsAsync(CancellationToken cancellationToken = default)
        {
            var question = Current;
            var wantFull = IsRevealed;
            var store = wantFull ? _fullHighlights : _contextHighlights;
            if (store.ContainsKey(question.Id))
                return false;
            var key = (wantFull ? "full:" : "context:") + question.Id;
            if (!_highlightsLoading.Add(key))
                return false;

            QuestionHighlights result;
            try
            {
                result = await _round.GetHighlightsAsync(question.Id, cancellationToken);
            }
            finally
            {
                _highlightsLoading.Remove(key);
            }

            if (result == null || (result.QuestionId.Length > 0 && result.QuestionId != question.Id))
                result = QuestionHighlights.Empty(question.Id);
            if (result.Scope == HighlightScope.Full)
            {
                if (wantFull)
                    _fullHighlights[question.Id] = result;
                else
                    _contextHighlights[question.Id] = QuestionHighlights.Empty(question.Id);
            }
            else
            {
                // Context only, though the key was due (a round that serves no more): it still counts as the full list.
                _contextHighlights[question.Id] = result;
                if (wantFull)
                    _fullHighlights[question.Id] = result;
            }
            return true;
        }

        /// <summary>Advances to the next question. Returns false when the exam is over.</summary>
        /// <exception cref="InvalidOperationException">Unanswered, busy, or <see cref="NeedsMore"/> (load first).</exception>
        public bool MoveNext()
        {
            if (!IsCurrentAnswered)
                throw new InvalidOperationException("The current question has not been answered.");
            if (IsBusy)
                throw new InvalidOperationException("A request is still running.");
            if (NeedsMore)
                throw new InvalidOperationException("The loaded questions are used up; call LoadMoreAsync first.");
            if (IsLastQuestion)
            {
                IsFinished = true;
                return false;
            }

            CurrentIndex++;
            ResetCurrent();
            return true;
        }

        /// <summary>
        /// Loads the round's next questions after the loaded ones. Returns how many were added; 0 means the round
        /// has no more, and <see cref="MoveNext"/> then finishes the exam. If the request fails, nothing changes
        /// and it can be called again (the round returns the same batch).
        /// </summary>
        /// <exception cref="InvalidOperationException">Busy, finished, or out of lives.</exception>
        /// <exception cref="FormatException">The round returned a question that doesn't fit.</exception>
        public async Task<int> LoadMoreAsync(CancellationToken cancellationToken = default)
        {
            if (IsBusy)
                throw new InvalidOperationException("A request is still running.");
            if (IsFinished || Lives <= 0)
                throw new InvalidOperationException("The exam is over.");
            if (_exhausted)
                return 0;

            IReadOnlyList<Question> fetched;
            IsBusy = true;
            try
            {
                fetched = await _round.FetchMoreAsync(cancellationToken);
            }
            finally
            {
                IsBusy = false;
            }

            var added = new List<Question>();
            foreach (var question in fetched ?? Array.Empty<Question>())
            {
                QuestionValidator.ValidateQuestion(question);
                // The round never repeats a question; skip one anyway rather than show it twice.
                if (IndexOf(question.Id) < 0 && added.TrueForAll(q => q.Id != question.Id))
                    added.Add(question);
            }
            _questions.AddRange(added);
            if (added.Count == 0)
                _exhausted = true;
            return added.Count;
        }

        /// <summary>
        /// Where a question is in play order, or -1 if it isn't in this exam. Questions before
        /// <see cref="CurrentIndex"/> have been answered.
        /// </summary>
        public int IndexOf(string questionId) => _questions.FindIndex(q => q.Id == questionId);

        /// <summary>True if <see cref="PlayNowAsync"/> can run now.</summary>
        public bool CanPlayNow => !IsBusy && !IsFinished && Lives > 0;

        /// <summary>
        /// Makes a question, such as a search result, the current one. A question not yet in the exam is first
        /// added to the round and then counts towards the total. If the current question is unanswered, it is
        /// shown again right after; nothing about it is lost. If the request fails, nothing changes.
        /// </summary>
        /// <exception cref="InvalidOperationException">Finished, out of lives, or busy (see <see cref="CanPlayNow"/>).</exception>
        /// <exception cref="FormatException">The round returned a question that doesn't fit.</exception>
        public async Task<PlayNowOutcome> PlayNowAsync(string questionId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(questionId))
                throw new ArgumentException("No question id.", nameof(questionId));
            if (!CanPlayNow)
                throw new InvalidOperationException(IsBusy ? "A request is still running." : "The exam is over.");

            var index = IndexOf(questionId);
            // Already on screen: nothing to do.
            if (index == CurrentIndex)
                return PlayNowOutcome.AlreadyCurrent;
            // Everything before the current question has been answered.
            if (index >= 0 && index < CurrentIndex)
                return PlayNowOutcome.AlreadyAnswered;

            Question question;
            if (index >= 0)
            {
                question = _questions[index];
                _questions.RemoveAt(index);
            }
            else
            {
                IsBusy = true;
                try
                {
                    question = await _round.AddQuestionAsync(questionId, cancellationToken);
                }
                finally
                {
                    IsBusy = false;
                }
                QuestionValidator.ValidateQuestion(question);
                if (question.Id != questionId)
                    throw new FormatException($"Question {questionId}: the round added question {question.Id} instead.");
            }

            // An answered current question stays where it is; an unanswered one moves up behind the new one.
            if (IsCurrentAnswered)
                CurrentIndex++;
            _questions.Insert(CurrentIndex, question);
            ResetCurrent();
            return PlayNowOutcome.Moved;
        }

        void ResetCurrent()
        {
            AnsweredIndex = null;
            CurrentReview = null;
            IsCurrentCorrect = false;
        }
    }
}
