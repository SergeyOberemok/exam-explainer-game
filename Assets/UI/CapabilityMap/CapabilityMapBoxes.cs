using System.Globalization;
using ExamCards.Exam;
using UnityEngine.UIElements;
using static ExamCards.UI.UiElements;

namespace ExamCards.UI
{
    /// <summary>
    /// Builds the capability map's boxes. Everything a box may ever show is in it from the start, so showing it later
    /// is a class and nothing is measured again.
    /// </summary>
    static class CapabilityMapBoxes
    {
        public static VisualElement Root(string root)
        {
            var node = new VisualElement();
            node.AddToClassList("capmap__node--root");
            node.Add(Text(root, "capmap__root-title"));
            return node;
        }

        public static VisualElement Domain(CapabilityDomain domain, out VisualElement info, out VisualElement masteryFill)
        {
            var node = new VisualElement();
            node.AddToClassList("capmap__node--domain");
            node.Add(Text(domain.Title, "capmap__domain-title"));
            var questions = domain.QuestionCount > 0
                ? " · " + domain.QuestionCount.ToString(CultureInfo.InvariantCulture) + " questions"
                : string.Empty;
            node.Add(Text(Plural(domain.ProblemCount, "problem") + questions, "capmap__domain-counts"));
            // In the box's padding, so it changes nothing measured; a tap on it opens the panel, not the pick.
            info = new VisualElement();
            info.AddToClassList("capmap__info");
            var mark = Text("i", "capmap__info-text");
            mark.pickingMode = PickingMode.Ignore;
            info.Add(mark);
            node.Add(info);
            node.Add(MasteryBar(out masteryFill));
            return node;
        }

        /// <summary>A box's mastery bar: absolute along its bottom edge, hidden until mastery is known.</summary>
        static VisualElement MasteryBar(out VisualElement fill)
        {
            var bar = new VisualElement { pickingMode = PickingMode.Ignore };
            bar.AddToClassList("capmap__mastery");
            bar.AddToClassList(HiddenClass);
            fill = new VisualElement { pickingMode = PickingMode.Ignore };
            fill.AddToClassList("capmap__mastery-fill");
            bar.Add(fill);
            return bar;
        }

        public static VisualElement Capability(MapCapability capability) =>
            Text(capability.Title, "capmap__node--capability");

        /// <summary>A capability whose title can't be shown: a point where its problems branch off.</summary>
        public static VisualElement Branch()
        {
            var node = new VisualElement();
            node.AddToClassList("capmap__node--branch");
            return node;
        }

        public static VisualElement Problem(MapProblem problem, out VisualElement masteryFill)
        {
            var node = new VisualElement();
            node.AddToClassList("capmap__node--problem");
            node.AddToClassList(BoardPalette.ClassOf(problem.Colour, problem.Order));
            node.Add(Text(problem.Title, "capmap__problem-title"));
            node.Add(Text(problem.Count.ToString(CultureInfo.InvariantCulture), "capmap__problem-count"));
            node.Add(MasteryBar(out masteryFill));
            // A story walk's marks (ShowStory): absolute, shown only by the box's class.
            var ring = new VisualElement { pickingMode = PickingMode.Ignore };
            ring.AddToClassList("capmap__station-ring");
            node.Add(ring);
            var tag = Text("NEXT", "capmap__station-tag");
            tag.pickingMode = PickingMode.Ignore;
            node.Add(tag);
            var tick = Text("\u2713", "capmap__walked-tick");
            tick.pickingMode = PickingMode.Ignore;
            node.Add(tick);
            node.tooltip = Plural(problem.Count, "question");
            return node;
        }
    }
}
