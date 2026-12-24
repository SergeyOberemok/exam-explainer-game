using System;
using System.Collections.Generic;
using System.Linq;
using ExamCards.Exam;
using UnityEngine.UIElements;
using static ExamCards.UI.UiElements;

namespace ExamCards.UI
{
    /// <summary>The question view's buttons (50/50, Reveal, Show Answer, Next, back, End Game), counts and status line.</summary>
    sealed class QuestionToolsView : IDisposable
    {
        const string SkillStatusClass = "status-text--skill";

        readonly VisualElement _fiftyFiftyButton;
        readonly Label _fiftyFiftyCount;
        readonly VisualElement _revealButton;
        readonly Label _revealCount;
        readonly Label _streak;
        readonly Label _status;
        readonly Button _nextButton;
        readonly Button _showAnswerButton;
        readonly Button _endGameButton;
        readonly Button _backButton;
        readonly List<VisualElement> _hearts;
        readonly Subscriptions _subscriptions = new();

        public QuestionToolsView(VisualElement root)
        {
            _fiftyFiftyButton = root.Q("fiftyFiftyButton");
            _fiftyFiftyCount = root.Q<Label>("fiftyFiftyCount");
            _revealButton = root.Q("revealButton");
            _revealCount = root.Q<Label>("revealCount");
            _streak = root.Q<Label>("streakText");
            _status = root.Q<Label>("statusText");
            _nextButton = root.Q<Button>("nextButton");
            _showAnswerButton = root.Q<Button>("showAnswerButton");
            _endGameButton = root.Q<Button>("endGameButton");
            _backButton = root.Q<Button>("boardBackButton");
            _hearts = root.Q("hearts").Children().ToList();
            _subscriptions.Click(_fiftyFiftyButton, () => FiftyFiftyRequested?.Invoke());
            _subscriptions.Click(_revealButton, () => RevealRequested?.Invoke());
            _subscriptions.Click(_nextButton, () => NextRequested?.Invoke());
            _subscriptions.Click(_showAnswerButton, () => ShowAnswerRequested?.Invoke());
            _subscriptions.Click(_endGameButton, () => EndGameRequested?.Invoke());
            _subscriptions.Click(_backButton, () => BackRequested?.Invoke());
        }

        public event Action FiftyFiftyRequested;
        public event Action RevealRequested;
        public event Action NextRequested;

        /// <summary>Exploration: give up and see the key.</summary>
        public event Action ShowAnswerRequested;

        /// <summary>Freeflow: end the game.</summary>
        public event Action EndGameRequested;
        public event Action BackRequested;

        /// <summary>What differs between boards and freeflow.</summary>
        public void ShowGameKind(bool freeflow)
        {
            // Freeflow has no crates, so no secret skills to earn a Reveal with.
            _revealButton.SetVisible(!freeflow);
            _backButton.text = freeflow ? "← Back [Esc]" : "← Board [Esc]";
        }

        /// <summary>No question to act on.</summary>
        public void Clear()
        {
            ShowStatus(null);
            _nextButton.SetVisible(false);
            _showAnswerButton.SetVisible(false);
            _endGameButton.SetVisible(false);
            _fiftyFiftyButton.SetEnabled(false);
            _revealButton.SetEnabled(false);
        }

        /// <param name="streak">The game's streak, which runs over all its crates.</param>
        /// <param name="next">What Next does, or null while the question can't be left through it.</param>
        public void Bind(ExamSession session, int streak, string next, bool freeflow)
        {
            _fiftyFiftyCount.text = session.FiftyFiftyRemaining.ToString();
            _fiftyFiftyButton.SetEnabled(session.CanEliminate);
            _revealCount.text = session.RevealRemaining.ToString();
            _revealButton.SetEnabled(session.CanReveal);
            _streak.text = $"Streak {streak}/{ExamSession.StreakForCharge}";
            _backButton.SetEnabled(!session.IsBusy);
            _nextButton.text = next ?? string.Empty;
            _nextButton.SetVisible(next != null);
            _showAnswerButton.SetVisible(session.IsExploring);
            // Beside Next Question, once the question can be left: not next to Show Answer, where it would be a
            // mis-click away. The home's End Game is always there.
            _endGameButton.SetVisible(freeflow && next != null);
            for (var i = 0; i < _hearts.Count; i++)
                _hearts[i].EnableInClassList("icon--heart-used", i >= session.Lives);
        }

        /// <param name="skill">The line announces an earned skill.</param>
        public void ShowStatus(string message, bool skill = false)
        {
            _status.SetTextOrHide(message);
            _status.EnableInClassList(SkillStatusClass, skill);
        }

        public void Dispose() => _subscriptions.Dispose();
    }
}
