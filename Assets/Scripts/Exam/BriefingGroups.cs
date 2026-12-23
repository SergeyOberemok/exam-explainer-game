using System;
using System.Collections.Generic;

namespace ExamCards.Exam
{
    /// <summary>The briefing statements of one role, which the player opens and closes together.</summary>
    public sealed class BriefingGroup
    {
        public BriefingGroup(PartRole role, IReadOnlyList<QuestionPart> parts)
        {
            Role = role;
            Parts = parts;
        }

        public PartRole Role { get; }

        /// <summary>The role's statements in the briefing's order.</summary>
        public IReadOnlyList<QuestionPart> Parts { get; }
    }

    /// <summary>
    /// The briefing by role, so a long one can be read in parts: one group per role, where the role first appears.
    /// Plain C# so it can be unit-tested.
    /// </summary>
    public static class BriefingGroups
    {
        /// <summary>The briefing's groups; the ask is not part of it. Empty for a null or empty briefing.</summary>
        public static IReadOnlyList<BriefingGroup> Group(IReadOnlyList<QuestionPart> briefing)
        {
            var groups = new List<BriefingGroup>();
            var byRole = new Dictionary<PartRole, List<QuestionPart>>();
            foreach (var part in briefing ?? Array.Empty<QuestionPart>())
            {
                if (part.Role == PartRole.Ask)
                    continue;
                if (!byRole.TryGetValue(part.Role, out var parts))
                {
                    parts = new List<QuestionPart>();
                    byRole.Add(part.Role, parts);
                    groups.Add(new BriefingGroup(part.Role, parts));
                }
                parts.Add(part);
            }
            return groups;
        }

        /// <summary>
        /// What a new question shows open: the setting, what goes wrong, what is wanted, and the guide's cause. Its fact
        /// starts closed, since it hints at the answer the most.
        /// </summary>
        public static bool StartsOpen(PartRole role) =>
            role is PartRole.Context or PartRole.Problem or PartRole.Goal or PartRole.Cause;
    }
}
