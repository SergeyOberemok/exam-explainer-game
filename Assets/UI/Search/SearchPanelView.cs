using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using ExamCards.Exam;
using UnityEngine.UIElements;
using static ExamCards.UI.UiElements;

namespace ExamCards.UI
{
    /// <summary>Where a search result stands in the running exam; shown as a chip on its row.</summary>
    enum SearchResultState
    {
        /// <summary>Not in the exam yet; choosing it adds it to the round.</summary>
        New,
        InRound,
        Current,
        Answered,

        /// <summary>Answered wrong in exploration and neither solved nor given up: it can still be tried.</summary>
        Unsolved,

        /// <summary>Not in this game, and the player learned it before (answered it correctly).</summary>
        Learned,
    }

    /// <summary>
    /// The search modal: a text field, a status line and the results. It debounces typing and reports the text
    /// through <see cref="TextChanged"/>; <see cref="PickOneScreen"/> runs the search and decides what a
    /// chosen result does. Results show the question and its answers but never which answer is right.
    /// </summary>
    sealed class SearchPanelView : ModalView
    {
        const string SelectedClass = "search-result--selected";
        const long DebounceMs = 300;
        const int MaxQuestionPreview = 260;
        const int MaxAnswerPreview = 80;

        static readonly Regex Whitespace = new Regex(@"\s+");
        static readonly char[] LineBreaks = { '\n', '\r' };

        readonly TextField _input;
        readonly Label _status;
        readonly ScrollView _results;
        readonly List<(Question Question, VisualElement Row)> _rows = new();

        IVisualElementScheduledItem _pendingChange;
        string _lastText;
        int _selected = -1;

        public SearchPanelView(VisualElement root)
            : base(root, "searchOverlay", "searchCloseButton")
        {
            _input = root.Q<TextField>("searchInput");
            _status = root.Q<Label>("searchStatus");
            _results = root.Q<ScrollView>("searchResults");

            Subscriptions.On<ChangeEvent<string>>(_input, OnInputChanged);
            Subscriptions.On<KeyDownEvent>(_input, OnInputKeyDown, TrickleDown.TrickleDown);
        }

        /// <summary>The trimmed search text after typing pauses, or null when it is too short to search.</summary>
        public event Action<string> TextChanged;

        public event Action<Question> Chosen;
        public override void Dispose()
        {
            _pendingChange?.Pause();
            base.Dispose();
        }

        /// <summary>Shows the modal with the previous text and results, and focuses the text field.</summary>
        public void Open()
        {
            ShowOverlay();
            // Next frame, so the key that opened the modal isn't typed into the field.
            _input.schedule.Execute(() =>
            {
                _input.Focus();
                _input.SelectAll();
            });
        }

        public override void Close()
        {
            _pendingChange?.Pause();
            _input.Blur();
            base.Close();
        }

        /// <summary>Forgets the text and results, for a new round.</summary>
        public void Reset(string message)
        {
            _pendingChange?.Pause();
            _lastText = null;
            _input.SetValueWithoutNotify(string.Empty);
            ShowResults(Array.Empty<Question>(), _ => SearchResultState.New);
            ShowMessage(message);
        }

        public void ShowMessage(string message) => _status.text = message ?? string.Empty;

        public void ShowResults(IReadOnlyList<Question> results, Func<Question, SearchResultState> stateOf)
        {
            _results.Clear();
            _rows.Clear();
            _selected = -1;
            foreach (var question in results)
            {
                var row = MakeRow(question, stateOf(question), _rows.Count);
                _results.Add(row);
                _rows.Add((question, row));
            }
            Select(0);
            _results.scrollOffset = UnityEngine.Vector2.zero;
        }

        /// <summary>Moves the highlighted result up (-1) or down (+1).</summary>
        public void MoveSelection(int delta)
        {
            if (_rows.Count > 0)
                Select(Math.Clamp(_selected + delta, 0, _rows.Count - 1));
        }

        /// <summary>Reports the highlighted result through <see cref="Chosen"/>. False if there is none.</summary>
        public bool ChooseSelected()
        {
            if (_selected < 0 || _selected >= _rows.Count)
                return false;
            Chosen?.Invoke(_rows[_selected].Question);
            return true;
        }

