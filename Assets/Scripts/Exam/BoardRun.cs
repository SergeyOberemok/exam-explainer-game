using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ExamCards.Exam
{
    /// <summary>Where a crate's question stands.</summary>
    public enum CrateState
    {
        Unopened,
        Right,
        Wrong,

        /// <summary>A multi-select question with some cards picked, not scored yet.</summary>
        Picking,

        /// <summary>A crate of a story walk's later station: it opens once the current station is played.</summary>
        Sealed,
    }

    /// <summary>
    /// Free practice over a board of questions from one round: any question can be opened in any order, there
    /// are no lives, and only the score is kept. Each question is played in its own <see cref="ExamSession"/>,
    /// kept for the run, so reopening it shows its review or what 50/50 removed. The 50/50 charges and the
    /// streak that earns them back are the round's, shared by all of them. A session from here is never moved on.
    /// A <see cref="IsFreeflow"/> run is the freeflow game: it starts without crates, and each question the player
    /// opens (a search result) joins <see cref="Questions"/> and counts, until the player ends the game.
    /// </summary>
    public sealed partial class BoardRun
    {
        /// <summary>The most crates a board holds; the layout is tested up to this many.</summary>
        public const int MaxQuestions = 200;

        readonly IExamRound _round;
        readonly List<Question> _questions;
        readonly Dictionary<string, ExamSession> _sessions = new Dictionary<string, ExamSession>();

        // Questions a resumed round holds off the board and that nothing has happened to: opening one needs no request.
        readonly Dictionary<string, Question> _offBoard = new Dictionary<string, Question>();

        // Tries saved for questions the resumed round left out, kept so a later save doesn't lose them.
        readonly List<QuestionTries> _unrestored = new List<QuestionTries>();

        BoardRun(IExamRound round, List<Question> questions, Exception loadError, BoardMode mode,
            bool freeflow = false, bool story = false)
        {
            Mode = mode;
            Campaign = story && !freeflow ? round.Campaign : null;
            // The walk is over the crates as they stand; freeflow has none to walk.
            Walk = story && !freeflow ? StoryWalk.Build(questions, PlacesOf(questions, round)) : null;
            IsFreeflow = freeflow;
            _round = round;
            _questions = questions;
            _boardSize = questions.Count;
            LoadError = loadError;
            FiftyFiftyRemaining = Math.Max(0, round.FiftyFiftyCharges);
            RevealRemaining = Math.Max(0, round.RevealCharges);
            // Freeflow has no crates, so no secret ones.
            if (!freeflow)
                _secrets.UnionWith(round.SecretIds ?? Array.Empty<string>());
        }

        // The secret crates' question ids, and those whose earned skill was announced already.
        readonly HashSet<string> _secrets = new HashSet<string>();
        readonly HashSet<string> _announced = new HashSet<string>();

        /// <summary>How many Reveal charges are left in this run; secret crates earn them.</summary>
        public int RevealRemaining { get; private set; }

        /// <summary>True if a crate holds a secret skill: a correct answer on it earns a Reveal charge.</summary>
        public bool IsSecret(int index) => _secrets.Contains(_questions[index].Id);

        /// <summary>True if a secret crate's skill has been earned: it was answered correctly without a Reveal.</summary>
        public bool IsSkillEarned(int index) =>
            _sessions.TryGetValue(_questions[index].Id, out var session) && session.CurrentReview?.SkillEarned == true;

        /// <summary>
        /// True the first time it is asked about a question whose skill has been earned, so the game announces it once,
        /// however often the result is shown again. Skills earned before the run was resumed are never announced.
        /// </summary>
        public bool AnnounceSkill(string questionId) =>
            questionId != null && _sessions.TryGetValue(questionId, out var session)
            && session.CurrentReview?.SkillEarned == true && _announced.Add(questionId);

        /// <summary>How the board's questions are played.</summary>
        public BoardMode Mode { get; }

        /// <summary>
        /// The story walk the crates follow, station by station; null for a board whose crates are all open.
        /// </summary>
        public StoryWalk Walk { get; }

        public bool IsStory => Walk != null;

        // The last step announced as opened; -1 before the first.
        int _announcedStep = -1;

        /// <summary>
        /// True for a crate whose question is settled: answered (scored) and, in exploration, solved or given up, or
        /// withdrawn (<see cref="MarkWithdrawn"/>), since it can never be answered. A story walk's next station opens
        /// once each crate of the current one is.
        /// </summary>
        public bool IsCrateSettled(int index) =>
            _withdrawn.Contains(_questions[index].Id)
            || _sessions.TryGetValue(_questions[index].Id, out var session)
            && session.IsCurrentAnswered && !session.IsExploring;

        // Questions the round refused to play because they were withdrawn after they joined it.
        readonly HashSet<string> _withdrawn = new HashSet<string>();

        /// <summary>
        /// Notes that the round refused a question as withdrawn (422 <c>question_not_playable</c>): it can never be
        /// answered, so a story walk passes over its crate instead of keeping the later stations sealed. Not saved: a
        /// resumed walk passes it again on the next refused answer.
        /// </summary>
        public void MarkWithdrawn(string questionId)
        {
            if (!string.IsNullOrEmpty(questionId))
                _withdrawn.Add(questionId);
        }

        /// <summary>The story walk's station being played; -1 without a walk, <see cref="StoryWalk.StepCount"/> once all are played.</summary>
        public int CurrentStep => Walk?.CurrentStep(IsCrateSettled) ?? -1;

        /// <summary>The station being played, or null (no walk, or every station played).</summary>
        public WalkStep CurrentWalkStep
        {
            get
            {
                var step = CurrentStep;
                return step >= 0 && step < Walk.StepCount ? Walk.Steps[step] : null;
            }
        }

        /// <summary>
        /// Where a story walk stands, for the capability map: the current station (null once every one is played),
        /// the stations before it, and the count. Null without a walk.
        /// </summary>
        public StoryPlace StoryPlace
        {
            get
            {
                if (Walk == null)
                    return null;
                var step = CurrentStep;
                var walked = Walk.Steps.Take(step).Select(s => s.Station).Where(k => !string.IsNullOrEmpty(k))
                    .Distinct().ToArray();
                var current = CurrentWalkStep;
                return new StoryPlace(current?.Chapter, current?.Station, step, Walk.StepCount, walked);
            }
        }

        /// <summary>
        /// True for a crate that can't be opened yet: of a story walk's later station, or on a campaign neither the
        /// path's next crate nor one an answer has led to.
        /// </summary>
        public bool IsSealed(int index) =>
            Campaign != null ? IsSealedInCampaign(index) : Walk != null && Walk.IsSealed(index, CurrentStep);

        /// <summary>
        /// The station that has opened since this was last asked, once each: the first station when a walk starts,
        /// then each one the player's answers open. -1 when none has opened since. A resumed walk doesn't announce
        /// the station it was on.
        /// </summary>
        public int TakeOpenedStep()
        {
            var step = CurrentStep;
            if (Walk == null || step >= Walk.StepCount || step <= _announcedStep)
                return -1;
            _announcedStep = step;
            NoteMissingIntro(step);
            return step;
        }

        /// <summary>
        /// The freeflow game: no board; <see cref="Questions"/> are the questions opened so far, in the order
        /// opened, and the run is never complete (the player ends it).
        /// </summary>
        public bool IsFreeflow { get; }

        /// <summary>The questions on the board, one per crate; in freeflow, the questions played so far.</summary>
        public IReadOnlyList<Question> Questions => _questions;

        public int Count => _questions.Count;

        /// <summary>The id the run's round can be resumed by; null when it can't be.</summary>
        public string RoundId => (_round as IResumableRound)?.RoundId;

        /// <summary>Why the board has fewer questions than asked for, when loading more failed; otherwise null.</summary>
        public Exception LoadError { get; }

        /// <summary>How many 50/50 uses are left in this run.</summary>
        public int FiftyFiftyRemaining { get; private set; }

        /// <summary>Correct answers in a row, over all questions of the run, towards the next 50/50 charge.</summary>
        public int CorrectStreak { get; private set; }

        /// <summary>True while a question is being added to the round.</summary>
        public bool IsBusy { get; private set; }

        /// <summary>How many of the board's questions have been answered.</summary>
        public int AnsweredCount => _questions.Count(question => IsAnswered(question.Id));

        /// <summary>How many of the board's questions have been answered correctly.</summary>
        public int Score => _questions.Count(IsAnsweredCorrectly);

        /// <summary>The gold earned on this board: the <see cref="GoldReward"/> of each question answered correctly.</summary>
        public int Gold => _questions.Where(IsAnsweredCorrectly).Sum(GoldReward.For);

        // Not by StateOf: for a crate never opened that works out whether it is sealed, which walks the whole board.
        bool IsAnsweredCorrectly(Question question) =>
            _sessions.TryGetValue(question.Id, out var session) && session.IsCurrentAnswered && session.IsCurrentCorrect;

        /// <summary>Every crate is answered, so the score is final. Never in freeflow, which the player ends.</summary>
        public bool IsComplete => !IsFreeflow && AnsweredCount == Count;

        /// <summary>The board is over: every crate answered and, in exploration, none left to solve.</summary>
        public bool IsDone => IsComplete && !Enumerable.Range(0, Count).Any(IsUnsolved);

        /// <summary>
        /// Nothing is left half-played: a board is <see cref="IsDone"/>; a freeflow game, which never is, has no
        /// question it opened unanswered or unsolved. The capability map hides its capabilities until then.
        /// </summary>
        public bool IsSettled => IsFreeflow
            ? _questions.All(question => IsAnswered(question.Id) && !IsUnsolved(question.Id))
            : IsDone;

        /// <summary>
        /// Starts the freeflow game over a new round: nothing played yet, and every question opened joins
        /// <see cref="Questions"/>. The round should be empty; a question it starts with anyway (a backend that
        /// doesn't know empty rounds serves one) isn't played, so it doesn't count.
        /// </summary>
        public static BoardRun StartFreeflow(IExamRound round, BoardMode mode = BoardMode.Classic)
        {
            if (round == null)
                throw new ArgumentNullException(nameof(round));
            return new BoardRun(round, new List<Question>(), null, mode, freeflow: true);
        }

        /// <summary>True for a crate answered in exploration that is neither solved nor given up.</summary>
        public bool IsUnsolved(int index) => IsUnsolved(_questions[index].Id);

        /// <summary>True for a question, on the board or found by search, answered in exploration and neither solved nor given up.</summary>
        public bool IsUnsolved(string questionId) =>
            questionId != null && _sessions.TryGetValue(questionId, out var session) && session.IsExploring;

        /// <summary>The tries and give-ups to keep on the device, off the board too.</summary>
        public QuestionTries[] SavedTries() => _sessions
            .Where(pair => pair.Value.Tries.Count > 0 || pair.Value.HasGivenUp)
            .Select(pair => new QuestionTries
            {
                questionId = pair.Key,
                tries = pair.Value.Tries.ToArray(),
                gaveUp = pair.Value.HasGivenUp,
            })
            .Concat(_unrestored.Where(saved => !_sessions.ContainsKey(saved.questionId)))
            .ToArray();

        /// <summary>
        /// Fills a board with up to <paramref name="target"/> questions (at most <see cref="MaxQuestions"/>): the
        /// round's first ones and then its next batches. If a later batch fails, the board has what was loaded and <see cref="LoadError"/> says why.
        /// </summary>
        /// <exception cref="NoQuestionsException">The round has no questions.</exception>
        /// <exception cref="FormatException">One of the round's first questions is inconsistent.</exception>
        public static async Task<BoardRun> LoadAsync(IExamRound round, int target,
            CancellationToken cancellationToken = default, BoardMode mode = BoardMode.Classic, bool story = false)
        {
            if (round == null)
                throw new ArgumentNullException(nameof(round));
            if (target < 1)
                throw new ArgumentOutOfRangeException(nameof(target));
            target = Math.Min(target, MaxQuestions);

            var questions = new List<Question>();
            var ids = new HashSet<string>();
            Add(round.Questions, questions, ids);
            if (questions.Count == 0)
                throw new NoQuestionsException("The round has no questions.");

            Exception loadError = null;
            // A campaign cut short loses its last acts, so its missing batch is asked for once more.
            var retries = story && round.Campaign != null ? 1 : 0;
            while (questions.Count < target && round.HasMore)
            {
                try
                {
                    // A batch that brings nothing new means the round is used up.
                    if (Add(await round.FetchMoreAsync(cancellationToken), questions, ids) == 0)
                        break;
                }
                catch (Exception e) when (!(e is OperationCanceledException))
                {
                    if (retries-- > 0)
                        continue;
                    loadError = e;
                    break;
                }
            }
            cancellationToken.ThrowIfCancellationRequested();

            if (questions.Count > target)
                questions.RemoveRange(target, questions.Count - target);
            return new BoardRun(round, questions, loadError, mode, story: story);
        }

        /// <summary>
        /// The board of a resumed round: the crates <paramref name="boardIds"/> names, in that order, with what was
        /// answered or removed by 50/50 restored, off the board too. Ids the round no longer serves have no crate.
        /// A <paramref name="freeflow"/> game may have none: its questions are those ids, then the round's other
        /// questions that were played (answered, picked, 50/50 or tried), in the order added; the rest wait off it.
        /// </summary>
        /// <exception cref="RoundNotFoundException">The round has none of the board's questions any more.</exception>
        /// <exception cref="FormatException">A question, review or 50/50 is inconsistent.</exception>
        public static BoardRun Restore(ResumedRound resumed, IReadOnlyList<string> boardIds,
            BoardMode mode = BoardMode.Classic, IReadOnlyList<QuestionTries> tries = null, bool freeflow = false,
            bool story = false, IReadOnlyList<string> settledOrder = null, IReadOnlyList<string> trail = null)
        {
            if (resumed == null)
                throw new ArgumentNullException(nameof(resumed));
            if (boardIds == null)
                throw new ArgumentNullException(nameof(boardIds));

            var byId = new Dictionary<string, Question>();
            foreach (var question in resumed.Round.Questions)
            {
                QuestionValidator.ValidateQuestion(question);
                byId[question.Id] = question;
            }
            var board = new List<Question>();
            var onBoard = new HashSet<string>();
            foreach (var id in freeflow ? boardIds : boardIds.Take(MaxQuestions))
            {
                if (byId.TryGetValue(id, out var question) && onBoard.Add(id))
                    board.Add(question);
            }
            if (freeflow)
            {
                // A question played but missing from the save (it was closed before saving) still counts; one the
                // round holds that nothing happened to (added but never opened, or served by an older backend)
                // doesn't, and stays off the game until opened.
                var tried = new HashSet<string>((tries ?? Array.Empty<QuestionTries>())
                    .Where(saved => !string.IsNullOrEmpty(saved?.questionId)).Select(saved => saved.questionId));
                foreach (var question in resumed.Round.Questions)
                {
                    var played = resumed.Reviews.ContainsKey(question.Id) || resumed.Picks.ContainsKey(question.Id)
                        || resumed.Eliminated.ContainsKey(question.Id) || tried.Contains(question.Id);
                    if (played && onBoard.Add(question.Id))
                        board.Add(question);
                }
            }
            else if (board.Count == 0)
                throw new RoundNotFoundException("None of the saved board's questions are left in its round.");

            var run = new BoardRun(resumed.Round, board, null, mode, freeflow, story)
            {
                CorrectStreak = resumed.CorrectStreak,
            };
            foreach (var question in byId.Values)
            {
                if (!resumed.Reviews.TryGetValue(question.Id, out var review))
                    resumed.Picks.TryGetValue(question.Id, out review);
                resumed.Eliminated.TryGetValue(question.Id, out var eliminated);
                int? revealed = resumed.Revealed.TryGetValue(question.Id, out var shown) ? shown : (int?)null;
                if (review != null || eliminated != null || revealed != null)
                    run.SessionFor(question).Restore(review, eliminated, revealed);
                else if (!onBoard.Contains(question.Id))
                    run._offBoard[question.Id] = question;
                // Earned before the game was closed: announced then.
                if (review?.SkillEarned == true)
                    run._announced.Add(question.Id);
            }
            foreach (var saved in tries ?? Array.Empty<QuestionTries>())
            {
                if (string.IsNullOrEmpty(saved?.questionId))
                    continue;
                if (run._sessions.TryGetValue(saved.questionId, out var session))
                    session.RestoreTries(saved.tries, saved.gaveUp);
                else if (!byId.ContainsKey(saved.questionId))
                    run._unrestored.Add(saved);
            }
            // Questions the round left out this time still have their place in it.
            run._boardSize = Math.Max(board.Count, boardIds.Distinct().Take(MaxQuestions).Count());
            run.RestoreCampaign(settledOrder, trail);
            // The station the board was on was announced before it was closed.
            if (run.Walk != null)
                run._announcedStep = run.CurrentStep;
            return run;
        }

        /// <summary>Adds a batch's new questions; a batch with an inconsistent question adds none of them.</summary>
        static int Add(IReadOnlyList<Question> batch, List<Question> questions, HashSet<string> ids)
        {
            batch ??= Array.Empty<Question>();
            foreach (var question in batch)
                QuestionValidator.ValidateQuestion(question);

            var added = 0;
            foreach (var question in batch)
            {
                if (!ids.Add(question.Id))
                    continue;
                questions.Add(question);
                added++;
            }
            return added;
        }

        /// <summary>The board position of a question, or -1 if it isn't on the board.</summary>
        public int IndexOf(string questionId) => _questions.FindIndex(q => q.Id == questionId);

        public CrateState StateOf(int index)
        {
            if (!_sessions.TryGetValue(_questions[index].Id, out var session))
                return IsSealed(index) ? CrateState.Sealed : CrateState.Unopened;
            if (!session.IsCurrentAnswered)
                return session.CurrentPicks.Count > 0 ? CrateState.Picking : CrateState.Unopened;
            return session.IsCurrentCorrect ? CrateState.Right : CrateState.Wrong;
        }

        /// <summary>True if a question, on the board or found by search, has been answered in this run.</summary>
        public bool IsAnswered(string questionId) =>
            questionId != null && _sessions.TryGetValue(questionId, out var session) && session.IsCurrentAnswered;

        /// <summary>True if a question, on the board or found by search, has been opened in this run.</summary>
        public bool Has(string questionId) => questionId != null && _sessions.ContainsKey(questionId);

        /// <summary>The session that plays a crate's question; the same one every time it is opened.</summary>
        /// <exception cref="InvalidOperationException">The crate is sealed (<see cref="IsSealed"/>).</exception>
        public ExamSession Open(int index)
        {
            // A crate opened before is never sealed again, but one of a later station can't be opened yet.
            if (!_sessions.ContainsKey(_questions[index].Id) && IsSealed(index))
                throw new InvalidOperationException($"Crate {index} is sealed.");
            return SessionFor(_questions[index]);
        }

        /// <summary>
        /// Opens a question by id, such as a search result: its crate's session if it is on the board, otherwise
        /// it is added to the round and played off the board, where it doesn't count towards the board's score.
        /// In freeflow it joins <see cref="Questions"/> instead, and counts. If the request fails, nothing changes.
        /// </summary>
        /// <exception cref="InvalidOperationException">Busy.</exception>
        /// <exception cref="FormatException">The round returned a question that doesn't fit.</exception>
        public async Task<ExamSession> OpenQuestionAsync(string questionId, CancellationToken cancellationToken = default)
        {
            if (TryOpen(questionId, out var known))
                return known;
            await AddQuestionAsync(questionId, cancellationToken);
            TryOpen(questionId, out var session);
            return session;
        }

        /// <summary>
        /// Adds a question (a search result) to the round without opening it: it is held off the board, and
        /// <see cref="TryOpen"/> then opens it without a request. In freeflow it joins <see cref="Questions"/> only
        /// once opened, so a question the player turned away from while it was being added doesn't count as played.
        /// Does nothing for a question the run already has. If the request fails, nothing changes.
        /// </summary>
        /// <exception cref="InvalidOperationException">Busy.</exception>
        /// <exception cref="FormatException">The round returned a question that doesn't fit.</exception>
        public async Task AddQuestionAsync(string questionId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(questionId))
                throw new ArgumentException("No question id.", nameof(questionId));
            if (IndexOf(questionId) >= 0 || _sessions.ContainsKey(questionId) || _offBoard.ContainsKey(questionId))
                return;
            if (IsBusy)
                throw new InvalidOperationException("A request is still running.");

            Question question;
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
            _offBoard[question.Id] = question;
        }

        /// <summary>
        /// Opens a question the run already has, on the board or off it, without a request.
        /// </summary>
        /// <returns>False when the run doesn't have it: see <see cref="OpenQuestionAsync"/>.</returns>
        public bool TryOpen(string questionId, out ExamSession session)
        {
            session = null;
            if (string.IsNullOrEmpty(questionId))
                return false;
            var index = IndexOf(questionId);
            if (index >= 0)
            {
                // A sealed crate opens only once its station does.
                if (!_sessions.ContainsKey(questionId) && IsSealed(index))
                    return false;
                session = Open(index);
            }
            else if (_sessions.TryGetValue(questionId, out var existing))
                session = SessionFor(existing.Current);
            else if (_offBoard.TryGetValue(questionId, out var question))
            {
                // On a board it stays off it; in freeflow, opening it is what joins the game.
                if (IsFreeflow)
                {
                    _offBoard.Remove(questionId);
                    _questions.Add(question);
                }
                session = SessionFor(question);
            }
            return session != null;
        }

        ExamSession SessionFor(Question question)
        {
            if (!_sessions.TryGetValue(question.Id, out var session))
            {
                session = new ExamSession(new SingleQuestionRound(this, question), Mode);
                _sessions.Add(question.Id, session);
            }
            // Another question may have used a charge since this one was last open.
            session.SyncFiftyFiftyCharges(FiftyFiftyRemaining);
            session.SyncRevealCharges(RevealRemaining);
            return session;
        }

        /// <summary>The run's round as one question's session sees it: that question only, with the run's charges.</summary>
        sealed class SingleQuestionRound : IExamRound
        {
            readonly BoardRun _run;
            readonly Question _question;

            public SingleQuestionRound(BoardRun run, Question question)
            {
                _run = run;
                _question = question;
                Questions = new[] { question };
            }

            public IReadOnlyList<Question> Questions { get; }
            public int FiftyFiftyCharges => _run.FiftyFiftyRemaining;
            public int RevealCharges => _run.RevealRemaining;
            public bool HasMore => false;

            public async Task<AnswerReview> SubmitAnswerAsync(string questionId, int answerIndex,
                CancellationToken cancellationToken = default)
            {
                var review = await _run._round.SubmitAnswerAsync(Own(questionId), answerIndex, cancellationToken);
                TakeCounters(review);
                return review;
            }

            public async Task<RevealResult> RevealAsync(string questionId, CancellationToken cancellationToken = default)
            {
                RevealResult result;
                try
                {
                    result = await _run._round.RevealAsync(Own(questionId), cancellationToken);
                }
                catch (AlreadyAnsweredException e)
                {
                    TakeCounters(e.Recorded);
                    throw;
                }
                catch (NoRevealChargesException)
                {
                    _run.RevealRemaining = 0;
                    throw;
                }
                if (result != null)
                    _run.RevealRemaining = result.Remaining;
                return result;
            }

            /// <summary>The run takes over the round's charges and streak from a review.</summary>
            void TakeCounters(AnswerReview review)
            {
                if (review?.FiftyFiftyRemaining is int charges)
                    _run.FiftyFiftyRemaining = Math.Max(0, charges);
                if (review?.CorrectStreak is int streak)
                    _run.CorrectStreak = Math.Max(0, streak);
                if (review?.RevealRemaining is int reveals)
                    _run.RevealRemaining = Math.Max(0, reveals);
            }

            public async Task<FiftyFiftyResult> EliminateAsync(string questionId,
                CancellationToken cancellationToken = default)
            {
                FiftyFiftyResult result;
                try
                {
                    result = await _run._round.EliminateAsync(Own(questionId), cancellationToken);
                }
                catch (AlreadyAnsweredException e)
                {
                    // The session catches up with what the round recorded; so does the run.
                    TakeCounters(e.Recorded);
                    throw;
                }
                if (result != null)
                    _run.FiftyFiftyRemaining = Math.Max(0, result.Remaining);
                return result;
            }

            public Task<Question> AddQuestionAsync(string questionId, CancellationToken cancellationToken = default) =>
                throw new NotSupportedException("A crate plays one question; use BoardRun.OpenQuestionAsync.");

            public Task<IReadOnlyList<Question>> FetchMoreAsync(CancellationToken cancellationToken = default) =>
                Task.FromResult<IReadOnlyList<Question>>(Array.Empty<Question>());

            string Own(string questionId) => questionId == _question.Id
                ? questionId
                : throw new ArgumentException($"Question {questionId} is not this crate's.", nameof(questionId));
        }
    }
}
