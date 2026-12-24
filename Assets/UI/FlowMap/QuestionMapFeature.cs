using System;
using System.Linq;
using ExamCards.Exam;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The MAP chip and the map modal: the question's flow with its answers, or the steps of one answer, asked for from
    /// its card's info button. Neither judges an answer, so both show before answering.
    /// </summary>
    sealed class QuestionMapFeature : IModal, IDisposable
    {
        readonly GameContext _game;
        readonly FlowMapView _view;
        readonly VisualElement _button;
        readonly Subscriptions _subscriptions = new();

        /// <summary>The answer whose steps show, or -1 for the question's map.</summary>
        int _answer = -1;

        public QuestionMapFeature(VisualElement root, GameContext game)
        {
            _game = game;
            _view = new FlowMapView(root);
            _view.CloseRequested += Close;
            _button = root.Q("mapButton");
            _subscriptions.Click(_button, Open);
        }

        /// <summary>The map is about to stand in for the question, so the question should show whole.</summary>
        public event Action Opening;

        public bool IsOpen => _view.IsOpen;

        /// <summary>A question is on screen and has a map to show; not over the results.</summary>
        public bool CanOpen => _game.Question is { Flow: { IsEmpty: false } };

        public void HandleKeys()
        {
            if (Keys.Escape || Keys.Pressed(Key.M))
                Close();
        }

        /// <summary>Opens on the question's map.</summary>
        public void Open()
        {
            if (CanOpen)
                Open(-1);
        }

        /// <summary>Opens on the steps of one answer.</summary>
        public void OpenAnswer(int index)
        {
            if (HasSteps(_game.Question, index))
                Open(index);
        }

        public void Close() => _view.Close();

        /// <summary>The question on screen changed or its answers did: updates the chip, and the map while open.</summary>
        public void Refresh()
        {
            _button.SetVisible(CanOpen);
            if (IsOpen)
                Bind();
        }

        /// <summary>Forgets the layout: a new round's question can have the same id and a different map.</summary>
        public void Reset()
        {
            _view.Reset();
            if (_game.Session == null)
                _button.SetVisible(false);
        }

        public void Dispose()
        {
            _subscriptions.Dispose();
            _view.Dispose();
        }

        static bool HasSteps(Question question, int answer) =>
            question != null && answer >= 0 && answer < question.Tools.Count && !question.Tools[answer].Steps.IsEmpty;

        void Open(int answer)
        {
            _answer = answer;
            Opening?.Invoke();
            _view.Open();
            Bind();
        }

        /// <summary>Binds the map to show; the view keeps its layout while the key is the same.</summary>
        void Bind()
        {
            var question = _game.Session?.Current;
            if (question == null)
            {
                Close();
                return;
            }
            if (HasSteps(question, _answer))
            {
                _view.SetTitle($"Answer {AnswerLabels.Letter(_answer)}");
                _view.Bind(FlowMapModel.ForAnswer(question, _answer), AnswerKey(question, _answer));
                return;
            }
            // A 50/50 dims answers, so it is part of what the map shows.
            var session = _game.Session;
            var eliminated = string.Concat(Enumerable.Range(0, question.Tools.Count)
                .Select(i => session.IsEliminated(i) ? '1' : '0'));
            _view.SetTitle("Map");
            _view.Bind(FlowMapModel.ForQuestion(question, session.IsEliminated), $"{question.Id}|question|{eliminated}");
        }

        /// <summary>What an answer's diagram shows; the same key again keeps its layout.</summary>
        public static string AnswerKey(Question question, int answer) => $"{question.Id}|answer|{answer}";
    }
}
