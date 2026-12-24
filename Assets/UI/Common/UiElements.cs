using System.Globalization;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>The elements and small texts every feature builds from code.</summary>
    static class UiElements
    {
        /// <summary>Hides any element.</summary>
        public const string HiddenClass = "is-hidden";

        /// <summary>A box that takes no clicks.</summary>
        public static VisualElement Passive(params string[] classes)
        {
            var element = Element(classes);
            element.pickingMode = PickingMode.Ignore;
            return element;
        }

        public static VisualElement Element(params string[] classes)
        {
            var element = new VisualElement();
            foreach (var name in classes)
                element.AddToClassList(name);
            return element;
        }

        /// <summary>A label that takes no clicks. Rich text is off: exam text can hold literal tags such as &lt;example&gt;.</summary>
        public static Label Text(string text, params string[] classes)
        {
            var label = new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore };
            foreach (var name in classes)
                label.AddToClassList(name);
            return label;
        }

        /// <summary>A chip (<c>chip</c> plus <paramref name="classes"/>) with its text.</summary>
        public static VisualElement Chip(string text, params string[] classes)
        {
            var chip = Element("chip");
            foreach (var name in classes)
                chip.AddToClassList(name);
            chip.Add(Text(text, "chip__text"));
            return chip;
        }

        public static void SetVisible(this VisualElement element, bool visible) =>
            element.EnableInClassList(HiddenClass, !visible);

        /// <summary>Shows <paramref name="text"/>, or hides the label when there is none.</summary>
        public static void SetTextOrHide(this Label label, string text)
        {
            label.text = text ?? string.Empty;
            label.SetVisible(!string.IsNullOrEmpty(text));
        }

        /// <summary>Whether the element was laid out; a hidden one never is.</summary>
        public static bool HasSize(VisualElement element)
        {
            var size = element.layout.size;
            return !float.IsNaN(size.x) && !float.IsNaN(size.y) && size.x > 0f && size.y > 0f;
        }

        public static FlowSize SizeOf(VisualElement element, FlowSize fallback) =>
            HasSize(element) ? new FlowSize(element.layout.width, element.layout.height) : fallback;

        public static string Count(int count) => count.ToString(CultureInfo.InvariantCulture);

        /// <summary>"1 problem", "3 problems".</summary>
        public static string Plural(int count, string noun) => Count(count) + " " + noun + (count == 1 ? string.Empty : "s");
    }

    /// <summary>How an answer is named and judged on screen.</summary>
    static class AnswerLabels
    {
        /// <summary>"A" for the first answer.</summary>
        public static string Letter(int index) => ((char)('A' + index)).ToString();

        /// <summary>The impact in a class name: <c>card__impact--success</c>.</summary>
        public static string ImpactName(AnswerImpact impact) => impact == AnswerImpact.Success ? "success" : "failure";

        public static string ImpactText(AnswerImpact impact) => impact == AnswerImpact.Success ? "WORKS" : "FAILS";
    }
}
