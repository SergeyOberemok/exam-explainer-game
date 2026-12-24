using System;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;
using static ExamCards.UI.UiElements;

namespace ExamCards.UI
{
    /// <summary>The question panel's chips: what the question is about, how hard it is, how many answers it takes.</summary>
    sealed class QuestionHeadView : IDisposable
    {
        const int MaxEntities = 8;
        const long CopiedMs = 1200;

        readonly Label _category;
        readonly VisualElement _icon;
        readonly EntityStripView _entities;
        readonly VisualElement _chapterChip;
        readonly Label _chapter;
        readonly VisualElement _originalChip;
        readonly VisualElement _difficultyChip;
        readonly Label _difficulty;
        readonly VisualElement _pickChip;
        readonly Label _pick;
        readonly VisualElement _objectiveChip;
        readonly Label _objective;
        readonly VisualElement _idChip;
        readonly Label _id;
        readonly VisualElement _flagButton;
        readonly Subscriptions _subscriptions = new();

        string _questionId;

        public QuestionHeadView(VisualElement root)
        {
            _category = root.Q<Label>("categoryLabel");
            _icon = root.Q("questionIcon");
            _entities = new EntityStripView(root.Q("questionEntities"), compact: false, maxShown: MaxEntities);
            _chapterChip = root.Q("chapterChip");
            _chapter = root.Q<Label>("chapterLabel");
            _originalChip = root.Q("originalChip");
            _difficultyChip = root.Q("difficultyChip");
            _difficulty = root.Q<Label>("difficultyLabel");
            _pickChip = root.Q("pickChip");
            _pick = root.Q<Label>("pickLabel");
            _objectiveChip = root.Q("objectiveChip");
            _objective = root.Q<Label>("objectiveLabel");
            _idChip = root.Q("devIdChip");
            _id = root.Q<Label>("devIdLabel");
            _flagButton = root.Q("flagButton");
            _subscriptions.Click(_chapterChip, () => WholeTextToggled?.Invoke());
            _subscriptions.Click(_originalChip, () => WholeTextToggled?.Invoke());
            _subscriptions.Click(_idChip, CopyId);
        }

        /// <summary>The chapter or ORIGINAL chip: the whole text, with its scenario paragraph, or back.</summary>
        public event Action WholeTextToggled;

        /// <param name="showsWholeText">The whole text is on screen, so ORIGINAL is lit.</param>
        /// <param name="canFlag">The question service keeps marks on questions.</param>
        public void Bind(ExamSession session, bool showsWholeText, bool canFlag)
        {
            var question = session.Current;
            _category.text = question.Section?.ToUpperInvariant();
            EntityIcons.Show(_icon, question.Icon);
            // The question's shapes lead its chips, in their own colour; then the scene's members.
            _entities.Bind(question.SceneCast, question.Patterns);

            _chapter.text = ChapterText(question);
            _chapterChip.SetVisible(!string.IsNullOrEmpty(question.Scenario));
            // Without a chapter there is no chapter chip, so a decomposed question has its own way back to the text.
            _originalChip.SetVisible(question.Ask != null);
            _originalChip.EnableInClassList("original-chip--active", showsWholeText);

            ShowChip(_difficultyChip, _difficulty, QuestionLabels.Difficulty(question.Difficulty));
            ShowChip(_pickChip, _pick, PickText(session));
            // The objective can name the answer ("sessions"), so it is part of the debrief.
            ShowChip(_objectiveChip, _objective, session.IsRevealed && question.Objectives.Count > 0
                ? QuestionLabels.Objective(question.Objectives[0])
                : null);

            _questionId = question.Id;
            // In every build, so a question can be looked up in the database.
            ShowChip(_idChip, _id, IdText);
            _flagButton.SetVisible(canFlag && !string.IsNullOrEmpty(_questionId));
        }

        public void Dispose() => _subscriptions.Dispose();

        string IdText => string.IsNullOrEmpty(_questionId) ? null : $"ID {_questionId}";

        static void ShowChip(VisualElement chip, Label label, string text)
        {
            label.text = text ?? string.Empty;
            chip.SetVisible(!string.IsNullOrEmpty(text));
        }

        /// <summary>"dev-tools" and "incident" as "DEV TOOLS · INCIDENT".</summary>
        static string ChapterText(Question question)
        {
            var chapter = question.Scenario.Replace('-', ' ').ToUpperInvariant();
            return string.IsNullOrEmpty(question.Stage)
                ? chapter
                : $"{chapter} · {question.Stage.Replace('-', ' ').ToUpperInvariant()}";
        }

        /// <summary>"SELECT 2", and how many are picked while a multi-select question is being answered.</summary>
        static string PickText(ExamSession session)
        {
            var question = session.Current;
            if (!question.IsMultiSelect)
                return null;
            var picked = session.IsCurrentAnswered ? 0 : session.CurrentPicks.Count;
            return picked > 0 ? $"SELECT {question.PickCount} · {picked} PICKED" : $"SELECT {question.PickCount}";
        }

        void CopyId()
        {
            if (string.IsNullOrEmpty(_questionId))
                return;
            GUIUtility.systemCopyBuffer = _questionId;
            _id.text = "COPIED";
            _idChip.schedule.Execute(() => _id.text = IdText ?? string.Empty).StartingIn(CopiedMs);
        }
    }
}
