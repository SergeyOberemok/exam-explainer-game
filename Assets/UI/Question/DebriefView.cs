using System.Linq;
using ExamCards.Exam;
using UnityEngine.UIElements;
using static ExamCards.UI.UiElements;

namespace ExamCards.UI
{
    /// <summary>The debrief of a revealed question: its analogy finished, the explanation, and the explainer's rest.</summary>
    sealed class DebriefView
    {
        readonly VisualElement _section;
        readonly Label _explanation;
        readonly VisualElement _analogySection;
        readonly Label _analogySetup;
        readonly Label _analogyPayoff;
        readonly ExplainerView _explainer;

        public DebriefView(VisualElement root)
        {
            _section = root.Q("explanationSection");
            _explanation = root.Q<Label>("explanationText");
            _analogySection = root.Q("analogySection");
            _analogySetup = root.Q<Label>("analogySetup");
            _analogyPayoff = root.Q<Label>("analogyPayoff");
            _explainer = new ExplainerView(root.Q("simpleSection"));
        }

        public void Hide() => _section.SetVisible(false);

        /// <param name="review">The question's key, or null until it is revealed.</param>
        public void Bind(Question question, AnswerReview review, AnswerExplainer explainer, bool visible)
        {
            _section.SetVisible(visible);
            _section.EnableInClassList("explanation--alone", visible);
            _explanation.text = review?.Review?.Explanation ?? string.Empty;
            _explainer.Bind(explainer);
            // The setup is repeated, because the debrief hides the briefing.
            var payoff = review?.AnalogyPayoff;
            _analogySetup.SetTextOrHide(question.Briefing.FirstOrDefault(part => part.Role == PartRole.Analogy)?.Text);
            _analogyPayoff.text = payoff ?? string.Empty;
            _analogySection.SetVisible(!string.IsNullOrEmpty(payoff));
        }
    }
}
