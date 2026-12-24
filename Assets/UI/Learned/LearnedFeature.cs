using System;
using System.Threading.Tasks;
using ExamCards.Exam;
using ExamCards.Exam.Api;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>The learned questions modal (Settings ▸ Learned questions…): the counts per exam, and the resets.</summary>
    sealed class LearnedFeature : IModal, IDisposable
    {
        const string NoPlayerText = "This device couldn't keep a player id, so no question is marked learned.";
        const string UnsupportedText =
            "This server doesn't keep learned questions. Update the backend to use NEW ONLY boards.";
        const string FailedText = "Couldn't reach the server. Try again in a moment.";

        readonly GameContext _game;
        readonly LearnedResetView _view;
        readonly RequestScope _request = new();

        public LearnedFeature(VisualElement root, GameContext game)
        {
            _game = game;
            _view = new LearnedResetView(root);
            _view.CloseRequested += Close;
            _view.ResetRequested += Reset;
        }

        /// <summary>The server forgot the learned questions of an exam, or of both.</summary>
        public event Action WasReset;

        public bool IsOpen => _view.IsOpen;

        /// <summary>Opens with the counts loading from the server in use.</summary>
        public void Open()
        {
            _game.Modals.CloseAll(this);
            _view.Open();
            // No counts at all means the service in use can't keep any.
            _request.Run(
                token => _game.EnsureService() is ILearnedQuestions { CanLearn: true } learned
                    ? learned.GetCountsAsync(token)
                    : Task.FromResult<LearnedCounts>(null),
                counts =>
                {
                    if (counts != null)
                        _view.ShowCounts(counts);
                    else
                        _view.ShowFailure(_game.Service is ILearnedQuestions ? NoPlayerText : UnsupportedText);
                },
                ShowFailure);
        }

        public void HandleKeys()
        {
            if (Keys.Escape)
                Close();
        }

        public void Close()
        {
            _request.Cancel();
            _view.Close();
        }

        public void Dispose()
        {
            _request.Dispose();
            _view.Dispose();
        }

        void Reset(ExamKind? kind)
        {
            if (_game.Service is not ILearnedQuestions learned)
                return;
            _request.Run(token => learned.ResetAsync(kind, token),
                counts =>
                {
                    // The new-board modal counts new-only boards afresh on each open, so it shows the reset by itself.
                    _view.ShowCounts(counts, "Reset. " + LearnedResetView.Describe(counts));
                    WasReset?.Invoke();
                },
                ShowFailure);
        }

        void ShowFailure(Exception e) => _view.ShowFailure(e switch
        {
            ApiException { StatusCode: 404 } => UnsupportedText,
            _ => RequestErrors.Describe(e, FailedText),
        });
    }
}
