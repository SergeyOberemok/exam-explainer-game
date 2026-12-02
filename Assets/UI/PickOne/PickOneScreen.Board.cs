using System;
using System.Threading;
using ExamCards.Exam;
using ExamCards.Exam.Api;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The board, the screen's first view: one crate per question on a tile map (<see cref="CrateBoard"/> draws
    /// it, <see cref="BoardView"/> lies over it). A crate opens its question in the question view; once answered,
    /// Next goes back to the board, and Esc or the board button leave it at any time no request is running.
    /// </summary>
    public sealed partial class PickOneScreen
    {
        const string BoardLoadingText = "Loading questions…";
        const string BoardMissingText =
            "The board is not set up. In the Editor, run Tools ▸ ExamCards ▸ Setup PickOne Scene.";
        const string BoardClass = "screen--board";

        enum ScreenView
        {
            Board,
            Question,
        }

        [SerializeField] CrateBoard _board;

        BoardView _boardView;
        BoardRun _run;

        /// <summary>Where the run's crates are; made once the run is loaded and the board's area has a size.</summary>
        CrateBoardLayout _layout;

        ScreenView _view;

        /// <summary>The results of a finished board are on screen.</summary>
        bool _boardFinished;

        VisualElement _main;
        Button _boardBackButton;

        void EnableBoard(VisualElement root)
        {
            _main = root.Q("main");
            _boardBackButton = root.Q<Button>("boardBackButton");
            _boardBackButton.clicked += BackToBoard;
            _boardView = new BoardView(root);
            _boardView.CrateChosen += OpenCrate;
            _boardView.RetryRequested += LoadRound;
            _boardView.AreaChanged += UpdateBoard;
        }

        void DisableBoard()
        {
            if (_boardBackButton != null)
                _boardBackButton.clicked -= BackToBoard;
            if (_boardView != null)
            {
                _boardView.CrateChosen -= OpenCrate;
                _boardView.RetryRequested -= LoadRound;
                _boardView.AreaChanged -= UpdateBoard;
                _boardView.Dispose();
                _boardView = null;
            }
            if (_board != null)
                _board.SetVisible(false);
            _run = null;
            _layout = null;
        }

        /// <summary>Clears the board for a new round and shows it loading.</summary>
        void ResetBoard()
        {
            _run = null;
            _layout = null;
            _boardFinished = false;
            if (_board != null)
                _board.SetVisible(false);
            _boardView.ShowMessage(BoardLoadingText);
            SetView(ScreenView.Board);
            RenderProgress();
        }

        void StartBoard(BoardRun run)
        {
            _run = run;
            if (run.LoadError != null)
                Debug.LogWarning($"The board has {run.Count} questions; loading more failed: {run.LoadError.Message}", this);
            if (_board == null || !_board.IsReady)
            {
                Debug.LogError(BoardMissingText, this);
                _boardView.ShowMessage(BoardMissingText);
                return;
            }
            RenderProgress();
            UpdateBoard();
        }

        /// <summary>
        /// Draws the run's board into the area it has now. The first time, the area's shape sizes the grid; later
        /// only the tiles are refitted, so the crates never move around.
        /// </summary>
        void UpdateBoard()
        {
            if (_run == null || _board == null || !_board.IsReady || _view != ScreenView.Board)
                return;
            var area = _boardView.Area;
            if (area == Rect.zero)
                return;

            if (_layout == null)
            {
                _layout = CrateBoardLayout.Compute(_run.Questions, area.width / area.height);
                _board.Show(_layout);
                BindBoard();
            }
            _board.Fit(area, _boardView.PanelSize);
            _board.SetVisible(true);
        }

        /// <summary>Shows which crates have been opened, and how that went.</summary>
        void BindBoard()
        {
            _boardView.Bind(_layout, _run.StateOf);
            for (var i = 0; i < _run.Count; i++)
                _board.SetOpened(i, _run.StateOf(i) != CrateState.Unopened);
        }

        void SetView(ScreenView view)
        {
            _view = view;
            var board = view == ScreenView.Board;
            _main.EnableInClassList(HiddenClass, board);
            _screen.EnableInClassList(BoardClass, board);
            _boardView.SetVisible(board);
            // Shown by UpdateBoard once fitted: until the board view has a layout again, the tiles' fit may be old.
            if (_board != null && !board)
                _board.SetVisible(false);
        }

        void OpenCrate(int index)
        {
            if (_view != ScreenView.Board || _run == null || _boardFinished)
                return;
            PlayQuestion(_run.Open(index));
        }

        /// <summary>Shows a session's question, a crate's or one found by search, in the question view.</summary>
        void PlayQuestion(ExamSession session)
        {
            _typing.Stop();
            CloseCriteria();
            CloseAnswerInfo();
            // A card keeps its face while its text is the same, so another question starts with new cards.
            EnsureCardCount(0);
            _panelView = null;
            _session = session;
            SetView(ScreenView.Question);
            ShowCurrentQuestion();
        }

        /// <summary>Not while a request runs: its result belongs to the question on screen.</summary>
        void BackToBoard()
        {
            if (_view != ScreenView.Question || _session is { IsBusy: true })
                return;

            _typing.Stop();
            CloseMap();
            CloseCriteria();
            CloseAnswerInfo();
            ShowStatus(null);
            _session = null;
            SetView(ScreenView.Board);
            RenderProgress();
            if (_run == null)
                return;
            if (_layout != null)
                BindBoard();
            UpdateBoard();
            if (_run.IsComplete)
                ShowBoardResults();
        }

        void ShowBoardResults()
        {
            _boardFinished = true;
            _resultsScore.text = $"You scored {_run.Score} / {_run.Count}";
            _resultsOverlay.RemoveFromClassList(ResultsHiddenClass);
        }

        /// <summary>The header's progress: how much of the board is answered, and the score.</summary>
        void RenderProgress()
        {
            var answered = _run?.AnsweredCount ?? 0;
            var count = _run?.Count ?? 0;
            _progressLabel.text = _run == null ? string.Empty : $"Answered {answered}/{count} · Score {_run.Score}";
            var percent = count == 0 ? 0 : Mathf.RoundToInt(100f * answered / count);
            _progressPercent.text = $"{percent}%";
            _progressFill.style.width = Length.Percent(percent);
        }

        void HandleBoardKeys(Keyboard keyboard)
        {
            if (keyboard[Key.Slash].wasPressedThisFrame && CanOpenSearch)
            {
                OpenSearch();
                return;
            }
            if ((_loadFailed || _boardFinished) && WasNextKeyPressed(keyboard))
                LoadRound();
        }

        // ---------- search ----------

        SearchResultState GetSearchResultState(Question question)
        {
            if (_run == null)
                return SearchResultState.New;
            if (_run.IsAnswered(question.Id))
                return SearchResultState.Answered;
            if (_session?.Current.Id == question.Id)
                return SearchResultState.Current;
            // A question found by search and opened before is in the round too, though not on the board.
            return _run.IndexOf(question.Id) >= 0 || _run.Has(question.Id)
                ? SearchResultState.InRound
                : SearchResultState.New;
        }

        /// <summary>
        /// Plays the chosen question: its crate's, or one added to the round off the board. A failure keeps the
        /// modal open, so the player can choose again.
        /// </summary>
        async void OnSearchResultChosen(Question question)
        {
            var run = _run;
            if (run == null || _roundCancellation == null)
            {
                _search.ShowMessage(NoRoundText);
                return;
            }
            if (run.IsBusy || _session is { IsBusy: true })
                return;
            if (_session?.Current.Id == question.Id)
            {
                CloseSearch();
                return;
            }

            var token = _roundCancellation.Token;
            _search.ShowMessage(AddingText);

            ExamSession session;
            try
            {
                session = await run.OpenQuestionAsync(question.Id, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested || run != _run)
                    return;
                Debug.LogException(e, this);
                _search.ShowMessage(IsRateLimited(e) ? RateLimitedText : AddFailedText);
                return;
            }

            // Closed while the question was being added, or a request started meanwhile: stay where the player is.
            if (token.IsCancellationRequested || run != _run || !_search.IsOpen || _session is { IsBusy: true })
                return;
            CloseSearch();
            PlayQuestion(session);
        }
    }
}
