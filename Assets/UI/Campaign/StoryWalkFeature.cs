using System;
using ExamCards.Exam;
using UnityEngine;

namespace ExamCards.UI
{
    /// <summary>
    /// The lines of a story walk: the header's chapter and station, and the banner as a station opens. A campaign has
    /// its own (<see cref="CampaignLines"/>). Nothing shows on a free board.
    /// </summary>
    sealed class StoryWalkFeature
    {
        readonly GameContext _game;
        readonly HeaderView _header;
        readonly BoardView _board;
        readonly CampaignFeature _campaign;

        // The story's chapters, per question service and exam; empty until loaded.
        StoryCatalog _catalog = StoryCatalog.Empty;
        (IQuestionService Service, ExamKind Kind) _catalogFor;

        public StoryWalkFeature(GameContext game, HeaderView header, BoardView board, CampaignFeature campaign)
        {
            _game = game;
            _header = header;
            _board = board;
            _campaign = campaign;
        }

        BoardRun Run => _game.Run;

        /// <summary>The header's line.</summary>
        public void RenderProgress() => _header.ShowStory(
            _campaign.IsActive ? CampaignLines.Progress(Run.Campaign, Run.Walk, Run.CurrentStep)
            : Run is { IsStory: true } ? StoryLines.Progress(Run.Walk, Run.CurrentStep, _catalog)
            : null);

        /// <summary>
        /// Says which station the walk has just opened, once each: the chapter's lines as it enters one.
        /// </summary>
        public void Announce()
        {
            RenderProgress();
            if (Run is not { IsStory: true } || _game.View != ScreenView.Board)
                return;
            var step = Run.TakeOpenedStep();
            // An act whose intro came after it was announced is announced again, with it.
            if (step < 0)
                step = Run.TakeLateIntro();
            if (step < 0)
                return;
            // A campaign opens with its own page; later acts with a line on the board.
            if (!_campaign.IsActive)
                _board.ShowBanner(StoryLines.Opened(Run.Walk, step, _catalog), story: true);
            else if (Run.AnsweredCount == 0)
                _campaign.ShowPage();
            else
                _board.ShowBanner(CampaignLines.Opened(Run.Campaign, Run.Walk, step), story: true);
        }

        /// <summary>A sealed crate was clicked: says which station comes first.</summary>
        public void ExplainSealed() =>
            _board.ShowBanner(_campaign.IsActive ? CampaignLines.Sealed : StoryLines.Sealed(Run.CurrentWalkStep), story: true);

        /// <summary>
        /// Loads the story's chapters for the run's lines, once per question service and exam. Without them the lines
        /// name chapters by key; a failure only leaves them so.
        /// </summary>
        public void LoadCatalog(ExamKind kind)
        {
            var run = Run;
            var service = _game.Service;
            if (!run.IsStory || run.Campaign != null || service is not IStorySource source)
                return;
            if (ReferenceEquals(_catalogFor.Service, service) && _catalogFor.Kind == kind && _catalog.Count > 0)
                return;
            _game.Round.RunShared(
                async token =>
                {
                    try
                    {
                        return await source.GetStoryAsync(kind, token);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        Debug.LogWarning($"Couldn't load the story's chapters: {e.Message}");
                        return null;
                    }
                },
                catalog =>
                {
                    if (catalog == null)
                        return;
                    _catalog = catalog;
                    _catalogFor = (service, kind);
                    if (ReferenceEquals(run, Run))
                        ShowTitles();
                },
                _ => { });
        }

        /// <summary>The run on screen gets the chapter's title, and the opening line it showed without one again.</summary>
        void ShowTitles()
        {
            RenderProgress();
            var step = Run.CurrentStep;
            // A notice such as an expired save's stays: the walk's opening line is only shown again.
            if (_game.View == ScreenView.Board && step == 0 && Run.Walk.IsChapterStart(step) && Run.AnsweredCount == 0
                && !_board.ShowsNotice)
                _board.ShowBanner(StoryLines.Opened(Run.Walk, step, _catalog), story: true);
        }
    }
}