        void Select(int index)
        {
            if (_selected >= 0 && _selected < _rows.Count)
                _rows[_selected].Row.RemoveFromClassList(SelectedClass);
            _selected = index < _rows.Count ? index : -1;
            if (_selected < 0)
                return;

            var row = _rows[_selected].Row;
            row.AddToClassList(SelectedClass);
            // After layout, so a row that was just added can be scrolled to.
            _results.schedule.Execute(() => _results.ScrollTo(row));
        }

        /// <summary>
        /// The field is multiline only so long text wraps, so it must not act on the keys PickOneScreen.HandleSearchKeys
        /// uses: Enter (which would replace the selected text with a line break) plays the highlighted result, and
        /// ↑/↓ (which would move the cursor between wrapped lines) move the highlight.
        /// </summary>
        static void OnInputKeyDown(KeyDownEvent evt)
        {
            if (evt.keyCode is UnityEngine.KeyCode.Return or UnityEngine.KeyCode.KeypadEnter
                    or UnityEngine.KeyCode.UpArrow or UnityEngine.KeyCode.DownArrow
                || evt.character is '\n' or '\r')
                evt.StopImmediatePropagation();
        }

        void OnInputChanged(ChangeEvent<string> evt)
        {
            // Pasted line breaks become spaces (Enter itself never reaches the field, see OnInputKeyDown).
            var value = _input.value ?? string.Empty;
            if (value.IndexOfAny(LineBreaks) >= 0)
            {
                // Same length, so the cursor stays where it was.
                var cursor = _input.cursorIndex;
                _input.SetValueWithoutNotify(value.Replace('\r', ' ').Replace('\n', ' '));
                _input.SelectRange(cursor, cursor);
            }

            _pendingChange?.Pause();
            _pendingChange = _input.schedule.Execute(() =>
            {
                var text = QuestionSearchText.Normalize(_input.value);
                if (text == _lastText)
                    return;
                _lastText = text;
                TextChanged?.Invoke(text);
            }).StartingIn(DebounceMs);
        }

        VisualElement MakeRow(Question question, SearchResultState state, int index)
        {
            var row = new VisualElement();
            row.AddToClassList("search-result");
            row.EnableInClassList("search-result--answered", state == SearchResultState.Answered);
            row.RegisterCallback<ClickEvent>(_ =>
            {
                Select(index);
                ChooseSelected();
            });

            var meta = new VisualElement();
            meta.AddToClassList("search-result__meta");
            if (!string.IsNullOrEmpty(question.Section))
                meta.Add(Chip(question.Section.ToUpperInvariant(), "chip--mint"));
            if (question.IsMultiSelect)
                meta.Add(Chip($"SELECT {question.PickCount}", "chip--gold"));
            meta.Add(state switch
            {
                SearchResultState.Current => Chip("CURRENT QUESTION", "chip--sand"),
                SearchResultState.InRound => Chip("IN THIS ROUND", "chip--peach-2"),
                SearchResultState.Answered => Chip("ANSWERED", "chip--dark"),
                SearchResultState.Unsolved => Chip("TRY AGAIN", "chip--pink"),
                SearchResultState.Learned => Chip("LEARNED", "chip--mint"),
                _ => Chip("NEW", "chip--gold"),
            });
            row.Add(meta);

            row.Add(Text(Shorten(question.OriginalText, MaxQuestionPreview), "search-result__question"));

            var answers = new VisualElement();
            answers.AddToClassList("search-result__answers");
            for (var i = 0; i < question.Answers.Count; i++)
            {
                var letter = AnswerLabels.Letter(i);
                answers.Add(Text($"{letter}  {Shorten(question.Answers[i], MaxAnswerPreview)}",
                    "search-result__answer"));
            }
            row.Add(answers);
            return row;
        }

        static string Shorten(string text, int maxLength)
        {
            text = Whitespace.Replace(text ?? string.Empty, " ").Trim();
            return text.Length <= maxLength ? text : text.Substring(0, maxLength).TrimEnd() + "…";
        }
    }
}
