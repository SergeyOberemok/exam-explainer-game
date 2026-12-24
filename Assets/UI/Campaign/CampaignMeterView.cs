using ExamCards.Exam;
using UnityEngine.UIElements;
using static ExamCards.UI.UiElements;

namespace ExamCards.UI
{
    /// <summary>The header's campaign meter: its name, a segment per level (fuller is worse) and the level's name.</summary>
    sealed class CampaignMeterView
    {
        readonly Label _name;
        readonly VisualElement _bar;
        readonly Label _level;

        public CampaignMeterView(VisualElement root)
        {
            Root = root.Q("campaignMeter");
            _name = root.Q<Label>("campaignMeterName");
            _bar = root.Q("campaignMeterBar");
            _level = root.Q<Label>("campaignMeterLevel");
        }

        public VisualElement Root { get; }

        /// <summary>Hidden without a campaign.</summary>
        public void Show(BoardRun run)
        {
            var campaign = run?.Campaign;
            Root.SetVisible(campaign != null);
            if (campaign == null)
                return;
            var levels = campaign.MeterLevels;
            var level = run.MeterLevel;
            _name.text = campaign.MeterName;
            _level.text = levels[level];
            if (_bar.childCount != levels.Count)
            {
                _bar.Clear();
                for (var i = 0; i < levels.Count; i++)
                    _bar.Add(Passive("campaign-meter__segment"));
            }
            var middle = CampaignMeter.StartLevel(levels.Count);
            _bar.EnableInClassList("campaign-meter__bar--good", level < middle);
            _bar.EnableInClassList("campaign-meter__bar--bad", level > middle);
            for (var i = 0; i < levels.Count; i++)
                _bar[i].EnableInClassList("campaign-meter__segment--on", i <= level);
        }
    }
}
