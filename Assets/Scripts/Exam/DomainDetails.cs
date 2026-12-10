using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam
{
    /// <summary>
    /// What the capability map's domain panel shows: the domain's counts, its problems with their counts and mastery,
    /// the domains it builds on and those building on it, and the principles its problems rest on.
    /// <para>
    /// It never holds what names a fix while play is unsettled: no capability titles at all, no domain summary (the
    /// route's <c>summary</c> names fixes, so the client never reads it), and relation labels and principles only
    /// with capabilities shown (<see cref="CapabilityMapLayers"/>).
    /// </para>
    /// </summary>
    public sealed class DomainDetails
    {
        DomainDetails(CapabilityDomain domain, int learned, IReadOnlyList<DomainProblemLine> problems,
            IReadOnlyList<RelatedDomain> buildsOn, IReadOnlyList<RelatedDomain> leadsTo,
            IReadOnlyList<PrincipleLink> principles)
        {
            Domain = domain;
            Learned = learned;
            Problems = problems;
            BuildsOn = buildsOn;
            LeadsTo = leadsTo;
            Principles = principles;
        }

        public CapabilityDomain Domain { get; }
        public string Key => Domain.Key;
        public string Title => Domain.Title;
        public int ProblemCount => Domain.ProblemCount;
        public int QuestionCount => Domain.QuestionCount;

        /// <summary>Questions learned under the domain, or -1 when mastery isn't known.</summary>
        public int Learned { get; }

        public IReadOnlyList<DomainProblemLine> Problems { get; }

        /// <summary>The domains this one builds on (a relation's sources).</summary>
        public IReadOnlyList<RelatedDomain> BuildsOn { get; }

        /// <summary>The domains building on this one (a relation's targets).</summary>
        public IReadOnlyList<RelatedDomain> LeadsTo { get; }

        /// <summary>The principles of its problems, the most shared first; empty while capabilities are hidden.</summary>
        public IReadOnlyList<PrincipleLink> Principles { get; }

        /// <summary>The panel of <paramref name="domainKey"/>, or null when the map has no such domain.</summary>
        public static DomainDetails For(CapabilityMap map, string domainKey, MapMastery mastery, bool showCapabilities)
        {
            var domain = map?.Domains.FirstOrDefault(d => d.Key == domainKey);
            if (domain == null)
                return null;
            mastery ??= MapMastery.None;
            var known = mastery.IsKnown;
            var problems = domain.Capabilities.SelectMany(c => c.Problems)
                .Select(p => new DomainProblemLine(p, known ? mastery.LearnedOf(p) : -1))
                .ToArray();
            var titles = map.Domains.ToDictionary(d => d.Key, d => d.Title);
            RelatedDomain Related(string key, string label) =>
                new RelatedDomain(key, titles[key], showCapabilities ? label : string.Empty);
            var buildsOn = map.Relations.Where(r => r.Target == domain.Key && titles.ContainsKey(r.Source))
                .Select(r => Related(r.Source, r.Label)).ToArray();
            var leadsTo = map.Relations.Where(r => r.Source == domain.Key && titles.ContainsKey(r.Target))
                .Select(r => Related(r.Target, r.Label)).ToArray();
            var principles = showCapabilities
                ? map.Principles.Where(p => p.Domain == domain.Key)
                    .OrderByDescending(p => p.Count)
                    .ThenBy(p => p.Principle, StringComparer.OrdinalIgnoreCase)
                    .ToArray()
                : Array.Empty<PrincipleLink>();
            return new DomainDetails(domain, known ? mastery.LearnedOf(domain) : -1, problems, buildsOn, leadsTo,
                principles);
        }
    }

    /// <summary>A problem in the domain panel: the problem and its learned questions (-1 when not known).</summary>
    public readonly struct DomainProblemLine
    {
        public DomainProblemLine(MapProblem problem, int learned)
        {
            Problem = problem;
            Learned = learned;
        }

        public MapProblem Problem { get; }
        public int Learned { get; }
    }

    /// <summary>A domain related to the one in the panel, with the relation's label (empty when it can't show).</summary>
    public readonly struct RelatedDomain
    {
        public RelatedDomain(string key, string title, string label)
        {
            Key = key;
            Title = title;
            Label = label ?? string.Empty;
        }

        public string Key { get; }
        public string Title { get; }
        public string Label { get; }
    }
}
