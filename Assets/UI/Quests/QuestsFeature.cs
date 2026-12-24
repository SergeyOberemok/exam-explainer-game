using System;
using System.Collections.Generic;
using System.Linq;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>The header's Quests link: every unfinished game saved on this device, to resume or throw away.</summary>
    sealed class QuestsFeature : IModal, IDisposable
    {
        readonly GameContext _game;
        readonly BoardSaves _saves;
        readonly QuestsView _view;
        readonly Subscriptions _subscriptions = new();

        public QuestsFeature(VisualElement root, GameContext game, BoardSaves saves)
        {
            _game = game;
            _saves = saves;
            _view = new QuestsView(root);
            _view.CloseRequested += Close;
            _view.ResumeRequested += Resume;
            _view.DeleteRequested += Delete;
            _subscriptions.Click(root.Q("questsButton"), Open);
        }

        /// <summary>The list is about to show: save the game on screen, so it is in it.</summary>
        public event Action Opening;

        /// <summary>The player chose a saved game, by its round.</summary>
        public event Action<string> ResumeRequested;

        /// <summary>A saved game was thrown away.</summary>
        public event Action Deleted;

        public bool IsOpen => _view.IsOpen;

        public void HandleKeys()
        {
            if (Keys.Escape)
                Close();
            else if (Keys.Vertical != 0)
                _view.Move(Keys.Vertical);
            else if (Keys.Enter)
                _view.ResumeSelected();
        }

        public void Close() => _view.Close();

        public void Dispose()
        {
            _subscriptions.Dispose();
            _view.Dispose();
        }

        void Open()
        {
            // An answer or 50/50 in flight belongs to the question on screen; leaving it for another game waits.
            if (IsOpen || _game.IsBusy)
                return;
            _game.Modals.CloseAll(this);
            Opening?.Invoke();
            _view.Open(Entries(), _game.Run?.RoundId);
        }

        void Resume(string roundId)
        {
            Close();
            ResumeRequested?.Invoke(roundId);
        }

        void Delete(string roundId)
        {
            // Deleting the game on screen would only be written again by the next save.
            if (_game.Run?.RoundId == roundId)
                return;
            _saves.Delete(roundId);
            _view.Refresh(Entries());
            Deleted?.Invoke();
        }

        IReadOnlyList<QuestEntry> Entries()
        {
            var now = DateTime.UtcNow;
            return _saves.Resumable()
                .Select(saved => QuestEntry.From(saved, now))
                .Where(entry => entry != null)
                .ToList();
        }
    }
}
