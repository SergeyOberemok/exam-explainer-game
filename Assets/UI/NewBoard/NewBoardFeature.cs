using System;
using System.Linq;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>The new-board modal: loads what a board can hold and asks for the one the player chose.</summary>
    sealed class NewBoardFeature : IModal, IDisposable
    {
        const string FailedText = "Couldn't load the problems, chapters and tags from the server.";

        readonly GameContext _game;
        readonly NewBoardView _view;
        readonly RequestScope _request = new();

        public NewBoardFeature(VisualElement root, GameContext game)
        {
            _game = game;
            _view = new NewBoardView(root, BoardChoiceStore.LoadNewOnly());
            _view.StartRequested += request => StartRequested?.Invoke(request);
            _view.CloseRequested += Close;
            _view.RetryRequested += LoadOptions;
            _view.KindChanged += OnKindChanged;
        }

        /// <summary>The player asked for this board.</summary>
        public event Action<BoardRequest> StartRequested;

        /// <summary>The player dismissed the modal without starting a board: back to what it covered.</summary>
        public event Action Dismissed;

        public bool IsOpen => _view.IsOpen;

        /// <summary>Opens on <paramref name="current"/>, the board last chosen.</summary>
        public void Open(BoardRequest current)
        {
            if (IsOpen)
                return;
            _game.Modals.CloseAll(this);
            _view.SetCanLearn(_game.CanLearn);
            _view.Open(current, BoardChoiceStore.LoadStory());
            // Freeflow needs no lists; an exam's load when it is chosen.
            if (!_view.HasOptions && !_view.IsFreeflow)
                LoadOptions();
        }

        public void HandleKeys()
        {
            if (Keys.Escape || Keys.Pressed(Key.N))
            {
                Close();
                return;
            }
            if (Keys.Pressed(Key.T))
                _view.ToggleMode();
            if (Keys.Pressed(Key.E))
                _view.ToggleKind();
            if (Keys.Pressed(Key.L))
                _view.ToggleNewOnly();
            if (Keys.Pressed(Key.W))
                _view.ToggleStory();
            if (Keys.Horizontal != 0)
                _view.MoveFilter(Keys.Horizontal);
            else if (Keys.Vertical != 0)
                _view.MoveSelection(Keys.Vertical);
            else if (Keys.Next)
                _view.Start();
        }

        public void Close()
        {
            Hide();
            Dismissed?.Invoke();
        }

        /// <summary>Closes it because a board starts, so nothing it covered comes back.</summary>
        public void Hide()
        {
            _request.Cancel();
            _view.Close();
        }

        /// <summary>A new server: the options load again on the next open.</summary>
        public void ResetOptions() => _view.ResetOptions();

        public void Dispose()
        {
            _request.Dispose();
            _view.Dispose();
        }

        void OnKindChanged()
        {
            if (IsOpen && !_view.HasOptions)
                LoadOptions();
        }

        /// <summary>Loads the lists of the modal's exam, once per question service and exam.</summary>
        void LoadOptions()
        {
            var kind = _view.Kind;
            var newOnly = _view.NewOnly;
            _view.ShowLoading(_view.LoadingText);
            _request.Run(token => _game.EnsureService().GetBoardOptionsAsync(kind, newOnly, token),
                options =>
                {
                    if (options.Unavailable.Count > 0)
                        Debug.LogWarning($"Couldn't load the board lists for: {string.Join(", ", options.Unavailable)}.");
                    WarnIfProblemColoursRepeat(options);
                    _view.ShowOptions(kind, newOnly, options);
                },
                _ =>
                {
                    // The player switched back to an exam that has its lists: this failure isn't what the modal
                    // shows. The failed exam loads again when it is chosen, since it has no options.
                    if (_view.Kind == kind && _view.NewOnly == newOnly)
                        _view.ShowFailure(FailedText);
                });
        }

        /// <summary>
        /// Crates have <see cref="BoardPalette.ProblemColours"/> colours, and the backend gives each problem a slot of
        /// its own; a slot past them shares a colour with another problem, so the palette needs more slots.
        /// </summary>
        static void WarnIfProblemColoursRepeat(BoardOptions options)
        {
            var past = options.For(BoardFilter.Problem).Count(option => BoardPalette.RepeatsAColour(option.Colour, option.Order));
            if (past > 0)
                Debug.LogWarning($"{past} problem(s) have a colour slot past {BoardPalette.ProblemColours - 1} and " +
                    "share a crate colour with another problem. Raise BoardPalette.ProblemColours and run " +
                    "Tools > ExamCards > Generate Problem Palette.");
        }
    }
}
