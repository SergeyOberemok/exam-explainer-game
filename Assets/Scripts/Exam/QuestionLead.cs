using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam
{
    /// <summary>
    /// Who or what a question is about, for its crate's title: one of the scene's cast members, never one only an
    /// answer names (that would give the answer away).
    /// </summary>
    public static class QuestionLead
    {
        /// <returns>
        /// The scene member that acts most often in the question's actions (a tie goes to the one that acts first);
        /// without actions, the scene's first actor; else its first member; null for a question without a scene cast.
        /// </returns>
        public static CastMember For(Question question)
        {
            if (question == null)
                return null;
            var scene = question.SceneCast;
            if (scene.Count == 0)
                return null;

            var byRef = new Dictionary<string, CastMember>();
            foreach (var member in scene)
                byRef.TryAdd(member.Ref, member);

            var actor = (question.Actions ?? System.Array.Empty<QuestionAction>())
                .Where(action => action != null && !string.IsNullOrEmpty(action.ActorRef) && byRef.ContainsKey(action.ActorRef))
                .GroupBy(action => action.ActorRef)
                .Select(group => (Ref: group.Key, Count: group.Count(), First: group.Min(action => action.Sequence)))
                .OrderByDescending(entry => entry.Count)
                .ThenBy(entry => entry.First)
                .Select(entry => byRef[entry.Ref])
                .FirstOrDefault();
            return actor
                ?? scene.FirstOrDefault(member => member.Type == CastType.Actor)
                ?? scene[0];
        }

        /// <returns>The lead's name, trimmed; empty without a lead.</returns>
        public static string TitleFor(Question question) => For(question)?.Name?.Trim() ?? string.Empty;
    }
}
