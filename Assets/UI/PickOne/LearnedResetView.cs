using System;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The learned questions modal (Settings ▸ Learned questions…): how many questions the player has learned per
    /// exam, and the resets that bring them back to "new only" boards. A reset is deliberate: its button asks for a
    /// second click before <see cref="ResetRequested"/>. <see cref="PickOneScreen"/> loads the counts and runs the
    /// reset.
    /// </summary>
    sealed class LearnedResetView : IDisposable
    {
        const string HiddenClass = "search--hidden";

        readonly VisualElement _overlay;
        readonly VisualElement _closeButton;
        readonly Label _status;
        readonly Button _architectButton;
        readonly Button _developerButton;
        readonly Button _allButton;

        LearnedCounts _counts;
        bool _busy;

        /// <summary>The reset waiting for its second click: an exam, both (null), or none.</summary>
        (bool Armed, ExamKind? Kind) _armed;

        public LearnedResetView(VisualElement root)
        {
            _overlay = root.Q("learnedOverlay");
            _closeButton = root.Q("learnedCloseButton");
            _status = root.Q<Label>("learnedStatus");
            _architectButton = root.Q<Button>("learnedResetArchitectButton");
            _developerButton = root.Q<Button>("learnedResetDeveloperButton");
            _allButton = root.Q<Button>("learnedResetAllButton");

            _overlay.RegisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.RegisterCallback<ClickEvent>(OnCloseClicked);
            _architectButton.clicked += OnArchitect;
            _developerButton.clicked += OnDeveloper;
            _allButton.clicked += OnAll;
        }

        /// <summary>The player confirmed a reset: one exam, or both when null.</summary>
        public event Action<ExamKind?> ResetRequested;

        public event Action CloseRequested;

        public bool IsOpen => !_overlay.ClassListContains(HiddenClass);

        public void Dispose()
        {
            _overlay.UnregisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.UnregisterCallback<ClickEvent>(OnCloseClicked);
            _architectButton.clicked -= OnArchitect;
            _developerButton.clicked -= OnDeveloper;
            _allButton.clicked -= OnAll;
        }

        /// <summary>Opens with the counts loading.</summary>
        public void Open()
        {
            _counts = null;
            _armed = default;
            SetBusy(true);
            _status.text = "Counting what you learned…";
            Render();
            _overlay.RemoveFromClassList(HiddenClass);
        }

        public void Close()
        {
            _armed = default;
            _overlay.AddToClassList(HiddenClass);
        }

        public void ShowCounts(LearnedCounts counts, string message = null)
        {
            _counts = counts ?? LearnedCounts.None;
            _armed = default;
            SetBusy(false);
            _status.text = message ?? Describe(_counts);
            Render();
        }

        /// <summary>The counts or the reset failed; the buttons stay off without counts to go by.</summary>
        public void ShowFailure(string message)
        {
            _armed = default;
            SetBusy(false);
            _status.text = message;
            Render();
        }

        public void SetBusy(bool busy)
        {
            _busy = busy;
            Render();
        }

        public static string Describe(LearnedCounts counts) => counts.Total == 0
            ? "You haven't learned any question yet."
            : $"Learned: Architect {counts.Architect} · Developer {counts.Developer}.";

        void Render()
        {
            Show(_architectButton, ExamKind.Architect, "Reset Architect");
            Show(_developerButton, ExamKind.Developer, "Reset Developer");
            Show(_allButton, null, "Reset all");
        }

        void Show(Button button, ExamKind? kind, string text)
        {
            var count = _counts == null ? 0 : kind == null ? _counts.Total : _counts.For(kind.Value);
            var armed = _armed.Armed && _armed.Kind == kind;
            button.text = armed ? $"Click again to reset {count}" : text;
            button.SetEnabled(!_busy && count > 0);
        }

        void OnArchitect() => Click(ExamKind.Architect);

        void OnDeveloper() => Click(ExamKind.Developer);

        void OnAll() => Click(null);

        void Click(ExamKind? kind)
        {
            if (_busy || _counts == null)
                return;
            if (_armed.Armed && _armed.Kind == kind)
            {
                _armed = default;
                SetBusy(true);
                _status.text = "Resetting…";
                ResetRequested?.Invoke(kind);
                return;
            }
            _armed = (true, kind);
            var what = kind == null ? "every learned question" : $"the learned {ExamKinds.Label(kind.Value)} questions";
            _status.text = $"Reset {what}? They come back to NEW ONLY boards. This can't be undone.";
            Render();
        }

        void OnOverlayClicked(ClickEvent evt)
        {
            if (evt.target == _overlay)
                CloseRequested?.Invoke();
        }

        void OnCloseClicked(ClickEvent evt) => CloseRequested?.Invoke();
    }
}
