using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ExamCards.Exam.Api
{
    /// <summary>A round held by the backend: answers and 50/50 are decided there, since only it has the key.</summary>
    sealed class ApiExamRound : IResumableRound
    {
        readonly GameApiClient _client;
        readonly string _roundPath;
        readonly int _batchSize;

        // Batch 0 is the start. A failed request leaves the index alone, so a retry asks for the same batch again
        // and the backend returns it, rather than handing out (and so skipping) another one.
        int _nextBatch;

        /// <param name="nextBatch">The first batch to ask for: 1 for a new round, more for a resumed one.</param>
        /// <param name="secretIds">The round's secret crates; none if null.</param>
        /// <param name="revealCharges">The Reveal charges the round holds (0 for a new round).</param>
        public ApiExamRound(GameApiClient client, string roundId, IReadOnlyList<Question> questions,
            int fiftyFiftyCharges, int batchSize, bool hasMore, int nextBatch = 1,
            IReadOnlyCollection<string> secretIds = null, int revealCharges = 0,
            IReadOnlyDictionary<string, WalkPlace> walk = null, Campaign campaign = null)
        {
            Campaign = campaign;
            _client = client;
            foreach (var pair in walk ?? new Dictionary<string, WalkPlace>())
                _walk[pair.Key] = pair.Value;
            SecretIds = secretIds ?? Array.Empty<string>();
            RevealCharges = Math.Max(0, revealCharges);
            _nextBatch = nextBatch;
            RoundId = roundId;
            _roundPath = ApiQuestionService.RoundPath(roundId);
            Questions = questions;
            FiftyFiftyCharges = fiftyFiftyCharges;
            _batchSize = batchSize;
            HasMore = hasMore;
        }

        public string RoundId { get; }
        public IReadOnlyList<Question> Questions { get; }
        public int FiftyFiftyCharges { get; }
        public bool HasMore { get; private set; }
        public IReadOnlyCollection<string> SecretIds { get; }
        public int RevealCharges { get; }

        // A route walk's places, the start's and each batch's.
        readonly Dictionary<string, WalkPlace> _walk = new Dictionary<string, WalkPlace>();

        public IReadOnlyDictionary<string, WalkPlace> Walk => _walk;

        public Campaign Campaign { get; private set; }

        public async Task<Campaign> LoadCampaignAsync(int boardSize, CancellationToken cancellationToken = default)
        {
            if (Campaign == null)
                return null;
            var dto = await _client.GetAsync<GameCampaignDto>($"{_roundPath}/campaign?board={boardSize}",
                cancellationToken);
            // A reply without a campaign changes nothing: the round has one.
            return Campaign = GameQuestionMapper.ToCampaign(dto) ?? Campaign;
        }

        public async Task<RevealResult> RevealAsync(string questionId, CancellationToken cancellationToken = default)
        {
            var request = new GameRevealRequestDto { question_id = questionId };
            GameRevealResultDto result;
            try
            {
                result = await _client.PostAsync<GameRevealResultDto>(_roundPath + "/reveal", request, true,
                    cancellationToken);
            }
            catch (ApiException e) when (e.Code == ApiErrorCodes.AlreadyAnswered)
            {
                // Scored meanwhile (a lost response): hand back what the round recorded, as the 50/50 does.
                var recorded = await _client.GetAsync<GameCardAnswerResultDto>(
                    _roundPath + "/answers/" + Uri.EscapeDataString(questionId), cancellationToken);
                throw new AlreadyAnsweredException(questionId, GameQuestionMapper.ToReview(recorded, questionId, null), e);
            }
            catch (ApiException e) when (e.Code == ApiErrorCodes.NoRevealCharges)
            {
                // The round's count is the one that counts: a Reveal whose response was lost spent the last charge.
                throw new NoRevealChargesException(questionId, e);
            }
            return GameQuestionMapper.ToReveal(result, questionId);
        }

        public async Task<AnswerReview> SubmitAnswerAsync(string questionId, int answerIndex,
            CancellationToken cancellationToken = default)
        {
            var request = new GameAnswerRequestDto { question_id = questionId, answer_index = answerIndex };
            GameCardAnswerResultDto result;
            try
            {
                result = await _client.PostAsync<GameCardAnswerResultDto>(_roundPath + "/answers", request, true,
                    cancellationToken);
            }
            catch (ApiException e) when (e.Code == ApiErrorCodes.AlreadyAnswered)
            {
                // An earlier answer reached the server but its response was lost: that answer counts. Read it, so the
                // question shows its result instead of refusing every other card.
                var recorded = await _client.GetAsync<GameCardAnswerResultDto>(
                    _roundPath + "/answers/" + Uri.EscapeDataString(questionId), cancellationToken);
                return GameQuestionMapper.ToReview(recorded, questionId, null);
            }
            return GameQuestionMapper.ToReview(result, questionId, answerIndex);
        }

        public async Task<FiftyFiftyResult> EliminateAsync(string questionId, CancellationToken cancellationToken = default)
        {
            var request = new GameFiftyFiftyRequestDto { question_id = questionId };
            GameFiftyFiftyResultDto result;
            try
            {
                result = await _client.PostAsync<GameFiftyFiftyResultDto>(_roundPath + "/fifty-fifty", request, true,
                    cancellationToken);
            }
            catch (ApiException e) when (e.Code == ApiErrorCodes.AlreadyAnswered)
            {
                // An answer or pick reached the server but its response was lost, so 50/50 is refused: hand back what
                // it recorded, so the question catches up instead of refusing every 50/50.
                var recorded = await _client.GetAsync<GameCardAnswerResultDto>(
                    _roundPath + "/answers/" + Uri.EscapeDataString(questionId), cancellationToken);
                throw new AlreadyAnsweredException(questionId, GameQuestionMapper.ToReview(recorded, questionId, null), e);
            }
            return GameQuestionMapper.ToFiftyFifty(result, questionId);
        }

        public async Task<Question> AddQuestionAsync(string questionId, CancellationToken cancellationToken = default)
        {
            var request = new GameRoundQuestionRequestDto { question_id = questionId };
            var result = await _client.PostAsync<GameCardRoundQuestionDto>(_roundPath + "/questions", request, true,
                cancellationToken);
            return GameQuestionMapper.ToAddedQuestion(result, questionId);
        }

        public async Task<IReadOnlyList<Question>> FetchMoreAsync(CancellationToken cancellationToken = default)
        {
            while (true)
            {
                var (questions, remaining) = await FetchBatchAsync(cancellationToken);
                // An empty batch with nothing remaining isn't stored on the server, so the index stays. With
                // questions remaining it is a stored one whose questions were all withdrawn: the next one follows.
                if (questions.Count > 0 || remaining > 0)
                    _nextBatch++;
                HasMore = remaining > 0;
                if (questions.Count > 0 || remaining <= 0)
                    return questions;
            }
        }

        async Task<(IReadOnlyList<Question> Questions, int Remaining)> FetchBatchAsync(
            CancellationToken cancellationToken)
        {
            var batchIndex = _nextBatch;
            var request = new GameRoundBatchRequestDto { batch_index = batchIndex, count = _batchSize };
            var result = await _client.PostAsync<GameCardBatchDto>(_roundPath + "/batches", request, true,
                cancellationToken);
            var questions = GameQuestionMapper.BuildBatch(result, batchIndex);
            foreach (var pair in GameQuestionMapper.ToWalk(result.walk, questions))
                _walk[pair.Key] = pair.Value;
            return (questions, result.remaining);
        }
    }
}
