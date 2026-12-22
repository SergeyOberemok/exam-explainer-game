using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ExamCards.Exam
{
    /// <summary>
    /// A round that holds its own answer key, for the mock and tests. It follows the backend's round rules:
    /// one answer per question (asking again returns the recorded answer), 50/50 once per unanswered
    /// question within the round's charges, and a charge back for <see cref="ExamSession.StreakForCharge"/> correct
    /// answers in a row, up to <see cref="ExamSession.DefaultFiftyFiftyCharges"/> (or the starting count, if more).
    /// A multi-select question takes one pick per call: the pick that reaches its <see cref="Question.PickCount"/>
    /// scores it all or nothing and alone counts into the streak; later picks are recorded until every correct card
    /// is found, after which a new one is refused; the same pick again repeats its result; no 50/50 after a pick.
    /// Questions from <c>catalog</c> can be added to the round, and
    /// <c>more</c> supplies later batches, without anything the round already has.
    /// </summary>
    public sealed class LocalExamRound : IExamRound
    {
        readonly Dictionary<string, KeyedQuestion> _byId = new Dictionary<string, KeyedQuestion>();
        readonly Dictionary<string, int> _answers = new Dictionary<string, int>();
        readonly Dictionary<string, List<int>> _picks = new Dictionary<string, List<int>>();
        readonly Dictionary<string, IReadOnlyList<int>> _eliminated = new Dictionary<string, IReadOnlyList<int>>();
        readonly Dictionary<string, KeyedQuestion> _catalog = new Dictionary<string, KeyedQuestion>();
        readonly List<KeyedQuestion> _more;
        readonly int _batchSize;
        readonly Random _random;
        readonly int _maxCharges;
        readonly Action<string> _onLearned;
        readonly HashSet<string> _secrets;
        readonly HashSet<string> _secretsEarned = new HashSet<string>();
        readonly Dictionary<string, int> _revealed = new Dictionary<string, int>();
        int _chargesLeft;
        int _streak;
        int _revealsLeft;

        /// <returns>
        /// A board's secret crates as the backend draws them: <see cref="SecretCrates.CountFor"/> the board's size (or
        /// the questions' count), at random among the hardest <paramref name="questions"/>, ties at the cut-off included.
        /// </returns>
        public static IReadOnlyList<string> PickSecrets(IReadOnlyList<Question> questions, int boardSize = 0,
            Random random = null)
        {
            questions ??= Array.Empty<Question>();
            var wanted = Math.Min(questions.Count, SecretCrates.CountFor(boardSize > 0 ? boardSize : questions.Count));
            if (wanted == 0)
                return Array.Empty<string>();
            var ranked = questions.OrderByDescending(q => q.Difficulty).ToList();
            var cutoff = ranked[wanted - 1].Difficulty;
            random ??= new Random();
            return ranked.Where(q => q.Difficulty >= cutoff)
                .OrderBy(_ => random.Next())
                .Take(wanted)
                .Select(q => q.Id)
                .ToList();
        }

        /// <param name="catalog">Questions that <see cref="AddQuestionAsync"/> may add; none if null.</param>
        /// <param name="more">Questions <see cref="FetchMoreAsync"/> hands out, in order; none if null.</param>
        /// <param name="batchSize">How many questions one <see cref="FetchMoreAsync"/> returns at most.</param>
        /// <param name="onLearned">
        /// Called with a question's id when its scored answer is correct, as the backend marks it learned.
        /// </param>
        /// <param name="secrets">The round's secret crates (question ids); none if null.</param>
        /// <param name="revealCharges">The Reveal charges the round starts with (0 for a new round).</param>
        /// <param name="campaign">
        /// The campaign the round plays, with all its texts: the round shows each once its act is finished, an act
        /// being the questions whose main problem is its station. None if null.
        /// </param>
        /// <exception cref="FormatException">A question or its review is inconsistent, or an id repeats.</exception>
        public LocalExamRound(IReadOnlyList<KeyedQuestion> questions, Random random = null,
            int fiftyFiftyCharges = ExamSession.DefaultFiftyFiftyCharges, IEnumerable<KeyedQuestion> catalog = null,
            IEnumerable<KeyedQuestion> more = null, int batchSize = 10, Action<string> onLearned = null,
            IEnumerable<string> secrets = null, int revealCharges = 0, Campaign campaign = null)
        {
            _campaign = campaign;
            _onLearned = onLearned;
            if (revealCharges < 0)
                throw new ArgumentOutOfRangeException(nameof(revealCharges));
            _secrets = new HashSet<string>(secrets ?? Enumerable.Empty<string>());
            RevealCharges = _revealsLeft = revealCharges;
            if (questions == null)
                throw new ArgumentNullException(nameof(questions));
            if (fiftyFiftyCharges < 0)
                throw new ArgumentOutOfRangeException(nameof(fiftyFiftyCharges));
            if (batchSize < 1)
                throw new ArgumentOutOfRangeException(nameof(batchSize));

            foreach (var keyed in questions)
            {
                Validate(keyed);
                if (!_byId.TryAdd(keyed.Question.Id, keyed))
                    throw new FormatException($"Question {keyed.Question.Id}: listed more than once.");
            }

            foreach (var keyed in catalog ?? Enumerable.Empty<KeyedQuestion>())
            {
                Validate(keyed);
                _catalog[keyed.Question.Id] = keyed;
            }

            _more = new List<KeyedQuestion>();
            foreach (var keyed in more ?? Enumerable.Empty<KeyedQuestion>())
            {
                Validate(keyed);
                _more.Add(keyed);
            }
            _batchSize = batchSize;

            Questions = questions.Select(keyed => keyed.Question).ToList();
            FiftyFiftyCharges = fiftyFiftyCharges;
            _chargesLeft = fiftyFiftyCharges;
            _maxCharges = Math.Max(fiftyFiftyCharges, ExamSession.DefaultFiftyFiftyCharges);
            _random = random ?? new Random();
        }

        public IReadOnlyList<Question> Questions { get; }
        public int FiftyFiftyCharges { get; }
        public bool HasMore => _more.Any(keyed => !_byId.ContainsKey(keyed.Question.Id));
        public IReadOnlyCollection<string> SecretIds => _secrets;
        public int RevealCharges { get; }

        readonly Campaign _campaign;

        // Added by their id: they count in their act, but say nothing about how far the round has come.
        readonly HashSet<string> _added = new HashSet<string>();

        /// <summary>The campaign as the backend would show it now: no text before the answers that earn it.</summary>
        public Campaign Campaign =>
            CampaignOver(_byId.Values.Concat(_more.Where(keyed => !_byId.ContainsKey(keyed.Question.Id))).ToList());

        /// <summary>Like the backend's <c>?board=</c>: the round's first questions alone decide what is finished.</summary>
        public Task<Campaign> LoadCampaignAsync(int boardSize, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Nothing is ever removed, so the values are in the order the questions joined the round.
            return Task.FromResult(boardSize > 0 ? CampaignOver(_byId.Values.Take(boardSize).ToList()) : Campaign);
        }

        /// <param name="questions">The questions that decide what is finished, those still to be served included.</param>
        Campaign CampaignOver(IReadOnlyList<KeyedQuestion> questions)
        {
            if (_campaign == null)
                return null;
            var held = _campaign.Acts
                .Select(act => questions.Where(keyed => keyed.Question.MainProblem?.Key == act.Station).ToList()).ToList();
            // An act after the last one the board reaches is never finished; one it skips on the way is.
            var last = held.FindLastIndex(act => act.Any(keyed => !_added.Contains(keyed.Question.Id)));
            var open = true;
            var acts = new List<CampaignAct>();
            for (var i = 0; i < held.Count; i++)
            {
                var act = _campaign.Acts[i];
                var finished = i <= last && held[i].All(keyed => _answers.ContainsKey(keyed.Question.Id));
                acts.Add(new CampaignAct(act.Station, act.Title, open ? act.Intro : null, finished,
                    finished ? act.Outro : null, finished ? act.Bridge : null));
                open = finished;
            }
            var done = questions.Count > 0 && questions.All(keyed => _answers.ContainsKey(keyed.Question.Id));
            return new Campaign(_campaign.Key, _campaign.Title, _campaign.Goal, _campaign.Opening,
                _campaign.MeterName, _campaign.MeterLevels, acts, done, done ? _campaign.Good : null,
                done ? _campaign.Mixed : null, done ? _campaign.Bad : null);
        }

        /// <summary>
        /// Like the backend: one correct answer not picked yet (nor removed by 50/50), once per question not scored yet,
        /// within the round's Reveal charges; asking again repeats it. Refused once the question is scored.
        /// </summary>
        public Task<RevealResult> RevealAsync(string questionId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var keyed = Find(questionId);
            if (_revealed.TryGetValue(questionId, out var already))
                return Task.FromResult(new RevealResult(already, _revealsLeft));
            if (_answers.TryGetValue(questionId, out var answered))
            {
                if (keyed.Question.IsMultiSelect)
                {
                    var picked = _picks[questionId];
                    throw new AlreadyAnsweredException(questionId, PickReview(keyed, picked, picked[picked.Count - 1]));
                }
                throw new AlreadyAnsweredException(questionId, Review(keyed, answered));
            }
            if (_revealsLeft <= 0)
                throw new NoRevealChargesException(questionId);

            _picks.TryGetValue(questionId, out var picks);
            _eliminated.TryGetValue(questionId, out var eliminated);
            var candidates = keyed.Review.CorrectIndices
                .Where(i => (picks == null || !picks.Contains(i)) && (eliminated == null || !eliminated.Contains(i)))
                .ToList();
            if (candidates.Count == 0)
                throw new InvalidOperationException($"Question {questionId} has no correct answer left to reveal.");

            var index = candidates[_random.Next(candidates.Count)];
            _revealed[questionId] = index;
            _revealsLeft--;
            return Task.FromResult(new RevealResult(index, _revealsLeft));
        }

        public Task<AnswerReview> SubmitAnswerAsync(string questionId, int answerIndex, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var keyed = Find(questionId);
            if (keyed.Question.IsMultiSelect)
                return Task.FromResult(SubmitPick(keyed, questionId, answerIndex));
            if (_answers.TryGetValue(questionId, out var previous))
            {
                // Like the backend: the recorded answer counts, also when another one is sent later.
                return Task.FromResult(Review(keyed, previous));
            }
            if (answerIndex < 0 || answerIndex >= keyed.Question.Answers.Count)
                throw new ArgumentOutOfRangeException(nameof(answerIndex));
            if (_eliminated.TryGetValue(questionId, out var eliminated) && eliminated.Contains(answerIndex))
                throw new InvalidOperationException("That answer was eliminated by 50/50.");

            _answers[questionId] = answerIndex;
            Count(questionId, keyed.Review.IsCorrectAnswer(answerIndex));
            return Task.FromResult(Review(keyed, answerIndex));
        }

        AnswerReview SubmitPick(KeyedQuestion keyed, string questionId, int answerIndex)
        {
            if (!_picks.TryGetValue(questionId, out var picks))
                picks = new List<int>();
            // The same card again is a retry after a lost response: its result as the round stands.
            if (picks.Contains(answerIndex))
                return PickReview(keyed, picks, answerIndex);
            if (keyed.Review.CorrectIndices.All(picks.Contains))
                throw new InvalidOperationException($"Question {questionId} has already been answered.");
            if (answerIndex < 0 || answerIndex >= keyed.Question.Answers.Count)
                throw new ArgumentOutOfRangeException(nameof(answerIndex));
            if (_eliminated.TryGetValue(questionId, out var eliminated) && eliminated.Contains(answerIndex))
                throw new InvalidOperationException("That answer was eliminated by 50/50.");

            picks.Add(answerIndex);
            _picks[questionId] = picks;
            if (picks.Count == keyed.Question.PickCount)
            {
                _answers[questionId] = picks[0];
                Count(questionId, PickReview(keyed, picks, answerIndex).IsCorrect);
            }
            return PickReview(keyed, picks, answerIndex);
        }

        AnswerReview PickReview(KeyedQuestion keyed, List<int> picks, int answerIndex)
        {
            var review = keyed.ReviewForPicks(picks.ToArray(), answerIndex);
            return WithRound(review, keyed.Question.Id);
        }

        /// <summary>The review with the round's charges, streak and Reveal fields as they are now.</summary>
        AnswerReview WithRound(AnswerReview review, string questionId)
        {
            review.FiftyFiftyRemaining = _chargesLeft;
            review.CorrectStreak = _streak;
            review.RevealRemaining = _revealsLeft;
            review.SkillEarned = _secretsEarned.Contains(questionId);
            return review;
        }

        /// <summary>
        /// Counts a newly recorded answer into the streak, which a wrong one restarts; a correct one is learned and,
        /// on a secret crate, earns a Reveal charge. After a Reveal on the question none of that happens.
        /// </summary>
        void Count(string questionId, bool correct)
        {
            if (_revealed.ContainsKey(questionId))
                return;
            if (correct)
            {
                _onLearned?.Invoke(questionId);
                if (_secrets.Contains(questionId) && _secretsEarned.Add(questionId))
                    _revealsLeft++;
            }
            _streak = correct ? _streak + 1 : 0;
            if (_streak < ExamSession.StreakForCharge)
                return;
            // With the charges full the streak starts over all the same: nothing is saved up.
            _streak = 0;
            _chargesLeft = Math.Min(_maxCharges, _chargesLeft + 1);
        }

        /// <summary>The answer's review with the round's charges and streak as they are now.</summary>
        AnswerReview Review(KeyedQuestion keyed, int answerIndex)
        {
            return WithRound(keyed.ReviewFor(answerIndex), keyed.Question.Id);
        }

        public Task<FiftyFiftyResult> EliminateAsync(string questionId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var keyed = Find(questionId);
            if (_eliminated.TryGetValue(questionId, out var already))
                return Task.FromResult(new FiftyFiftyResult(already, _chargesLeft));
            // Like the backend: refused once a pick or answer is recorded, which is handed back.
            if (_picks.TryGetValue(questionId, out var picks))
                throw new AlreadyAnsweredException(questionId, PickReview(keyed, picks, picks[picks.Count - 1]));
            if (_answers.TryGetValue(questionId, out var answered))
                throw new AlreadyAnsweredException(questionId, Review(keyed, answered));
            if (_chargesLeft <= 0)
                throw new InvalidOperationException("No 50/50 charges left.");

            var wrong = Enumerable.Range(0, keyed.Question.Answers.Count)
                .Where(i => !keyed.Review.IsCorrectAnswer(i))
                .ToList();
            var removes = ExamSession.EliminatesFor(keyed.Question);
            if (removes < 1 || wrong.Count < removes)
                throw new InvalidOperationException($"Question {questionId} has too few answers for 50/50.");

            var picked = new List<int>();
            for (var n = 0; n < removes; n++)
            {
                var pick = _random.Next(wrong.Count);
                picked.Add(wrong[pick]);
                wrong.RemoveAt(pick);
            }
            picked.Sort();

            _eliminated[questionId] = picked;
            _chargesLeft--;
            return Task.FromResult(new FiftyFiftyResult(picked, _chargesLeft));
        }

        public Task<Question> AddQuestionAsync(string questionId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (questionId != null && _byId.TryGetValue(questionId, out var existing))
                return Task.FromResult(existing.Question);
            if (questionId == null || !_catalog.TryGetValue(questionId, out var keyed))
                throw new ArgumentException($"Question {questionId} was not found.", nameof(questionId));

            _byId.Add(questionId, keyed);
            _added.Add(questionId);
            return Task.FromResult(keyed.Question);
        }

        public Task<IReadOnlyList<Question>> FetchMoreAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = _more.Where(keyed => !_byId.ContainsKey(keyed.Question.Id)).Take(_batchSize).ToList();
            foreach (var keyed in batch)
                _byId.Add(keyed.Question.Id, keyed);
            return Task.FromResult<IReadOnlyList<Question>>(batch.Select(keyed => keyed.Question).ToList());
        }

        /// <exception cref="FormatException">The question or its key is inconsistent.</exception>
        static void Validate(KeyedQuestion keyed)
        {
            QuestionValidator.ValidateQuestion(keyed?.Question);
            var question = keyed.Question;
            if (!question.IsMultiSelect || keyed.Review == null)
            {
                QuestionValidator.ValidateReview(question, keyed.Review);
                return;
            }
            // A multi-select key is checked as the review its correct picks would bring.
            var correct = keyed.Review.CorrectIndices;
            if (correct.Count != question.PickCount)
                throw new FormatException($"Question {question.Id}: {correct.Count} correct answers for a question that takes {question.PickCount}.");
            QuestionValidator.ValidateReview(question, keyed.ReviewForPicks(correct, correct[correct.Count - 1]));
        }

        KeyedQuestion Find(string questionId) =>
            questionId != null && _byId.TryGetValue(questionId, out var keyed)
                ? keyed
                : throw new ArgumentException($"Question {questionId} is not in this round.", nameof(questionId));
    }
}
