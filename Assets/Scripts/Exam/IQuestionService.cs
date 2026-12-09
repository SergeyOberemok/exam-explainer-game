using System.Threading;
using System.Threading.Tasks;

namespace ExamCards.Exam
{
    /// <summary>Starts rounds of questions. The game uses the backend API; tests use <see cref="MockQuestionService"/>.</summary>
    public interface IQuestionService
    {
        /// <summary>A round of any playable questions, in the service's usual batch size.</summary>
        Task<IExamRound> StartRoundAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// A round of the questions <paramref name="request"/> asks for, in batches big enough to fill its board
        /// quickly. The board takes the round's first questions and then its next batches.
        /// </summary>
        /// <exception cref="NoQuestionsException">No playable question matches.</exception>
        Task<IExamRound> StartRoundAsync(BoardRequest request, CancellationToken cancellationToken = default);

        /// <summary>
        /// What a board of one exam's questions can be filtered by, with counts; with <paramref name="newOnly"/>,
        /// counts of the questions the player hasn't learned (<see cref="BoardRequest.NewOnly"/>).
        /// </summary>
        Task<BoardOptions> GetBoardOptionsAsync(ExamKind kind, bool newOnly = false,
            CancellationToken cancellationToken = default);
    }
}
