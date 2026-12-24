using System;
using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;
using static ExamCards.UI.UiElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The question's words: the story beat, the briefing item by item and the ask. A new question types them one
    /// after another, like someone writing the player instructions.
    /// </summary>
    sealed class QuestionTextView : IDisposable
    {
        const float StepGapSeconds = 0.25f;

        /// <summary>
        /// A little faster than one long text, each part capped on its own, with a short breath before the next.
        /// </summary>
        static readonly TypewriterOptions Typing = new(110f, 2.5f, 0.1f);

        readonly ScrollView _scroll;
        readonly Label _beat;
        readonly QuestionPartsView _parts;
        readonly Label _text;
        readonly TypingSequence _typing;
        readonly Subscriptions _subscriptions = new();

        /// <summary>What the panel showed last, to scroll back to the top only when that changes.</summary>
        string _shown;

        public QuestionTextView(VisualElement root)
        {
            _scroll = root.Q<ScrollView>("questionScroll");
            _beat = root.Q<Label>("storyBeat");
            _parts = new QuestionPartsView(root.Q("questionParts"));
            _parts.Toggled += OnGroupToggled;
            _text = root.Q<Label>("questionText");
            // The question's font is a Dynamic OS font: without the system's Verdana it draws no text at all.
            if (Array.IndexOf(Font.GetOSInstalledFontNames(), "Verdana") >= 0)
                _text.AddToClassList("question__text--verdana");
            _typing = new TypingSequence(_scroll, Typing, StepGapSeconds);
            _typing.StepStarted += OnTypingStepStarted;
            _subscriptions.Click(_scroll, OnClicked);
        }

        /// <summary>The player clicked the question, or opened or closed a part of it: they are reading.</summary>
        public event Action Read;

        public bool IsTyping => _typing.IsPlaying;

        /// <summary>Shows the whole question at once.</summary>
        public void CompleteTyping() => _typing.Complete();

        /// <summary>Shows only a message, such as why the questions didn't load.</summary>
        public void ShowMessage(string message)
        {
            Clear();
            _text.text = message;
            _text.SetVisible(true);
        }

        /// <summary>Stops the typing and forgets the question.</summary>
        public void Clear()
        {
            _typing.Stop();
            _parts.Bind(null);
            _beat.SetVisible(false);
            _shown = null;
        }

        /// <summary>Another question: what the player opened or closed in a briefing lasts for that question only.</summary>
        public void ResetGroups() => _parts.Reset();

        /// <param name="debrief">The debrief shows instead of the question.</param>
        /// <param name="wholeText">
        /// The original text with its scenario paragraph, which otherwise the chapter stands for.
        /// </param>
        /// <param name="type">Types an unanswered question; a redraw leaves typing that still runs alone.</param>
        public void Bind(ExamSession session, bool debrief, bool wholeText, bool type)
        {
            var question = session.Current;
            var answered = session.IsCurrentAnswered;
            var text = wholeText ? question.Text : question.Ask?.Text ?? question.OriginalText;
            // The briefing ends with what is going on and what to know, also for a question without an ask.
            var briefing = debrief || wholeText ? null : question.BriefingWithGuide;
            var showBeat = !debrief && !string.IsNullOrEmpty(question.Beat);
            _text.SetVisible(!debrief);
            _beat.SetVisible(showBeat);
            if (type && !answered)
                Type(question, briefing, text, showBeat);
            else if (answered || !_typing.IsPlaying || _typing.FinalText != text)
            {
                // An answer or another text shows everything at once.
                _typing.Complete();
                _parts.Bind(briefing, question.CastFor);
                _beat.text = question.Beat;
                _text.text = text;
            }
            ScrollToTopOfNew($"{question.Id}|{debrief}|{wholeText}", type);
        }

        public void Dispose()
        {
            _typing.Complete();
            _subscriptions.Dispose();
        }

        void Type(Question question, IReadOnlyList<QuestionPart> briefing, string text, bool showBeat)
        {
            _parts.Bind(briefing, question.CastFor, forTyping: true);
            var steps = new List<TypingStep>();
            if (showBeat)
                steps.Add(new TypingStep(_beat, question.Beat));
            steps.AddRange(_parts.Steps);
            steps.Add(new TypingStep(_text, text));
            _typing.Play(steps);
        }

        /// <summary>
        /// Back to the top for a new question, another tab or the other text; not for a 50/50 or a busy state. On the
        /// next panel update, because the new text has to be laid out first.
        /// </summary>
        void ScrollToTopOfNew(string shown, bool isNew)
        {
            if (!isNew && shown == _shown)
                return;
            _shown = shown;
            _scroll.schedule.Execute(() => _scroll.scrollOffset = Vector2.zero);
        }

        /// <summary>Keeps the part that starts typing in view, once its row has a layout.</summary>
        void OnTypingStepStarted(TypingStep step)
        {
            var target = (VisualElement)step.Row ?? step.Label;
            _scroll.schedule.Execute(() =>
            {
                if (_typing.IsPlaying && target.panel != null)
                    _scroll.ScrollTo(target);
            });
        }

        void OnClicked()
        {
            if (_typing.IsPlaying)
                _typing.Complete();
            Read?.Invoke();
        }

        void OnGroupToggled(bool opened)
        {
            // Closing a group finishes the typing, so it never types into hidden rows.
            if (!opened && _typing.IsPlaying)
                _typing.Complete();
            Read?.Invoke();
        }
    }
}
