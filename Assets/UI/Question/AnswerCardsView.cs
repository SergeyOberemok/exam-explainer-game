using System;
using System.Collections.Generic;
using System.Linq;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>The row of answer cards: one per answer, showing what the session lets it show.</summary>
    sealed class AnswerCardsView
    {
        /// <summary>The pause between two cards turning over once the question is answered.</summary>
        const long FlipStaggerMs = 90;

        readonly VisualElement _row;
        readonly VisualTreeAsset _template;
        readonly List<AnswerCardView> _cards = new();

        public AnswerCardsView(VisualElement row, VisualTreeAsset template)
        {
            _row = row;
            _template = template;
            _row.Clear();
        }

        /// <summary>A card was picked.</summary>
        public event Action<int> Selected;

        /// <summary>A small card was clicked, to be read.</summary>
        public event Action<int> ExpandRequested;

        /// <summary>The info button of an explained card.</summary>
        public event Action<int> InfoRequested;

        /// <summary>The info button of a card not explained yet, whose answer has steps to show.</summary>
        public event Action<int> StepsRequested;

        public int Count => _cards.Count;

        /// <summary>Drops the cards: one keeps its face while its text is the same, so another question needs new ones.</summary>
        public void Clear()
        {
            _cards.Clear();
            _row.Clear();
        }

        public void SetCount(int count)
        {
            while (_cards.Count > count)
            {
                _cards[_cards.Count - 1].Root.RemoveFromHierarchy();
                _cards.RemoveAt(_cards.Count - 1);
            }
            while (_cards.Count < count)
                _cards.Add(MakeCard(_cards.Count));
        }

        /// <summary>Turns a card over.</summary>
        public void Toggle(int index) => _cards[index].Toggle();

        public void Bind(ExamSession session, AnswerExplainer explainer)
        {
            var question = session.Current;
            // While exploring, the question is answered but its key stays hidden.
            var feedbacks = session.IsRevealed ? session.CurrentReview.Review?.Feedbacks : null;
            for (var i = 0; i < _cards.Count; i++)
            {
                var card = _cards[i];
                var tool = question.Tools[i];
                card.Bind(question.Answers[i], feedbacks != null && i < feedbacks.Count ? feedbacks[i] : null, tool.Label);
                card.BindIcon(question.IconForAnswer(i));
                // Everything the answer is made of, the members only it names first.
                card.BindEntities(question.ToolComponents(i));
                card.BindSteps(!tool.Steps.IsEmpty);
                // A multi-select pick before the score, or a card tried while exploring, shows only its verdict.
                card.BindResolution(session.ShownOutcome(i), session.IsExploring);
                card.BindExplained(explainer?.Tests, explainer?.ForAnswer(i), explainer?.IsPlain ?? false);
                card.SetState(StateOf(session, i), FlipDelayMs(session, i));
                card.SetRevealed(session.ShowsRevealed(i));
            }
        }

        AnswerCardView MakeCard(int index)
        {
            var instance = _template.Instantiate();
            instance.AddToClassList("answer-card-slot");
            _row.Add(instance);
            var card = new AnswerCardView(instance, index);
            card.Selected += i => Selected?.Invoke(i);
            card.ExpandRequested += i => ExpandRequested?.Invoke(i);
            card.InfoRequested += i => InfoRequested?.Invoke(i);
            card.StepsRequested += i => StepsRequested?.Invoke(i);
            return card;
        }

        /// <summary>
        /// When a card turns over after an answer: the answer that counts first, then the others in order after it.
        /// Only used when a card becomes answered; a pick of a multi-select question turns at once.
        /// </summary>
        long FlipDelayMs(ExamSession session, int index)
        {
            // While exploring, a card turns over as it is tried.
            if (!session.IsRevealed)
                return 0;
            // On a multi-select question the answer that counts is the scoring pick, the last counted one: the
            // earlier picks have turned over already.
            var counted = session.Current.IsMultiSelect ? session.CurrentReview?.CountedPicks : null;
            var first = counted is { Count: > 0 } ? counted[counted.Count - 1] : session.AnsweredIndex ?? 0;
            return (index - first + _cards.Count) % _cards.Count * FlipStaggerMs;
        }

        /// <summary>What a card may show of its answer: before the key is revealed, only what the player tried.</summary>
        internal static AnswerCardState StateOf(ExamSession session, int index)
        {
            if (!session.IsCurrentAnswered)
            {
                // A pick of a multi-select question shows whether that card is a correct one.
                if (session.IsPicked(index))
                    return Verdict(session.CurrentPickReview?.IsCorrectAnswer(index) == true);
                return session.IsEliminated(index) ? AnswerCardState.Eliminated : AnswerCardState.Interactive;
            }

            var review = session.CurrentReview;
            var tried = session.IsTried(index);
            if (session.IsExploring)
            {
                if (tried)
                    return Verdict(review.IsCorrectAnswer(index));
                return session.IsEliminated(index) ? AnswerCardState.Eliminated : AnswerCardState.Interactive;
            }

            var multiSelect = session.Current.IsMultiSelect;
            var chosen = tried || (multiSelect ? review.CountedPicks.Contains(index) : session.AnsweredIndex == index);
            if (review.IsCorrectAnswer(index))
                return chosen || !multiSelect ? AnswerCardState.Correct : AnswerCardState.Missed;
            return chosen ? AnswerCardState.Wrong : AnswerCardState.Dimmed;
        }

        static AnswerCardState Verdict(bool correct) => correct ? AnswerCardState.Correct : AnswerCardState.Wrong;
    }
}
