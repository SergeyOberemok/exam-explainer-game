using System;
using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The screen's side of the board: the frame around the tile map's area, and over the floor tiles the crates,
    /// the cell names of empty cells, the right/wrong badges and the hover frame. It turns the pointer into crates,
    /// and shows the loading and failure messages. The floor is <see cref="CrateBoard"/>'s.
    /// The grid is built once per layout (<see cref="Bind"/>); answering a question only updates its crate
    /// (<see cref="Refresh"/>), since a board can hold hundreds of cells.
    /// </summary>
    sealed class BoardView : IDisposable
    {
        const string HiddenClass = "is-hidden";
        const string SealedClass = "crate--sealed";

        /// <summary>The icon key of a sealed crate's lock (the backend's icon catalog, <c>pick=False</c>).</summary>
        const string SealedIcon = "sealed";

        /// <summary>How long a banner stays: it lies over the top row of crates.</summary>
        const long BannerMs = 8000;

        /// <summary>One empty cell in about this many has the design's small dot, at two places in the stretch.</summary>
        const int DotStride = 21;
        const int DotSecond = 11;

        /// <summary>Below this cell size (panel units) a crate shows its icon and colours only, without a title.</summary>
        const float CompactWidth = 60f;
        const float CompactHeight = 84f;
        const float LargeWidth = 110f;
        const float LargeHeight = 160f;

        /// <summary>Below this a crate shows only its colours and corner.</summary>
        const float TinyWidth = 36f;
        const float TinyHeight = 50f;

        readonly VisualElement _view;
        readonly VisualElement _safeArea;
        readonly VisualElement _area;
        readonly VisualElement _grid;
        readonly VisualElement _message;
        readonly Label _status;
        readonly Button _retry;
        readonly VisualElement _freeflowActions;
        readonly Button _search;
        readonly Button _end;
        readonly Label _banner;
        IVisualElementScheduledItem _bannerTimeout;
        readonly VisualElement _hover = new() { pickingMode = PickingMode.Ignore };

        CrateBoardLayout _layout;

        /// <summary>A campaign's lines, under the crates; off the grid on any other board.</summary>
        readonly CampaignPathLayer _paths = new();

        /// <summary>Per crate index: its crate element and its right/wrong badge.</summary>
        readonly List<(VisualElement Crate, Label Badge)> _crates = new();

        public BoardView(VisualElement root)
        {
            _view = root.Q("boardView");
            _area = root.Q("boardArea");
            _grid = root.Q("boardGrid");
            _message = root.Q("boardMessage");
            _status = root.Q<Label>("boardStatus");
            _retry = root.Q<Button>("boardRetryButton");
            _freeflowActions = root.Q("boardFreeflowActions");
            _search = root.Q<Button>("boardSearchButton");
            _end = root.Q<Button>("boardEndButton");
            _banner = root.Q<Label>("boardBanner");
            _hover.AddToClassList("board__hover");

            // The safe area can move the whole UI without resizing it (a phone turned from one landscape side to
            // the other); the grid then keeps its layout, which is relative to its parent, and gets no event.
            _safeArea = root.Q("safeArea");
            _safeArea?.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            _grid.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            _grid.RegisterCallback<PointerMoveEvent>(OnPointerMove);
            _grid.RegisterCallback<PointerLeaveEvent>(OnPointerLeave);
            _grid.RegisterCallback<ClickEvent>(OnClick);
            _retry.clicked += OnRetry;
            _search.clicked += OnSearch;
            _end.clicked += OnEnd;
        }

        public event Action<int> CrateChosen;
        public event Action RetryRequested;

        /// <summary>The freeflow home's Search button.</summary>
        public event Action SearchRequested;

        /// <summary>The freeflow home's End Game button.</summary>
        public event Action EndRequested;

        /// <summary>The tile map's area got a size or a new one.</summary>
        public event Action AreaChanged;

        /// <summary>The tile map's area in panel units, empty while it has no layout.</summary>
        public Rect Area
        {
            get
            {
                var bounds = _grid.worldBound;
                return bounds.width > 0 && bounds.height > 0 ? bounds : Rect.zero;
            }
        }

        public Vector2 PanelSize => _grid.panel?.visualTree.layout.size ?? Vector2.zero;

        public void SetVisible(bool visible)
        {
            _view.EnableInClassList(HiddenClass, !visible);
            ClearHover();
        }

        /// <summary>A loading or failure message instead of the board.</summary>
        public void ShowMessage(string message, bool canRetry = false)
        {
            _layout = null;
            _crates.Clear();
            _grid.Clear();
            _area.AddToClassList("board__area--empty");
            _message.RemoveFromClassList(HiddenClass);
            _status.text = message;
            _retry.EnableInClassList(HiddenClass, !canRetry);
            _freeflowActions.AddToClassList(HiddenClass);
        }

        /// <summary>The freeflow game's home, in place of a board: a line, Search and End Game.</summary>
        public void ShowFreeflow(string message)
        {
            ShowMessage(message);
            _freeflowActions.RemoveFromClassList(HiddenClass);
        }

        /// <summary>True while a banner that isn't the walk's (such as an expired save's notice) is showing.</summary>
        public bool ShowsNotice =>
            !_banner.ClassListContains(HiddenClass) && !_banner.ClassListContains("board__banner--story");

        /// <summary>A line over the board for a few seconds, or none for null; a <paramref name="story"/> line is the walk's.</summary>
        public void ShowBanner(string text, bool story = false)
        {
            _banner.text = text ?? string.Empty;
            _banner.EnableInClassList("board__banner--story", story);
            _banner.EnableInClassList(HiddenClass, string.IsNullOrEmpty(text));
            _bannerTimeout?.Pause();
            _bannerTimeout = string.IsNullOrEmpty(text)
                ? null
                : _banner.schedule.Execute(() => ShowBanner(null)).StartingIn(BannerMs);
        }

        /// <summary>Puts the crates, the names of empty cells and the badges over a board's cells.</summary>
        /// <param name="isSecret">Whether a crate holds a secret skill; none do if null.</param>
        /// <param name="skillEarned">Whether a secret crate's skill has been earned; none has if null.</param>
        /// <param name="isCurrent">Whether a crate is of a story walk's station being played; none is if null.</param>
        public void Bind(CrateBoardLayout layout, IReadOnlyList<Question> questions, Func<int, CrateState> stateOf,
            Func<int, bool> isUnsolved, Func<int, bool> isSecret = null, Func<int, bool> skillEarned = null,
            Func<int, bool> isCurrent = null)
        {
            _layout = layout;
            _message.AddToClassList(HiddenClass);
            _area.RemoveFromClassList("board__area--empty");
            _crates.Clear();
            for (var i = 0; i < layout.Crates.Count; i++)
                _crates.Add(default);
            _grid.Clear();
            for (var row = 0; row < layout.Rows; row++)
            {
                for (var column = 0; column < layout.Columns; column++)
                {
                    var crate = layout.CrateAt(column, row);
                    if (crate < 0)
                        AddEmptyCell(column, row);
                    else
                    {
                        _crates[crate] = AddCrate(column, row, questions[crate], stateOf(crate), isUnsolved(crate),
                            isSecret?.Invoke(crate) == true);
                        SetSkill(_crates[crate].Crate, skillEarned?.Invoke(crate) == true);
                        SetCurrent(_crates[crate].Crate, isCurrent?.Invoke(crate) == true);
                    }
                }
            }
            _grid.Add(_hover);
            ClearHover();
            UpdateDensity();
        }

        /// <summary>Shows which crates have been opened and how that went, on the grid <see cref="Bind"/> built.</summary>
        /// <returns>False when the view doesn't show <paramref name="layout"/>'s board: bind it instead.</returns>
        public bool Refresh(CrateBoardLayout layout, Func<int, CrateState> stateOf, Func<int, bool> isUnsolved,
            Func<int, bool> skillEarned = null, Func<int, bool> isCurrent = null)
        {
            if (layout == null || layout != _layout)
                return false;
            for (var i = 0; i < _crates.Count; i++)
            {
                SetState(_crates[i].Crate, _crates[i].Badge, stateOf(i), isUnsolved(i));
                SetSkill(_crates[i].Crate, skillEarned?.Invoke(i) == true);
                SetCurrent(_crates[i].Crate, isCurrent?.Invoke(i) == true);
            }
            return true;
        }

        /// <summary>Draws a campaign's path and doors under the crates <see cref="Bind"/> built.</summary>
        public void ShowPaths(int next, IReadOnlyList<(int From, int To)> doors)
        {
            if (_layout == null)
                return;
            _grid.Insert(0, _paths);
            _paths.Show(_layout, next, doors);
        }

        /// <summary>A crate of the story walk's station being played, still to answer: framed in ink.</summary>
        static void SetCurrent(VisualElement crate, bool current) => crate.EnableInClassList("crate--current", current);

        /// <summary>A secret crate whose skill was earned: its marker turns gold, the skill taken.</summary>
        static void SetSkill(VisualElement crate, bool earned) => crate.EnableInClassList("crate--skill-earned", earned);

        public void ClearHover() => _hover.AddToClassList(HiddenClass);

        public void Dispose()
        {
            ShowBanner(null);
            _safeArea?.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            _grid.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            _grid.UnregisterCallback<PointerMoveEvent>(OnPointerMove);
            _grid.UnregisterCallback<PointerLeaveEvent>(OnPointerLeave);
            _grid.UnregisterCallback<ClickEvent>(OnClick);
            _retry.clicked -= OnRetry;
            _search.clicked -= OnSearch;
            _end.clicked -= OnEnd;
            _crates.Clear();
            _grid.Clear();
        }

        // ---------- cells ----------

        void AddEmptyCell(int column, int row)
        {
            var cell = MakeCell(column, row);
            var name = new Label(CrateBoardLayout.Coordinate(column, row)) { pickingMode = PickingMode.Ignore };
            name.AddToClassList("board__name");
            cell.Add(name);
            var place = (row * _layout.Columns + column) % DotStride;
            if (place == 0 || place == DotSecond)
            {
                var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                dot.AddToClassList("board__dot");
                cell.Add(dot);
            }
        }

        /// <summary>
        /// A crate: its problem's colour, its domain's corner, the question's icon, its lead as the title and a
        /// difficulty bar. None of it depends on the answer.
        /// </summary>
        (VisualElement Crate, Label Badge) AddCrate(int column, int row, Question question, CrateState state,
            bool unsolved, bool secret)
        {
            var cell = MakeCell(column, row);

            var crate = Element("crate", "brutal", "brutal--s3");
            crate.Add(Element("brutal__shadow"));

            var body = Element("crate__body");
            body.AddToClassList(BoardPalette.ClassOf(question.MainProblem));
            crate.Add(body);

            var domain = BoardPalette.DomainOf(question);
            if (domain > 0)
            {
                var corner = new CornerTriangle();
                corner.AddToClassList("crate__corner");
                corner.AddToClassList($"crate__corner--d{domain}");
                body.Add(corner);
            }

            var icon = Element("crate__icon");
            EntityIcons.Show(icon, question.Icon);
            body.Add(icon);

            // A multi-select question says up front how many cards answer it.
            if (question.IsMultiSelect)
            {
                var picks = new Label("\u00d7" + question.PickCount) { pickingMode = PickingMode.Ignore, enableRichText = false };
                picks.AddToClassList("crate__picks");
                body.Add(picks);
            }

            var title = new Label(QuestionLead.TitleFor(question)) { pickingMode = PickingMode.Ignore, enableRichText = false };
            title.AddToClassList("crate__title");
            body.Add(title);

            // The question's shapes (near twin, version trap…), one small icon each; the legend names them.
            if (question.Patterns.Count > 0)
            {
                var patterns = Element("crate__patterns");
                foreach (var pattern in question.Patterns)
                {
                    var glyph = Element("crate__pattern");
                    EntityIcons.Show(glyph, pattern.Icon);
                    patterns.Add(glyph);
                }
                body.Add(patterns);
            }

            var bar = Element("crate__bar");
            var filled = BoardPalette.DifficultyBars(question);
            if (filled > 0) bar.AddToClassList("crate__bar--d" + filled);
            for (var i = 0; i < 3; i++)
            {
                var segment = Element("crate__bar-seg");
                segment.EnableInClassList("crate__bar-seg--on", i < filled);
                bar.Add(segment);
            }
            body.Add(bar);

            // A story walk's later station: the lock shows (and the rest hides) while the crate is sealed.
            var seal = Element("crate__lock");
            EntityIcons.Show(seal, SealedIcon);
            body.Add(seal);
            crate.Add(Element("crate__current-frame"));

            // A secret skill: a correct answer here earns a Reveal. A permanent violet frame round the crate (gold
            // once earned), a child of the crate because the body clips its overflow.
            if (secret)
            {
                crate.AddToClassList("crate--secret");
                crate.Add(Element("crate__secret-frame"));
            }
            cell.Add(crate);

            var badge = new Label { pickingMode = PickingMode.Ignore };
            badge.AddToClassList("board__badge");
            cell.Add(badge);
            SetState(crate, badge, state, unsolved);
            return (crate, badge);
        }

        /// <summary>
        /// An answered crate fades, with a badge saying how it went; one with cards picked but not scored keeps its
        /// colour, with a PICKING badge. So does one still to be solved in exploration, with TRY AGAIN.
        /// </summary>
        static void SetState(VisualElement crate, Label badge, CrateState state, bool unsolved)
        {
            var answered = state is CrateState.Right or CrateState.Wrong;
            crate.EnableInClassList("crate--opened", answered && !unsolved);
            crate.EnableInClassList(SealedClass, state == CrateState.Sealed);
            badge.EnableInClassList(HiddenClass, state is CrateState.Unopened or CrateState.Sealed);
            badge.EnableInClassList("board__badge--right", state == CrateState.Right);
            badge.EnableInClassList("board__badge--wrong", state == CrateState.Wrong);
            badge.EnableInClassList("board__badge--picking", state == CrateState.Picking);
            badge.text = state switch
            {
                CrateState.Right => "✓ RIGHT",
                CrateState.Wrong => unsolved ? "TRY AGAIN" : "✗ WRONG",
                CrateState.Picking => "PICKING",
                _ => string.Empty,
            };
        }

        static VisualElement Element(params string[] classes)
        {
            var element = new VisualElement { pickingMode = PickingMode.Ignore };
            foreach (var name in classes)
                element.AddToClassList(name);
            return element;
        }

        VisualElement MakeCell(int column, int row)
        {
            var cell = new VisualElement { pickingMode = PickingMode.Ignore };
            cell.AddToClassList("board__cell");
            Place(cell, column, row);
            _grid.Add(cell);
            return cell;
        }

        // Percentages, so the overlay follows the area as the tiles do.
        void Place(VisualElement element, int column, int row)
        {
            element.style.left = Length.Percent(column * 100f / _layout.Columns);
            element.style.top = Length.Percent(row * 100f / _layout.Rows);
            element.style.width = Length.Percent(100f / _layout.Columns);
            element.style.height = Length.Percent(100f / _layout.Rows);
        }

        /// <summary>Small cells leave the title out, and very small ones the icon and bar too.</summary>
        void UpdateDensity()
        {
            if (_layout == null)
                return;
            var width = _grid.layout.width / _layout.Columns;
            var height = _grid.layout.height / _layout.Rows;
            if (!(width > 0 && height > 0))
                return;
            var tiny = width < TinyWidth || height < TinyHeight;
            _grid.EnableInClassList("board__grid--tiny", tiny);
            _grid.EnableInClassList("board__grid--compact", !tiny && (width < CompactWidth || height < CompactHeight));
            _grid.EnableInClassList("board__grid--large", width >= LargeWidth && height >= LargeHeight);
        }

        // ---------- input ----------

        bool TryGetCrate(Vector2 position, out int crate, out int column, out int row)
        {
            crate = -1;
            column = row = -1;
            if (_layout == null
                || !_layout.TryGetCell(position.x, position.y, _grid.layout.width, _grid.layout.height,
                    out column, out row))
                return false;
            crate = _layout.CrateAt(column, row);
            return crate >= 0;
        }

        void OnPointerMove(PointerMoveEvent evt)
        {
            // A sealed crate can't be opened, so it gets no hover frame.
            if (!TryGetCrate(evt.localPosition, out var crate, out var column, out var row)
                || _crates[crate].Crate?.ClassListContains(SealedClass) == true)
            {
                ClearHover();
                return;
            }
            Place(_hover, column, row);
            _hover.RemoveFromClassList(HiddenClass);
        }

        void OnPointerLeave(PointerLeaveEvent evt) => ClearHover();

        void OnClick(ClickEvent evt)
        {
            if (TryGetCrate(evt.localPosition, out var crate, out _, out _))
                CrateChosen?.Invoke(crate);
        }

        void OnGeometryChanged(GeometryChangedEvent evt)
        {
            UpdateDensity();
            AreaChanged?.Invoke();
        }

        void OnRetry() => RetryRequested?.Invoke();

        void OnSearch() => SearchRequested?.Invoke();

        void OnEnd() => EndRequested?.Invoke();
    }
}
