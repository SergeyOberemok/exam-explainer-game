using System;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The frame every modal shares: an overlay hidden by a class, closed by its close button or a click on the dimmed
    /// backdrop. A view only asks to be closed (<see cref="CloseRequested"/>); its feature decides.
    /// </summary>
    abstract class ModalView : IDisposable
    {
        const string ModalHiddenClass = "modal--hidden";

        /// <param name="closeButton">The close button's name, or null for a menu without one.</param>
        protected ModalView(VisualElement root, string overlay, string closeButton)
        {
            Overlay = root.Q(overlay);
            Subscriptions.On<ClickEvent>(Overlay, OnOverlayClicked);
            if (closeButton != null)
                Subscriptions.Click(root.Q(closeButton), RequestClose);
        }

        public event Action CloseRequested;

        public bool IsOpen => !Overlay.ClassListContains(ModalHiddenClass);

        /// <summary>What the view registered; undone on <see cref="Dispose"/>.</summary>
        protected Subscriptions Subscriptions { get; } = new();

        public virtual void Close() => Overlay.AddToClassList(ModalHiddenClass);

        public virtual void Dispose() => Subscriptions.Dispose();

        /// <summary>The frame itself, for a class that changes its size.</summary>
        protected VisualElement Overlay { get; }

        protected void ShowOverlay() => Overlay.RemoveFromClassList(ModalHiddenClass);

        protected void RequestClose() => CloseRequested?.Invoke();

        void OnOverlayClicked(ClickEvent evt)
        {
            // Only a click on the dimmed backdrop itself, not on the panel.
            if (evt.target == Overlay)
                RequestClose();
        }
    }
}
