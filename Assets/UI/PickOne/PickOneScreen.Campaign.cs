using System;
using System.Threading;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// A campaign on the screen (<see cref="Campaign"/>, a story board of a domain that has one): the header's meter,
    /// the doors in an answered question's debrief, the way back, and the story-so-far modal. On any other board
    /// <see cref="IsCampaign"/> is false and all of it stays hidden.
    /// </summary>
    public sealed partial class PickOneScreen
    {
        VisualElement _campaignMeter;
        Label _campaignMeterName;
        VisualElement _campaignMeterBar;
        Label _campaignMeterLevel;
        Button _cameFromButton;
        Label _resultsStory;
        CampaignThreadView _thread;
        CampaignView _campaignView;

        // Between tries for the ending, which no later answer would ask for.
        const float CampaignRetrySeconds = 3f;

        bool IsCampaign => _run is { Campaign: not null };

        void EnableCampaign(VisualElement root)
        {
            _campaignMeter = root.Q("campaignMeter");
            _campaignMeterName = root.Q<Label>("campaignMeterName");
            _campaignMeterBar = root.Q("campaignMeterBar");
            _campaignMeterLevel = root.Q<Label>("campaignMeterLevel");
            _campaignMeter.RegisterCallback<ClickEvent>(OnCampaignMeterClicked);
            _cameFromButton = root.Q<Button>("cameFromButton");
            _cameFromButton.clicked += GoBackToQuestion;
            _resultsStory = root.Q<Label>("resultsStory");
            _thread = new CampaignThreadView(root);
            _thread.DoorChosen += GoThroughDoor;
            _campaignView = new CampaignView(root);
            _campaignView.CloseRequested += CloseCampaign;
        }

        void DisableCampaign()
        {
            _campaignMeter?.UnregisterCallback<ClickEvent>(OnCampaignMeterClicked);
            if (_cameFromButton != null)
                _cameFromButton.clicked -= GoBackToQuestion;
            if (_thread != null)
                _thread.DoorChosen -= GoThroughDoor;
            if (_campaignView != null)
            {
                _campaignView.CloseRequested -= CloseCampaign;
                _campaignView.Dispose();
                _campaignView = null;
            }
        }

        /// <summary>The header's meter: its name, a segment per level (fuller is worse) and the level's name.</summary>
        void RenderCampaignMeter()
        {
            _campaignMeter.EnableInClassList(HiddenClass, !IsCampaign);
            _progress.EnableInClassList("progress--campaign", IsCampaign);
            if (!IsCampaign)
                return;
            var levels = _run.Campaign.MeterLevels;
            var level = _run.MeterLevel;
            _campaignMeterName.text = _run.Campaign.MeterName;
            _campaignMeterLevel.text = levels[level];
            if (_campaignMeterBar.childCount != levels.Count)
            {
                _campaignMeterBar.Clear();
                for (var i = 0; i < levels.Count; i++)
                {
                    var segment = new VisualElement { pickingMode = PickingMode.Ignore };
                    segment.AddToClassList("campaign-meter__segment");
                    _campaignMeterBar.Add(segment);
                }
            }
            var middle = CampaignMeter.StartLevel(levels.Count);
            _campaignMeterBar.EnableInClassList("campaign-meter__bar--good", level < middle);
            _campaignMeterBar.EnableInClassList("campaign-meter__bar--bad", level > middle);
            for (var i = 0; i < levels.Count; i++)
                _campaignMeterBar[i].EnableInClassList("campaign-meter__segment--on", i <= level);
        }

        /// <summary>The doors and the way back of the question on screen.</summary>
        void RenderCampaign(bool debrief)
        {
            RenderCampaignMeter();
            // Going on from question to question never passes the board, which sets it otherwise.
            if (IsCampaign)
                RenderStoryProgress();
            _thread.Bind(IsCampaign && debrief ? _run : null, _session.Current.Id);
            _cameFromButton.EnableInClassList(HiddenClass, !IsCampaign || _run.CameFrom == null);
            _cameFromButton.SetEnabled(!_session.IsBusy);
        }

        /// <summary>The way on along the path from the question on screen, or null.</summary>
        DoorOffer ContinueOffer()
        {
            if (!IsCampaign || _session == null)
                return null;
            var offers = _run.Offers(_session.Current.Id);
            return offers.Count > 0 && offers[0].IsContinue ? offers[0] : null;
        }

        void GoThroughDoor(DoorOffer offer)
        {
            if (offer == null || !IsCampaign || _view != ScreenView.Question || _session == null || _session.IsBusy)
                return;
            // Opened before the trail changes: a sealed crate can't be offered, but nothing should move if one were.
            if (!_run.TryOpen(offer.QuestionId, out var session))
                return;
            _run.GoThrough(_session.Current.Id, offer.QuestionId);
            PlayQuestion(session);
        }

        /// <summary>J and K: the first and second side door.</summary>
        void GoThroughSideDoor(int index)
        {
            if (!IsCampaign || _session == null)
                return;
            foreach (var offer in _run.Offers(_session.Current.Id))
            {
                if (offer.IsContinue || index-- > 0)
                    continue;
                GoThroughDoor(offer);
                return;
            }
        }

        /// <summary>Came from (B): the question before, as the player left it.</summary>
        void GoBackToQuestion()
        {
            if (!IsCampaign || _view != ScreenView.Question || _session is not { IsBusy: false } || _run.CameFrom == null)
                return;
            if (_run.TryOpen(_run.GoBack(), out var session))
                PlayQuestion(session, type: false);
        }

        /// <summary>The campaign's keys on a question; true when one was pressed.</summary>
        bool HandleCampaignKeys(Keyboard keyboard)
        {
            if (!IsCampaign)
                return false;
            if (keyboard[Key.C].wasPressedThisFrame)
                OpenCampaign();
            else if (_view != ScreenView.Question)
                return false;
            else if (keyboard[Key.B].wasPressedThisFrame)
                GoBackToQuestion();
            else if (keyboard[Key.J].wasPressedThisFrame)
                GoThroughSideDoor(0);
            else if (keyboard[Key.K].wasPressedThisFrame)
                GoThroughSideDoor(1);
            else
                return false;
            return true;
        }

        /// <summary>
        /// Reads the texts an act's last answer has earned and shows them where they belong. A failure only leaves them
        /// out: the next answer, or the board, asks again, and the results, which nothing follows, keep trying a while.
        /// </summary>
        async void LoadCampaignTexts()
        {
            var run = _run;
            if (run == null || _roundCancellation == null)
                return;
            try
            {
                if (!await run.LoadCampaignTextsAsync(() => _boardFinished && run == _run,
                        async token => await Awaitable.WaitForSecondsAsync(CampaignRetrySeconds, token),
                        e => Debug.LogWarning($"Couldn't load the campaign's texts: {e.Message}", this),
                        _roundCancellation.Token))
                    return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (run != _run || _campaignView == null)
                return;
            if (_campaignView.IsOpen)
                _campaignView.Bind(run);
            if (_view == ScreenView.Question && _session != null)
                RenderPrompt();
            if (_boardFinished)
                RenderCampaignEnding();
            else if (_view == ScreenView.Board && !_boardView.ShowsNotice)
                AnnounceStoryStep();
        }

        /// <summary>The results' story: where the meter ended and the ending it earned.</summary>
        void RenderCampaignEnding()
        {
            var ending = IsCampaign ? _run.Ending : string.Empty;
            _resultsStory.text = IsCampaign
                ? $"{_run.Campaign.MeterName}: {_run.Campaign.MeterLevels[_run.MeterLevel]}\n{ending}".Trim()
                : string.Empty;
            _resultsStory.EnableInClassList(HiddenClass, !IsCampaign);
        }

        void OnCampaignMeterClicked(ClickEvent evt) => OpenCampaign();

        void OpenCampaign()
        {
            if (!IsCampaign)
                return;
            CloseSearch();
            CloseSettings();
            CloseLegend();
            CloseMap();
            CloseAnswerInfo();
            if (_typing.IsPlaying)
                _typing.Complete();
            LoadCampaignTexts();
            _campaignView.Open(_run);
        }

        void CloseCampaign() => _campaignView?.Close();
    }
}
