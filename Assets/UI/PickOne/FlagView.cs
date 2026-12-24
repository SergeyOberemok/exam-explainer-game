using System;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The mark modal (the FLAG chip of the question panel): an optional note and the two marks a question's texts can
    /// get. <see cref="PickOneScreen"/> sends the mark.
    /// </summary>
    sealed class FlagView : IDisposable
    {
        const string HiddenClass = "search--hidden";
        const string HelpText = "Needs review: unclear or doubtful. Needs update: wrong or outdated.";

        readonly VisualElement _overlay;
        readonly VisualElement _closeButton;
        readonly TextField _note;
        readonly Label _status;
        readonly Button _reviewButton;
        readonly Button _updateButton;

        public FlagView(VisualElement root)
        {
            _overlay = root.Q("flagOverlay");
            _closeButton = root.Q("flagCloseButton");
            _note = root.Q<TextField>("flagNote");
            _status = root.Q<Label>("flagStatus");
            _reviewButton = root.Q<Button>("flagReviewButton");
            _updateButton = root.Q<Button>("flagUpdateButton");

            _overlay.RegisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.RegisterCallback<ClickEvent>(OnCloseClicked);
            _reviewButton.clicked += OnReview;
            _updateButton.clicked += OnUpdate;
        }

        /// <summary>The player chose a mark; the note may be empty.</summary>
        public event Action<FlagState, string> FlagRequested;

        public event Action CloseRequested;

        public bool IsOpen => !_overlay.ClassListContains(HiddenClass);

        public void Dispose()
        {
            _overlay.UnregisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.UnregisterCallback<ClickEvent>(OnCloseClicked);
            _reviewButton.clicked -= OnReview;
            _updateButton.clicked -= OnUpdate;
        }

        public void Open()
        {
            _note.SetValueWithoutNotify(string.Empty);
            Show(HelpText, false);
            _overlay.RemoveFromClassList(HiddenClass);
        }

        public void Close() => _overlay.AddToClassList(HiddenClass);

        /// <summary>Shows how sending went; while <paramref name="busy"/> the marks can't be clicked.</summary>
        public void Show(string message, bool busy)
        {
            _status.text = message;
            _reviewButton.SetEnabled(!busy);
            _updateButton.SetEnabled(!busy);
        }

        void OnReview() => FlagRequested?.Invoke(FlagState.NeedsReview, _note.value);

        void OnUpdate() => FlagRequested?.Invoke(FlagState.NeedsUpdate, _note.value);

        void OnOverlayClicked(ClickEvent evt)
        {
            if (evt.target == _overlay)
                CloseRequested?.Invoke();
        }

        void OnCloseClicked(ClickEvent evt) => CloseRequested?.Invoke();
    }
}
