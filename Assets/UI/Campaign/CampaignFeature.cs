using System;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using static ExamCards.UI.UiElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The campaign of a story board that has one: the header's meter, the story so far (C), the doors from question
    /// to question and the way back. Without a campaign everything here stays hidden and every key does nothing.
    /// </summary>
    sealed class CampaignFeature : IModal, IDisposable
    {
        /// <summary>How long the results wait before they ask for the ending again.</summary>
        const float RetrySeconds = 3f;

        readonly GameContext _game;
        readonly CampaignView _view;
        readonly CampaignMeterView _meter;
        readonly CampaignThreadView _thread;
        readonly Button _cameFromButton;
        readonly Subscriptions _subscriptions = new();

        public CampaignFeature(VisualElement root, GameContext game)
        {
            _game = game;
            _view = new CampaignView(root);
            _view.CloseRequested += Close;
            _meter = new CampaignMeterView(root);
            _subscriptions.Click(_meter.Root, Open);
            _thread = new CampaignThreadView(root);
            _thread.DoorChosen += GoThrough;
            _cameFromButton = root.Q<Button>("cameFromButton");
            _subscriptions.Click(_cameFromButton, GoBack);
        }

        /// <summary>A door was taken, or the way back: play this question.</summary>
        /// <remarks>The flag is false for a question being returned to, which shows whole at once.</remarks>
        public event Action<ExamSession, bool> QuestionChosen;

        /// <summary>The page is about to cover the question, so the question should show whole.</summary>
        public event Action Opening;

        /// <summary>Texts the last answer earned have arrived: draw again whatever shows them.</summary>
        public event Action TextsLoaded;

        public bool IsActive => _game.Run is { Campaign: not null };

        public bool IsOpen => _view.IsOpen;

        /// <summary>The way on along the path from the question on screen, or null.</summary>
        public DoorOffer ContinueOffer
        {
            get
            {
                if (!IsActive || _game.Session == null)
                    return null;
                var offers = _game.Run.Offers(_game.Session.Current.Id);
                return offers.Count > 0 && offers[0].IsContinue ? offers[0] : null;
            }
        }

        /// <summary>The results' story: where the meter ended and the ending it earned; null without a campaign.</summary>
        public string EndingText
        {
            get
            {
                if (!IsActive)
                    return null;
                var run = _game.Run;
                return $"{run.Campaign.MeterName}: {run.Campaign.MeterLevels[run.MeterLevel]}\n{run.Ending}".Trim();
            }
        }

        /// <summary>The player's own opening, from the meter or C.</summary>
        public void Open()
        {
            if (!IsActive)
                return;
            _game.Modals.CloseAll(this);
            ShowPage();
        }

        /// <summary>The page a new campaign opens with. A modal the player has open stays above it.</summary>
        public void ShowPage()
        {
            Opening?.Invoke();
            LoadTexts();
            _view.Open(_game.Run);
        }

        public void HandleKeys()
        {
            if (Keys.Escape || Keys.Pressed(Key.C) || Keys.Next)
                Close();
        }

        public void Close() => _view.Close();

        public void RenderMeter() => _meter.Show(_game.Run);

        /// <summary>The doors and the way back of the question on screen.</summary>
        /// <param name="debrief">The debrief shows, which opens with the doors.</param>
        public void RenderQuestion(bool debrief)
        {
            _thread.Bind(IsActive && debrief ? _game.Run : null, _game.Session.Current.Id);
            _cameFromButton.SetVisible(IsActive && _game.Run.CameFrom != null);
            _cameFromButton.SetEnabled(!_game.Session.IsBusy);
        }

        /// <summary>The campaign's keys on the board and on a question; true when one was pressed.</summary>
        public bool HandleGameKeys()
        {
            if (!IsActive)
                return false;
            if (Keys.Pressed(Key.C))
                Open();
            else if (_game.View != ScreenView.Question)
                return false;
            else if (Keys.Pressed(Key.B))
                GoBack();
            else if (Keys.Pressed(Key.J))
                GoThroughSideDoor(0);
            else if (Keys.Pressed(Key.K))
                GoThroughSideDoor(1);
            else
                return false;
            return true;
        }

        public void GoThrough(DoorOffer offer)
        {
            if (offer == null || !CanLeaveQuestion)
                return;
            // Opened before the trail changes: a sealed crate can't be offered, but nothing should move if one were.
            if (!_game.Run.TryOpen(offer.QuestionId, out var session))
                return;
            _game.Run.GoThrough(_game.Session.Current.Id, offer.QuestionId);
            QuestionChosen?.Invoke(session, true);
        }

        /// <summary>
        /// Reads the texts an act's last answer has earned. A failure only leaves them out: the next answer, or the
        /// board, asks again, and the results, which nothing follows, keep trying a while.
        /// </summary>
        public void LoadTexts()
        {
            var run = _game.Run;
            if (run == null || !_game.Round.IsActive)
                return;
            _game.Round.RunShared(
                token => run.LoadCampaignTextsAsync(() => _game.IsFinished && run == _game.Run,
                    async retryToken => await Awaitable.WaitForSecondsAsync(RetrySeconds, retryToken),
                    e => Debug.LogWarning($"Couldn't load the campaign's texts: {e.Message}"),
                    token),
                loaded =>
                {
                    if (!loaded || run != _game.Run)
                        return;
                    if (IsOpen)
                        _view.Bind(run);
                    TextsLoaded?.Invoke();
                },
                _ => { });
        }

        public void Dispose()
        {
            _subscriptions.Dispose();
            _view.Dispose();
        }

        bool CanLeaveQuestion =>
            IsActive && _game.View == ScreenView.Question && _game.Session is { IsBusy: false };

        /// <summary>J and K: the first and second side door.</summary>
        void GoThroughSideDoor(int index)
        {
            if (!CanLeaveQuestion)
                return;
            foreach (var offer in _game.Run.Offers(_game.Session.Current.Id))
            {
                if (offer.IsContinue || index-- > 0)
                    continue;
                GoThrough(offer);
                return;
            }
        }

        /// <summary>Came from (B): the question before, as the player left it.</summary>
        void GoBack()
        {
            if (CanLeaveQuestion && _game.Run.CameFrom != null && _game.Run.TryOpen(_game.Run.GoBack(), out var session))
                QuestionChosen?.Invoke(session, false);
        }
    }
}
