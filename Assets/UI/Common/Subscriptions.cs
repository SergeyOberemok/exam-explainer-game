using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// Registers handlers and undoes them all on <see cref="Dispose"/>, so no view keeps a second list of what to
    /// unregister.
    /// </summary>
    sealed class Subscriptions : IDisposable
    {
        readonly List<Action> _undo = new();

        public void Click(VisualElement element, Action handler) => On<ClickEvent>(element, _ => handler());

        /// <summary>A button's <c>clicked</c>, which also fires for a press held by its manipulator.</summary>
        public void Click(Button button, Action handler)
        {
            button.clicked += handler;
            _undo.Add(() => button.clicked -= handler);
        }

        public void On<TEvent>(VisualElement element, EventCallback<TEvent> handler, TrickleDown phase = TrickleDown.NoTrickleDown)
            where TEvent : EventBase<TEvent>, new()
        {
            element.RegisterCallback(handler, phase);
            _undo.Add(() => element.UnregisterCallback(handler, phase));
        }

        /// <summary>Anything else to undo.</summary>
        public void Add(Action undo) => _undo.Add(undo);

        /// <summary>Disposes <paramref name="part"/> with the rest and returns it.</summary>
        public T Own<T>(T part) where T : IDisposable
        {
            _undo.Add(part.Dispose);
            return part;
        }

        /// <summary>Undoes everything, the latest first.</summary>
        public void Dispose()
        {
            for (var i = _undo.Count - 1; i >= 0; i--)
                _undo[i]();
            _undo.Clear();
        }
    }
}
