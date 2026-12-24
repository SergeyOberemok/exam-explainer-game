using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam.Api
{
    /// <summary>What a board can be made of: the option lists and the capability map.</summary>
    public static partial class GameQuestionMapper
    {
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
                        colour: Math.Max(-1, problem.colour), domain: EntityIconResolver.CleanKey(problem.domain)));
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
    }
}
