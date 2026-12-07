using System;
using System.Linq;

namespace ExamCards.Exam
{
    /// <summary>The cards an exploration board's player tried on one question after its scored answer.</summary>
    [Serializable]
    public sealed class QuestionTries
    {
        public string questionId;
        public int[] tries;
        public bool gaveUp;
    }

    /// <summary>
    /// What the device keeps of a board being played, to take it up again after the game was closed: which round
    /// it is and how it was on screen. Scored answers, score and keys are not here; they are read back from the round.
    /// An exploration board's later tries are only the player's, so they are kept here.
    /// Fields are public and lower camel case because <c>JsonUtility</c> writes them as they are.
    /// </summary>
    [Serializable]
    public sealed class BoardProgress
    {
        public string roundId;

        /// <summary>The server the round was last played on.</summary>
        public string server;

        /// <summary>The board's <see cref="BoardRequest.Serialize"/>.</summary>
        public string request;

        /// <summary>
        /// The crates' questions in order. A round can hold more than its board (the rest of a batch, search
        /// questions), and the same ids in the same order give the same layout. In freeflow, the questions played
        /// so far (none at the start).
        /// </summary>
        public string[] questionIds;

        public int elapsedSeconds;

        /// <summary>The width / height of the area the crates were laid out in; 0 before there was a layout.</summary>
        public float areaAspect;

        /// <summary>The question on screen; empty on the board.</summary>
        public string openQuestionId;

        /// <summary>Exploration tries and give-ups; null or empty without any.</summary>
        public QuestionTries[] tries;

        /// <summary>True if there is enough here to resume: a board needs crates, a freeflow game doesn't.</summary>
        public bool IsUsable =>
            !string.IsNullOrEmpty(roundId) && BoardRequest.TryParse(request) is BoardRequest parsed
            && questionIds != null && (questionIds.Length > 0 || parsed.IsFreeflow)
            && questionIds.All(id => !string.IsNullOrEmpty(id));
    }
}
