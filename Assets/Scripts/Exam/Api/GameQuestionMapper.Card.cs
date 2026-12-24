using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam.Api
{
    /// <summary>A question's card: what the player sees before answering. Never the key.</summary>
    public static partial class GameQuestionMapper
    {
        static Question ToQuestion(GameCardDto card)
        {
            if (card == null || string.IsNullOrEmpty(card.id))
                throw new FormatException("A question has no id.");

            var cast = ToCast(card.cast);
            var refs = new HashSet<string>(cast.Select(member => member.Ref));
            var question = new Question
            {
                Id = card.id,
                Section = card.section,
                Kind = ExamKinds.Parse(card.kind),
                Source = Source,
                Text = card.question ?? string.Empty,
                Tools = ToTools(card, refs),
                Objectives = ToObjectives(card.objectives),
                Difficulty = card.difficulty >= 1 && card.difficulty <= 3 ? card.difficulty : 0,
                // Decides play, so the validator checks it; JsonUtility gives 1 (the field's default) when missing.
                PickCount = card.pick_count,
                // Like objectives, the story only describes a question: a bad key is dropped, never fatal.
                Scenario = EntityIconResolver.CleanKey(card.scenario) ?? string.Empty,
                Stage = EntityIconResolver.CleanKey(card.stage) ?? string.Empty,
                Stem = card.stem?.Trim() ?? string.Empty,
                Beat = card.beat?.Trim() ?? string.Empty,
                Icon = EntityIconResolver.CleanKey(card.icon),
                Briefing = ToBriefing(card.briefing, refs),
                Ask = ToAsk(card.ask, refs),
                Cast = cast,
                Actions = ToActions(card.actions, refs),
                Flow = ToFlow(card.map, refs),
                Problems = ToProblems(card.problems),
                Tags = ToTags(card.tags).Where(tag => !tag.StartsWith(PatternRef.TagPrefix, StringComparison.Ordinal))
                    .ToArray(),
                Patterns = ToPatterns(card.patterns, card.tags),
                Guide = ToGuide(card.guide),
            };
            QuestionValidator.ValidateQuestion(question);
            return question;
        }

        /// <summary>
        /// Problems only group a question, so a ref without a key-shaped key or a title, or one that repeats, is
        /// dropped instead of failing the round.
        /// </summary>
        static IReadOnlyList<ProblemRef> ToProblems(GameProblemRefDto[] dtos)
        {
            var keys = new HashSet<string>();
            return (dtos ?? Array.Empty<GameProblemRefDto>())
                .Where(dto => dto != null)
                .Select(dto => new ProblemRef
                {
                    Key = EntityIconResolver.CleanKey(dto.key),
                    Title = dto.title?.Trim() ?? string.Empty,
                    Order = Math.Max(0, dto.order),
                    Colour = Math.Max(-1, dto.colour),
                })
                .Where(problem => problem.Key != null && problem.Title.Length > 0 && keys.Add(problem.Key))
                .ToArray();
        }

        /// <summary>
        /// The card's patterns, leniently: one without a kebab-case key, or repeating one, is dropped; a missing title
        /// is made from the key and a bad icon key is null. A card without <c>patterns</c> (a backend from before
        /// they had their own field) gets them from its <c>pattern/*</c> tags, with titles from their keys.
        /// </summary>
        static IReadOnlyList<PatternRef> ToPatterns(GamePatternDto[] dtos, string[] tags)
        {
            var given = (dtos ?? Array.Empty<GamePatternDto>()).Where(dto => dto != null).ToArray();
            if (given.Length == 0)
                given = ToTags(tags)
                    .Where(tag => tag.StartsWith(PatternRef.TagPrefix, StringComparison.Ordinal))
                    .Select(tag => new GamePatternDto { key = tag.Substring(PatternRef.TagPrefix.Length) })
                    .ToArray();

            var keys = new HashSet<string>();
            var patterns = new List<PatternRef>();
            foreach (var dto in given)
            {
                var key = dto.key?.Trim() ?? string.Empty;
                if (key.StartsWith(PatternRef.TagPrefix, StringComparison.Ordinal))
                    key = key.Substring(PatternRef.TagPrefix.Length);
                key = CleanTag(key);
                if (key == null || !keys.Add(key))
                    continue;
                var title = dto.title?.Trim();
                patterns.Add(new PatternRef
                {
                    Key = key,
                    Title = string.IsNullOrEmpty(title) ? PatternRef.TitleFromKey(key) : title,
                    Icon = EntityIconResolver.CleanKey(dto.icon),
                    Summary = dto.summary?.Trim() ?? string.Empty,
                });
                if (patterns.Count == PatternRef.MaxShown)
                    break;
            }
            return patterns;
        }

        /// <summary>Tags as the vault writes them: kebab-case words, nested with '/'. Anything else is dropped.</summary>
        static IReadOnlyList<string> ToTags(string[] tags) =>
            (tags ?? Array.Empty<string>())
                .Select(CleanTag)
                .Where(tag => tag != null)
                .Distinct()
                .ToArray();

        /// <returns>The tag trimmed, or null when it isn't lower-case words joined by '-' or '/'.</returns>
        public static string CleanTag(string tag)
        {
            tag = tag?.Trim();
            if (string.IsNullOrEmpty(tag) || tag.Length > 100)
                return null;
            var previousWasLetter = false;
            foreach (var c in tag)
            {
                var letter = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
                if (!letter && (c != '-' && c != '/' || !previousWasLetter))
                    return null;
                previousWasLetter = letter;
            }
            return previousWasLetter ? tag : null;
        }

        /// <summary>The answers in index order; indices must be 0..n-1 (the validator checks the count).</summary>
        static IReadOnlyList<AnswerTool> ToTools(GameCardDto card, HashSet<string> refs)
        {
            var tools = (card.tools ?? Array.Empty<GameToolDto>())
                .Where(tool => tool != null)
                .OrderBy(tool => tool.index)
                .ToArray();
            for (var i = 0; i < tools.Length; i++)
            {
                if (tools[i].index != i)
                    throw new FormatException($"Question {card.id}: answer indices are not 0..{tools.Length - 1}.");
            }
            return tools.Select(tool => new AnswerTool
            {
                Index = tool.index,
                Text = tool.text ?? string.Empty,
                Label = tool.label?.Trim() ?? string.Empty,
                Icon = EntityIconResolver.CleanKey(tool.icon),
                ComponentRefs = KnownRefs(tool.components, refs),
                // Like the map, the steps only describe an answer: bad pieces are dropped, a missing flow is empty.
                Steps = ToFlow(tool.steps, refs),
            }).ToArray();
        }

        /// <summary>
        /// Objectives only describe a question, so anything that isn't a key (see
        /// <see cref="EntityIconResolver.CleanKey"/>) or repeats is dropped instead of failing the round.
        /// </summary>
        static IReadOnlyList<string> ToObjectives(string[] keys) =>
            (keys ?? Array.Empty<string>())
                .Select(EntityIconResolver.CleanKey)
                .Where(key => key != null)
                .Distinct()
                .ToArray();

        // Cast, briefing, actions, flows and outcomes only explain a question, so bad pieces are dropped instead
        // of failing the round: a member without a ref or a name (or with a repeated ref), a ref that names no
        // member, an unknown role or flow type, and anything that isn't an icon key.

        static IReadOnlyList<CastMember> ToCast(GameCastMemberDto[] dtos)
        {
            var cast = new List<CastMember>();
            var refs = new HashSet<string>();
            foreach (var dto in dtos ?? Array.Empty<GameCastMemberDto>())
            {
                var reference = dto?.@ref?.Trim();
                if (string.IsNullOrEmpty(reference) || string.IsNullOrWhiteSpace(dto.name) || !refs.Add(reference))
                    continue;
                cast.Add(new CastMember
                {
                    Ref = reference,
                    Name = dto.name.Trim(),
                    Type = ToCastType(dto.type),
                    Aliases = CleanList(dto.aliases),
                    Icon = EntityIconResolver.CleanKey(dto.icon),
                    InScene = dto.scene,
                });
            }
            return cast;
        }

        static IReadOnlyList<QuestionPart> ToBriefing(GamePartDto[] dtos, HashSet<string> refs)
        {
            var parts = new List<QuestionPart>();
            foreach (var dto in dtos ?? Array.Empty<GamePartDto>())
            {
                // The ask has a field of its own; one in the briefing would show twice.
                if (dto == null || string.IsNullOrWhiteSpace(dto.text) || !TryParsePartRole(dto.role, out var role)
                    || role == PartRole.Ask)
                    continue;
                parts.Add(new QuestionPart { Role = role, Text = dto.text.Trim(), EntityRefs = KnownRefs(dto.entity_ids, refs) });
            }
            return parts;
        }

        static QuestionPart ToAsk(GameAskDto dto, HashSet<string> refs) =>
            string.IsNullOrWhiteSpace(dto?.text)
                ? null
                : new QuestionPart { Role = PartRole.Ask, Text = dto.text.Trim(), EntityRefs = KnownRefs(dto.entity_ids, refs) };

        static IReadOnlyList<QuestionAction> ToActions(GameActionDto[] dtos, HashSet<string> refs)
        {
            var actions = new List<QuestionAction>();
            foreach (var dto in dtos ?? Array.Empty<GameActionDto>())
            {
                if (dto == null || string.IsNullOrWhiteSpace(dto.name))
                    continue;
                actions.Add(new QuestionAction
                {
                    Ref = dto.@ref?.Trim() ?? string.Empty,
                    Name = dto.name.Trim(),
                    Sequence = dto.sequence,
                    ActorRef = KnownRef(dto.actor, refs),
                    TargetRef = KnownRef(dto.target, refs),
                    InputRefs = KnownRefs(dto.inputs, refs),
                    OutputRefs = KnownRefs(dto.outputs, refs),
                    Icon = EntityIconResolver.CleanKey(dto.icon),
                });
            }
            // Ordered by sequence; an action without one (0) goes last, in the order it came.
            return actions.OrderBy(action => action.Sequence <= 0 ? int.MaxValue : action.Sequence).ToArray();
        }

        /// <summary>Leniently, like everything that only describes a question: blank lines are dropped.</summary>
        static QuestionGuide ToGuide(GameGuideDto dto) => dto == null
            ? QuestionGuide.Empty
            : new QuestionGuide
            {
                Cause = Trimmed(dto.cause),
                Fact = Trimmed(dto.fact),
                Tests = ToLines(dto.tests),
                Terms = ToTerms(dto.terms),
                Ignore = ToLines(dto.ignore),
            };

        static ExplainedTerm[] ToTerms(GameTermDto[] terms) => (terms ?? Array.Empty<GameTermDto>())
            .Where(term => !string.IsNullOrWhiteSpace(term?.term) && !string.IsNullOrWhiteSpace(term.meaning))
            .Select(term => new ExplainedTerm { Term = term.term.Trim(), Meaning = term.meaning.Trim() }).ToArray();

        static CastType ToCastType(string value) => value switch
        {
            "actor" => CastType.Actor,
            "system" => CastType.System,
            "knowledge_source" => CastType.KnowledgeSource,
            "artifact" => CastType.Artifact,
            "external_service" => CastType.ExternalService,
            "concept" => CastType.Concept,
            _ => CastType.Object,
        };

        static bool TryParsePartRole(string value, out PartRole role)
        {
            switch (value)
            {
                case "context": role = PartRole.Context; return true;
                case "current_state": role = PartRole.CurrentState; return true;
                case "problem": role = PartRole.Problem; return true;
                case "consequence": role = PartRole.Consequence; return true;
                case "goal": role = PartRole.Goal; return true;
                case "constraint": role = PartRole.Constraint; return true;
                case "background": role = PartRole.Background; return true;
                case "analogy": role = PartRole.Analogy; return true;
                case "ask": role = PartRole.Ask; return true;
                default: role = default; return false;
            }
        }
    }
}
