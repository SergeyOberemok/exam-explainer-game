using System;
using System.Collections.Generic;
using ExamCards.Exam;
using ExamCards.Exam.Api;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The search modal, through which a freeflow game is played: finds questions of either exam and adds the one
    /// chosen to the round. Boards have no search: a searched question would be played off them.
    /// </summary>
    sealed class SearchFeature : IModal, IDisposable
    {
        const string HintText = "Type at least 2 characters to search all questions.";
        const string SearchingText = "Searching…";
        const string FailedText = "Search failed. Check the connection and try again.";
        const string UnavailableText = "Search is unavailable.";
        const string AddingText = "Adding the question to this round…";
        const string AddFailedText = "Could not add that question. Choose it again to retry.";
        const string QuestionChangedText =
            "That question was edited since this board started. Start a new board to play it.";
        const string RoundFullText =
            "This game holds 500 questions, the most it can. End it and start a new one to keep playing.";
        const string NoRoundText = "Wait for the round to load, then choose a question.";

        readonly GameContext _game;
        readonly SearchPanelView _view;
        readonly VisualElement _button;
        readonly RequestScope _search = new();
        readonly Subscriptions _subscriptions = new();

        IReadOnlyList<Question> _results = Array.Empty<Question>();

        /// <summary>The question last played from here; once it is answered the search is used up.</summary>
        string _playedId;

        public SearchFeature(VisualElement root, GameContext game)
        {
            _game = game;
            _view = new SearchPanelView(root);
            _view.CloseRequested += Close;
            _view.TextChanged += OnTextChanged;
            _view.Chosen += Choose;
            _button = root.Q("searchButton");
            _subscriptions.Click(_button, Open);
        }

        /// <summary>The chosen question, ready to be played.</summary>
        public event Action<ExamSession> QuestionChosen;

        public bool IsOpen => _view.IsOpen;

        /// <summary>Only in the freeflow game, and not over its results.</summary>
        public bool CanOpen => _game.IsFreeflow && !_game.IsFinished && _game.Session is not { IsFinished: true };

        /// <summary>The header's button shows only where search works.</summary>
        public void RenderButton() => _button.SetVisible(_game.IsFreeflow);

        public void Open()
        {
            if (!CanOpen)
                return;
            // Until the question played from the last search is answered (left, or still to be solved in exploration),
            // the search stays, so the player can find it again.
            if (_game.Run.IsAnswered(_playedId) && !_game.Run.IsUnsolved(_playedId))
                Clear();
            // The game may have moved on since the last search, so the rows' state chips are drawn afresh.
            _view.ShowResults(_results, StateOf);
            _view.Open();
        }

        public void HandleKeys()
        {
            if (Keys.Escape)
                Close();
            else if (Keys.Vertical != 0)
                _view.MoveSelection(Keys.Vertical);
            else if (Keys.Enter)
                _view.ChooseSelected();
        }

        public void Close()
        {
            _search.Cancel();
            _view.Close();
        }

        /// <summary>Empties the text and the results, for a new round.</summary>
        public void Clear()
        {
            _playedId = null;
            _results = Array.Empty<Question>();
            _view.Reset(HintText);
        }

        public void Dispose()
        {
            _search.Dispose();
            _subscriptions.Dispose();
            _view.Dispose();
        }

        void OnTextChanged(string text)
        {
            _search.Cancel();
            if (text == null)
            {
                ShowResults(Array.Empty<Question>(), HintText);
                return;
            }
            if (_game.Service is not IQuestionSearch search)
            {
                _view.ShowMessage(UnavailableText);
                return;
            }
            _view.ShowMessage(SearchingText);
            _search.Run(token => search.SearchAsync(text, token),
                results => ShowResults(results, results.Count == 0
                    ? $"No playable questions match “{text}”."
                    : $"{UiElements.Plural(results.Count, "question")} found. Choose one to play it now."),
                e => _view.ShowMessage(RequestErrors.Describe(e, FailedText)));
        }

        void ShowResults(IReadOnlyList<Question> results, string message)
        {
            _results = results;
            _view.ShowResults(results, StateOf);
            _view.ShowMessage(message);
        }

        SearchResultState StateOf(Question question)
        {
            var run = _game.Run;
            if (run == null)
                return SearchResultState.New;
            // Before Current: the question on screen can be unsolved too, and this says more.
            if (run.IsUnsolved(question.Id))
                return SearchResultState.Unsolved;
            if (run.IsAnswered(question.Id))
                return SearchResultState.Answered;
            if (_game.Session?.Current.Id == question.Id)
                return SearchResultState.Current;
            // A question found by search and opened before is in the round too, though not on the board.
            if (run.IndexOf(question.Id) >= 0 || run.Has(question.Id))
                return SearchResultState.InRound;
            return _game.Service is ILearnedQuestions learned && learned.IsLearned(question.Id)
                ? SearchResultState.Learned
                : SearchResultState.New;
        }

        /// <summary>
        /// Plays the chosen question, adding it to the round first unless the run has it. A failure keeps the modal
        /// open, so the player can choose again.
        /// </summary>
        void Choose(Question question)
        {
            var run = _game.Run;
            if (run == null || !_game.Round.IsActive)
            {
                _view.ShowMessage(NoRoundText);
                return;
            }
            if (_game.IsFinished || _game.IsBusy)
                return;
            if (_game.Session?.Current.Id == question.Id)
            {
                _playedId = question.Id;
                Close();
                return;
            }
            if (run.TryOpen(question.Id, out var known))
            {
                Play(known);
                return;
            }

            _view.ShowMessage(AddingText);
            _game.Round.RunShared(
                async token =>
                {
                    await run.AddQuestionAsync(question.Id, token);
                    return true;
                },
                _ =>
                {
                    // Closed while the question was being added, or a request started meanwhile: stay where the
                    // player is. The question waits in the round unopened, so it doesn't count as played.
                    if (run == _game.Run && IsOpen && !_game.IsBusy && run.TryOpen(question.Id, out var session))
                        Play(session);
                },
                e =>
                {
                    if (run == _game.Run)
                        _view.ShowMessage(AddFailureText(e));
                });
        }

        void Play(ExamSession session)
        {
            _playedId = session.Current.Id;
            Close();
            QuestionChosen?.Invoke(session);
        }

        static string AddFailureText(Exception e) => e switch
        {
            ApiException { Code: ApiErrorCodes.QuestionChanged } => QuestionChangedText,
            // Retrying can never work: the round has no room left.
            ApiException { Code: ApiErrorCodes.RoundFull } => RoundFullText,
            _ => RequestErrors.Describe(e, AddFailedText),
        };
    }
}
