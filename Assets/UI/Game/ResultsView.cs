using System;
using UnityEngine.UIElements;
using static ExamCards.UI.UiElements;

namespace ExamCards.UI
{
    /// <summary>The results over a finished game.</summary>
    sealed class ResultsView : IDisposable
    {
        const string ResultsHiddenClass = "results--hidden";

        readonly VisualElement _overlay;
        readonly Label _title;
        readonly Label _score;
        readonly Label _story;
        readonly Subscriptions _subscriptions = new();

        public ResultsView(VisualElement root)
        {
            _overlay = root.Q("resultsOverlay");
            _title = root.Q<Label>("resultsTitle");
            _score = root.Q<Label>("resultsScore");
            _story = root.Q<Label>("resultsStory");
            _subscriptions.Click(root.Q<Button>("playAgainButton"), () => PlayAgainRequested?.Invoke());
        }

        public event Action PlayAgainRequested;

        public void Show(string title, string score)
        {
            _title.text = title;
            _score.text = score;
            SetVisible(true);
        }

        /// <summary>Hides the results behind another view, or brings them back as they were.</summary>
        public void SetVisible(bool visible) => _overlay.EnableInClassList(ResultsHiddenClass, !visible);

        /// <summary>A campaign's ending; empty hides it.</summary>
        public void ShowStory(string text) => _story.SetTextOrHide(text);

        public void Dispose() => _subscriptions.Dispose();
    }
}
