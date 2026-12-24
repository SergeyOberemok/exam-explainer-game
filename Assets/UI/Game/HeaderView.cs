using System.Globalization;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;
using static ExamCards.UI.UiElements;

namespace ExamCards.UI
{
    /// <summary>The header's numbers: how much of the board is answered, the score, the gold and the time.</summary>
    sealed class HeaderView
    {
        readonly VisualElement _progress;
        readonly Label _progressLabel;
        readonly Label _progressPercent;
        readonly VisualElement _progressFill;
        readonly Label _scoreLabel;
        readonly Label _scorePercent;
        readonly Label _goldLabel;
        readonly Label _timerLabel;
        readonly Label _storyLabel;

        int _shownSeconds = -1;

        public HeaderView(VisualElement root)
        {
            _progress = root.Q("progress");
            _progressLabel = root.Q<Label>("progressLabel");
            _progressPercent = root.Q<Label>("progressPercent");
            _progressFill = root.Q("progressFill");
            _scoreLabel = root.Q<Label>("scoreLabel");
            _scorePercent = root.Q<Label>("scorePercent");
            _goldLabel = root.Q<Label>("goldLabel");
            _timerLabel = root.Q<Label>("timerLabel");
            _storyLabel = root.Q<Label>("storyLabel");
        }

        public void ShowProgress(BoardRun run)
        {
            var freeflow = run is { IsFreeflow: true };
            _progress.EnableInClassList("progress--freeflow", freeflow);
            _progress.EnableInClassList("progress--campaign", run is { Campaign: not null });
            var answered = run?.AnsweredCount ?? 0;
            var count = run?.Count ?? 0;
            var score = run?.Score ?? 0;
            // Freeflow has no fixed total, so no share answered and no bar: only the score's.
            _progressLabel.text = run == null ? string.Empty
                : freeflow ? $"Answered {answered}"
                : $"Answered {answered}/{count}";
            var percent = count == 0 ? 0 : Mathf.RoundToInt(100f * answered / count);
            _progressPercent.text = $"{percent}%";
            _progressFill.style.width = Length.Percent(percent);
            _scoreLabel.text = run == null ? string.Empty : $"Score {score}/{answered}";
            _scorePercent.text = run == null ? string.Empty : $"{ExamPass.Percent(score, answered)}%";
            var passing = ExamPass.IsPassing(score, answered);
            _scorePercent.EnableInClassList("progress__percent--passing", passing);
            _scorePercent.EnableInClassList("progress__percent--failing", answered > 0 && !passing);
            _goldLabel.text = (run?.Gold ?? 0).ToString("N0", CultureInfo.InvariantCulture);
        }

        /// <summary>Called every frame; the label changes once a second.</summary>
        public void ShowTime(int seconds)
        {
            if (seconds == _shownSeconds)
                return;
            _shownSeconds = seconds;
            _timerLabel.text = BoardClock.Format(seconds);
        }

        /// <summary>Where a story walk stands; empty hides it.</summary>
        public void ShowStory(string line) => _storyLabel.SetTextOrHide(line);
    }
}
