using System;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>The answer modal: one answer explained in full, from its card's info button, once the key is revealed.</summary>
    sealed class AnswerInfoFeature : IModal, IDisposable
    {
        readonly GameContext _game;
        readonly AnswerInfoView _view;

        int _index;

        public AnswerInfoFeature(VisualElement root, GameContext game)
        {
            _game = game;
            _view = new AnswerInfoView(root);
            _view.CloseRequested += Close;
        }

        /// <summary>The modal is about to stand in for the question, so the question should show whole.</summary>
        public event Action Opening;

        public bool IsOpen => _view.IsOpen;

        /// <summary>The review that explains the cards: the key, once revealed.</summary>
        AnswerReview Review =>
            _game.Session is { IsCurrentAnswered: true, IsRevealed: true } session ? session.CurrentReview : null;

        public void HandleKeys()
        {
            if (Keys.Escape)
                Close();
        }

        public void Open(int index)
        {
            if (Review == null)
                return;
            Opening?.Invoke();
            _index = index;
            _view.Open();
            Bind(keepScroll: false);
        }

        public void Close() => _view.Close();

        /// <summary>The question was drawn again: updates the modal while open, keeping the reading position.</summary>
        public void Refresh()
        {
            if (IsOpen)
                Bind(keepScroll: true);
        }

        /// <summary>Forgets the diagram's layout; see <see cref="FlowMapCanvas.Reset"/>.</summary>
        public void Reset() => _view.ResetDiagram();

        public void Dispose() => _view.Dispose();

        /// <summary>Fills the modal for its answer; closes it when there is nothing to explain.</summary>
        void Bind(bool keepScroll)
        {
            var question = _game.Session?.Current;
            var review = Review;
            if (question == null || review == null || _index < 0 || _index >= question.Answers.Count)
            {
                Close();
                return;
            }
            var feedbacks = review.Review?.Feedbacks;
            var explainer = _game.Explainer;
            _view.Bind(
                new AnswerInfo(
                    _index,
                    question.Answers[_index],
                    review.Resolution?.ForAnswer(_index),
                    feedbacks != null && _index < feedbacks.Count ? feedbacks[_index] : null,
                    question.ToolComponents(_index),
                    // The steps don't judge the answer: the same diagram its card offered before answering.
                    FlowMapModel.ForAnswer(question, _index),
                    QuestionMapFeature.AnswerKey(question, _index),
                    explainer?.Tests,
                    explainer?.ForAnswer(_index),
                    explainer?.IsPlain ?? false),
                keepScroll);
        }
    }
}
