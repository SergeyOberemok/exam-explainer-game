using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>A row of chips with one chosen, such as CLASSIC / EXPLORATION.</summary>
    sealed class ChipGroup<T>
    {
        const string ActiveClass = "chip--sand";

        readonly List<(T Value, VisualElement Chip)> _chips = new();
        readonly Action<T> _chosen;

        /// <param name="chosen">Called on a click, never by <see cref="Select"/>.</param>
        public ChipGroup(VisualElement row, string chipClass, Action<T> chosen, params (T Value, string Text)[] options)
        {
            _chosen = chosen;
            foreach (var (value, text) in options)
            {
                var chip = UiElements.Chip(text.ToUpperInvariant(), "chip--raised", chipClass);
                chip.RegisterCallback<ClickEvent>(_ => _chosen(value));
                row.Add(chip);
                _chips.Add((value, chip));
            }
        }

        /// <summary>Marks the chosen chip.</summary>
        public void Select(T value)
        {
            foreach (var (candidate, chip) in _chips)
                chip.EnableInClassList(ActiveClass, EqualityComparer<T>.Default.Equals(candidate, value));
        }
    }
}
