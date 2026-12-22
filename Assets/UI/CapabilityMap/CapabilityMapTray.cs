using System;
using System.Collections.Generic;
using System.Linq;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The capability map's tray (<c>capabilityMapTray</c>), shown while problems are picked: what is picked and how
    /// many questions it holds, the game type (Classic / Exploration, T), the path (Free, or Story: crates open
    /// station by station along the story, W), every question or only new ones (L, when the player can learn),
    /// Clear and Start (Enter). It names problems and domains only, never a
    /// capability, whose title names the fix.
    /// </summary>
    sealed class CapabilityMapTray : IDisposable
    {
        const string HiddenClass = "is-hidden";
        const string ActiveChipClass = "chip--sand";
        const string EnterClass = "capmap__tray--enter";
        const long EnterDelayMs = 30;
        static readonly BoardMode[] Modes = { BoardMode.Classic, BoardMode.Explore };

        readonly VisualElement _root;
        readonly Label _title;
        readonly Label _count;
        readonly VisualElement _newOnlyLabel;
        readonly VisualElement _newOnlyRow;
        readonly Button _clearButton;
        readonly Button _startButton;
        readonly List<VisualElement> _modeChips = new();
        readonly List<VisualElement> _newOnlyChips = new();
        readonly List<VisualElement> _pathChips = new();

        bool _canLearn;

        public CapabilityMapTray(VisualElement root)
        {
            _root = root.Q("capabilityMapTray");
            _title = root.Q<Label>("capabilityMapPickTitle");
            _count = root.Q<Label>("capabilityMapPickCount");
            _newOnlyLabel = root.Q("capabilityMapNewOnlyLabel");
            _newOnlyRow = root.Q("capabilityMapNewOnly");
            _clearButton = root.Q<Button>("capabilityMapClearButton");
            _startButton = root.Q<Button>("capabilityMapStartButton");
            _clearButton.clicked += OnClear;
            _startButton.clicked += OnStart;

            var modes = root.Q("capabilityMapModes");
            foreach (var mode in Modes)
            {
                var chip = Chip(BoardRequest.ModeLabel(mode).ToUpperInvariant());
                chip.RegisterCallback<ClickEvent>(_ => SetMode(mode));
                modes.Add(chip);
                _modeChips.Add(chip);
            }
            var paths = root.Q("capabilityMapPaths");
            for (var i = 0; i < 2; i++)
            {
                var story = i == 1;
                var chip = Chip((story ? BoardRequest.StoryLabel : BoardRequest.FreeLabel).ToUpperInvariant());
                chip.RegisterCallback<ClickEvent>(_ => SetStory(story));
                paths.Add(chip);
                _pathChips.Add(chip);
            }
            for (var i = 0; i < 2; i++)
            {
                var newOnly = i == 1;
                var chip = Chip(newOnly ? BoardRequest.NewOnlyLabel.ToUpperInvariant() : "ALL");
                chip.RegisterCallback<ClickEvent>(_ => SetNewOnly(newOnly));
                _newOnlyRow.Add(chip);
                _newOnlyChips.Add(chip);
            }
        }

        /// <summary>Start was clicked.</summary>
        public event Action StartRequested;

        /// <summary>Clear was clicked.</summary>
        public event Action ClearRequested;

        /// <summary>The choices changed (the count shown may read "up to" now).</summary>
        public event Action Changed;

        public BoardMode Mode { get; private set; }

        /// <summary>Every question or only new ones; false when the player can't learn.</summary>
        public bool NewOnly => _newOnly && _canLearn;

        /// <summary>A story walk: the crates open station by station along the story.</summary>
        public bool Story { get; private set; }

        public bool IsVisible => !_root.ClassListContains(HiddenClass);

        bool _newOnly;

        /// <summary>Takes the last board's choices (or the defaults).</summary>
        public void Init(BoardRequest last, bool newOnly, bool story = false)
        {
            SetStory(story, notify: false);
            SetMode(last?.Mode ?? BoardMode.Classic, notify: false);
            _newOnly = newOnly;
            ShowNewOnly();
        }

        /// <summary>Whether the player has an id, so a board can leave out what they learned.</summary>
        public void SetCanLearn(bool canLearn)
        {
            _canLearn = canLearn;
            _newOnlyLabel.EnableInClassList(HiddenClass, !canLearn);
            _newOnlyRow.EnableInClassList(HiddenClass, !canLearn);
            ShowNewOnly();
        }

        /// <summary>Shows the tray for <paramref name="selection"/>, or hides it when nothing is picked.</summary>
        public void Show(MapSelection selection)
        {
            var empty = selection == null || selection.IsEmpty;
            var appearing = !empty && !IsVisible;
            _root.EnableInClassList(HiddenClass, empty);
            if (empty)
                return;
            if (appearing)
            {
                // Below and clear at once (the class has no transition), then it slides up as the class comes off.
                _root.AddToClassList(EnterClass);
                _root.schedule.Execute(() => _root.RemoveFromClassList(EnterClass)).StartingIn(EnterDelayMs);
            }
            var domain = selection.WholeDomain;
            var problems = selection.Problems;
            _title.text = domain != null && problems.Count > 1
                ? domain.Title
                : problems.Count == 1
                    ? problems[0].Title
                    : $"{problems.Count} problems: {MapSelection.TitleOf(problems)}";
            _count.text = selection.DescribeCount(NewOnly);
        }

        public void ToggleStory() => SetStory(!Story);

        void SetStory(bool story) => SetStory(story, notify: true);

        void SetStory(bool story, bool notify)
        {
            Story = story;
            for (var i = 0; i < _pathChips.Count; i++)
                _pathChips[i].EnableInClassList(ActiveChipClass, (i == 1) == story);
            if (notify)
                Changed?.Invoke();
        }

        public void ToggleMode() => SetMode(Mode == BoardMode.Classic ? BoardMode.Explore : BoardMode.Classic);

        public void ToggleNewOnly()
        {
            if (_canLearn)
                SetNewOnly(!_newOnly);
        }

        void SetMode(BoardMode mode) => SetMode(mode, notify: true);

        void SetMode(BoardMode mode, bool notify)
        {
            Mode = mode;
            for (var i = 0; i < _modeChips.Count; i++)
                _modeChips[i].EnableInClassList(ActiveChipClass, Modes[i] == mode);
            if (notify)
                Changed?.Invoke();
        }

        void SetNewOnly(bool newOnly)
        {
            _newOnly = newOnly;
            ShowNewOnly();
            Changed?.Invoke();
        }

        void ShowNewOnly()
        {
            for (var i = 0; i < _newOnlyChips.Count; i++)
                _newOnlyChips[i].EnableInClassList(ActiveChipClass, (i == 1) == NewOnly);
        }

        static VisualElement Chip(string text)
        {
            var chip = new VisualElement();
            chip.AddToClassList("chip");
            chip.AddToClassList("chip--raised");
            chip.AddToClassList("capmap__tray-chip");
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.AddToClassList("chip__text");
            chip.Add(label);
            return chip;
        }

        void OnClear() => ClearRequested?.Invoke();
        void OnStart() => StartRequested?.Invoke();

        public void Dispose()
        {
            _clearButton.clicked -= OnClear;
            _startButton.clicked -= OnStart;
        }
    }
}
