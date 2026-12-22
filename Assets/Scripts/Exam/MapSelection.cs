using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ExamCards.Exam
{
    /// <summary>
    /// The problems picked on the capability map, and the board they make. A click on a problem toggles it; a click on
    /// a domain picks all of its problems, or drops them when all are picked. The selection makes a
    /// <see cref="BoardFilter.Problem"/> request for one problem (the field every backend knows), a
    /// <see cref="BoardFilter.Domain"/> request for exactly one whole domain, and <see cref="BoardFilter.Problems"/>
    /// otherwise. A story request of problems of one domain names that domain too (<see cref="CommonDomain"/>), for its
    /// campaign. It never names a capability: their titles name the fix.
    /// </summary>
    public sealed class MapSelection
    {
        /// <summary>Problem titles a <see cref="BoardFilter.Problems"/> board names before "+N".</summary>
        public const int TitlesNamed = 2;

        readonly HashSet<string> _keys = new(StringComparer.Ordinal);
        CapabilityMap _map = CapabilityMap.Empty;

        /// <summary>The map the selection is on.</summary>
        public CapabilityMap Map => _map;

        /// <summary>
        /// Puts the selection on <paramref name="map"/>: a problem it no longer has is dropped, so the same exam's map
        /// loaded again keeps the pick.
        /// </summary>
        public void Bind(CapabilityMap map)
        {
            _map = map ?? CapabilityMap.Empty;
            var known = new HashSet<string>(_map.Problems.Select(p => p.Key), StringComparer.Ordinal);
            _keys.RemoveWhere(key => !known.Contains(key));
        }

        public bool IsEmpty => _keys.Count == 0;

        public int Count => _keys.Count;

        public bool IsSelected(string problemKey) => problemKey != null && _keys.Contains(problemKey);

        /// <summary>The picked problems in map order.</summary>
        public IReadOnlyList<MapProblem> Problems => _map.Problems.Where(p => _keys.Contains(p.Key)).ToArray();

        /// <summary>Every problem of the domain is picked.</summary>
        public bool IsDomainSelected(string domainKey)
        {
            var problems = ProblemsOf(domainKey);
            return problems.Count > 0 && problems.All(p => _keys.Contains(p.Key));
        }

        /// <summary>Some, not all, of the domain's problems are picked.</summary>
        public bool IsDomainPartlySelected(string domainKey)
        {
            var problems = ProblemsOf(domainKey);
            var picked = problems.Count(p => _keys.Contains(p.Key));
            return picked > 0 && picked < problems.Count;
        }

        /// <returns>False when the map has no such problem.</returns>
        public bool ToggleProblem(string problemKey)
        {
            if (problemKey == null || !_map.Problems.Any(p => p.Key == problemKey))
                return false;
            if (!_keys.Remove(problemKey))
                _keys.Add(problemKey);
            return true;
        }

        /// <summary>Picks all of the domain's problems, or drops them when all are picked already.</summary>
        /// <returns>False when the map has no such domain.</returns>
        public bool ToggleDomain(string domainKey)
        {
            var problems = ProblemsOf(domainKey);
            if (problems.Count == 0)
                return false;
            var all = problems.All(p => _keys.Contains(p.Key));
            foreach (var problem in problems)
            {
                if (all)
                    _keys.Remove(problem.Key);
                else
                    _keys.Add(problem.Key);
            }
            return true;
        }

        public void Clear() => _keys.Clear();

        /// <summary>The one domain whose problems are exactly the selection; null otherwise.</summary>
        public CapabilityDomain WholeDomain =>
            _keys.Count == 0
                ? null
                : _map.Domains.FirstOrDefault(d =>
                {
                    var problems = ProblemsOf(d);
                    return problems.Count == _keys.Count && problems.All(p => _keys.Contains(p.Key));
                });

        /// <summary>The one domain that has every picked problem, all of its problems or some; null otherwise.</summary>
        public CapabilityDomain CommonDomain =>
            _keys.Count == 0
                ? null
                : _map.Domains.FirstOrDefault(d => ProblemsOf(d).Count(p => _keys.Contains(p.Key)) == _keys.Count);

        /// <summary>
        /// How many questions the board can have: exact for one problem or a whole domain; otherwise the sum of the
        /// problems' counts, which is only an upper bound, because problems share questions
        /// (<see cref="CapabilityMap.Shared"/>). See <see cref="IsQuestionCountExact"/>.
        /// </summary>
        public int QuestionCount
        {
            get
            {
                var problems = Problems;
                if (problems.Count == 1)
                    return problems[0].Count;
                return WholeDomain?.QuestionCount ?? problems.Sum(p => p.Count);
            }
        }

        public bool IsQuestionCountExact => _keys.Count == 1 || WholeDomain != null;

        /// <summary>
        /// "12 questions", or "up to 30 questions" when the count is only a bound: the problems may share questions,
        /// and a new-only board leaves out the learned ones.
        /// </summary>
        public string DescribeCount(bool newOnly)
        {
            var count = QuestionCount;
            var text = count.ToString(CultureInfo.InvariantCulture) + (count == 1 ? " question" : " questions");
            return IsQuestionCountExact && !newOnly ? text : "up to " + text;
        }

        /// <summary>The board of the selection; null when nothing is picked.</summary>
        public BoardRequest ToRequest(int count, BoardMode mode, ExamKind kind, bool newOnly, bool story = false)
        {
            var problems = Problems;
            if (problems.Count == 0)
                return null;
            if (problems.Count == 1)
                return new BoardRequest(BoardFilter.Problem, problems[0].Key, count, problems[0].Title, mode, kind,
                    newOnly: newOnly, story: story, domain: CommonDomain?.Key);
            var domain = WholeDomain;
            if (domain != null)
                return new BoardRequest(BoardFilter.Domain, domain.Key, count, domain.Title, mode, kind,
                    newOnly: newOnly, story: story);
            return new BoardRequest(BoardFilter.Problems,
                string.Join(BoardRequest.KeySeparator.ToString(), problems.Select(p => p.Key)), count,
                TitleOf(problems), mode, kind, newOnly: newOnly, story: story, domain: CommonDomain?.Key);
        }

        /// <summary>"First, Second +3": the first problems' titles and how many more.</summary>
        public static string TitleOf(IReadOnlyList<MapProblem> problems)
        {
            var named = string.Join(", ", problems.Take(TitlesNamed).Select(p => p.Title));
            return problems.Count > TitlesNamed
                ? named + " +" + (problems.Count - TitlesNamed).ToString(CultureInfo.InvariantCulture)
                : named;
        }

        IReadOnlyList<MapProblem> ProblemsOf(string domainKey) =>
            ProblemsOf(_map.Domains.FirstOrDefault(d => d.Key == domainKey));

        static IReadOnlyList<MapProblem> ProblemsOf(CapabilityDomain domain) =>
            domain == null
                ? Array.Empty<MapProblem>()
                : domain.Capabilities.SelectMany(c => c.Problems).ToArray();
    }
}
