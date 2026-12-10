using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// Fills a container with one chip per <see cref="CastMember"/>: its icon, plus its name unless compact
    /// (then the name is the tooltip). An expandable chip shows only its icon until clicked, and a click
    /// shows or hides its name. The container is hidden while it has nothing to show.
    /// </summary>
    public sealed class EntityStripView
    {
        const string HiddenClass = "is-hidden";
        const string ExpandableClass = "entity--expandable";
        const string ExpandedClass = "entity--expanded";

        readonly VisualElement _container;
        readonly bool _compact;
        readonly int _maxShown;
        readonly bool _expandable;
        IReadOnlyList<CastMember> _shown;

        public EntityStripView(VisualElement container, bool compact, int maxShown, bool expandable = false)
        {
            _container = container;
            _compact = compact;
            _maxShown = maxShown;
            _expandable = expandable;
        }

        /// <param name="entities">What to show; null or empty hides the strip.</param>
        public void Bind(IReadOnlyList<CastMember> entities)
        {
            if (entities != null && entities.Count == 0)
                entities = null;
            // Lists are rebuilt on every redraw, so compare what they hold.
            if (SameMembers(entities, _shown))
                return;
            _shown = entities;

            _container.Clear();
            _container.EnableInClassList(HiddenClass, entities == null);
            if (entities == null)
                return;

            for (var i = 0; i < entities.Count && i < _maxShown; i++)
                _container.Add(CreateChip(entities[i]));
        }

        static bool SameMembers(IReadOnlyList<CastMember> a, IReadOnlyList<CastMember> b)
        {
            if (a == null || b == null)
                return a == b;
            if (a.Count != b.Count)
                return false;
            for (var i = 0; i < a.Count; i++)
            {
                if (!ReferenceEquals(a[i], b[i]))
                    return false;
            }
            return true;
        }

        VisualElement CreateChip(CastMember entity)
        {
            var chip = new VisualElement { pickingMode = PickingMode.Position };
            chip.AddToClassList("entity");
            chip.AddToClassList(TypeClass(entity.Type));

            var icon = new VisualElement { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("entity__icon");
            // The icon depends on the data, like the progress width, so it's the one inline style here.
            icon.style.backgroundImage = new StyleBackground(EntityIcons.For(entity));
            chip.Add(icon);

            if (_compact)
            {
                chip.AddToClassList("entity--compact");
                chip.tooltip = entity.Name;
            }
            else
            {
                var name = new Label(entity.Name) { enableRichText = false, pickingMode = PickingMode.Ignore };
                name.AddToClassList("entity__name");
                chip.Add(name);
            }

            if (_expandable)
            {
                chip.AddToClassList(ExpandableClass);
                chip.RegisterCallback<ClickEvent>(evt =>
                {
                    // Only the chip: the card around it must not flip.
                    evt.StopPropagation();
                    chip.ToggleInClassList(ExpandedClass);
                });
            }
            return chip;
        }

        static string TypeClass(CastType type) => type switch
        {
            CastType.Actor => "entity--actor",
            CastType.Concept => "entity--concept",
            _ => "entity--object",
        };
    }
}
