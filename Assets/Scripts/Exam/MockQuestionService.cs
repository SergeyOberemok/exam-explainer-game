using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ExamCards.Exam
{
    /// <summary>
    /// Stand-in for live data, used by tests and whenever <see cref="QuestionServices.Factory"/> isn't set:
    /// starts a <see cref="LocalExamRound"/> over a fixed set of questions after a short fake latency.
    /// Search looks through those and a few more, which can be added to the round.
    /// The questions have the shape of the backend's composed cards: a briefing, the ask, a cast, the answers as
    /// tools, and one outcome per answer. What the player learns in its rounds is kept for the service's lifetime.
    /// </summary>
    public sealed class MockQuestionService : IQuestionService, IQuestionSearch, ILearnedQuestions, ICapabilityMapSource
    {
        /// <summary>The chapter every sample question belongs to.</summary>
        public const string SampleScenario = "sample-service";

        readonly int _latencyMs;
        readonly HashSet<string> _learned = new HashSet<string>();
        readonly LearnedSearchMarks _searchMarks = new LearnedSearchMarks();

        public MockQuestionService(int latencyMs = 300)
        {
            _latencyMs = latencyMs;
        }

        public async Task<IExamRound> StartRoundAsync(CancellationToken cancellationToken = default)
        {
            if (_latencyMs > 0)
                await Task.Delay(_latencyMs, cancellationToken);
            return new LocalExamRound(BuildQuestions(), catalog: BuildCatalog(), onLearned: Learn);
        }

        /// <summary>
        /// A round of the catalog's questions the request matches, the first <see cref="BatchSize"/> to start with
        /// and the rest in later batches, like the backend's.
        /// </summary>
        public async Task<IExamRound> StartRoundAsync(BoardRequest request, CancellationToken cancellationToken = default)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            if (_latencyMs > 0)
                await Task.Delay(_latencyMs, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            // Freeflow starts empty, like the backend's empty round; search adds from either exam.
            if (request.IsFreeflow)
                return new LocalExamRound(new List<KeyedQuestion>(), catalog: BuildCatalog(), onLearned: Learn);

            var domainProblems = request.Filter == BoardFilter.Domain
                ? SampleDomainProblems(request.Kind, request.Value)
                : request.ProblemKeys;
            var pool = BuildCatalog()
                .Where(keyed => Matches(keyed.Question, request, domainProblems))
                .Where(keyed => !request.NewOnly || !IsLearnedId(keyed.Question.Id))
                .ToList();
            if (pool.Count == 0)
                throw new NoQuestionsException($"No sample question matches {request.Describe()}.");
            var first = Math.Min(BatchSize, request.Target);
            var start = pool.Take(first).ToList();
            // Like the backend: the secret crates are drawn from the start's questions, counted for the whole board.
            var secrets = LocalExamRound.PickSecrets(start.Select(keyed => keyed.Question).ToList(), request.Target);
            return new LocalExamRound(start, catalog: BuildCatalog(), more: pool.Skip(first),
                batchSize: BatchSize, onLearned: Learn, secrets: secrets);
        }

        /// <summary>Questions per request of a board round: small, so the sample board shows its batches.</summary>
        public const int BatchSize = 2;

        /// <param name="problemKeys">The problems a Problem, Problems or Domain request takes questions of.</param>
        static bool Matches(Question question, BoardRequest request, IReadOnlyList<string> problemKeys) =>
            question.Kind == request.Kind && request.Filter switch
        {
            BoardFilter.All => true,
            BoardFilter.Problem or BoardFilter.Problems or BoardFilter.Domain =>
                question.Problems.Any(problem => problemKeys.Contains(problem.Key)),
            BoardFilter.Chapter => question.Scenario == request.Value,
            BoardFilter.Objective => question.Objectives.Contains(request.Value),
            BoardFilter.Section => question.Section == request.Value,
            BoardFilter.Tag => question.Tags.Contains(request.Value),
            _ => false,
        };

        /// <summary>What the sample questions of one exam can be filtered by, counted like the backend counts.</summary>
        public async Task<BoardOptions> GetBoardOptionsAsync(ExamKind kind, bool newOnly = false,
            CancellationToken cancellationToken = default)
        {
            if (_latencyMs > 0)
                await Task.Delay(_latencyMs, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            var questions = BuildCatalog().Select(keyed => keyed.Question)
                .Where(q => q.Kind == kind && (!newOnly || !IsLearnedId(q.Id)))
                .ToList();
            var options = new List<BoardOption>();
            options.AddRange(questions.SelectMany(q => q.Problems)
                .GroupBy(problem => problem.Key)
                .OrderBy(group => group.First().Order)
                .Select(group => new BoardOption(BoardFilter.Problem, group.Key, group.First().Title, group.Count(),
                    order: group.First().Order, colour: group.First().Colour)));
            // The developer exam has no chapters.
            var chapter = questions.Count(q => q.Scenario == SampleScenario);
            if (chapter > 0)
                options.Add(new BoardOption(BoardFilter.Chapter, SampleScenario, "The Sample Service", chapter, "Sample district"));
            options.AddRange(questions.SelectMany(q => q.Objectives).GroupBy(key => key).OrderBy(group => group.Key)
                .Select(group => new BoardOption(BoardFilter.Objective, group.Key, group.Key, group.Count())));
            options.AddRange(questions.Select(q => q.Section).Distinct().OrderBy(section => section)
                .Select(section => new BoardOption(BoardFilter.Section, section, section, -1)));
            options.AddRange(questions.SelectMany(q => q.Tags).GroupBy(tag => tag).OrderBy(group => group.Key)
                .Select(group => new BoardOption(BoardFilter.Tag, group.Key, group.Key, group.Count())));
            return new BoardOptions(options, questions.Count);
        }

        /// <summary>
        /// A small capability map of the sample problems of one exam: two sample domains taking the problems in turn,
        /// one capability per problem.
        /// </summary>
        public async Task<CapabilityMap> GetCapabilityMapAsync(ExamKind kind, bool newOnly = false,
            CancellationToken cancellationToken = default)
        {
            if (_latencyMs > 0)
                await Task.Delay(_latencyMs, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            var questions = BuildCatalog().Select(keyed => keyed.Question)
                .Where(q => q.Kind == kind && (!newOnly || !IsLearnedId(q.Id)))
                .ToList();
            var problems = questions.SelectMany(q => q.Problems)
                .GroupBy(problem => problem.Key)
                .OrderBy(group => group.First().Order)
                .Select(group => new MapProblem(group.Key, group.First().Title, group.First().Order,
                    group.First().Colour, group.Count()))
                .ToList();
            var titles = SampleDomains;
            var domains = new List<CapabilityDomain>();
            for (var d = 0; d < titles.Length; d++)
            {
                var mine = problems.Where((_, i) => i % titles.Length == d).ToList();
                if (mine.Count == 0)
                    continue;
                var capabilities = mine.Select((p, i) => new MapCapability($"Sample capability {d + 1}.{i + 1}",
                    new[] { p })).ToArray();
                var ids = questions.Where(q => q.Problems.Any(p => mine.Any(m => m.Key == p.Key))).Count();
                domains.Add(new CapabilityDomain(titles[d].Item1, titles[d].Item2, d, mine.Count,
                    ids, capabilities));
            }
            var relations = domains.Count == 2
                ? new[] { new DomainRelation(domains[1].Key, domains[0].Key, "the loop of tool calls is the agent") }
                : null;
            return new CapabilityMap("Claude", domains, relations);
        }

        /// <summary>The sample map's domains (key, title); they take an exam's problems in turn, in problem order.</summary>
        static readonly (string Key, string Title)[] SampleDomains =
            { ("sample-agents", "Sample agents"), ("sample-tools", "Sample tools") };

        /// <summary>The problem keys the sample map places under <paramref name="domain"/> in one exam.</summary>
        static IReadOnlyList<string> SampleDomainProblems(ExamKind kind, string domain)
        {
            var d = Array.FindIndex(SampleDomains, entry => entry.Key == domain);
            if (d < 0)
                return Array.Empty<string>();
            return BuildCatalog().Select(keyed => keyed.Question).Where(q => q.Kind == kind)
                .SelectMany(q => q.Problems)
                .GroupBy(problem => problem.Key)
                .OrderBy(group => group.First().Order)
                .Select(group => group.Key)
                .Where((_, i) => i % SampleDomains.Length == d)
                .ToArray();
        }

        /// <summary>Case-insensitive match on the question, its answers or its section, like the backend's.</summary>
        public async Task<IReadOnlyList<Question>> SearchAsync(string text, CancellationToken cancellationToken = default)
        {
            text = QuestionSearchText.Normalize(text)
                ?? throw new ArgumentException($"Search for at least {IQuestionSearch.MinTextLength} characters.", nameof(text));
            if (_latencyMs > 0)
                await Task.Delay(_latencyMs, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            bool Matches(string value) => value != null && value.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
            // Like the backend's search results: whole cards, without their key.
            var found = BuildCatalog()
                .Select(keyed => keyed.Question)
                .Where(q => Matches(q.Text) || Matches(q.Section) || q.Answers.Any(Matches))
                .ToList();
            _searchMarks.Replace(found.Select(q => q.Id).Where(IsLearnedId));
            return found;
        }

        // ---------- learned questions ----------

        void Learn(string questionId)
        {
            lock (_learned)
                _learned.Add(questionId);
        }

        bool IsLearnedId(string questionId)
        {
            lock (_learned)
                return _learned.Contains(questionId);
        }

        public async Task<LearnedCounts> GetCountsAsync(CancellationToken cancellationToken = default)
        {
            if (_latencyMs > 0)
                await Task.Delay(_latencyMs, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return Counts();
        }

        public async Task<LearnedCounts> ResetAsync(ExamKind? kind, CancellationToken cancellationToken = default)
        {
            if (_latencyMs > 0)
                await Task.Delay(_latencyMs, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var kinds = BuildCatalog().ToDictionary(keyed => keyed.Question.Id, keyed => keyed.Question.Kind);
            lock (_learned)
                _learned.RemoveWhere(id => kind == null || (kinds.TryGetValue(id, out var k) && k == kind));
            _searchMarks.Clear();
            return Counts();
        }

        public bool CanLearn => true;

        public bool IsLearned(string questionId) => _searchMarks.Contains(questionId);

        LearnedCounts Counts()
        {
            var kinds = BuildCatalog().ToDictionary(keyed => keyed.Question.Id, keyed => keyed.Question.Kind);
            lock (_learned)
                return new LearnedCounts(
                    _learned.Count(id => kinds.TryGetValue(id, out var k) && k == ExamKind.Architect),
                    _learned.Count(id => kinds.TryGetValue(id, out var k) && k == ExamKind.Developer));
        }

        // ---------- builders ----------

        static CastMember Member(string reference, string name, CastType type, string icon, bool scene = true) =>
            new CastMember { Ref = reference, Name = name, Type = type, Icon = icon, InScene = scene };

        static QuestionPart Part(PartRole role, string text, params string[] refs) =>
            new QuestionPart { Role = role, Text = text, EntityRefs = refs };

        static AnswerTool Tool(int index, string text, string label, string icon, params string[] components) =>
            new AnswerTool { Index = index, Text = text, Label = label, Icon = icon, ComponentRefs = components };

        /// <summary>Gives a tool the steps applying it takes, drawn without judging it, as the backend does.</summary>
        static AnswerTool WithSteps(AnswerTool tool, FlowNode[] nodes, FlowEdge[] edges)
        {
            tool.Steps = new DecisionFlow { Primary = "process_flow", Nodes = nodes, Edges = edges };
            return tool;
        }

        static AnswerOutcome Outcome(int index, bool correct, AnswerImpact impact, string consequence, string reason,
            string misconception = "", string[] meets = null, string[] gaps = null, PlayoutBeat[] beats = null,
            string finding = "", string nextMove = "") =>
            new AnswerOutcome
            {
                Index = index,
                IsCorrect = correct,
                Impact = impact,
                Consequence = consequence,
                Reason = reason,
                Misconception = misconception,
                SupportedRequirements = meets ?? Array.Empty<string>(),
                Gaps = gaps ?? Array.Empty<string>(),
                Beats = beats ?? Array.Empty<PlayoutBeat>(),
                Finding = finding,
                NextMove = nextMove,
            };

        static PlayoutBeat Beat(PlayoutBeatKind kind, string text) => new PlayoutBeat { Kind = kind, Text = text };

        static FlowNode Node(string id, FlowNodeType type, string label, bool isQuestion = false, bool added = false,
            string[] refs = null) =>
            new FlowNode
            {
                Id = id, Type = type, Label = label, Status = FlowStatus.Explicit, IsQuestion = isQuestion, Added = added,
                EntityRefs = refs ?? Array.Empty<string>(),
            };

        static FlowEdge Edge(string source, string target, bool added = false, string label = "", bool inferred = false) =>
            new FlowEdge
            {
                Source = source, Target = target, Type = FlowEdgeType.Next, Added = added, Label = label,
                Status = inferred ? FlowStatus.Inferred : FlowStatus.Explicit,
            };

        sealed class Sample
        {
            public string Id;
            public ExamKind Kind;
            public string Section;
            public string[] Objectives;
            public int Difficulty;
            public string Stage;
            public string Beat;
            public string Icon;
            public string Text;
            public QuestionPart[] Briefing;
            public QuestionPart Ask;
            public CastMember[] Cast;
            public AnswerTool[] Tools;
            public DecisionFlow Flow = DecisionFlow.Empty;
            public int Correct;

            /// <summary>Every correct answer of a multi-select question; null for a single answer (<see cref="Correct"/>).</summary>
            public int[] CorrectAll;
            public string[] Feedbacks;
            public string Explanation;
            public string[] Requirements = Array.Empty<string>();
            public AnswerOutcome[] Outcomes = Array.Empty<AnswerOutcome>();
            public DecisionFlow ResolutionFlow = DecisionFlow.Empty;
            public string Rule = string.Empty;
            public string Win = "The sample service moves on.";
            public string Fail = "The sample service stumbles, and the team digs in again.";
            public ProblemRef[] Problems = Array.Empty<ProblemRef>();
            public string[] Tags = Array.Empty<string>();
            public PatternRef[] Patterns = Array.Empty<PatternRef>();

            /// <summary>Every keyword (part of the key), and the ones that may show before the question is scored.</summary>
            public string[] Highlights = Array.Empty<string>();
            public string[] ContextHighlights = Array.Empty<string>();
        }

        /// <summary>The sample problems, as the vault would group the sample questions.</summary>
        public static readonly ProblemRef WrongAnswerProblem =
            new ProblemRef { Key = "sample-misleading-responses", Title = "A response that says the wrong thing", Order = 0 };

        public static readonly ProblemRef DataProblem =
            new ProblemRef { Key = "sample-slow-or-lost-data", Title = "Data that is slow or goes missing", Order = 1 };

        /// <summary>The sample question shapes, as the backend's pattern catalog describes them.</summary>
        static PatternRef Pattern(string key, string title, string summary) =>
            new PatternRef { Key = key, Title = title, Icon = "pattern-" + key, Summary = summary };

        static readonly PatternRef NearTwin = Pattern("near-twin", "Near twin",
            "A wrong answer nearly copies a right one; one clause decides.");
        static readonly PatternRef PartialFix = Pattern("partial", "Partial fix",
            "A tempting answer makes the symptom go away but loses a guarantee.");
        static readonly PatternRef ReadTheTrace = Pattern("read-the-trace", "Read the trace",
            "The evidence in the question rules out a tempting answer; read it closely.");
        static readonly PatternRef VersionTrap = Pattern("version-trap", "Version trap",
            "A wrong answer was true on an older model or API, not on the one named.");
        static readonly PatternRef RealNameMisused = Pattern("real-name-misused", "Real name, wrong role",
            "A wrong answer uses a real API or Claude Code name where it doesn't belong.");
        static readonly PatternRef Evident = Pattern("evident", "Evident", "Some answers are bad practice on their face.");

        static KeyedQuestion Make(Sample sample) => new KeyedQuestion
        {
            Question = new Question
            {
                Id = sample.Id,
                Section = sample.Section,
                Kind = sample.Kind,
                Source = "mock",
                Text = sample.Text,
                Tools = sample.Tools,
                Objectives = sample.Objectives,
                Requirements = sample.Requirements ?? Array.Empty<string>(),
                Difficulty = sample.Difficulty,
                PickCount = sample.CorrectAll?.Length ?? 1,
                // A developer question has no chapter.
                Scenario = sample.Kind == ExamKind.Developer ? string.Empty : SampleScenario,
                Stage = sample.Stage,
                Beat = sample.Beat,
                Icon = sample.Icon,
                Briefing = sample.Briefing ?? Array.Empty<QuestionPart>(),
                Ask = sample.Ask,
                Cast = sample.Cast ?? Array.Empty<CastMember>(),
                Flow = sample.Flow,
                Problems = sample.Problems,
                Tags = sample.Tags,
                Patterns = sample.Patterns,
            },
            Review = new AnswerReview
            {
                CorrectIndex = sample.CorrectAll?[0] ?? sample.Correct,
                CorrectIndices = sample.CorrectAll ?? new[] { sample.Correct },
                Review = new PromptReview { Explanation = sample.Explanation, Feedbacks = sample.Feedbacks },
                Resolution = new Resolution
                {
                    AnswerRequirements = sample.Requirements,
                    Options = sample.Outcomes,
                    Flow = sample.ResolutionFlow,
                    Rule = sample.Rule,
                },
            },
            Win = sample.Win,
            Fail = sample.Fail,
            Highlights = sample.Highlights,
            ContextHighlights = sample.ContextHighlights,
        };

        // ---------- questions ----------

        /// <summary>Every question search can find: the round's, and some that only search reaches.</summary>
        static IReadOnlyList<KeyedQuestion> BuildCatalog() =>
            BuildQuestions().Concat(BuildExtraQuestions()).Concat(BuildDeveloperQuestions()).ToList();

        const string Q1Failure = "Reports an authentication failure";
        const string Q1LogIn = "Tells the client to log in again";
        const string Q1Resource = "Keeps the resource's existence accurate";

        static IReadOnlyList<KeyedQuestion> BuildQuestions()
        {
            return new[]
            {
                Make(new Sample
                {
                    Id = "q1",
                    Problems = new[] { WrongAnswerProblem },
                    Highlights = new[] { "session token", "logging in again", "authentication failure", "401" },
                    ContextHighlights = new[] { "session token", "logging in again" },
                    Tags = new[] { "web", "sample/http" },
                    Patterns = new[] { NearTwin, PartialFix },
                    Section = "Sample: Web Fundamentals",
                    Objectives = new[] { "sample-http-status" },
                    Difficulty = 1,
                    Stage = "build",
                    Beat = "The first endpoint of the sample service answers, and nobody agrees what it should say.",
                    Icon = "api",
                    Text = "SCENARIO: A public website sends users to a login page whenever their session has expired. QUESTION: Which HTTP status code should the API return for a request that carries an expired session token?",
                    Briefing = new[]
                    {
                        Part(PartRole.Context, "A public website sends users to a login page whenever their session has expired.", "e1", "e2"),
                        Part(PartRole.Problem, "A request arrives carrying a session token that has already expired.", "e3", "e4"),
                        Part(PartRole.Goal, "The client should know that logging in again will fix it.", "e1"),
                    },
                    Ask = Part(PartRole.Ask, "Which HTTP status code should the API return for a request that carries an expired session token?", "e2", "e3"),
                    Cast = new[]
                    {
                        Member("e1", "User", CastType.Actor, "user"),
                        Member("e2", "API", CastType.System, "api"),
                        Member("e3", "Session Token", CastType.Artifact, "session"),
                        Member("e4", "Request", CastType.Object, "send"),
                        Member("e5", "Log In", CastType.Concept, "permission", scene: false),
                        Member("e6", "Permission", CastType.Concept, "permission", scene: false),
                    },
                    Tools = new[]
                    {
                        // Each answer's steps say what it does, never whether it works.
                        WithSteps(Tool(0, "400 Bad Request", "Blame the request's format", "send", "e4"),
                            new[]
                            {
                                Node("s1", FlowNodeType.Start, "Expired token arrives", refs: new[] { "e3", "e4" }),
                                Node("s2", FlowNodeType.Process, "Answer 400 Bad Request", refs: new[] { "e2" }),
                                Node("s3", FlowNodeType.End, "The client reads the request as malformed", refs: new[] { "e4" }),
                            },
                            new[] { Edge("s1", "s2"), Edge("s2", "s3") }),
                        WithSteps(Tool(1, "401 Unauthorized", "Ask for valid credentials", "permission", "e5", "e3"),
                            new[]
                            {
                                Node("s1", FlowNodeType.Start, "Expired token arrives", refs: new[] { "e3" }),
                                Node("s2", FlowNodeType.Process, "Answer 401 Unauthorized", refs: new[] { "e2" }),
                                Node("s3", FlowNodeType.Decision, "Does the client handle 401?", refs: new[] { "e2" }),
                                Node("s4", FlowNodeType.Output, "The client asks for credentials", refs: new[] { "e5" }),
                                Node("s5", FlowNodeType.End, "The client shows the error", refs: new[] { "e1" }),
                            },
                            new[] { Edge("s1", "s2"), Edge("s2", "s3"), Edge("s3", "s4", label: "yes"), Edge("s3", "s5", label: "no") }),
                        WithSteps(Tool(2, "403 Forbidden", "Refuse the known identity", "policy", "e6"),
                            new[]
                            {
                                Node("s1", FlowNodeType.Start, "Expired token arrives", refs: new[] { "e3" }),
                                Node("s2", FlowNodeType.Process, "Answer 403 Forbidden", refs: new[] { "e2", "e6" }),
                                Node("s3", FlowNodeType.End, "The client reads the identity as refused", refs: new[] { "e1" }),
                            },
                            new[] { Edge("s1", "s2"), Edge("s2", "s3") }),
                        WithSteps(Tool(3, "404 Not Found", "Say the resource is missing", "web", "e2"),
                            new[]
                            {
                                Node("s1", FlowNodeType.Start, "Expired token arrives", refs: new[] { "e3" }),
                                Node("s2", FlowNodeType.Process, "Answer 404 Not Found", refs: new[] { "e2" }),
                                Node("s3", FlowNodeType.End, "The client reads the page as gone", refs: new[] { "e1" }),
                            },
                            new[] { Edge("s1", "s2"), Edge("s2", "s3") }),
                    },
                    Flow = new DecisionFlow
                    {
                        Primary = "decision_flow",
                        Trigger = "A request with an expired token",
                        Nodes = new[]
                        {
                            Node("n1", FlowNodeType.Start, "Request arrives", refs: new[] { "e4" }),
                            Node("n2", FlowNodeType.Process, "Check the session token", refs: new[] { "e2", "e3" }),
                            Node("n3", FlowNodeType.Input, "The user expects the login page when the session is over", refs: new[] { "e1" }),
                            Node("n4", FlowNodeType.Output, "The token has expired", refs: new[] { "e3" }),
                            Node("n5", FlowNodeType.Decision, "Which status code?", isQuestion: true, refs: new[] { "e2", "e3" }),
                        },
                        Edges = new[]
                        {
                            Edge("n1", "n2"), Edge("n1", "n3", label: "a person is waiting", inferred: true), Edge("n2", "n4"),
                            Edge("n4", "n5"), Edge("n3", "n5", label: "what the client must do"),
                        },
                    },
                    Correct = 1,
                    Feedbacks = new[]
                    {
                        "400 means the request itself is malformed, which is not the problem here.",
                        "401 means valid authentication is required, so the client knows to log in again.",
                        "403 means the identity is known but not allowed, so logging in again would not help.",
                        "404 means the resource does not exist, which would mislead the client.",
                    },
                    Explanation = "HTTP separates authentication from authorization. An expired token is an authentication failure, which is what 401 reports.",
                    Requirements = new[] { Q1Failure, Q1LogIn, Q1Resource },
                    Outcomes = new[]
                    {
                        Outcome(0, false, AnswerImpact.Failure, "The client retries the same request and fails again.",
                            "400 blames the request's format, but the request is well formed.",
                            "A failed login is a problem with the request's format.",
                            new[] { Q1Resource }, new[] { "Doesn't report an authentication failure" }),
                        Outcome(1, true, AnswerImpact.Success, "The client sends the user to the login page, and the session starts again.",
                            "401 says valid credentials are needed, which is exactly what logging in again provides.",
                            meets: new[] { Q1Failure, Q1LogIn, Q1Resource }),
                        Outcome(2, false, AnswerImpact.Partial, "The user is told they aren't allowed, though logging in again would have worked.",
                            "403 says the identity is known and refused, so logging in again would not help.",
                            "An expired session means the user isn't allowed.",
                            new[] { Q1Failure, Q1Resource }, new[] { "Doesn't tell the client to log in again" }),
                        Outcome(3, false, AnswerImpact.Failure, "The client decides the page is gone and stops asking for it.",
                            "404 says the resource is missing, which sends the client looking in the wrong place.",
                            "Hiding the resource is a safe answer to any failed request.",
                            gaps: new[] { "Doesn't report an authentication failure", "Misleads the client about the resource" }),
                    },
                    Rule = "Missing or expired credentials are 401; known but not allowed is 403.",
                    // The backend reuses the decision's id for the step that replaces it, as here (n5).
                    ResolutionFlow = new DecisionFlow
                    {
                        Primary = "process_flow",
                        Trigger = "A request with an expired token",
                        Nodes = new[]
                        {
                            Node("n1", FlowNodeType.Start, "Request arrives", refs: new[] { "e4" }),
                            Node("n2", FlowNodeType.Process, "Check the session token", refs: new[] { "e2", "e3" }),
                            Node("n4", FlowNodeType.Output, "The token has expired", refs: new[] { "e3" }),
                            Node("n5", FlowNodeType.Process, "Answer 401 Unauthorized", added: true, refs: new[] { "e2", "e5" }),
                            Node("n6", FlowNodeType.End, "The client sends the user to log in again", added: true, refs: new[] { "e1", "e5" }),
                        },
                        Edges = new[]
                        {
                            Edge("n1", "n2"), Edge("n2", "n4"), Edge("n4", "n5", added: true, label: "authentication failed"),
                            Edge("n5", "n6", added: true),
                        },
                    },
                }),
                Make(new Sample
                {
                    Id = "q2",
                    Problems = new[] { DataProblem },
                    Tags = new[] { "databases" },
                    Section = "Sample: Databases",
                    Objectives = new[] { "sample-query-performance" },
                    Difficulty = 1,
                    Stage = "scale",
                    Beat = "The sample service slows down as its tables grow.",
                    Icon = "database",
                    Text = "SCENARIO: A reporting query filters a table of ten million orders by customer, and it has become slow as the table has grown. QUESTION: Which change most directly speeds up this query?",
                    Briefing = new[]
                    {
                        Part(PartRole.Context, "A reporting query filters a table of ten million orders by customer.", "e1", "e2"),
                        Part(PartRole.Problem, "The query has become slow as the table has grown.", "e1"),
                    },
                    Ask = Part(PartRole.Ask, "Which change most directly speeds up this query?", "e1"),
                    Cast = new[]
                    {
                        Member("e1", "Query", CastType.Object, "search"),
                        Member("e2", "Order", CastType.Object, "order"),
                        Member("e3", "Index", CastType.Concept, "steps", scene: false),
                        Member("e4", "Connection Pool", CastType.System, "database", scene: false),
                    },
                    Tools = new[]
                    {
                        Tool(0, "Increase the connection pool size.", "Allow more connections", "database", "e4"),
                        Tool(1, "Add more columns to the query's result.", "Return more data", "steps", "e1"),
                        Tool(2, "Add an index on the customer column.", "Index the filtered column", "steps", "e3"),
                        Tool(3, "Run the query twice and keep the second result.", "Repeat the query", "search", "e1"),
                    },
                    Correct = 2,
                    Feedbacks = new[]
                    {
                        "More connections allow more concurrent queries but don't make this one faster.",
                        "Returning more data makes the query slower, not faster.",
                        "An index lets the database find matching rows without scanning the whole table.",
                        "Repeating the query only adds work.",
                    },
                    Explanation = "Without an index the database scans every row. An index on the filtered column turns that scan into a fast lookup.",
                }),
                Make(new Sample
                {
                    Id = "q3",
                    Tags = new[] { "git" },
                    Patterns = new[] { ReadTheTrace },
                    Section = "Sample: Version Control",
                    Objectives = new[] { "sample-git-history" },
                    Difficulty = 2,
                    Stage = "team",
                    Beat = "Two teammates changed the same history and want it sorted out.",
                    Icon = "commit",
                    Text = "SCENARIO: A developer has pushed a commit to a shared branch and later finds that it introduced a bug. QUESTION: What is the safest way to undo that commit?",
                    Briefing = new[]
                    {
                        Part(PartRole.Context, "A developer works on a branch the whole team pushes to.", "e1", "e2"),
                        Part(PartRole.CurrentState, "A commit that is already pushed introduced a bug.", "e3"),
                        Part(PartRole.Constraint, "Teammates may already have pulled the commit.", "e3"),
                    },
                    Ask = Part(PartRole.Ask, "What is the safest way to undo that commit?", "e3"),
                    Cast = new[]
                    {
                        Member("e1", "Developer", CastType.Actor, "user"),
                        Member("e2", "Shared Branch", CastType.Artifact, "branch"),
                        Member("e3", "Commit", CastType.Artifact, "commit"),
                        Member("e4", "git revert", CastType.Concept, "undo", scene: false),
                        Member("e5", "git reset --hard", CastType.Concept, "reset", scene: false),
                    },
                    Tools = new[]
                    {
                        Tool(0, "Run git revert on the commit and push the result.", "Undo with a new commit", "undo", "e4", "e3"),
                        Tool(1, "Run git reset --hard and force-push the branch.", "Rewrite the branch's history", "reset", "e5", "e2"),
                        Tool(2, "Delete the branch and recreate it from a teammate's copy.", "Recreate the branch", "branch", "e2"),
                        Tool(3, "Edit the files back by hand without committing.", "Fix the files locally", "file", "e1"),
                    },
                    Correct = 0,
                    Feedbacks = new[]
                    {
                        "A revert adds a new commit that undoes the change, so shared history stays intact.",
                        "A force-push rewrites shared history and can discard teammates' work.",
                        "This is disruptive and can lose any work that isn't in that copy.",
                        "Uncommitted edits never reach the shared branch, so the bug stays.",
                    },
                    Explanation = "On shared branches, prefer adding a commit over rewriting history. git revert does that.",
                    Outcomes = new[]
                    {
                        Outcome(0, true, AnswerImpact.Success, "The fix lands as a new commit and nobody's checkout breaks.",
                            "A revert adds a commit that undoes the change, so nobody's history is rewritten."),
                        Outcome(1, false, AnswerImpact.Failure, "Teammates' next pull fails, and work they pushed is gone.",
                            "A hard reset and force-push rewrite history that teammates already have.",
                            "Rewriting a pushed commit is harmless if you force-push.", gaps: new[] { "Keeps shared history intact" }),
                        Outcome(2, false, AnswerImpact.Partial, "The bug is gone, along with a morning of someone's work.",
                            "Recreating the branch is disruptive and loses work that isn't in that copy.",
                            "Any copy of a branch is as good as the shared one.", gaps: new[] { "Keeps everyone's work" }),
                        Outcome(3, false, AnswerImpact.Failure, "The bug stays on the branch for everyone else.",
                            "Edits that are never committed never reach the branch.",
                            "Local edits change the shared branch.", gaps: new[] { "Actually changes the shared branch" }),
                    },
                    Rule = "On a shared branch, undo with a new commit instead of rewriting history.",
                }),
            };
        }

        const string D1Transient = "Recovers from a transient overload";
        const string D1Invalid = "Never resends a request the API rejected as invalid";
        const string D2Complete = "Acts only on a complete reply";

        /// <summary>
        /// The developer exam's samples: bare stems without a chapter. One has five answers, which only a client
        /// that lays out more than four cards is served.
        /// </summary>
        static IEnumerable<KeyedQuestion> BuildDeveloperQuestions()
        {
            yield return Make(new Sample
            {
                Id = "d1",
                Kind = ExamKind.Developer,
                Tags = new[] { "sample/api-errors" },
                Section = "Sample: Debugging API Errors",
                Objectives = new[] { "sample-api-errors" },
                Difficulty = 2,
                Stage = "incident",
                Beat = "Overnight, the summary service failed a few hundred requests in two different ways.",
                Icon = "failure",
                Text = "A service calls the Messages API. Some requests come back 529 (overloaded) during traffic peaks; others come back 400 (invalid_request_error) because a field is missing. Which TWO changes handle these failures correctly? (Select TWO)",
                Briefing = new[]
                {
                    Part(PartRole.Context, "A service calls the Messages API.", "e1", "e2"),
                    Part(PartRole.Problem, "Some requests come back 529 (overloaded) during traffic peaks.", "e2", "e3"),
                    Part(PartRole.Problem, "Others come back 400 (invalid_request_error) because a field is missing.", "e2", "e4"),
                },
                Ask = Part(PartRole.Ask, "Which TWO changes handle these failures correctly? (Select TWO)", "e1"),
                Cast = new[]
                {
                    Member("e1", "Summary Service", CastType.System, "server"),
                    Member("e2", "Messages API", CastType.ExternalService, "api"),
                    Member("e3", "Overloaded Error", CastType.Artifact, "failure"),
                    Member("e4", "Invalid Request", CastType.Artifact, "bug"),
                    Member("e5", "Backoff", CastType.Concept, "retry", scene: false),
                    Member("e6", "Request Validation", CastType.Concept, "validate", scene: false),
                },
                Tools = new[]
                {
                    Tool(0, "Retry 529 responses with exponential backoff and jitter, up to a limit", "Back off and retry overloads", "retry", "e5", "e3"),
                    Tool(1, "Retry every 400 response the same way until it succeeds", "Retry invalid requests", "reset", "e4"),
                    Tool(2, "Validate the request before sending it and fix the field the 400 names, without resending it unchanged", "Fix what the API rejected", "validate", "e6", "e4"),
                    Tool(3, "Raise max_tokens so the API has room to accept the request", "Give the reply more room", "token-budget"),
                    Tool(4, "Catch every error and return an empty summary to the user", "Hide the failures", "stop"),
                },
                CorrectAll = new[] { 0, 2 },
                Feedbacks = new[]
                {
                    "A 529 is transient: waiting longer between tries, with jitter, lets the peak pass without a stampede.",
                    "A 400 fails the same way every time; resending it only burns rate limit.",
                    "An invalid request needs a different request: validating first stops it being sent at all.",
                    "max_tokens limits the reply; it neither causes nor cures overloads or a missing field.",
                    "An empty summary hides the failure from the user and from the team.",
                },
                Explanation = "Tell transient errors from permanent ones: retry an overload with backoff, and fix a request the API rejected instead of resending it.",
                Requirements = new[] { D1Transient, D1Invalid },
                Outcomes = new[]
                {
                    Outcome(0, true, AnswerImpact.Success, "The peak passes and the queued summaries go through.",
                        "An overload is transient, so a later try succeeds.", meets: new[] { D1Transient },
                        beats: new[]
                        {
                            Beat(PlayoutBeatKind.Action, "The client waits longer after each 529, with a random spread."),
                            Beat(PlayoutBeatKind.Signal, "The retries land after the peak and succeed."),
                        },
                        finding: "Some failures only need time.", nextMove: "Look at the failures time doesn't fix."),
                    Outcome(1, false, AnswerImpact.Failure, "The same 400s repeat until the rate limit runs out.",
                        "An invalid request fails the same way every time.", "Every error is worth a retry.",
                        gaps: new[] { D1Invalid },
                        beats: new[]
                        {
                            Beat(PlayoutBeatKind.Action, "The client resends each rejected request."),
                            Beat(PlayoutBeatKind.Signal, "Each retry gets the same invalid_request_error."),
                        },
                        finding: "Resending changes nothing the API checks.", nextMove: "Read what the 400 names."),
                    Outcome(2, true, AnswerImpact.Success, "No request without the field leaves the service any more.",
                        "The API rejects the same body every time; only a fixed one passes.", meets: new[] { D1Invalid },
                        beats: new[]
                        {
                            Beat(PlayoutBeatKind.Action, "The service checks each request against the schema first."),
                            Beat(PlayoutBeatKind.Signal, "The 400s stop; the missing field is caught before sending."),
                        },
                        finding: "A rejected request has to change.", nextMove: "Check the overloads too."),
                    Outcome(3, false, AnswerImpact.Failure, "Both errors keep coming, now with longer replies.",
                        "max_tokens sizes the reply; it has nothing to do with either error.", "A bigger budget avoids errors.",
                        gaps: new[] { D1Transient, D1Invalid },
                        beats: new[]
                        {
                            Beat(PlayoutBeatKind.Action, "max_tokens is doubled."),
                            Beat(PlayoutBeatKind.Signal, "The 529s and 400s arrive as before."),
                        },
                        finding: "The reply's size isn't what fails.", nextMove: "Read each error's type."),
                    Outcome(4, false, AnswerImpact.Failure, "Users get blank summaries, and nobody sees why.",
                        "Swallowing errors hides them without handling them.", "A quiet failure is a handled one.",
                        gaps: new[] { D1Transient, D1Invalid },
                        beats: new[]
                        {
                            Beat(PlayoutBeatKind.Action, "Every exception returns an empty summary."),
                            Beat(PlayoutBeatKind.Signal, "Support tickets about empty summaries pile up."),
                        },
                        finding: "A hidden failure still fails.", nextMove: "Sort the errors by type."),
                },
                Rule = "Retry what time fixes; change what the API rejected.",
                Win = "The summary service rides out the next peak, and its error log goes quiet.",
                Fail = "The summary service keeps failing in the same two ways.",
            });

            yield return Make(new Sample
            {
                Id = "d2",
                Highlights = new[] { "max_tokens", "cut off", "JSON report", "complete, valid reply" },
                ContextHighlights = new[] { "cut off", "JSON report" },
                Kind = ExamKind.Developer,
                Tags = new[] { "sample/api-errors" },
                Section = "Sample: Debugging API Errors",
                Objectives = new[] { "sample-api-errors" },
                Difficulty = 1,
                Stage = "build",
                Beat = "A reply that should be JSON ends in the middle of a string.",
                Icon = "schema",
                Text = "An application asks Claude for a JSON report. Some replies end with stop_reason \"max_tokens\" and the JSON is cut off. What should the application do with such a reply?",
                Briefing = new[]
                {
                    Part(PartRole.Context, "An application asks Claude for a JSON report.", "e1"),
                    Part(PartRole.Problem, "Some replies end with stop_reason \"max_tokens\" and the JSON is cut off.", "e2"),
                },
                Ask = Part(PartRole.Ask, "What should the application do with such a reply?", "e1"),
                Cast = new[]
                {
                    Member("e1", "Application", CastType.System, "code"),
                    Member("e2", "Reply", CastType.Artifact, "result"),
                },
                Tools = new[]
                {
                    Tool(0, "Parse what arrived and fill the missing fields with defaults", "Patch the partial reply", "schema", "e2"),
                    Tool(1, "Treat it as incomplete: raise max_tokens or ask for the rest, then validate the whole reply", "Finish it, then check it", "validate", "e2"),
                    Tool(2, "Set temperature to 0 so replies come out shorter", "Make replies predictable", "parameter"),
                    Tool(3, "Resend the identical request until a reply ends with end_turn", "Try again as is", "retry"),
                },
                Correct = 1,
                Feedbacks = new[]
                {
                    "Defaults invent data the model never produced.",
                    "max_tokens means the reply stopped early; only a complete reply can be validated and used.",
                    "Temperature changes sampling, not how long the reply may be.",
                    "The same request with the same budget will often stop at the same place.",
                },
                Explanation = "stop_reason \"max_tokens\" means the reply was cut off: give it room or continue it, and act only on a complete, valid reply.",
                Requirements = new[] { D2Complete },
                Outcomes = new[]
                {
                    Outcome(0, false, AnswerImpact.Failure, "Reports go out with invented values.",
                        "Defaults fill in what the model never said.", "A partial reply is mostly right.", gaps: new[] { D2Complete }),
                    Outcome(1, true, AnswerImpact.Success, "Every report the application stores is complete and valid.",
                        "It acts only once the reply is whole.", meets: new[] { D2Complete }),
                    Outcome(2, false, AnswerImpact.Failure, "Replies are as long as before, and still cut off.",
                        "Temperature doesn't limit length.", "Randomness makes replies longer.", gaps: new[] { D2Complete }),
                    Outcome(3, false, AnswerImpact.Partial, "Some retries finish, most stop at the same place.",
                        "The budget that cut the reply is unchanged.", "A retry fixes any bad reply.", gaps: new[] { D2Complete }),
                },
                Rule = "Act only on a reply that ended on its own.",
                Win = "The reports parse cleanly every time.",
                Fail = "Half-written reports keep reaching the database.",
            });
        }

        const string Q6OutOfLogs = "Keeps the key out of the build logs";
        const string Q6OutOfRepo = "Keeps the key out of the repository";

        static IEnumerable<KeyedQuestion> BuildExtraQuestions()
        {
            // A multi-select question ("Select TWO"), played one pick at a time.
            yield return Make(new Sample
            {
                Id = "q6",
                Tags = new[] { "sample/secrets" },
                Patterns = new[] { VersionTrap, RealNameMisused, Evident },
                Section = "Sample: Delivery",
                Objectives = new[] { "sample-secrets" },
                Difficulty = 2,
                Stage = "build",
                Beat = "The deploy job needs a key, and the last one turned up in a pasted log.",
                Icon = "security",
                Text = "SCENARIO: A CI pipeline deploys the sample service with a deploy key. Last month the key showed up in a build log shared in a chat. QUESTION: Which TWO practices keep the deploy key secret? (Select TWO)",
                Briefing = new[]
                {
                    Part(PartRole.Context, "A CI pipeline deploys the sample service with a deploy key.", "e1", "e2"),
                    Part(PartRole.Problem, "Last month the key showed up in a build log shared in a chat.", "e2", "e3"),
                },
                Ask = Part(PartRole.Ask, "Which TWO practices keep the deploy key secret? (Select TWO)", "e2"),
                Cast = new[]
                {
                    Member("e1", "CI Pipeline", CastType.System, "workflow"),
                    Member("e2", "Deploy Key", CastType.Artifact, "security"),
                    Member("e3", "Build Log", CastType.Artifact, "log"),
                    Member("e4", "Secrets Manager", CastType.ExternalService, "credential", scene: false),
                },
                Tools = new[]
                {
                    Tool(0, "Store the key as a masked CI secret", "Mask it in the CI settings", "security", "e1", "e2"),
                    Tool(1, "Print the key once at the start of the job to check it loaded", "Check it in the log", "log", "e3"),
                    Tool(2, "Fetch the key at run time from a secrets manager", "Fetch it when needed", "credential", "e4"),
                    Tool(3, "Commit the key to a private repository", "Keep it next to the code", "repository"),
                },
                CorrectAll = new[] { 0, 2 },
                Feedbacks = new[]
                {
                    "A masked secret is never written to the log, even when a step echoes it.",
                    "Printing the key is exactly how it reached the shared log.",
                    "A secrets manager hands the key over only when the job runs, so it lives nowhere else.",
                    "A private repository is still copied to every clone and every fork.",
                },
                Explanation = "Keep a secret out of both the logs and the code: mask it in CI, and fetch it at run time from a secrets manager.",
                Requirements = new[] { Q6OutOfLogs, Q6OutOfRepo },
                Outcomes = new[]
                {
                    Outcome(0, true, AnswerImpact.Success, "The next log shows *** where the key was.",
                        "CI masks a registered secret in every line it writes.", meets: new[] { Q6OutOfLogs, Q6OutOfRepo },
                        beats: new[]
                        {
                            Beat(PlayoutBeatKind.Action, "The team registers the key as a masked secret."),
                            Beat(PlayoutBeatKind.Signal, "The deploy log prints *** where a step echoes it."),
                        },
                        finding: "The log can't leak what CI never writes.", nextMove: "Check where else the key lives."),
                    Outcome(1, false, AnswerImpact.Failure, "The key is in the log again by lunch.",
                        "A printed key is in every copy of the log.", "Printing a secret once is harmless.",
                        meets: new[] { Q6OutOfRepo }, gaps: new[] { Q6OutOfLogs },
                        beats: new[]
                        {
                            Beat(PlayoutBeatKind.Action, "The job prints the key to show it loaded."),
                            Beat(PlayoutBeatKind.Signal, "The key appears in plain text in the build log."),
                        },
                        finding: "Every line of the log is shared.", nextMove: "Look at what reaches the log."),
                    Outcome(2, true, AnswerImpact.Success, "The key exists only while the job runs.",
                        "A secrets manager hands it over at run time and nowhere else.", meets: new[] { Q6OutOfLogs, Q6OutOfRepo },
                        beats: new[]
                        {
                            Beat(PlayoutBeatKind.Action, "The job asks the secrets manager for the key."),
                            Beat(PlayoutBeatKind.Effect, "No file in the repository holds it any more."),
                            Beat(PlayoutBeatKind.Signal, "The audit trail lists each job that fetched it."),
                        },
                        finding: "A key fetched when needed is stored nowhere else.", nextMove: "Check what the log shows."),
                    Outcome(3, false, AnswerImpact.Partial, "The log is clean, but every clone now has the key.",
                        "A repository is copied to every clone and fork.", "A private repository keeps a secret safe.",
                        meets: new[] { Q6OutOfLogs }, gaps: new[] { Q6OutOfRepo },
                        beats: new[]
                        {
                            Beat(PlayoutBeatKind.Action, "The key is committed next to the code."),
                            Beat(PlayoutBeatKind.Signal, "A new laptop clones the repository, key included."),
                        },
                        finding: "Code travels further than the team.", nextMove: "Look at who has a copy."),
                },
                Rule = "A secret belongs neither in the logs nor in the code.",
            });

            yield return Make(new Sample
            {
                Id = "q4",
                Problems = new[] { WrongAnswerProblem },
                Tags = new[] { "web", "sample/security" },
                Patterns = new[] { PartialFix },
                Section = "Sample: Web Fundamentals",
                Objectives = new[] { "sample-browser-security", "sample-http-status" },
                Difficulty = 2,
                Stage = "incident",
                Beat = "The browser refuses a request that works everywhere else.",
                Icon = "web",
                Text = "SCENARIO: A browser page loads data from an API on another domain, and the request fails before the API sees it. QUESTION: Which mechanism decides whether the browser may make that request?",
                Briefing = new[]
                {
                    Part(PartRole.Context, "A browser page loads data from an API on another domain.", "e1", "e2"),
                    Part(PartRole.Problem, "The request fails before the API sees it.", "e2"),
                },
                Ask = Part(PartRole.Ask, "Which mechanism decides whether the browser may make that request?", "e1"),
                Cast = new[]
                {
                    Member("e1", "Browser", CastType.System, "web"),
                    Member("e2", "API", CastType.ExternalService, "api"),
                    Member("e3", "CORS", CastType.Concept, "policy", scene: false),
                },
                Tools = new[]
                {
                    Tool(0, "DNS resolution", "Look up the address", "server"),
                    Tool(1, "TLS certificate pinning", "Restrict trusted certificates", "security"),
                    Tool(2, "HTTP keep-alive", "Reuse connections", "link"),
                    Tool(3, "CORS (Cross-Origin Resource Sharing)", "Check the server's origin rules", "policy", "e3"),
                },
                Correct = 3,
                Feedbacks = new[]
                {
                    "DNS only finds the server's address; it says nothing about which pages may call it.",
                    "Pinning restricts which certificates a client trusts, not which origins may call the API.",
                    "Keep-alive reuses connections; it doesn't allow or block requests.",
                    "The browser checks the API's CORS headers before letting a page on another origin read the response.",
                },
                Explanation = "Browsers block cross-origin requests unless the server allows them with CORS headers, often after a preflight request.",
            });
            yield return Make(new Sample
            {
                Id = "q5",
                Problems = new[] { DataProblem },
                Tags = new[] { "databases" },
                Section = "Sample: Databases",
                Objectives = new[] { "sample-transactions" },
                Difficulty = 3,
                Stage = "incident",
                Beat = "A transfer left money in neither account.",
                Icon = "transfer",
                Text = "SCENARIO: Two transfers run at the same time against the same bank account, and the final balance is wrong. QUESTION: Which database feature prevents this kind of lost update?",
                Briefing = new[]
                {
                    Part(PartRole.CurrentState, "Two transfers run at the same time against the same bank account.", "e1", "e2"),
                    Part(PartRole.Problem, "The final balance is wrong.", "e2"),
                },
                Ask = Part(PartRole.Ask, "Which database feature prevents this kind of lost update?"),
                Cast = new[]
                {
                    Member("e1", "Transfer", CastType.Object, "transfer"),
                    Member("e2", "Account", CastType.Object, "calculation"),
                },
                Tools = new[]
                {
                    Tool(0, "Transactions with proper isolation", "Isolate concurrent writes", "transfer"),
                    Tool(1, "A larger buffer pool", "Add memory", "memory"),
                    Tool(2, "Read replicas", "Spread the reads", "copy"),
                    Tool(3, "Column compression", "Compress the data", "compress"),
                },
                Correct = 0,
                Feedbacks = new[]
                {
                    "Isolation makes concurrent transactions behave as if they ran one after another, so no update is lost.",
                    "More memory speeds queries up but doesn't coordinate concurrent writes.",
                    "Replicas spread reads; the conflicting writes still hit the primary.",
                    "Compression saves space and has nothing to do with concurrency.",
                },
                Explanation = "A lost update happens when two writes interleave. Transactions with a suitable isolation level, or row locks, serialize them.",
            });
        }
    }
}
