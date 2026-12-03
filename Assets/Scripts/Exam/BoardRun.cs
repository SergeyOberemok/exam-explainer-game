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
    }

    /// <summary>
    /// Free practice over a board of questions from one round: any question can be opened in any order, there
    /// are no lives, and only the score is kept. Each question is played in its own <see cref="ExamSession"/>,
    /// kept for the run, so reopening it shows its review or what 50/50 removed. The 50/50 charges and the
    /// streak that earns them back are the round's, shared by all of them. A session from here is never moved on.
    /// </summary>
    public sealed class BoardRun
    {
        /// <summary>The most crates a board holds; the layout is tested up to this many.</summary>
        public const int MaxQuestions = 200;

        readonly IExamRound _round;
        readonly List<Question> _questions;
        readonly Dictionary<string, ExamSession> _sessions = new Dictionary<string, ExamSession>();

        BoardRun(IExamRound round, List<Question> questions, Exception loadError)
        {
            _round = round;
            _questions = questions;
            LoadError = loadError;
            FiftyFiftyRemaining = Math.Max(0, round.FiftyFiftyCharges);
        }

        /// <summary>The questions on the board, one per crate.</summary>
        public IReadOnlyList<Question> Questions => _questions;

        public int Count => _questions.Count;

        /// <summary>Why the board has fewer questions than asked for, when loading more failed; otherwise null.</summary>
        public Exception LoadError { get; }

        /// <summary>How many 50/50 uses are left in this run.</summary>
        public int FiftyFiftyRemaining { get; private set; }

        /// <summary>Correct answers in a row, over all questions of the run, towards the next 50/50 charge.</summary>
        public int CorrectStreak { get; private set; }

        /// <summary>True while a question is being added to the round.</summary>
        public bool IsBusy { get; private set; }

        /// <summary>How many of the board's questions have been answered.</summary>
        public int AnsweredCount => Enumerable.Range(0, Count).Count(i => StateOf(i) != CrateState.Unopened);

        /// <summary>How many of the board's questions have been answered correctly.</summary>
        public int Score => Enumerable.Range(0, Count).Count(i => StateOf(i) == CrateState.Right);

        /// <summary>The gold earned on this board: the <see cref="GoldReward"/> of each question answered correctly.</summary>
        public int Gold => Enumerable.Range(0, Count)
            .Where(i => StateOf(i) == CrateState.Right)
            .Sum(i => GoldReward.For(_questions[i]));

        public bool IsComplete => AnsweredCount == Count;

        /// <summary>
        /// Fills a board with up to <paramref name="target"/> questions (at most <see cref="MaxQuestions"/>): the
        /// round's first ones and then its next batches. If a later batch fails, the board has what was loaded and <see cref="LoadError"/> says why.
        /// </summary>
        /// <exception cref="NoQuestionsException">The round has no questions.</exception>
        /// <exception cref="FormatException">One of the round's first questions is inconsistent.</exception>
        public static async Task<BoardRun> LoadAsync(IExamRound round, int target,
            CancellationToken cancellationToken = default)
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
            try
            {
                while (questions.Count < target && round.HasMore)
                {
                    // A batch that brings nothing new means the round is used up.
                    if (Add(await round.FetchMoreAsync(cancellationToken), questions, ids) == 0)
                        break;
                }
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                loadError = e;
            }
            cancellationToken.ThrowIfCancellationRequested();

            if (questions.Count > target)
                questions.RemoveRange(target, questions.Count - target);
            return new BoardRun(round, questions, loadError);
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
            if (!_sessions.TryGetValue(_questions[index].Id, out var session) || !session.IsCurrentAnswered)
                return CrateState.Unopened;
            return session.AnsweredIndex == session.CurrentReview.CorrectIndex ? CrateState.Right : CrateState.Wrong;
        }

        /// <summary>True if a question, on the board or found by search, has been answered in this run.</summary>
        public bool IsAnswered(string questionId) =>
            questionId != null && _sessions.TryGetValue(questionId, out var session) && session.IsCurrentAnswered;

        /// <summary>True if a question, on the board or found by search, has been opened in this run.</summary>
        public bool Has(string questionId) => questionId != null && _sessions.ContainsKey(questionId);

        /// <summary>The session that plays a crate's question; the same one every time it is opened.</summary>
        public ExamSession Open(int index) => SessionFor(_questions[index]);

        /// <summary>
        /// Opens a question by id, such as a search result: its crate's session if it is on the board, otherwise
        /// it is added to the round and played off the board, where it doesn't count towards the board's score.
        /// If the request fails, nothing changes.
        /// </summary>
        /// <exception cref="InvalidOperationException">Busy.</exception>
        /// <exception cref="FormatException">The round returned a question that doesn't fit.</exception>
        public async Task<ExamSession> OpenQuestionAsync(string questionId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(questionId))
                throw new ArgumentException("No question id.", nameof(questionId));
            var index = IndexOf(questionId);
            if (index >= 0)
                return Open(index);
            if (_sessions.TryGetValue(questionId, out var existing))
                return SessionFor(existing.Current);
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
            return SessionFor(question);
        }

        ExamSession SessionFor(Question question)
        {
            if (!_sessions.TryGetValue(question.Id, out var session))
            {
                session = new ExamSession(new SingleQuestionRound(this, question));
                _sessions.Add(question.Id, session);
            }
            // Another question may have used a charge since this one was last open.
            session.SyncFiftyFiftyCharges(FiftyFiftyRemaining);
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
            public bool HasMore => false;

            public async Task<AnswerReview> SubmitAnswerAsync(string questionId, int answerIndex,
                CancellationToken cancellationToken = default)
            {
                var review = await _run._round.SubmitAnswerAsync(Own(questionId), answerIndex, cancellationToken);
                if (review?.FiftyFiftyRemaining is int charges)
                    _run.FiftyFiftyRemaining = Math.Max(0, charges);
                if (review?.CorrectStreak is int streak)
                    _run.CorrectStreak = Math.Max(0, streak);
                return review;
            }

            public async Task<FiftyFiftyResult> EliminateAsync(string questionId,
                CancellationToken cancellationToken = default)
            {
                var result = await _run._round.EliminateAsync(Own(questionId), cancellationToken);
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
