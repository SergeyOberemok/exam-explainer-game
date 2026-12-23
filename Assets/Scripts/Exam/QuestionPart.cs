using System;
using System.Collections.Generic;

namespace ExamCards.Exam
{
    /// <summary>What a <see cref="QuestionPart"/> says about the situation.</summary>
    public enum PartRole
    {
        /// <summary>Who and where: the setting of the scenario.</summary>
        Context,

        /// <summary>How things stand now.</summary>
        CurrentState,

        /// <summary>What goes wrong: a symptom the scenario reports.</summary>
        Problem,

        /// <summary>What the problem leads to.</summary>
        Consequence,

        /// <summary>What the people in the scenario want.</summary>
        Goal,

        /// <summary>A condition the scenario states, which an answer has to respect.</summary>
        Constraint,

        /// <summary>The question itself, word for word (<see cref="Question.Ask"/>).</summary>
        Ask,

        /// <summary>General knowledge, not a fact of the scenario: how a component the question names works.</summary>
        Background,

        /// <summary>Not a fact either: an everyday situation that mirrors the scenario's problem, and stops at it.</summary>
        Analogy,

        /// <summary>What is going on, from the question's <see cref="Question.Guide"/>. Never in the wire's briefing.</summary>
        Cause,

        /// <summary>What one needs to know, from the guide too. It hints at the answer.</summary>
        Fact,
    }

    /// <summary>
    /// One piece of a composed question: a briefing item (one of the scenario's facts, a
    /// <see cref="PartRole.Background"/> fact about how its components work, or an
    /// <see cref="PartRole.Analogy"/>, both written by the backend without the key) or the ask. Never about what
    /// only an answer names, so it gives nothing away.
    /// </summary>
    [Serializable]
    public sealed class QuestionPart
    {
        public PartRole Role { get; set; }
        public string Text { get; set; }

        /// <summary>The <see cref="CastMember.Ref"/>s of the cast members the part names.</summary>
        public IReadOnlyList<string> EntityRefs { get; set; } = Array.Empty<string>();
    }
}
