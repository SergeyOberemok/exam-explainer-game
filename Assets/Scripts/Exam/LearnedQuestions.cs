using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ExamCards.Exam
{
    /// <summary>How many questions the player has learned, in all and per exam.</summary>
    public sealed class LearnedCounts
    {
        public static readonly LearnedCounts None = new LearnedCounts(0, 0);

        public LearnedCounts(int architect, int developer)
        {
            Architect = architect < 0 ? 0 : architect;
            Developer = developer < 0 ? 0 : developer;
        }

        public int Architect { get; }
        public int Developer { get; }
        public int Total => Architect + Developer;

        public int For(ExamKind kind) => kind == ExamKind.Developer ? Developer : Architect;
    }

    /// <summary>
    /// The questions the player has learned. A question is learned when the answer that counts is correct (the
    /// first answer in exploration; every counted pick of a multi-select question): the backend marks it when it
    /// records that answer, in any round the player plays, freeflow included. A <see cref="BoardRequest.NewOnly"/>
    /// board leaves learned questions out, and only <see cref="ResetAsync"/>, the player's own choice, brings them
    /// back. Services that can't keep them don't implement it.
    /// </summary>
    public interface ILearnedQuestions
    {
        /// <summary>
        /// Questions are learned at all: the service has a player to keep them for. Without, nothing is marked, the
        /// other members fail and a new-only board is of every question.
        /// </summary>
        bool CanLearn { get; }

        Task<LearnedCounts> GetCountsAsync(CancellationToken cancellationToken = default);

        /// <summary>Forgets what the player learned of one exam, or of both when <paramref name="kind"/> is null.</summary>
        /// <returns>What is still learned.</returns>
        Task<LearnedCounts> ResetAsync(ExamKind? kind, CancellationToken cancellationToken = default);

        /// <summary>True when the last search's response said the player has learned the question.</summary>
        bool IsLearned(string questionId);
    }

    /// <summary>The learned ids a search response named, for <see cref="ILearnedQuestions.IsLearned"/>.</summary>
    public sealed class LearnedSearchMarks
    {
        readonly HashSet<string> _ids = new HashSet<string>();

        public void Replace(IEnumerable<string> ids)
        {
            _ids.Clear();
            if (ids == null)
                return;
            foreach (var id in ids)
                if (!string.IsNullOrEmpty(id))
                    _ids.Add(id);
        }

        public void Clear() => _ids.Clear();

        public bool Contains(string id) => id != null && _ids.Contains(id);
    }
}
