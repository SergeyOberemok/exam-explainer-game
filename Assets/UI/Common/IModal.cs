using System.Collections.Generic;

namespace ExamCards.UI
{
    /// <summary>A feature that covers the screen while it is open and then has the keyboard to itself.</summary>
    interface IModal
    {
        bool IsOpen { get; }

        /// <summary>Handles this frame's keys while open.</summary>
        void HandleKeys();

        /// <summary>Closes it and drops what it was loading. Does nothing when closed.</summary>
        void Close();
    }

    /// <summary>Every modal of the screen, the ones that take the keys first at the front.</summary>
    sealed class ModalStack
    {
        readonly List<IModal> _modals = new();

        public void Add(IModal modal) => _modals.Add(modal);

        public void Clear() => _modals.Clear();

        public bool IsAnyOpen => Top() != null;

        /// <summary>Gives the frame's keys to the open modal; false when none is open.</summary>
        public bool HandleKeys()
        {
            var top = Top();
            top?.HandleKeys();
            return top != null;
        }

        /// <summary>Closes every open modal but <paramref name="keep"/>.</summary>
        public void CloseAll(IModal keep = null)
        {
            foreach (var modal in _modals)
            {
                if (modal != keep && modal.IsOpen)
                    modal.Close();
            }
        }

        IModal Top()
        {
            foreach (var modal in _modals)
            {
                if (modal.IsOpen)
                    return modal;
            }
            return null;
        }
    }
}
