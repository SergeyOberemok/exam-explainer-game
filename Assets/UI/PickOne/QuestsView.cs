using System;
using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The Quests modal (header ▸ Quests): every unfinished game saved on this device, to resume one or throw it
    /// away. A row shows only what the device saved of the game, never anything from the answer key.
    /// <see cref="PickOneScreen"/> reads the saves and acts on the events.
    /// </summary>
    sealed class QuestsView : IDisposable
    {
        const string HiddenClass = "search--hidden";
        const string SelectedClass = "search-result--selected";

        readonly VisualElement _overlay;
        readonly VisualElement _closeButton;
        readonly Label _status;
        readonly ScrollView _list;

        readonly List<VisualElement> _rows = new List<VisualElement>();
        readonly List<QuestEntry> _entries = new List<QuestEntry>();
        string _currentRoundId;
        int _selected;

        /// <summary>The round whose delete waits for its second click, or null.</summary>
        string _armedRoundId;

        public QuestsView(VisualElement root)
        {
            _overlay = root.Q("questsOverlay");
            _closeButton = root.Q("questsCloseButton");
            _status = root.Q<Label>("questsStatus");
            _list = root.Q<ScrollView>("questsList");

            _overlay.RegisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.RegisterCallback<ClickEvent>(OnCloseClicked);
        }

        /// <summary>The player chose a game to resume.</summary>
        public event Action<string> ResumeRequested;

        /// <summary>The player confirmed throwing a game away.</summary>
        public event Action<string> DeleteRequested;

        public event Action CloseRequested;

        public bool IsOpen => !_overlay.ClassListContains(HiddenClass);

        public void Dispose()
        {
            _overlay.UnregisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.UnregisterCallback<ClickEvent>(OnCloseClicked);
        }

        /// <summary>Shows the games; <paramref name="currentRoundId"/> is the one already on screen, if any.</summary>
        public void Open(IReadOnlyList<QuestEntry> entries, string currentRoundId)
        {
            _currentRoundId = currentRoundId;
            _armedRoundId = null;
            _selected = 0;
            Bind(entries);
            _overlay.RemoveFromClassList(HiddenClass);
        }

        /// <summary>The list changed (a game was deleted): draws it again, keeping the highlight near its place.</summary>
        public void Refresh(IReadOnlyList<QuestEntry> entries)
        {
            _armedRoundId = null;
            Bind(entries);
        }

        public void Close()
        {
            _armedRoundId = null;
            _overlay.AddToClassList(HiddenClass);
        }

        public void Move(int delta)
        {
            if (_entries.Count == 0)
                return;
            _selected = (_selected + delta + _entries.Count) % _entries.Count;
            Highlight();
            _rows[_selected].schedule.Execute(() => _list.ScrollTo(_rows[_selected])).StartingIn(0);
        }

        /// <summary>Enter: resumes the highlighted game.</summary>
        public void ResumeSelected()
        {
            if (_selected >= 0 && _selected < _entries.Count)
                ResumeRequested?.Invoke(_entries[_selected].RoundId);
        }

        void Bind(IReadOnlyList<QuestEntry> entries)
        {
            _entries.Clear();
            _entries.AddRange(entries);
            _rows.Clear();
            _list.Clear();
            _selected = Math.Min(_selected, Math.Max(0, _entries.Count - 1));

            _status.text = _entries.Count == 0
                ? "No unfinished games. Start one with New Game [N]."
                : "Choose a game to pick up where you left it.";
            for (var i = 0; i < _entries.Count; i++)
            {
                var row = BuildRow(_entries[i], i);
                _rows.Add(row);
                _list.Add(row);
            }
            Highlight();
        }

        VisualElement BuildRow(QuestEntry entry, int index)
        {
            var row = new VisualElement();
            row.AddToClassList("search-result");
            row.AddToClassList("quests__row");
            row.RegisterCallback<PointerEnterEvent>(_ =>
            {
                _selected = index;
                Highlight();
            });

            var text = new VisualElement();
            text.AddToClassList("quests__text");
            text.pickingMode = PickingMode.Ignore;
            var title = new Label(entry.Title) { enableRichText = false, pickingMode = PickingMode.Ignore };
            title.AddToClassList("search-result__question");
            var detail = new Label(entry.Detail) { enableRichText = false, pickingMode = PickingMode.Ignore };
            detail.AddToClassList("quests__detail");
            text.Add(title);
            text.Add(detail);
            row.Add(text);

            var actions = new VisualElement();
            actions.AddToClassList("quests__actions");
            var resume = new Button(() => ResumeRequested?.Invoke(entry.RoundId))
            {
                text = entry.RoundId == _currentRoundId ? "Back to it" : "Resume",
                focusable = false,
            };
            resume.AddToClassList("server__button");
            var delete = new Button { text = "Delete", focusable = false };
            delete.AddToClassList("server__button");
            delete.clicked += () => OnDeleteClicked(entry.RoundId, delete);
            actions.Add(resume);
            actions.Add(delete);
            row.Add(actions);
            return row;
        }

        void OnDeleteClicked(string roundId, Button button)
        {
            // A second click confirms: a game thrown away can't be brought back.
            if (_armedRoundId == roundId)
            {
                _armedRoundId = null;
                DeleteRequested?.Invoke(roundId);
                return;
            }
            _armedRoundId = roundId;
            ResetDeleteLabels();
            button.text = "Click again";
        }

        void ResetDeleteLabels()
        {
            foreach (var row in _rows)
            {
                var buttons = row.Query<Button>().ToList();
                if (buttons.Count > 1)
                    buttons[1].text = "Delete";
            }
        }

        void Highlight()
        {
            for (var i = 0; i < _rows.Count; i++)
                _rows[i].EnableInClassList(SelectedClass, i == _selected);
        }

        void OnOverlayClicked(ClickEvent evt)
        {
            if (evt.target == _overlay)
                CloseRequested?.Invoke();
        }

        void OnCloseClicked(ClickEvent evt) => CloseRequested?.Invoke();
    }
}
