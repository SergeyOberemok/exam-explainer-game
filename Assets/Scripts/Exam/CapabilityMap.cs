using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ExamCards.Exam
{
    /// <summary>
    /// The capability map of the question bank (<c>GET /v2/game/capability-map</c>): the platform's domains, the
    /// capabilities the questions test under each, and the problems under those, with their crate colours and
    /// playable counts. A capability's title names the fix of its problems, so it is shown only outside play
    /// (<see cref="CapabilityMapVisibility"/>). "Domain" here is a capability domain, not the exam's "Domain N".
    /// </summary>
    public sealed class CapabilityMap
    {
        public static readonly CapabilityMap Empty = new CapabilityMap("Claude", Array.Empty<CapabilityDomain>());

        public CapabilityMap(string root, IReadOnlyList<CapabilityDomain> domains,
            IReadOnlyList<DomainRelation> relations = null, IReadOnlyList<PrincipleLink> principles = null,
            IReadOnlyList<SharedProblems> shared = null)
        {
            Root = string.IsNullOrWhiteSpace(root) ? "Claude" : root.Trim();
            Domains = domains ?? Array.Empty<CapabilityDomain>();
            Relations = relations ?? Array.Empty<DomainRelation>();
            Principles = principles ?? Array.Empty<PrincipleLink>();
            Shared = shared ?? Array.Empty<SharedProblems>();
        }

        /// <summary>The centre of the map ("Claude").</summary>
        public string Root { get; }

        /// <summary>The domains in their order, each with at least one problem.</summary>
        public IReadOnlyList<CapabilityDomain> Domains { get; }

        /// <summary>Domain → domain dependencies: the target builds on the source.</summary>
        public IReadOnlyList<DomainRelation> Relations { get; }

        /// <summary>How many of a domain's problems rest on a principle.</summary>
        public IReadOnlyList<PrincipleLink> Principles { get; }

        /// <summary>Pairs of problems that list the same questions.</summary>
        public IReadOnlyList<SharedProblems> Shared { get; }

        public bool IsEmpty => Domains.Count == 0;

        /// <summary>The problems on the map, in map order (domain, capability, problem).</summary>
        public IEnumerable<MapProblem> Problems =>
            Domains.SelectMany(d => d.Capabilities).SelectMany(c => c.Problems);

        public int ProblemCount => Problems.Count();
    }

    /// <summary>
    /// A domain of the map. Its summary on the route names fixes, so the client never holds it (see
    /// <c>GameCapabilityDomainDto</c>).
    /// </summary>
    public sealed class CapabilityDomain
    {
        public CapabilityDomain(string key, string title, int order, int problemCount,
            int questionCount, IReadOnlyList<MapCapability> capabilities)
        {
            Key = key ?? throw new ArgumentNullException(nameof(key));
            Title = title ?? key;
            Order = order;
            ProblemCount = problemCount;
            QuestionCount = questionCount;
            Capabilities = capabilities ?? Array.Empty<MapCapability>();
        }

        public string Key { get; }
        public string Title { get; }
        public int Order { get; }
        public int ProblemCount { get; }

        /// <summary>Playable questions under the domain, each counted once.</summary>
        public int QuestionCount { get; }

        public IReadOnlyList<MapCapability> Capabilities { get; }
    }

    /// <summary>A feature the questions test; its title names the fix of its problems.</summary>
    public sealed class MapCapability
    {
        public MapCapability(string title, IReadOnlyList<MapProblem> problems)
        {
            Title = title ?? string.Empty;
            Problems = problems ?? Array.Empty<MapProblem>();
        }

        public string Title { get; }
        public IReadOnlyList<MapProblem> Problems { get; }
    }

    /// <summary>A problem on the map: its key and title (as on its crates), colour slot and playable questions.</summary>
    public sealed class MapProblem
    {
        public MapProblem(string key, string title, int order, int colour, int count,
            IReadOnlyList<string> principles = null)
        {
            Key = key ?? throw new ArgumentNullException(nameof(key));
            Title = title ?? key;
            Order = order;
            Colour = colour;
            Count = count;
            Principles = principles ?? Array.Empty<string>();
        }

        public string Key { get; }
        public string Title { get; }
        public int Order { get; }

        /// <summary>The permanent colour slot (<see cref="BoardPalette.SlotOf(int,int)"/>); -1 without one.</summary>
        public int Colour { get; }

        public int Count { get; }
        public IReadOnlyList<string> Principles { get; }
    }

    public readonly struct DomainRelation
    {
        public DomainRelation(string source, string target, string label)
        {
            Source = source;
            Target = target;
            Label = label ?? string.Empty;
        }

        public string Source { get; }
        public string Target { get; }
        public string Label { get; }
    }

    public readonly struct PrincipleLink
    {
        public PrincipleLink(string domain, string principle, int count)
        {
            Domain = domain;
            Principle = principle;
            Count = count;
        }

        public string Domain { get; }
        public string Principle { get; }
        public int Count { get; }
    }

    public readonly struct SharedProblems
    {
        public SharedProblems(string source, string target, int count)
        {
            Source = source;
            Target = target;
            Count = count;
        }

        public string Source { get; }
        public string Target { get; }
        public int Count { get; }
    }

    /// <summary>A question service that can serve the capability map.</summary>
    public interface ICapabilityMapSource
    {
        /// <summary>
        /// The capability map of one exam's playable questions; with <paramref name="newOnly"/>, counted without the
        /// questions the player has learned. Empty before the backend has a map.
        /// </summary>
        Task<CapabilityMap> GetCapabilityMapAsync(ExamKind kind, bool newOnly = false,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// The answer-key rule of the map: capability titles name the fix, so they are shown only when no board could
    /// still be played: none loaded with questions left, and no save that could be resumed.
    /// </summary>
    public static class CapabilityMapVisibility
    {
        public static bool ShowsCapabilities(bool boardUnfinished, bool hasResumableSave) =>
            !boardUnfinished && !hasResumableSave;
    }
}
