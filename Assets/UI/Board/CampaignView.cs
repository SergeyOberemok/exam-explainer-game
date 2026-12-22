using System;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The campaign's story so far, in the legend's frame: the goal and opening, the meter, each act with the texts the
    /// answers have earned, and the ending. It opens by itself on a new campaign and from the header's meter (C).
    /// </summary>
    sealed class CampaignView : IDisposable
    {
        const string HiddenClass = "map--hidden";

        readonly VisualElement _overlay;
        readonly VisualElement _closeButton;
        readonly Label _title;
        readonly Label _goal;
        readonly ScrollView _scroll;
        readonly VisualElement _body;
        readonly Button _play;

        public CampaignView(VisualElement root)
        {
            _overlay = root.Q("campaignOverlay");
            _closeButton = root.Q("campaignCloseButton");
            _title = root.Q<Label>("campaignTitle");
            _goal = root.Q<Label>("campaignGoal");
            _scroll = root.Q<ScrollView>("campaignScroll");
            _body = root.Q("campaignBody");
            _play = root.Q<Button>("campaignPlayButton");
            _overlay.RegisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.RegisterCallback<ClickEvent>(OnCloseClicked);
            _play.clicked += OnPlay;
        }

        public event Action CloseRequested;

        public bool IsOpen => !_overlay.ClassListContains(HiddenClass);

        public void Open(BoardRun run)
        {
            Bind(run);
            _scroll.scrollOffset = Vector2.zero;
            _overlay.RemoveFromClassList(HiddenClass);
        }

        public void Close() => _overlay.AddToClassList(HiddenClass);

        public void Dispose()
        {
            _overlay.UnregisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.UnregisterCallback<ClickEvent>(OnCloseClicked);
            _play.clicked -= OnPlay;
        }

        /// <summary>Fills the modal; also when an act's texts arrive while it is open.</summary>
        public void Bind(BoardRun run)
        {
            _body.Clear();
            var campaign = run?.Campaign;
            if (campaign == null)
                return;
            _title.text = campaign.Title;
            _goal.text = campaign.Goal;
            Add(campaign.Opening, "campaign__text");

            var level = run.MeterLevel;
            var meter = new VisualElement();
            meter.AddToClassList("campaign__levels");
            var name = new Label(campaign.MeterName) { enableRichText = false };
            name.AddToClassList("campaign__meter-name");
            meter.Add(name);
            for (var i = 0; i < campaign.MeterLevels.Count; i++)
            {
                var chip = new Label(campaign.MeterLevels[i]) { enableRichText = false };
                chip.AddToClassList("campaign__level");
                chip.EnableInClassList("campaign__level--now", i == level);
                meter.Add(chip);
            }
            _body.Add(meter);
            Add("A right answer moves it one step to the left, a wrong one a step to the right.", "campaign__hint");

            var current = run.CurrentStep;
            foreach (var step in run.Walk.Steps)
            {
                Add($"Act {step.Index + 1} \u00b7 {CampaignLines.ActTitle(campaign, step)} \u00b7 "
                    + CampaignLines.ActState(run, step.Index),
                    step.Index == current ? "campaign__act--now" : "campaign__act");
                // The run says what may be read: the round's texts can be ahead of a question still being solved.
                var (intro, outro, bridge) = run.ActTexts(step.Index);
                Add(intro, "campaign__text");
                Add(outro, "campaign__text");
                Add(bridge, "campaign__text");
            }
            var ending = run.Ending;
            if (ending.Length > 0)
            {
                Add("The end", "campaign__act--now");
                Add(ending, "campaign__text");
            }
            _play.text = run.AnsweredCount == 0 ? "Begin [Enter]" : "Close [Enter]";
        }

        void Add(string text, string className)
        {
            if (string.IsNullOrEmpty(text))
                return;
            var label = new Label(text) { enableRichText = false };
            label.AddToClassList("campaign__line");
            label.AddToClassList(className);
            _body.Add(label);
        }

        void OnOverlayClicked(ClickEvent evt)
        {
            if (evt.target == _overlay)
                CloseRequested?.Invoke();
        }

        void OnCloseClicked(ClickEvent evt) => CloseRequested?.Invoke();

        void OnPlay() => CloseRequested?.Invoke();
    }
}
