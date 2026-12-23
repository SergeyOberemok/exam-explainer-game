using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam
{
    /// <summary>
    /// A pick-one question as the player meets it: the story beat, the briefing item by item, the ask, and the
    /// answers as tools, with the cast they name. Which answer is correct is only known after answering it in
    /// an <see cref="IExamRound"/>.
    /// </summary>
    [Serializable]
    public sealed class Question
    {
        /// <summary>
        /// The most answers a question can have; the screen has one letter, one key and one card for each, and the
        /// game asks the backend for questions with no more (<c>max_answers</c>).
        /// </summary>
        public const int MaxAnswers = 6;

        IReadOnlyList<AnswerTool> _tools = Array.Empty<AnswerTool>();
        IReadOnlyList<string> _answers = Array.Empty<string>();

        public string Id { get; set; }
        public string Section { get; set; }

        /// <summary>The exam the question is from; architect for a backend that doesn't say.</summary>
        public ExamKind Kind { get; set; }
        public string Source { get; set; }

        /// <summary>The full original text, scenario paragraph included.</summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>
        /// The answers in index order. Each tool's <see cref="AnswerTool.Index"/> is its position here.
        /// </summary>
        public IReadOnlyList<AnswerTool> Tools
        {
            get => _tools;
            set
            {
                _tools = value ?? Array.Empty<AnswerTool>();
                _answers = _tools.Select(tool => tool.Text ?? string.Empty).ToArray();
            }
        }

        /// <summary>The answers' texts, index-aligned with <see cref="Tools"/>.</summary>
        public IReadOnlyList<string> Answers => _answers;

        /// <summary>
        /// Keys of the learning objectives the question tests, the main one first. Empty when the backend
        /// hasn't tagged it. The backend's objective catalog says what a key means.
        /// </summary>
        public IReadOnlyList<string> Objectives { get; set; } = Array.Empty<string>();

        /// <summary>1 (easy) to 3 (hard); 0 when the backend hasn't tagged the question.</summary>
        public int Difficulty { get; set; }

        int _pickCount = 1;

        /// <summary>
        /// How many cards answer the question: 1, or the number of correct answers of a multi-select question
        /// ("Select TWO"), played one pick at a time. Never less than 1.
        /// </summary>
        public int PickCount
        {
            get => _pickCount;
            set => _pickCount = Math.Max(1, value);
        }

        /// <summary>True for a question answered by more than one card.</summary>
        public bool IsMultiSelect => PickCount > 1;

        /// <summary>Key of the story chapter the question belongs to; empty when it has none.</summary>
        public string Scenario { get; set; } = string.Empty;

        /// <summary>Key of the chapter's stage the question is in; empty until the backend has placed it.</summary>
        public string Stage { get; set; } = string.Empty;

        /// <summary>
        /// The original text without the scenario paragraph the source repeats in every question of a chapter.
        /// Empty when the question has no chapter; <see cref="Text"/> is then all there is.
        /// </summary>
        public string Stem { get; set; } = string.Empty;

        /// <summary>One story line to show before the question; empty when the backend has none.</summary>
        public string Beat { get; set; } = string.Empty;

        /// <summary>Icon key for the question as a whole; null when the backend picked none.</summary>
        public string Icon { get; set; }

        /// <summary>
        /// The problems the question poses, in the vault's order (usually one); empty when no problem lists it.
        /// </summary>
        public IReadOnlyList<ProblemRef> Problems { get; set; } = Array.Empty<ProblemRef>();

        /// <summary>
        /// The question's vault tags (kebab-case, nested with '/'); empty when it has none. Never a
        /// <c>pattern/*</c> tag: those are <see cref="Patterns"/>.
        /// </summary>
        public IReadOnlyList<string> Tags { get; set; } = Array.Empty<string>();

        /// <summary>
        /// The question's shape patterns, in the backend's display order (at most <see cref="PatternRef.MaxShown"/>);
        /// empty when it has none. Shown before answering: they name the shape, never the fix.
        /// </summary>
        public IReadOnlyList<PatternRef> Patterns { get; set; } = Array.Empty<PatternRef>();

        /// <summary>The problem the question is grouped under: the first of <see cref="Problems"/>, or null.</summary>
        public ProblemRef MainProblem => Problems.Count > 0 ? Problems[0] : null;

        /// <summary>
        /// The exam domain, 1 to 5, from a section named "Domain N: …"; 0 for any other section.
        /// </summary>
        public int Domain => DomainOf(Section);

        /// <returns>N for a section that starts with "Domain N" (N from 1 to 9); 0 otherwise.</returns>
        public static int DomainOf(string section)
        {
            const string prefix = "Domain ";
            if (section == null || !section.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || section.Length <= prefix.Length)
                return 0;
            var digit = section[prefix.Length];
            if (digit < '1' || digit > '9')
                return 0;
            // "Domain 12" is not a domain the exam has.
            return section.Length > prefix.Length + 1 && char.IsDigit(section[prefix.Length + 1]) ? 0 : digit - '0';
        }

        /// <summary>
        /// The scenario's facts in the order to show them, item by item (context, current state, constraint…),
        /// without the ask. Empty for a question the backend hasn't decomposed.
        /// </summary>
        public IReadOnlyList<QuestionPart> Briefing { get; set; } = Array.Empty<QuestionPart>();

        /// <summary>The question itself, word for word (<see cref="PartRole.Ask"/>); null without a decomposition.</summary>
        public QuestionPart Ask { get; set; }

        /// <summary>Every entity the briefing, the ask, the tools, the actions and the flow name.</summary>
        public IReadOnlyList<CastMember> Cast { get; set; } = Array.Empty<CastMember>();

        /// <summary>What happens in the scenario, step by step. Data for the planned interactive icons.</summary>
        public IReadOnlyList<QuestionAction> Actions { get; set; } = Array.Empty<QuestionAction>();

        /// <summary>The situation as a flow chart ending in the question's decision; empty without one.</summary>
        public DecisionFlow Flow { get; set; } = DecisionFlow.Empty;

        /// <summary>
        /// Help for thinking the question through before it is answered; <see cref="QuestionGuide.Empty"/> for a
        /// question without an explainer, and on a round that didn't ask for guides.
        /// </summary>
        public QuestionGuide Guide { get; set; } = QuestionGuide.Empty;

        IReadOnlyList<QuestionPart> _briefingWithGuide;

        /// <summary>
        /// The <see cref="Briefing"/>, then the guide's cause and fact. Built on first use and kept, since the view
        /// tells a briefing it already shows by its reference.
        /// </summary>
        public IReadOnlyList<QuestionPart> BriefingWithGuide => _briefingWithGuide ??= AddGuide();

        IReadOnlyList<QuestionPart> AddGuide()
        {
            var parts = new List<QuestionPart>(Briefing);
            if (!string.IsNullOrEmpty(Guide?.Cause))
                parts.Add(new QuestionPart { Role = PartRole.Cause, Text = Guide.Cause });
            if (!string.IsNullOrEmpty(Guide?.Fact))
                parts.Add(new QuestionPart { Role = PartRole.Fact, Text = Guide.Fact });
            return parts;
        }

        /// <summary>
        /// What to show for the original text: the <see cref="Stem"/> when the question has a chapter (its intro
        /// stands for the scenario paragraph), otherwise the whole text.
        /// </summary>
        public string OriginalText => string.IsNullOrEmpty(Stem) ? Text : Stem;

        /// <summary>The cast members the scenario names, for the question's own chips.</summary>
        public IReadOnlyList<CastMember> SceneCast => Cast.Where(member => member.InScene).ToArray();

        /// <returns>The cast member with <paramref name="reference"/>; null when there is none.</returns>
        public CastMember FindCast(string reference)
        {
            if (string.IsNullOrEmpty(reference))
                return null;
            foreach (var member in Cast)
            {
                if (member.Ref == reference)
                    return member;
            }
            return null;
        }

        /// <returns>The cast members <paramref name="references"/> name, in that order, without unknown refs.</returns>
        public IReadOnlyList<CastMember> CastFor(IEnumerable<string> references) =>
            (references ?? Enumerable.Empty<string>()).Select(FindCast).Where(member => member != null).Distinct().ToArray();

        /// <returns>
        /// The cast members answer <paramref name="index"/> is made of that the scene doesn't name, so a card
        /// shows what is specific to its answer; empty for an index without a tool.
        /// </returns>
        public IReadOnlyList<CastMember> ToolCast(int index) =>
            index >= 0 && index < Tools.Count
                ? CastFor(Tools[index].ComponentRefs).Where(member => !member.InScene).ToArray()
                : Array.Empty<CastMember>();

        /// <returns>
        /// Every cast member answer <paramref name="index"/> is made of, those the scene doesn't name first
        /// (they are what sets the answer apart), then the scene's; empty for an index without a tool.
        /// </returns>
        public IReadOnlyList<CastMember> ToolComponents(int index)
        {
            if (index < 0 || index >= Tools.Count)
                return Array.Empty<CastMember>();
            var members = CastFor(Tools[index].ComponentRefs);
            return members.Where(member => !member.InScene).Concat(members.Where(member => member.InScene)).ToArray();
        }

        /// <returns>The icon key of answer <paramref name="index"/>; null when it has none.</returns>
        public string IconForAnswer(int index) => index >= 0 && index < Tools.Count ? Tools[index].Icon : null;
    }
}
