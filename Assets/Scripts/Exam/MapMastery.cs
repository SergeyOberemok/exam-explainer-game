using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam
{
    /// <summary>
    /// How much of the capability map the player has learned: per problem and per domain, the questions learned out of
    /// those played. It is the map counted twice, with every question and with new ones only
    /// (<see cref="ICapabilityMapSource.GetCapabilityMapAsync"/> with <c>newOnly</c>), since a "new only" count leaves
    /// out exactly the learned questions: learned = all − new. The mapper drops a problem with no question left, and a
    /// domain left without problems, so a key missing from the new-only map is wholly learned.
    /// </summary>
    public sealed class MapMastery
    {
        /// <summary>No mastery known: no player id, a failed fetch, or not fetched yet.</summary>
        public static readonly MapMastery None = new MapMastery(null, null);

        readonly IReadOnlyDictionary<string, int> _problems;
        readonly IReadOnlyDictionary<string, int> _domains;

        MapMastery(IReadOnlyDictionary<string, int> problems, IReadOnlyDictionary<string, int> domains)
        {
            _problems = problems;
            _domains = domains;
        }

        /// <summary>False for <see cref="None"/>: the screen then shows no mastery at all, rather than nothing learned.</summary>
        public bool IsKnown => _problems != null;

        /// <param name="all">The map with every playable question (the one drawn).</param>
        /// <param name="newOnly">The same exam's map counted without the learned questions.</param>
        public static MapMastery From(CapabilityMap all, CapabilityMap newOnly)
        {
            if (all == null || newOnly == null)
                return None;
            var fresh = newOnly.Problems.GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.First().Count);
            var problems = new Dictionary<string, int>();
            foreach (var problem in all.Problems)
                problems[problem.Key] = Learned(problem.Count, fresh.TryGetValue(problem.Key, out var n) ? n : 0);
            var freshDomains = newOnly.Domains.GroupBy(d => d.Key).ToDictionary(g => g.Key, g => g.First().QuestionCount);
            var domains = new Dictionary<string, int>();
            foreach (var domain in all.Domains)
                domains[domain.Key] = Learned(domain.QuestionCount,
                    freshDomains.TryGetValue(domain.Key, out var n) ? n : 0);
            return new MapMastery(problems, domains);
        }

        /// <summary>Learned questions of a problem on the map (0 when unknown).</summary>
        public int LearnedOf(MapProblem problem) =>
            problem != null && _problems != null && _problems.TryGetValue(problem.Key, out var n)
                ? Math.Min(n, problem.Count)
                : 0;

        /// <summary>Learned questions under a domain, each counted once (0 when unknown).</summary>
        public int LearnedOf(CapabilityDomain domain) =>
            domain != null && _domains != null && _domains.TryGetValue(domain.Key, out var n)
                ? Math.Min(n, domain.QuestionCount)
                : 0;

        /// <summary>The problem's learned share, 0–1.</summary>
        public float ShareOf(MapProblem problem) =>
            problem == null || problem.Count <= 0 ? 0f : (float)LearnedOf(problem) / problem.Count;

        /// <summary>The domain's learned share, 0–1.</summary>
        public float ShareOf(CapabilityDomain domain) =>
            domain == null || domain.QuestionCount <= 0 ? 0f : (float)LearnedOf(domain) / domain.QuestionCount;

        /// <summary>Every question of the problem is learned.</summary>
        public bool IsMastered(MapProblem problem) =>
            IsKnown && problem != null && problem.Count > 0 && LearnedOf(problem) >= problem.Count;

        // A new-only count above the full one is a race between the two fetches: nothing learned, never negative.
        static int Learned(int all, int fresh) => Math.Max(0, all - Math.Max(0, fresh));
    }
}
