using System;
using System.Collections.Generic;
using System.Linq;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The new-board modal: the exam, what the board's questions have in common (a filter tab and one of its
    /// values, with how many questions each has), how many crates and the game's type. <see cref="PickOneScreen"/>
    /// loads each exam's options (they are counted per exam) and starts the board the player asks for through
    /// <see cref="StartRequested"/>. The exam row's third chip is the freeflow game, which has no board: no filter,
    /// list or crate count, only the game's type.
    /// </summary>
    sealed class NewBoardView : IDisposable
    {
        const string HiddenClass = "search--hidden";
        const string SelectedClass = "search-result--selected";
        const string ActiveChipClass = "chip--sand";
        const string StartText = "Start [Enter]";
        const string RetryText = "Try again [Enter]";
        const string FreeflowText = "Freeflow: no board. Search any question of either exam and answer it, then " +
            "search for the next. The game goes on until you end it.";

        static readonly BoardFilter[] Filters =
        {
            BoardFilter.All, BoardFilter.Problem, BoardFilter.Chapter, BoardFilter.Objective, BoardFilter.Section,
            BoardFilter.Tag,
        };

        static readonly BoardMode[] Modes = { BoardMode.Classic, BoardMode.Explore };

        static readonly ExamKind[] Kinds = { ExamKind.Architect, ExamKind.Developer };

        readonly VisualElement _overlay;
        readonly VisualElement _closeButton;
        readonly VisualElement _filtersRow;
        readonly Label _status;
        readonly ScrollView _list;
        readonly VisualElement _countsRow;
        readonly VisualElement _countsLabel;
        readonly VisualElement _freeflowChip;
        readonly Button _startButton;
        readonly List<VisualElement> _filterChips = new();
        readonly List<VisualElement> _countChips = new();
        readonly List<VisualElement> _modeChips = new();
        readonly List<VisualElement> _kindChips = new();
        readonly List<(BoardOption Option, VisualElement Row)> _rows = new();

        /// <summary>Each exam's options, once loaded; the lists and their counts differ per exam.</summary>
        readonly Dictionary<ExamKind, BoardOptions> _optionsByKind = new();

        BoardOptions _options;
        BoardFilter _filter;
        BoardMode _mode;
        ExamKind _kind;

        /// <summary>The freeflow chip is chosen instead of an exam.</summary>
        bool _freeflow;

        int _count = BoardRequest.DefaultCount;
        int _selected = -1;

        /// <summary>True when the player chose the selected row; only then does a click on it start the board.</summary>
        bool _selectedByPlayer;

        string _preferredValue;
        bool _canRetry;

        public NewBoardView(VisualElement root)
        {
            _overlay = root.Q("newBoardOverlay");
            _closeButton = root.Q("newBoardCloseButton");
            _filtersRow = root.Q("newBoardFilters");
            _status = root.Q<Label>("newBoardStatus");
            _list = root.Q<ScrollView>("newBoardOptions");
            _countsRow = root.Q("newBoardCounts");
            _countsLabel = root.Q("newBoardCountsLabel");
            _startButton = root.Q<Button>("newBoardStartButton");

            foreach (var filter in Filters)
            {
                var chip = Chip(BoardRequest.Label(filter).ToUpperInvariant(), "new-board__filter");
                chip.RegisterCallback<ClickEvent>(_ => ShowFilter(filter));
                _filtersRow.Add(chip);
                _filterChips.Add(chip);
            }
            foreach (var count in BoardRequest.CountChoices)
            {
                var chip = Chip(BoardRequest.CountLabel(count), "new-board__chip");
                chip.RegisterCallback<ClickEvent>(_ => SetCount(count));
                _countsRow.Add(chip);
                _countChips.Add(chip);
            }

            var modesRow = root.Q("newBoardModes");
            foreach (var mode in Modes)
            {
                var chip = Chip(BoardRequest.ModeLabel(mode).ToUpperInvariant(), "new-board__chip");
                chip.RegisterCallback<ClickEvent>(_ => SetMode(mode));
                modesRow.Add(chip);
                _modeChips.Add(chip);
            }

            var kindsRow = root.Q("newBoardExams");
            foreach (var kind in Kinds)
            {
                var chip = Chip(ExamKinds.Label(kind).ToUpperInvariant(), "new-board__chip");
                chip.RegisterCallback<ClickEvent>(_ => SetKind(kind));
                kindsRow.Add(chip);
                _kindChips.Add(chip);
            }
            _freeflowChip = Chip(BoardRequest.FreeflowLabel.ToUpperInvariant(), "new-board__chip");
            _freeflowChip.RegisterCallback<ClickEvent>(_ => SetFreeflow());
            kindsRow.Add(_freeflowChip);

            _overlay.RegisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.RegisterCallback<ClickEvent>(OnCloseClicked);
            _startButton.clicked += OnStartClicked;
        }

        /// <summary>The player asked for this board.</summary>
        public event Action<BoardRequest> StartRequested;

        public event Action CloseRequested;

        /// <summary>Loading the options failed and the player asked to try again.</summary>
        public event Action RetryRequested;

        /// <summary>The player switched to another exam; its options may need loading (<see cref="HasOptions"/>).</summary>
        public event Action KindChanged;

        /// <summary>The exam whose options are shown (the last one chosen, while freeflow is).</summary>
        public ExamKind Kind => _kind;

        /// <summary>The freeflow game is chosen: it needs no options.</summary>
        public bool IsFreeflow => _freeflow;

        public bool IsOpen => !_overlay.ClassListContains(HiddenClass);

        /// <summary>
        /// True once every list of the shown exam is loaded; until then (or after a list failed to load) the screen
        /// loads them again.
        /// </summary>
        public bool HasOptions => _options is { IsComplete: true };

        /// <summary>Opens on the current board's exam, filter, value, count and game type.</summary>
        public void Open(BoardRequest current)
        {
            current ??= BoardRequest.All();
            _filter = current.Filter;
            _preferredValue = current.Value;
            // Freeflow has no count (it is saved as All): an exam chosen from it keeps the last crate count.
            SetCount(current.IsFreeflow ? _count : current.Count);
            SetMode(current.Mode);
            _freeflow = current.IsFreeflow;
            ShowKind(current.Kind);
            _overlay.RemoveFromClassList(HiddenClass);
            Render();
        }

        public void Close() => _overlay.AddToClassList(HiddenClass);

        /// <summary>Forgets the options (a new server): the next <see cref="Open"/> shows them loading again.</summary>
        public void ResetOptions()
        {
            _optionsByKind.Clear();
            _options = null;
            _canRetry = false;
        }

        public void ShowLoading(string message)
        {
            _canRetry = false;
            // Freeflow shows no lists; the exam's load again once it is chosen.
            if (_freeflow)
                return;
            _rows.Clear();
            _list.Clear();
            _status.text = message;
            _startButton.text = StartText;
            _startButton.SetEnabled(false);
        }

        public void ShowFailure(string message)
        {
            if (_freeflow)
                return;
            _canRetry = true;
            _rows.Clear();
            _list.Clear();
            _status.text = message;
            _startButton.text = RetryText;
            _startButton.SetEnabled(true);
        }

        /// <summary>Keeps <paramref name="kind"/>'s options, and shows them when that exam is the one shown.</summary>
        public void ShowOptions(ExamKind kind, BoardOptions options)
        {
            _optionsByKind[kind] = options;
            if (kind != _kind)
                return;
            _options = options;
            _canRetry = false;
            Render();
        }

        public void HandleKeys(bool left, bool right, bool up, bool down, bool enter)
        {
            if (_freeflow)
            {
                if (enter)
                    OnStartClicked();
                return;
            }
            if (left || right)
                ShowFilter(Filters[(Array.IndexOf(Filters, _filter) + (right ? 1 : Filters.Length - 1)) % Filters.Length]);
            else if (up || down)
                Select(Math.Clamp(_selected + (down ? 1 : -1), 0, Math.Max(0, _rows.Count - 1)), byPlayer: true);
            else if (enter)
                OnStartClicked();
        }

        public void Dispose()
        {
            _overlay.UnregisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.UnregisterCallback<ClickEvent>(OnCloseClicked);
            _startButton.clicked -= OnStartClicked;
        }

        /// <summary>Switches between the classic game and exploration (T).</summary>
        public void ToggleMode() => SetMode(_mode == BoardMode.Classic ? BoardMode.Explore : BoardMode.Classic);

        /// <summary>Goes from the architect exam to the developer exam to freeflow, and round again (E).</summary>
        public void ToggleKind()
        {
            if (_freeflow)
                SetKind(ExamKind.Architect);
            else if (_kind == ExamKind.Architect)
                SetKind(ExamKind.Developer);
            else
                SetFreeflow();
        }

        void SetFreeflow()
        {
            if (_freeflow)
                return;
            _freeflow = true;
            _canRetry = false;
            ShowKind(_kind);
            Render();
        }

        void SetKind(ExamKind kind)
        {
            if (kind == _kind && !_freeflow)
                return;
            _freeflow = false;
            ShowKind(kind);
            // Values differ per exam (a developer board has no chapter), so the tab's preferred value goes.
            _preferredValue = null;
            _canRetry = false;
            Render();
            if (!HasOptions)
                ShowLoading("Loading the " + ExamKinds.Label(kind).ToLowerInvariant() + " exam's lists\u2026");
            KindChanged?.Invoke();
        }

        /// <summary>Marks <paramref name="kind"/>'s chip and takes its options, if they are loaded.</summary>
        void ShowKind(ExamKind kind)
        {
            _kind = kind;
            _options = _optionsByKind.TryGetValue(kind, out var options) ? options : null;
            for (var i = 0; i < _kindChips.Count; i++)
                _kindChips[i].EnableInClassList(ActiveChipClass, !_freeflow && Kinds[i] == kind);
            _freeflowChip.EnableInClassList(ActiveChipClass, _freeflow);
        }

        void SetMode(BoardMode mode)
        {
            _mode = mode;
            for (var i = 0; i < _modeChips.Count; i++)
                _modeChips[i].EnableInClassList(ActiveChipClass, Modes[i] == mode);
        }

        void ShowFilter(BoardFilter filter)
        {
            if (filter == _filter)
                return;
            _filter = filter;
            _preferredValue = null;
            Render();
        }

        void SetCount(int count)
        {
            _count = BoardRequest.CountChoices.Contains(count) ? count : BoardRequest.DefaultCount;
            for (var i = 0; i < _countChips.Count; i++)
                _countChips[i].EnableInClassList(ActiveChipClass, BoardRequest.CountChoices[i] == _count);
        }

        void Render()
        {
            for (var i = 0; i < _filterChips.Count; i++)
                _filterChips[i].EnableInClassList(ActiveChipClass, Filters[i] == _filter);
            // Freeflow has no board to describe: no filter, list or crate count.
            _filtersRow.EnableInClassList(HiddenClass, _freeflow);
            _list.EnableInClassList(HiddenClass, _freeflow);
            _countsRow.EnableInClassList(HiddenClass, _freeflow);
            _countsLabel.EnableInClassList(HiddenClass, _freeflow);
            if (_freeflow)
            {
                _rows.Clear();
                _list.Clear();
                _selected = -1;
                _status.text = FreeflowText;
                _startButton.text = StartText;
                _startButton.SetEnabled(true);
                return;
            }
            if (_options == null)
                return;

            _rows.Clear();
            _list.Clear();
            var options = _filter == BoardFilter.All
                ? new[] { new BoardOption(BoardFilter.All, string.Empty, "All questions", _options.Total) }
                : _options.For(_filter).ToArray();
            foreach (var option in options)
            {
                var index = _rows.Count;
                var row = MakeRow(option);
                // A click chooses a row; a click on the row the player chose starts the board. The row selected on
                // opening needs a click to choose it first, so one stray click doesn't start a board.
                row.RegisterCallback<ClickEvent>(_ =>
                {
                    if (_selected == index && _selectedByPlayer)
                        OnStartClicked();
                    else
                        Select(index, byPlayer: true);
                });
                _list.Add(row);
                _rows.Add((option, row));
            }
            var label = BoardRequest.Label(_filter).ToLowerInvariant();
            var retry = IsRetry;
            _status.text = retry
                ? $"Couldn't load the {label}s from the server."
                : options.Length == 0 && _filter == BoardFilter.Chapter && _kind == ExamKind.Developer
                    ? "The developer exam has no story chapters."
                : options.Length == 0
                    ? $"The server lists no {label}s to choose from."
                    : _filter == BoardFilter.All
                        ? "Any playable question, at random."
                        : $"Choose a {label}. Crates show the problem as their colour.";
            _startButton.text = retry ? RetryText : StartText;
            _startButton.SetEnabled(retry || options.Length > 0);

            var preferred = _preferredValue == null ? -1 : _rows.FindIndex(r => r.Option.Value == _preferredValue);
            _selected = -1;
            Select(preferred >= 0 ? preferred : 0);
            _list.scrollOffset = UnityEngine.Vector2.zero;
        }

        /// <summary>
        /// Start retries instead: loading every list failed, or the shown filter's list did (only when it has no
        /// rows to start from).
        /// </summary>
        bool IsRetry => !_freeflow
            && (_canRetry || _filter != BoardFilter.All && _options != null && _options.IsUnavailable(_filter));

        void Select(int index, bool byPlayer = false)
        {
            if (_selected >= 0 && _selected < _rows.Count)
                _rows[_selected].Row.RemoveFromClassList(SelectedClass);
            _selected = index >= 0 && index < _rows.Count ? index : -1;
            _selectedByPlayer = byPlayer && _selected >= 0;
            if (_selected < 0)
                return;
            var row = _rows[_selected].Row;
            row.AddToClassList(SelectedClass);
            _preferredValue = _rows[_selected].Option.Value;
            // Later: the row needs a layout. By then a re-render (another exam, a load starting) may have dropped it,
            // and ScrollTo throws for a row that isn't in the list, every tick, which stops the panel drawing.
            _list.schedule.Execute(() =>
            {
                if (row.parent == _list.contentContainer)
                    _list.ScrollTo(row);
            });
        }

        void OnStartClicked()
        {
            if (IsRetry)
            {
                RetryRequested?.Invoke();
                return;
            }
            if (_freeflow)
            {
                StartRequested?.Invoke(BoardRequest.Freeflow(_mode));
                return;
            }
            if (_selected < 0 || _selected >= _rows.Count)
                return;
            var option = _rows[_selected].Option;
            StartRequested?.Invoke(option.Filter == BoardFilter.All
                ? BoardRequest.All(_count, _mode, _kind)
                : option.ToRequest(_count, _mode, _kind));
        }

        void OnOverlayClicked(ClickEvent evt)
        {
            if (evt.target == _overlay)
                CloseRequested?.Invoke();
        }

        void OnCloseClicked(ClickEvent evt) => CloseRequested?.Invoke();

        static VisualElement MakeRow(BoardOption option)
        {
            var row = new VisualElement();
            row.AddToClassList("search-result");
            row.AddToClassList("new-board__option");

            var text = new VisualElement { pickingMode = PickingMode.Ignore };
            text.AddToClassList("new-board__option-text");
            var title = new Label(option.Title) { pickingMode = PickingMode.Ignore, enableRichText = false };
            title.AddToClassList("search-result__question");
            text.Add(title);
            if (option.Detail.Length > 0)
            {
                var detail = new Label(option.Detail) { pickingMode = PickingMode.Ignore, enableRichText = false };
                detail.AddToClassList("new-board__option-detail");
                text.Add(detail);
            }
            row.Add(text);

            if (option.Count >= 0)
            {
                var chip = Chip(option.Count == 1 ? "1 QUESTION" : $"{option.Count} QUESTIONS", "chip--mint");
                chip.pickingMode = PickingMode.Ignore;
                row.Add(chip);
            }
            return row;
        }

        static VisualElement Chip(string text, string extraClass)
        {
            var chip = new VisualElement();
            chip.AddToClassList("chip");
            chip.AddToClassList("chip--raised");
            chip.AddToClassList(extraClass);
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.AddToClassList("chip__text");
            chip.Add(label);
            return chip;
        }
    }
}
