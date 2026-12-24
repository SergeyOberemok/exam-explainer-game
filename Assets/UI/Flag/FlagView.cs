using System;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The mark modal (the FLAG chip of the question panel): an optional note and the two marks a question's texts can
    /// get. <see cref="PickOneScreen"/> sends the mark.
    /// </summary>
    sealed class FlagView : ModalView
    {
        const string HelpText = "Needs review: unclear or doubtful. Needs update: wrong or outdated.";

        readonly TextField _note;
        readonly Label _status;
        readonly Button _reviewButton;
        readonly Button _updateButton;

        public FlagView(VisualElement root)
            : base(root, "flagOverlay", "flagCloseButton")
        {
            _note = root.Q<TextField>("flagNote");
            _status = root.Q<Label>("flagStatus");
            _reviewButton = root.Q<Button>("flagReviewButton");
            _updateButton = root.Q<Button>("flagUpdateButton");

            Subscriptions.Click(_reviewButton, OnReview);
            Subscriptions.Click(_updateButton, OnUpdate);
        }

        /// <summary>The player chose a mark; the note may be empty.</summary>
        public event Action<FlagState, string> FlagRequested;

        public void Open()
        {
            _note.SetValueWithoutNotify(string.Empty);
            Show(HelpText, false);
            ShowOverlay();
        }

        /// <summary>Shows how sending went; while <paramref name="busy"/> the marks can't be clicked.</summary>
        public void Show(string message, bool busy)
        {
            _status.text = message;
            _reviewButton.SetEnabled(!busy);
            _updateButton.SetEnabled(!busy);
        }

        void OnReview() => FlagRequested?.Invoke(FlagState.NeedsReview, _note.value);

        void OnUpdate() => FlagRequested?.Invoke(FlagState.NeedsUpdate, _note.value);
    }
}
