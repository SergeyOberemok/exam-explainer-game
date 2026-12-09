using System;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The settings dropdown under the header: the font size steps and rows that open the server modal and the
    /// learned questions modal.
    /// A click outside the panel closes it. <see cref="PickOneScreen"/> applies the chosen step.
    /// </summary>
    sealed class SettingsMenuView
    {
        const string HiddenClass = "settings--hidden";
        const string ActiveClass = "settings__step--active";

        readonly VisualElement _menu;
        readonly VisualElement _serverRow;
        readonly VisualElement _learnedRow;
        readonly VisualElement[] _stepButtons;
        readonly EventCallback<ClickEvent>[] _stepHandlers;

        public SettingsMenuView(VisualElement root)
        {
            _menu = root.Q("settingsMenu");
            _serverRow = root.Q("settingsServerRow");
            _learnedRow = root.Q("settingsLearnedRow");
            _stepButtons = new[]
            {
                root.Q("fontStepDefault"),
                root.Q("fontStepLarge"),
                root.Q("fontStepXlarge"),
            };

            _menu.RegisterCallback<ClickEvent>(OnMenuClicked);
            _serverRow.RegisterCallback<ClickEvent>(OnServerClicked);
            _learnedRow.RegisterCallback<ClickEvent>(OnLearnedClicked);
            _stepHandlers = new EventCallback<ClickEvent>[_stepButtons.Length];
            for (var i = 0; i < _stepButtons.Length; i++)
            {
                var step = (FontStep)i;
                _stepHandlers[i] = _ => FontStepChosen?.Invoke(step);
                _stepButtons[i].RegisterCallback(_stepHandlers[i]);
            }
        }

        public event Action<FontStep> FontStepChosen;

        public event Action ServerRequested;

        public event Action LearnedRequested;

        public event Action CloseRequested;

        public bool IsOpen => !_menu.ClassListContains(HiddenClass);

        public void Dispose()
        {
            _menu.UnregisterCallback<ClickEvent>(OnMenuClicked);
            _serverRow.UnregisterCallback<ClickEvent>(OnServerClicked);
            _learnedRow.UnregisterCallback<ClickEvent>(OnLearnedClicked);
            for (var i = 0; i < _stepButtons.Length; i++)
                _stepButtons[i].UnregisterCallback(_stepHandlers[i]);
        }

        public void Open(FontStep current)
        {
            ShowStep(current);
            _menu.RemoveFromClassList(HiddenClass);
        }

        public void Close() => _menu.AddToClassList(HiddenClass);

        /// <summary>Marks the step in use.</summary>
        public void ShowStep(FontStep current)
        {
            for (var i = 0; i < _stepButtons.Length; i++)
                _stepButtons[i].EnableInClassList(ActiveClass, i == (int)current);
        }

        // Only a click on the backdrop itself closes; clicks inside the panel have other targets.
        void OnMenuClicked(ClickEvent evt)
        {
            if (evt.target == _menu)
                CloseRequested?.Invoke();
        }

        void OnServerClicked(ClickEvent evt) => ServerRequested?.Invoke();

        void OnLearnedClicked(ClickEvent evt) => LearnedRequested?.Invoke();
    }
}
