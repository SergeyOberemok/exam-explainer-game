using System.Threading;
using System.Threading.Tasks;

namespace ExamCards.Exam
{
    /// <summary>What a player says of a question's texts.</summary>
    public enum FlagState
    {
        /// <summary>Unclear or doubtful.</summary>
        NeedsReview,

        /// <summary>Wrong or outdated.</summary>
        NeedsUpdate,
    }

    /// <summary>
    /// Marks a question whose texts (the briefing, what is going on, what is said of the answers) are not good enough,
    /// so they can be improved. The server keeps the texts as they stood with the mark. Services that can't keep marks
    /// don't implement it.
    /// </summary>
    public interface IQuestionFlags
    {
        /// <summary>The service has a player to keep the mark for.</summary>
        bool CanFlag { get; }

        /// <summary>Marks the question; the player's earlier mark on it is replaced.</summary>
        Task FlagAsync(string questionId, FlagState state, string note, CancellationToken cancellationToken = default);
    }
}
