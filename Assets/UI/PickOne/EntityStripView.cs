using System.Collections.Generic;
using System.Linq;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// Fills a container with one chip per <see cref="CastMember"/>: its icon, plus its name unless compact
    /// (then the name is the tooltip). An expandable chip shows only its icon until clicked, and a click
    /// shows or hides its name, closing any other chip's. The question's shape patterns can lead the strip as chips of
    /// their own colour (<c>entity--pattern</c>). The container is hidden while it has nothing to show.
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
        string _shownPatterns = string.Empty;

        public EntityStripView(VisualElement container, bool compact, int maxShown, bool expandable = false)
        {
            _container = container;
            _compact = compact;
            _maxShown = maxShown;
            _expandable = expandable;
        }

        /// <param name="entities">What to show; null or empty (with no patterns) hides the strip.</param>
        /// <param name="patterns">The question's shape patterns, shown first, icon and title; not counted in the cast's limit.</param>
        public void Bind(IReadOnlyList<CastMember> entities, IReadOnlyList<PatternRef> patterns = null)
        {
            if (entities != null && entities.Count == 0)
                entities = null;
            var patternKey = patterns == null ? string.Empty : string.Join("|", patterns.Select(p => p.Key + ":" + p.Title + ":" + p.Icon));
            // Lists are rebuilt on every redraw, so compare what they hold.
            if (SameMembers(entities, _shown) && patternKey == _shownPatterns)
                return;
            _shown = entities;
            _shownPatterns = patternKey;

            _container.Clear();
            var any = entities != null || patternKey.Length > 0;
            _container.EnableInClassList(HiddenClass, !any);
            if (!any)
                return;

            foreach (var pattern in patterns ?? System.Array.Empty<PatternRef>())
                _container.Add(CreatePatternChip(pattern));
            for (var i = 0; entities != null && i < entities.Count && i < _maxShown; i++)
                _container.Add(CreateChip(entities[i]));
        }

        /// <summary>A question shape: its icon and title, in the pattern colour, so it reads apart from the cast.</summary>
        static VisualElement CreatePatternChip(PatternRef pattern)
        {
            var chip = new VisualElement { pickingMode = PickingMode.Ignore };
            chip.AddToClassList("entity");
            chip.AddToClassList("entity--pattern");
            var icon = new VisualElement { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("entity__icon");
            EntityIcons.Show(icon, pattern.Icon);
            chip.Add(icon);
            var name = new Label(pattern.Title) { enableRichText = false, pickingMode = PickingMode.Ignore };
            name.AddToClassList("entity__name");
            chip.Add(name);
            return chip;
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
                    Toggle(chip);
                });
            }
            return chip;
        }

        /// <summary>Shows or hides the chip's name. Only one expandable chip in the panel shows its name.</summary>
        static void Toggle(VisualElement chip)
        {
            var expand = !chip.ClassListContains(ExpandedClass);
            chip.panel?.visualTree.Query(className: ExpandedClass)
                .ForEach(other => other.RemoveFromClassList(ExpandedClass));
            chip.EnableInClassList(ExpandedClass, expand);
        }

        static string TypeClass(CastType type) => type switch
        {
            CastType.Actor => "entity--actor",
            CastType.Concept => "entity--concept",
            _ => "entity--object",
        };
    }
}
