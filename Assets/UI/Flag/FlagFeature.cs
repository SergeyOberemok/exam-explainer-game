using System;
using System.Threading.Tasks;
using ExamCards.Exam;
using ExamCards.Exam.Api;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>The FLAG chip and its modal: marks the question on screen as doubtful or outdated, with a note.</summary>
    sealed class FlagFeature : IModal, IDisposable
    {
        const string UnsupportedText = "This server doesn't keep marks. Update the backend.";
        const string FailedText = "Couldn't reach the server. Try again in a moment.";

        readonly GameContext _game;
        readonly FlagView _view;
        readonly RequestScope _request = new();
        readonly Subscriptions _subscriptions = new();

        public FlagFeature(VisualElement root, GameContext game)
        {
            _game = game;
            _view = new FlagView(root);
            _view.CloseRequested += Close;
            _view.FlagRequested += Send;
            _subscriptions.Click(root.Q("flagButton"), Open);
        }

        public bool IsOpen => _view.IsOpen;

        string QuestionId => _game.Session?.Current?.Id;

        // Its text field takes every other key.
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
            _subscriptions.Dispose();
            _view.Dispose();
        }

        void Open()
        {
            if (string.IsNullOrEmpty(QuestionId))
                return;
            _game.Modals.CloseAll(this);
            _view.Open();
        }

        void Send(FlagState state, string note)
        {
            var id = QuestionId;
            if (string.IsNullOrEmpty(id) || _game.Service is not IQuestionFlags flags)
                return;
            _view.Show("Sending…", busy: true);
            _request.Run(
                async token =>
                {
                    await flags.FlagAsync(id, state, note, token);
                    return true;
                },
                _ => _view.Show("Marked. Thank you!", busy: false),
                e => _view.Show(e is ApiException { StatusCode: 404 }
                    ? UnsupportedText
                    : RequestErrors.Describe(e, FailedText), busy: false));
        }
    }
}
