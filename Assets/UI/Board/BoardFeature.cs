using System;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The board view: the crates (<see cref="BoardView"/>) over the floor (<see cref="CrateBoard"/>), laid out once
    /// per run. A freeflow game has no crates: the same view is its home, with Search and End Game.
    /// </summary>
    sealed class BoardFeature : IDisposable
    {
        const string LoadingText = "Loading questions…";
        const string ResumingText = "Resuming your board…";
        const string MissingText =
            "The board is not set up. In the Editor, run Tools ▸ ExamCards ▸ Setup PickOne Scene.";
        const string FreeflowStartText = "Freeflow: search for any question of either exam [/], answer it, then " +
            "search for the next. End the game whenever you like.";

        readonly GameContext _game;
        readonly BoardSaves _saves;
        readonly CrateBoard _floor;

        /// <summary>Where the run's crates are; made once the run is loaded and the board's area has a size.</summary>
        CrateBoardLayout _layout;

        /// <param name="floor">The scene's floor; null when the scene isn't set up.</param>
        public BoardFeature(VisualElement root, GameContext game, BoardSaves saves, CrateBoard floor)
        {
            _game = game;
            _saves = saves;
            _floor = floor;
            View = new BoardView(root);
            View.AreaChanged += Fit;
        }

        /// <summary>The crates were drawn for the first time, in an area whose shape is now worth saving.</summary>
        public event Action LaidOut;

        public BoardView View { get; }

        /// <summary>Clears the board for a new round and shows it loading.</summary>
        public void Reset()
        {
            _layout = null;
            HideFloor();
            View.ShowBanner(null);
            ShowLoading(resuming: false);
        }

        public void ShowLoading(bool resuming) => View.ShowMessage(resuming ? ResumingText : LoadingText);

        /// <summary>Shows the loaded run; false when the scene has no board to show it on.</summary>
        public bool Show()
        {
            if (_game.Run.IsFreeflow)
            {
                ShowFreeflowHome();
                return true;
            }
            if (_floor == null || !_floor.IsReady)
            {
                Debug.LogError(MissingText);
                View.ShowMessage(MissingText);
                return false;
            }
            Fit();
            return true;
        }

        /// <summary>Back on the board: only the crates just played, and what they opened, change.</summary>
        public void Refresh()
        {
            var run = _game.Run;
            if (run.IsFreeflow)
            {
                ShowFreeflowHome();
                return;
            }
            if (_layout != null)
            {
                if (View.Refresh(_layout, run.StateOf, run.IsUnsolved, run.IsSkillEarned, CurrentCrates()))
                    ShowPaths();
                else
                    Bind();
            }
            Fit();
        }

        /// <param name="visible">False hides the floor too; it shows again once <see cref="Fit"/> has fitted it.</param>
        public void SetVisible(bool visible)
        {
            View.SetVisible(visible);
            if (!visible)
                HideFloor();
        }

        /// <summary>
        /// Draws the run's board into the area it has now. The first time, the area's shape sizes the grid; later only
        /// the tiles are refitted, so the crates never move around.
        /// </summary>
        public void Fit()
        {
            var run = _game.Run;
            if (run == null || run.IsFreeflow || _floor == null || !_floor.IsReady || _game.View != ScreenView.Board)
                return;
            var area = View.Area;
            if (area == Rect.zero)
                return;

            var first = _layout == null;
            if (first)
            {
                // A resumed board keeps the shape it was laid out for, so its crates are where they were.
                if (!(_saves.AreaAspect > 0f))
                    _saves.AreaAspect = area.width / area.height;
                _layout = CrateBoardLayout.Compute(run.Questions, _saves.AreaAspect);
                _floor.Show(_layout);
                Bind();
            }
            _floor.Fit(area, View.PanelSize);
            _floor.SetVisible(true);
            if (first)
                LaidOut?.Invoke();
        }

        public void Dispose()
        {
            View.Dispose();
            HideFloor();
        }

        void HideFloor()
        {
            if (_floor != null)
                _floor.SetVisible(false);
        }

        /// <summary>Draws the crates, with which have been opened and how that went.</summary>
        void Bind()
        {
            var run = _game.Run;
            View.Bind(_layout, run.Questions, run.StateOf, run.IsUnsolved, run.IsSecret, run.IsSkillEarned, CurrentCrates());
            ShowPaths();
        }

        void ShowPaths()
        {
            var run = _game.Run;
            if (run.Campaign != null)
                View.ShowPaths(run.NextCrate, run.OpenDoors());
        }

        /// <summary>
        /// Which crates are of the story walk's station being played and still to answer (framed on the board), or a
        /// campaign's next one; null without a walk. The station is worked out once per call.
        /// </summary>
        Func<int, bool> CurrentCrates()
        {
            var run = _game.Run;
            if (!run.IsStory)
                return null;
            if (run.Campaign != null)
            {
                var next = run.NextCrate;
                return crate => crate == next;
            }
            var step = run.CurrentStep;
            return crate => run.Walk.StepOf(crate) == step && !run.IsCrateSettled(crate);
        }

        /// <summary>The score so far, Search and End Game.</summary>
        void ShowFreeflowHome()
        {
            var answered = _game.Run.AnsweredCount;
            View.ShowFreeflow(answered == 0
                ? FreeflowStartText
                : $"Answered {answered} · Score {_game.Run.Score}. Search for the next question [/], or end the game.");
        }
    }
}
