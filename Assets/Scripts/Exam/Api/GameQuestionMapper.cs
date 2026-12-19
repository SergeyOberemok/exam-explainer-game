using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam.Api
{
    /// <summary>
    /// Turns backend <c>/v2/game</c> responses into the game's models. What decides play (ids, answers, the key) is
    /// checked strictly and a bad response fails; what only describes a question (cast, briefing, icons, flows,
    /// outcomes) is cleaned leniently, dropping the bad pieces, so it never fails a round.
    /// </summary>
    public static class GameQuestionMapper
    {
        /// <summary>The <see cref="Question.Source"/> of every question that came from the API.</summary>
        public const string Source = "api";

        /// <returns>The round's questions in play order.</returns>
        /// <exception cref="FormatException">The round is inconsistent; the message names the question id.</exception>
        public static IReadOnlyList<Question> BuildQuestions(GameCardRoundDto round)
        {
            if (round == null)
                throw new FormatException("The round response is empty.");
            if (string.IsNullOrEmpty(round.round_id))
                throw new FormatException("The round has no id.");
            return ToQuestions(round.items, "returned");
        }

        /// <returns>The batch's questions in order.</returns>
        /// <exception cref="FormatException">The batch is for another index, or inconsistent.</exception>
        public static IReadOnlyList<Question> BuildBatch(GameCardBatchDto batch, int batchIndex)
        {
            if (batch == null)
                throw new FormatException($"Batch {batchIndex}: the response is empty.");
            if (batch.batch_index != batchIndex)
                throw new FormatException($"Batch {batchIndex}: the response is for batch {batch.batch_index}.");
            return ToQuestions(batch.items, "returned");
        }

        /// <returns>
        /// A read-back round's questions, the reviews of the answered ones, what 50/50 removed, and the partial
        /// reviews of the multi-select questions picked but not scored yet.
        /// </returns>
        /// <exception cref="FormatException">The state is for another round, or inconsistent.</exception>
        public static (IReadOnlyList<Question> Questions, IReadOnlyDictionary<string, AnswerReview> Reviews,
            IReadOnlyDictionary<string, IReadOnlyList<int>> Eliminated, IReadOnlyDictionary<string, AnswerReview> Picks)
            BuildRoundState(GameRoundStateDto state, string roundId)
        {
            if (state == null || state.round_id != roundId)
                throw new FormatException($"Round {roundId}: the response is for round {state?.round_id}.");
            // Every round has its first batch; JsonUtility would read a response without the field as 0.
            if (state.batch_count < 1)
                throw new FormatException($"Round {roundId}: the response has no batches.");

            var questions = ToQuestions(state.items, "returned");
            var ids = new HashSet<string>(questions.Select(question => question.Id));

            var reviews = new Dictionary<string, AnswerReview>();
            foreach (var answer in state.answers ?? Array.Empty<GameCardAnswerResultDto>())
            {
                var id = answer?.question_id;
                if (id == null || !ids.Contains(id) || reviews.ContainsKey(id))
                    throw new FormatException($"Round {roundId}: an answer for question {id} doesn't fit the round.");
                var review = ToReview(answer, id, null);
                if (!review.IsScored)
                    throw new FormatException($"Round {roundId}: the answer for question {id} isn't scored.");
                reviews.Add(id, review);
            }

            var picks = new Dictionary<string, AnswerReview>();
            foreach (var pick in state.picks ?? Array.Empty<GameCardAnswerResultDto>())
            {
                var id = pick?.question_id;
                if (id == null || !ids.Contains(id) || reviews.ContainsKey(id) || picks.ContainsKey(id))
                    throw new FormatException($"Round {roundId}: a pick for question {id} doesn't fit the round.");
                var review = ToReview(pick, id, null);
                if (review.IsScored)
                    throw new FormatException($"Round {roundId}: the pick for question {id} is scored.");
                picks.Add(id, review);
            }

            var eliminated = new Dictionary<string, IReadOnlyList<int>>();
            foreach (var removed in state.eliminated ?? Array.Empty<GameRoundEliminatedDto>())
            {
                var id = removed?.question_id;
                if (id == null || !ids.Contains(id) || eliminated.ContainsKey(id))
                    throw new FormatException($"Round {roundId}: a 50/50 for question {id} doesn't fit the round.");
                eliminated.Add(id, removed.eliminated_indices ?? Array.Empty<int>());
            }
            return (questions, reviews, eliminated, picks);
        }

        /// <returns>The search results in their order.</returns>
        /// <exception cref="FormatException">A result is inconsistent, or listed twice.</exception>
        public static IReadOnlyList<Question> ToSearchResults(GameCardListDto list)
        {
            if (list == null)
                throw new FormatException("The search response is empty.");
            return ToQuestions(list.items, "found");
        }

        /// <exception cref="FormatException">The response is for another question, or inconsistent.</exception>
        public static Question ToAddedQuestion(GameCardRoundQuestionDto result, string questionId)
        {
            if (result?.item == null)
                throw new FormatException($"Question {questionId}: the add-question response is empty.");
            if (result.item.id != questionId)
                throw new FormatException($"Question {questionId}: the add-question response is for question {result.item.id}.");
            return ToQuestion(result.item);
        }

        static IReadOnlyList<Question> ToQuestions(GameCardDto[] items, string verb)
        {
            var ids = new HashSet<string>();
            return (items ?? Array.Empty<GameCardDto>()).Select(item =>
            {
                var question = ToQuestion(item);
                if (!ids.Add(question.Id))
                    throw new FormatException($"Question {question.Id}: {verb} more than once.");
                return question;
            }).ToList();
        }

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
                Requirements = CleanList(card.requirements),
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

        /// <summary>
        /// What a board can be filtered by, from the backend's lists. Any list may be missing (an older backend, or
        /// a failed request); entries without a key are dropped. <paramref name="unavailable"/> names the lists that
        /// failed, so the screen can tell them from empty ones.
        /// </summary>
        public static BoardOptions ToBoardOptions(GameProblemListDto problems, GameStoryDto story,
            GameObjectiveListDto objectives, GameSectionListDto sections, GameTagListDto tags,
            IEnumerable<BoardFilter> unavailable = null)
        {
            var options = new List<BoardOption>();
            foreach (var problem in (problems?.items ?? Array.Empty<GameProblemDto>()).Where(p => p != null)
                         .OrderBy(p => p.order))
            {
                var key = EntityIconResolver.CleanKey(problem.key);
                if (key != null && problem.count > 0)
                    options.Add(new BoardOption(BoardFilter.Problem, key, problem.title, problem.count, order: Math.Max(0, problem.order),
                        colour: Math.Max(-1, problem.colour)));
            }
            foreach (var chapter in (story?.chapters ?? Array.Empty<GameChapterDto>()).Where(c => c != null))
            {
                var key = EntityIconResolver.CleanKey(chapter.key);
                if (key != null && chapter.count > 0)
                    options.Add(new BoardOption(BoardFilter.Chapter, key, chapter.title, chapter.count, chapter.district));
            }
            foreach (var objective in (objectives?.items ?? Array.Empty<GameObjectiveDto>()).Where(o => o != null))
            {
                var key = EntityIconResolver.CleanKey(objective.key);
                if (key != null && objective.count > 0)
                    options.Add(new BoardOption(BoardFilter.Objective, key, objective.title, objective.count, objective.section));
            }
            foreach (var section in (sections?.items ?? Array.Empty<string>()).Where(s => !string.IsNullOrWhiteSpace(s)))
                options.Add(new BoardOption(BoardFilter.Section, section.Trim(), section.Trim(), -1));
            foreach (var tag in (tags?.items ?? Array.Empty<GameTagDto>()).Where(t => t != null))
            {
                var key = CleanTag(tag.key);
                if (key != null && tag.count > 0)
                    options.Add(new BoardOption(BoardFilter.Tag, key,
                        string.IsNullOrWhiteSpace(tag.title) ? key : tag.title.Trim(), tag.count));
            }
            return new BoardOptions(options, TotalOf(story), unavailable);
        }

        /// <summary>
        /// The capability map, leniently: a problem without a key or title, with no playable question, or already
        /// placed is dropped; then a capability or domain left without problems, and a relation, principle link or
        /// shared pair naming what is gone. Domains are in their order, problems under a capability in theirs.
        /// </summary>
        public static CapabilityMap ToCapabilityMap(GameCapabilityMapDto dto)
        {
            if (dto == null)
                return CapabilityMap.Empty;
            var placed = new HashSet<string>();
            var domains = new List<CapabilityDomain>();
            foreach (var domain in (dto.domains ?? Array.Empty<GameCapabilityDomainDto>()).Where(d => d != null)
                         .OrderBy(d => d.order))
            {
                var domainKey = EntityIconResolver.CleanKey(domain.key);
                if (domainKey == null || domains.Any(d => d.Key == domainKey))
                    continue;
                var capabilities = new List<MapCapability>();
                foreach (var capability in (domain.capabilities ?? Array.Empty<GameCapabilityDto>()).Where(c => c != null))
                {
                    var problems = new List<MapProblem>();
                    foreach (var problem in (capability.problems ?? Array.Empty<GameMapProblemDto>())
                                 .Where(p => p != null).OrderBy(p => p.order))
                    {
                        var key = EntityIconResolver.CleanKey(problem.key);
                        var problemTitle = problem.title?.Trim();
                        if (key == null || string.IsNullOrEmpty(problemTitle) || problem.count <= 0 || !placed.Add(key))
                            continue;
                        var principles = (problem.principles ?? Array.Empty<string>())
                            .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct().ToArray();
                        problems.Add(new MapProblem(key, problemTitle, Math.Max(0, problem.order), Math.Max(-1, problem.colour),
                            problem.count, principles));
                    }
                    if (problems.Count > 0)
                        capabilities.Add(new MapCapability(capability.title?.Trim() ?? string.Empty, problems));
                }
                if (capabilities.Count == 0)
                    continue;
                var title = string.IsNullOrWhiteSpace(domain.title) ? domainKey : domain.title.Trim();
                domains.Add(new CapabilityDomain(domainKey, title, domain.order,
                    capabilities.Sum(c => c.Problems.Count), Math.Max(0, domain.question_count), capabilities));
            }

            var domainKeys = new HashSet<string>(domains.Select(d => d.Key));
            var relations = (dto.relations ?? Array.Empty<GameDomainRelationDto>())
                .Where(r => r != null && r.source != r.target && domainKeys.Contains(r.source) && domainKeys.Contains(r.target))
                .Select(r => new DomainRelation(r.source, r.target, r.label?.Trim()))
                .ToArray();
            var principleLinks = (dto.principles ?? Array.Empty<GamePrincipleLinkDto>())
                .Where(p => p != null && domainKeys.Contains(p.domain) && !string.IsNullOrWhiteSpace(p.principle) && p.count > 0)
                .Select(p => new PrincipleLink(p.domain, p.principle.Trim(), p.count))
                .ToArray();
            var shared = (dto.shared ?? Array.Empty<GameSharedProblemsDto>())
                .Where(s => s != null && s.source != s.target && placed.Contains(s.source ?? "")
                            && placed.Contains(s.target ?? "") && s.count > 0)
                .Select(s => new SharedProblems(s.source, s.target, s.count))
                .ToArray();
            return new CapabilityMap(dto.root, domains, relations, principleLinks, shared);
        }

        /// <summary>
        /// The story's <c>total</c> (0 too: a "new only" board with everything learned), or from an older backend the
        /// chapters' sum, which leaves out questions without a chapter, so 0 there means unknown (-1).
        /// </summary>
        static int TotalOf(GameStoryDto story)
        {
            if (story == null)
                return -1;
            if (story.total >= 0)
                return story.total;
            var sum = story.chapters == null ? 0 : story.chapters.Where(c => c != null).Sum(c => Math.Max(0, c.count));
            return sum > 0 ? sum : -1;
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

        /// <summary>
        /// Drops nodes without a unique id or a known type, and edges that don't join two kept nodes or have an
        /// unknown type. An unknown status counts as <see cref="FlowStatus.Unknown"/>.
        /// </summary>
        static DecisionFlow ToFlow(GameFlowDto dto, HashSet<string> refs)
        {
            if (dto?.nodes == null || dto.nodes.Length == 0)
                return DecisionFlow.Empty;

            var nodes = new List<FlowNode>();
            var ids = new HashSet<string>();
            foreach (var node in dto.nodes)
            {
                var id = node?.id?.Trim();
                if (string.IsNullOrEmpty(id) || !TryParseNodeType(node.type, out var type) || !ids.Add(id))
                    continue;
                nodes.Add(new FlowNode
                {
                    Id = id,
                    Type = type,
                    Label = node.label?.Trim() ?? string.Empty,
                    EntityRefs = refs == null ? CleanList(node.entity_ids) : KnownRefs(node.entity_ids, refs),
                    Icon = EntityIconResolver.CleanKey(node.icon),
                    ConditionId = node.condition_id?.Trim() ?? string.Empty,
                    Status = ToStatus(node.source_status),
                    IsQuestion = node.is_question,
                    Added = node.added,
                });
            }
            if (nodes.Count == 0)
                return DecisionFlow.Empty;

            var edges = new List<FlowEdge>();
            foreach (var edge in dto.edges ?? Array.Empty<FlowEdgeDto>())
            {
                var source = edge?.source?.Trim();
                var target = edge?.target?.Trim();
                if (source == null || target == null || !ids.Contains(source) || !ids.Contains(target)
                    || !TryParseEdgeType(edge.type, out var type))
                    continue;
                edges.Add(new FlowEdge
                {
                    Source = source,
                    Target = target,
                    Type = type,
                    Label = edge.label?.Trim() ?? string.Empty,
                    Status = ToStatus(edge.source_status),
                    Added = edge.added,
                });
            }

            return new DecisionFlow
            {
                Primary = dto.primary?.Trim() ?? string.Empty,
                Secondary = CleanList(dto.secondary),
                Reason = dto.reason?.Trim() ?? string.Empty,
                Trigger = dto.trigger?.Trim() ?? string.Empty,
                Nodes = nodes,
                Edges = edges,
            };
        }

        /// <param name="answerIndex">The answer sent; null for a recorded answer, which may be any.</param>
        /// <remarks>
        /// A multi-select result (<c>needed</c> &gt; 1) is partial before its scoring pick: no key, only which picked
        /// cards are correct and their held-back outcomes. <see cref="QuestionValidator.ValidateReview"/> checks
        /// <c>needed</c> against the question's own <see cref="Question.PickCount"/>, so a response can't turn a
        /// question into another kind; JsonUtility reads an older backend's result (no <c>needed</c>, no
        /// <c>scored</c>) as a scored single answer, from the fields' defaults.
        /// </remarks>
        /// <exception cref="FormatException">The response is for another answer, incomplete, or contradicts itself.</exception>
        public static AnswerReview ToReview(GameCardAnswerResultDto result, string questionId, int? answerIndex)
        {
            if (result == null)
                throw new FormatException($"Question {questionId}: the answer response is empty.");
            if (result.question_id != questionId || (answerIndex.HasValue && result.answer_index != answerIndex.Value))
                throw new FormatException($"Question {questionId}: the answer response is for question {result.question_id}, answer {result.answer_index}.");

            var needed = Math.Max(1, result.needed);
            var picked = result.picked ?? Array.Empty<int>();
            HashSet<int> correct;
            if (needed == 1)
            {
                if (result.is_correct != (result.correct_index == result.answer_index))
                    throw new FormatException($"Question {questionId}: the answer response contradicts itself about the correct answer.");
                if (result.correct_indices is { Length: > 0 } listed
                    && (listed.Length != 1 || listed[0] != result.correct_index))
                    throw new FormatException($"Question {questionId}: the correct answers contradict the correct answer.");
                correct = new HashSet<int> { result.correct_index };
            }
            else if (!result.scored)
            {
                var found = result.found ?? Array.Empty<int>();
                if (result.correct_index != -1 || result.correct_indices is { Length: > 0 })
                    throw new FormatException($"Question {questionId}: an unscored pick carries the key.");
                if (!picked.Contains(result.answer_index) || found.Any(i => !picked.Contains(i))
                    || result.is_correct != found.Contains(result.answer_index))
                    throw new FormatException($"Question {questionId}: the pick response contradicts itself.");
                // QuestionValidator.ValidateReview checks the picks against the question.
                return new AnswerReview
                {
                    AnsweredIndex = result.answer_index,
                    CorrectIndex = -1,
                    IsScored = false,
                    Needed = needed,
                    Picked = picked,
                    Found = found,
                    FiftyFiftyRemaining = result.fifty_fifty_remaining >= 0 ? result.fifty_fifty_remaining : (int?)null,
                    CorrectStreak = result.correct_streak >= 0 ? result.correct_streak : (int?)null,
                    RevealRemaining = result.reveal_remaining >= 0 ? result.reveal_remaining : (int?)null,
                    Review = new PromptReview { Explanation = string.Empty },
                    Resolution = new Resolution { Options = ToOutcomes(result, new HashSet<int>(found)) },
                };
            }
            else
            {
                var listed = result.correct_indices ?? Array.Empty<int>();
                correct = new HashSet<int>(listed);
                if (listed.Length != needed || correct.Count != needed || !correct.Contains(result.correct_index))
                    throw new FormatException($"Question {questionId}: the correct answers don't fit a question that takes {needed}.");
                var counted = picked.Take(needed).ToArray();
                if (counted.Length != needed || !picked.Contains(result.answer_index))
                    throw new FormatException($"Question {questionId}: a scored answer without its picks.");
                if (result.is_correct != correct.SetEquals(counted))
                    throw new FormatException($"Question {questionId}: the answer response contradicts itself about the correct answers.");
            }
            // JsonUtility fills a missing field with its default (correct_index 0, empty review) instead of failing,
            // and every playable question has at least two answers, so an empty feedback list means a missing review.
            if (result.review?.feedbacks == null || result.review.feedbacks.Length == 0)
                throw new FormatException($"Question {questionId}: the answer response has no review.");

            // QuestionValidator.ValidateReview checks the index range and feedback counts against the question.
            var resolution = new Resolution
            {
                AnswerRequirements = CleanList(result.answer_requirements),
                // The cast isn't in the answer; the question's own flow already had its refs cleaned.
                Flow = ToFlow(result.resolution_flow, null),
                Options = ToOutcomes(result, correct),
                Rule = result.rule?.Trim() ?? string.Empty,
            };
            return new AnswerReview
            {
                AnsweredIndex = result.answer_index,
                CorrectIndex = result.correct_index,
                CorrectIndices = correct.OrderBy(i => i).ToArray(),
                Needed = needed,
                Picked = picked,
                FiftyFiftyRemaining = result.fifty_fifty_remaining >= 0 ? result.fifty_fifty_remaining : (int?)null,
                CorrectStreak = result.correct_streak >= 0 ? result.correct_streak : (int?)null,
                RevealRemaining = result.reveal_remaining >= 0 ? result.reveal_remaining : (int?)null,
                // Only a scored answer earns a skill.
                SkillEarned = result.skill_earned,
                Review = new PromptReview
                {
                    Explanation = result.review.explanation ?? string.Empty,
                    Feedbacks = result.review.feedbacks.Select(feedback => feedback ?? string.Empty).ToArray(),
                },
                Resolution = resolution.IsEmpty ? Resolution.Empty : resolution,
                StoryLine = result.story_line?.Trim() ?? string.Empty,
                AnalogyPayoff = result.analogy?.Trim() ?? string.Empty,
            };
        }

        /// <summary>
        /// Every answer's outcome, or only the answer's own from a backend that sends no list. Drops outcomes with
        /// a negative or repeated index or an unknown verdict, and all of them if a verdict contradicts
        /// <paramref name="correct"/> (the correct answers; the correct picks of a partial result): reasons that
        /// disagree with the key would mislead. One for an answer the question doesn't have is harmless, since the
        /// screen asks by index.
        /// </summary>
        static IReadOnlyList<AnswerOutcome> ToOutcomes(GameCardAnswerResultDto result, HashSet<int> correct)
        {
            var dtos = result.outcomes != null && result.outcomes.Length > 0
                ? result.outcomes
                : result.outcome != null && !string.IsNullOrEmpty(result.outcome.verdict)
                    ? new[] { result.outcome }
                    : Array.Empty<GameOutcomeDto>();

            var outcomes = new List<AnswerOutcome>();
            var indices = new HashSet<int>();
            foreach (var dto in dtos)
            {
                if (dto == null || dto.index < 0 || !indices.Add(dto.index))
                    continue;
                bool isCorrect;
                if (dto.verdict == "correct")
                    isCorrect = true;
                else if (dto.verdict == "incorrect")
                    isCorrect = false;
                else
                    continue;
                if (isCorrect != correct.Contains(dto.index))
                    return Array.Empty<AnswerOutcome>();
                outcomes.Add(new AnswerOutcome
                {
                    Index = dto.index,
                    IsCorrect = isCorrect,
                    Impact = ToImpact(dto.impact, isCorrect),
                    Consequence = dto.consequence?.Trim() ?? string.Empty,
                    // Never shown next to a correct answer.
                    Misconception = isCorrect ? string.Empty : dto.misconception?.Trim() ?? string.Empty,
                    Reason = dto.reason?.Trim() ?? string.Empty,
                    SupportedRequirements = CleanList(dto.supported_requirements),
                    Gaps = CleanList(dto.gaps),
                    Beats = ToBeats(dto.beats),
                    Finding = dto.finding?.Trim() ?? string.Empty,
                    NextMove = dto.next_move?.Trim() ?? string.Empty,
                });
            }
            return outcomes;
        }

        /// <summary>Drops beats without text or with an unknown kind.</summary>
        static IReadOnlyList<PlayoutBeat> ToBeats(GamePlayoutBeatDto[] dtos)
        {
            var beats = new List<PlayoutBeat>();
            foreach (var dto in dtos ?? Array.Empty<GamePlayoutBeatDto>())
            {
                if (dto == null || string.IsNullOrWhiteSpace(dto.text) || !TryParseBeatKind(dto.kind, out var kind))
                    continue;
                beats.Add(new PlayoutBeat { Kind = kind, Text = dto.text.Trim() });
            }
            return beats;
        }

        static bool TryParseBeatKind(string value, out PlayoutBeatKind kind)
        {
            switch (value)
            {
                case "action": kind = PlayoutBeatKind.Action; return true;
                case "effect": kind = PlayoutBeatKind.Effect; return true;
                case "signal": kind = PlayoutBeatKind.Signal; return true;
                default: kind = default; return false;
            }
        }

        /// <summary>The impact the verdict allows: a correct answer is a success, a wrong one partial or a failure.</summary>
        static AnswerImpact ToImpact(string value, bool isCorrect) =>
            isCorrect ? AnswerImpact.Success
            : value == "partial" ? AnswerImpact.Partial
            : AnswerImpact.Failure;

        /// <returns>
        /// The secret crates among <paramref name="questions"/>, each once. Lenient: an id the round's questions don't
        /// have is dropped (only a crate can be secret).
        /// </returns>
        public static IReadOnlyList<string> ToSecretIds(string[] ids, IReadOnlyList<Question> questions)
        {
            var known = new HashSet<string>((questions ?? Array.Empty<Question>()).Select(question => question.Id));
            return (ids ?? Array.Empty<string>()).Where(known.Contains).Distinct().ToArray();
        }

        /// <returns>
        /// The answer a Reveal showed, by question id, of a read-back round. An id the round doesn't have, or a second
        /// entry for one, is dropped; <see cref="ExamSession.Restore"/> checks the index against the question.
        /// </returns>
        public static IReadOnlyDictionary<string, int> ToRevealed(GameRoundStateDto state,
            IReadOnlyList<Question> questions)
        {
            var known = new HashSet<string>((questions ?? Array.Empty<Question>()).Select(question => question.Id));
            var revealed = new Dictionary<string, int>();
            foreach (var entry in state?.revealed ?? Array.Empty<GameRoundRevealedDto>())
            {
                if (entry?.question_id != null && known.Contains(entry.question_id))
                    revealed.TryAdd(entry.question_id, entry.revealed_index);
            }
            return revealed;
        }

        /// <exception cref="FormatException">The response is empty, for another question, or names no answer.</exception>
        public static RevealResult ToReveal(GameRevealResultDto result, string questionId)
        {
            if (result == null)
                throw new FormatException($"Question {questionId}: the Reveal response is empty.");
            if (result.question_id != questionId)
                throw new FormatException($"Question {questionId}: the Reveal response is for question {result.question_id}.");
            if (result.revealed_index < 0)
                throw new FormatException($"Question {questionId}: the Reveal response names no answer.");
            if (result.reveal_remaining < 0)
                throw new FormatException($"Question {questionId}: the Reveal left {result.reveal_remaining} charges.");
            // QuestionValidator.ValidateReveal checks the index against the question.
            return new RevealResult(result.revealed_index, result.reveal_remaining);
        }

        /// <summary>
        /// A question's keywords: trimmed, without empty or repeated phrases. Only a scope of exactly <c>full</c> reads
        /// as the whole key; anything else is <see cref="HighlightScope.Context"/>, the safe side.
        /// </summary>
        /// <exception cref="FormatException">The response is empty or for another question.</exception>
        public static QuestionHighlights ToHighlights(GameHighlightsDto result, string questionId)
        {
            if (result == null)
                throw new FormatException($"Question {questionId}: the highlights response is empty.");
            if (result.question_id != questionId)
                throw new FormatException($"Question {questionId}: the highlights response is for question {result.question_id}.");
            var phrases = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var phrase in result.phrases ?? Array.Empty<string>())
            {
                var clean = phrase?.Trim();
                if (!string.IsNullOrEmpty(clean) && seen.Add(clean))
                    phrases.Add(clean);
            }
            var scope = result.scope == "full" ? HighlightScope.Full : HighlightScope.Context;
            return new QuestionHighlights(questionId, phrases, scope);
        }

        /// <exception cref="FormatException">The response is for another question.</exception>
        public static FiftyFiftyResult ToFiftyFifty(GameFiftyFiftyResultDto result, string questionId)
        {
            if (result == null)
                throw new FormatException($"Question {questionId}: the 50/50 response is empty.");
            if (result.question_id != questionId)
                throw new FormatException($"Question {questionId}: the 50/50 response is for question {result.question_id}.");
            // QuestionValidator.ValidateFiftyFifty checks the indices and the count against the question.
            return new FiftyFiftyResult(result.eliminated_indices ?? Array.Empty<int>(), result.fifty_fifty_remaining);
        }

        static string KnownRef(string value, HashSet<string> refs)
        {
            var reference = value?.Trim();
            return !string.IsNullOrEmpty(reference) && refs.Contains(reference) ? reference : string.Empty;
        }

        static IReadOnlyList<string> KnownRefs(string[] values, HashSet<string> refs) =>
            CleanList(values).Where(refs.Contains).Distinct().ToArray();

        static IReadOnlyList<string> CleanList(string[] values) =>
            (values ?? Array.Empty<string>())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.Trim())
                .ToArray();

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

        static bool TryParseNodeType(string value, out FlowNodeType type)
        {
            switch (value)
            {
                case "start": type = FlowNodeType.Start; return true;
                case "process": type = FlowNodeType.Process; return true;
                case "decision": type = FlowNodeType.Decision; return true;
                case "input": type = FlowNodeType.Input; return true;
                case "output": type = FlowNodeType.Output; return true;
                case "human_review": type = FlowNodeType.HumanReview; return true;
                case "end": type = FlowNodeType.End; return true;
                default: type = default; return false;
            }
        }

        static bool TryParseEdgeType(string value, out FlowEdgeType type)
        {
            switch (value)
            {
                case "next": type = FlowEdgeType.Next; return true;
                case "yes": type = FlowEdgeType.Yes; return true;
                case "no": type = FlowEdgeType.No; return true;
                case "unknown": type = FlowEdgeType.Unknown; return true;
                case "approved": type = FlowEdgeType.Approved; return true;
                case "rejected": type = FlowEdgeType.Rejected; return true;
                case "custom": type = FlowEdgeType.Custom; return true;
                default: type = default; return false;
            }
        }

        static FlowStatus ToStatus(string value) =>
            value == "explicit" ? FlowStatus.Explicit
            : value == "inferred" ? FlowStatus.Inferred
            : FlowStatus.Unknown;
    }
}
