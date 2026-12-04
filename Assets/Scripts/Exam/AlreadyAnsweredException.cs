using System;

namespace ExamCards.Exam
{
    /// <summary>
    /// The round refused a request because the question already has an answer or a pick it recorded, whose response
    /// was lost. <see cref="Recorded"/> is what the round recorded (a partial review while a multi-select question
    /// isn't scored), so the session can catch up instead of failing again.
    /// </summary>
    public sealed class AlreadyAnsweredException : InvalidOperationException
    {
        public AlreadyAnsweredException(string questionId, AnswerReview recorded, Exception innerException = null)
            : base($"Question {questionId} has already been answered.", innerException)
        {
            QuestionId = questionId;
            Recorded = recorded ?? throw new ArgumentNullException(nameof(recorded));
        }

        public string QuestionId { get; }

        /// <summary>The review of what the round recorded for the question.</summary>
        public AnswerReview Recorded { get; }
    }
}
