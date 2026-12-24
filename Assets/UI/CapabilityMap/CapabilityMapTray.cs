using System;
using ExamCards.Exam;
using UnityEngine.UIElements;
using static ExamCards.UI.UiElements;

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
        const string ChipClass = "capmap__tray-chip";
        const string EnterClass = "capmap__tray--enter";
        const long EnterDelayMs = 30;

        readonly VisualElement _root;
        readonly Label _title;
        readonly Label _count;
        readonly VisualElement _newOnlyLabel;
        readonly VisualElement _newOnlyRow;
        readonly Button _clearButton;
        readonly Button _startButton;
        readonly ChipGroup<BoardMode> _modes;
        readonly ChipGroup<bool> _paths;
        readonly ChipGroup<bool> _questions;
        readonly Subscriptions _subscriptions = new();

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
            _subscriptions.Click(_clearButton, () => ClearRequested?.Invoke());
            _subscriptions.Click(_startButton, () => StartRequested?.Invoke());

            _modes = BoardChoiceChips.Modes(root.Q("capabilityMapModes"), ChipClass, SetMode);
            _paths = BoardChoiceChips.Paths(root.Q("capabilityMapPaths"), ChipClass, SetStory);
            _questions = BoardChoiceChips.Questions(_newOnlyRow, ChipClass, SetNewOnly);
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
            _paths.Select(story);
            if (notify)
                Changed?.Invoke();
        }

        public void ToggleMode() => SetMode(BoardChoiceChips.Other(Mode));

        public void ToggleNewOnly()
        {
            if (_canLearn)
                SetNewOnly(!_newOnly);
        }

        void SetMode(BoardMode mode) => SetMode(mode, notify: true);

        void SetMode(BoardMode mode, bool notify)
        {
            Mode = mode;
            _modes.Select(mode);
            if (notify)
                Changed?.Invoke();
        }

        void SetNewOnly(bool newOnly)
        {
            _newOnly = newOnly;
            ShowNewOnly();
            Changed?.Invoke();
        }

        void ShowNewOnly() => _questions.Select(NewOnly);

        public void Dispose() => _subscriptions.Dispose();
    }
}
