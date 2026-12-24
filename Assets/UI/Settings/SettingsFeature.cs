using System;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>The header's gear: the font size, and the way to the server and learned questions modals.</summary>
    sealed class SettingsFeature : IModal, IDisposable
    {
        readonly GameContext _game;
        readonly VisualElement _screen;
        readonly SettingsMenuView _view;
        readonly Subscriptions _subscriptions = new();

        FontStep _fontStep;

        public SettingsFeature(VisualElement root, GameContext game, ServerFeature server, LearnedFeature learned)
        {
            _game = game;
            _screen = root.Q("screen");
            _view = new SettingsMenuView(root);
            _view.CloseRequested += Close;
            _view.FontStepChosen += OnFontStepChosen;
            _view.ServerRequested += () => server.Open();
            _view.LearnedRequested += learned.Open;
            _subscriptions.Click(root.Q("settingsButton"), Toggle);
            _fontStep = FontScaleStore.Load();
            ApplyFontStep();
        }

        /// <summary>The reading text changed size: whatever was laid out from measured text must measure again.</summary>
        public event Action FontStepChanged;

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

        void Toggle()
        {
            if (IsOpen)
            {
                Close();
                return;
            }
            _game.Modals.CloseAll(this);
            _view.Open(_fontStep);
        }

        void OnFontStepChosen(FontStep step)
        {
            _fontStep = step;
            FontScaleStore.Save(step);
            ApplyFontStep();
            _view.ShowStep(step);
            FontStepChanged?.Invoke();
        }

        void ApplyFontStep()
        {
            foreach (var step in (FontStep[])Enum.GetValues(typeof(FontStep)))
            {
                var className = FontScaleStore.ClassFor(step);
                if (className != null)
                    _screen.EnableInClassList(className, step == _fontStep);
            }
        }
    }
}
