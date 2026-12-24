using System;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The settings dropdown under the header: the font size steps and rows that open the server modal and the
    /// learned questions modal.
    /// A click outside the panel closes it. <see cref="PickOneScreen"/> applies the chosen step.
    /// </summary>
    sealed class SettingsMenuView : ModalView
    {
        const string ActiveClass = "settings__step--active";

        readonly VisualElement _serverRow;
        readonly VisualElement _learnedRow;
        readonly VisualElement[] _stepButtons;

        public SettingsMenuView(VisualElement root)
            : base(root, "settingsMenu", null)
        {
            _serverRow = root.Q("settingsServerRow");
            _learnedRow = root.Q("settingsLearnedRow");
            _stepButtons = new[]
            {
                root.Q("fontStepDefault"),
                root.Q("fontStepLarge"),
                root.Q("fontStepXlarge"),
            };

            Subscriptions.Click(_serverRow, () => ServerRequested?.Invoke());
            Subscriptions.Click(_learnedRow, () => LearnedRequested?.Invoke());
            for (var i = 0; i < _stepButtons.Length; i++)
            {
                var step = (FontStep)i;
                Subscriptions.Click(_stepButtons[i], () => FontStepChosen?.Invoke(step));
            }
        }

        public event Action<FontStep> FontStepChosen;

        public event Action ServerRequested;

        public event Action LearnedRequested;

        public void Open(FontStep current)
        {
            ShowStep(current);
            ShowOverlay();
        }

        /// <summary>Marks the step in use.</summary>
        public void ShowStep(FontStep current)
        {
            for (var i = 0; i < _stepButtons.Length; i++)
                _stepButtons[i].EnableInClassList(ActiveClass, i == (int)current);
        }
    }
}
