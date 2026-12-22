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

        /// <summary>
        /// Nothing is left half-played (<see cref="BoardRun.IsSettled"/>): a board's every crate answered and solved, a
        /// freeflow game's every question opened answered and solved. The capability map then shows its capabilities,
        /// and offers no resume of a board (a freeflow game is always resumed). False in a save from before the
        /// field, which keeps the map's capabilities hidden, the safe side.
        /// </summary>
        public bool done;

        /// <summary>
        /// A story walk's place (<see cref="BoardRun.StoryPlace"/>), for the capability map: the station being
        /// played and its chapter (empty without a walk, or once every station is played), its index and the number
        /// of stations, and the stations already played. Keys only; a save from before them has none.
        /// </summary>
        public string storyChapter;

        public string storyStation;
        public int storyStep;
        public int storySteps;
        public string[] storyWalked;

        /// <summary>
        /// A campaign's settled questions in the order settled, which its meter is counted in, and the questions the
        /// player came through to the open one. Null or empty without a campaign and in a save from before them.
        /// </summary>
        public string[] settledOrder;

        public string[] trail;

        /// <summary>When the store last wrote this save (UTC, round-trip format); empty before there was a store stamp.</summary>
        public string savedAtUtc;

        /// <summary>True if there is enough here to resume: a board needs crates, a freeflow game doesn't.</summary>
        public bool IsUsable =>
            !string.IsNullOrEmpty(roundId) && BoardRequest.TryParse(request) is BoardRequest parsed
            && questionIds != null && (questionIds.Length > 0 || parsed.IsFreeflow)
            && questionIds.All(id => !string.IsNullOrEmpty(id));
    }
}
