using System;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>The header's info button: what the board's crates stand for, from either view.</summary>
    sealed class LegendFeature : IModal, IDisposable
    {
        readonly GameContext _game;
        readonly LegendView _view;
        readonly Subscriptions _subscriptions = new();

        public LegendFeature(VisualElement root, GameContext game)
        {
            _game = game;
            _view = new LegendView(root);
            _view.CloseRequested += Close;
            _subscriptions.Click(root.Q("legendButton"), Open);
        }

        public bool IsOpen => _view.IsOpen;

        public void HandleKeys()
        {
            if (Keys.Escape)
                Close();
        }

        public void Close() => _view.Close();

        public void Dispose()
        {
            _subscriptions.Dispose();
            _view.Dispose();
        }

        void Open()
        {
            _game.Modals.CloseAll(this);
            _view.Open(_game.Run);
        }
    }
}
