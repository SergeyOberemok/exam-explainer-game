using System;
using ExamCards.Exam;
using ExamCards.Exam.Api;
using UnityEngine;

namespace ExamCards.UI
{
    enum ScreenView
    {
        Board,
        Question,

        /// <summary>The capability map page: the launch's view, and where New Game goes.</summary>
        CapabilityMap,
    }

    /// <summary>
    /// The state the features share: the question service, the game being played and what is on screen. Features read
    /// it; <see cref="PickOneScreen"/> is the one that starts and ends games and switches views.
    /// </summary>
    sealed class GameContext
    {
        /// <summary>The question service in use; null before the first <see cref="EnsureService"/>.</summary>
        public IQuestionService Service { get; private set; }

        /// <summary>The game on screen or behind the capability map; null without one.</summary>
        public BoardRun Run { get; set; }

        /// <summary>The question in play; null on the board.</summary>
        public ExamSession Session { get; set; }

        public ScreenView View { get; set; }

        /// <summary>The board's last crate is answered and nothing is left to solve, or freeflow was ended.</summary>
        public bool IsFinished { get; set; }

        /// <summary>The round's load, and every request on its questions; cancelled when another round starts.</summary>
        public RequestScope Round { get; } = new();

        public ModalStack Modals { get; } = new();

        public bool IsFreeflow => Run is { IsFreeflow: true };

        /// <summary>A request on the question or the board is running, so the player can't leave it.</summary>
        public bool IsBusy => Session is { IsBusy: true } || (Run?.IsBusy ?? false);

        /// <summary>The question in play, while it can be played or read: not over the results.</summary>
        public Question Question => Session is { IsFinished: false } ? Session.Current : null;

        /// <summary>The question's explainer, once revealed; null without one.</summary>
        public AnswerExplainer Explainer =>
            Session is { IsRevealed: true } && Session.CurrentReview?.Explainer is { IsEmpty: false } explainer
                ? explainer
                : null;

        /// <summary>The address new services connect to.</summary>
        public static string ServerUrl => ApiEndpointStore.Resolve(ExamApiSettings.Load());

        /// <summary>
        /// The question service keeps learned questions, so new-only boards work. A service that fails to start
        /// counts as one that can: the request that needs it then shows why.
        /// </summary>
        public bool CanLearn
        {
            get
            {
                try
                {
                    return EnsureService() is ILearnedQuestions { CanLearn: true };
                }
                catch (Exception)
                {
                    return true;
                }
            }
        }

        /// <summary>The question service, created on first use (a new server drops it).</summary>
        public IQuestionService EnsureService()
        {
            if (Service != null)
                return Service;
#if !UNITY_EDITOR
            // In a player the API assembly always registers itself; mock questions there mean a broken build.
            if (QuestionServices.Factory == null)
                Debug.LogError("No question service is registered; the game is showing mock questions.");
#endif
            return Service = QuestionServices.Create();
        }

        /// <summary>The server changed: the next use creates a service for it.</summary>
        public void DropService() => Service = null;
    }
}
