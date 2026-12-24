using System;
using ExamCards.Exam.Api;

namespace ExamCards.UI
{
    /// <summary>What a failed request means for the player.</summary>
    static class RequestErrors
    {
        public const string RateLimitedText = "Too many requests. Wait a moment, then try again.";

        /// <summary>
        /// The question was withdrawn or edited since it entered the round, so the round can't take its answer.
        /// </summary>
        public const string WithdrawnText = "That question was withdrawn, so it can't be played.";

        public const string ServerHint =
            "\nIf the server address is wrong, open Settings at the top, then API server, to change it.";

        public static bool IsRateLimited(Exception e) => e is ApiException { IsRateLimited: true };

        public static bool IsWithdrawn(Exception e) => e is ApiException { Code: ApiErrorCodes.QuestionNotPlayable };

        /// <summary><paramref name="text"/>, or the wait-a-moment text when the server refused the pace.</summary>
        public static string Describe(Exception e, string text) => IsRateLimited(e) ? RateLimitedText : text;
    }
}
