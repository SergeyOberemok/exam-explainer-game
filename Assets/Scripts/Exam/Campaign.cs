using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam
{
    /// <summary>Why one question leads to another (the backend's link types).</summary>
    public enum DoorType
    {
        /// <summary>The path's next question, with nothing else joining the two.</summary>
        Next,

        /// <summary>The fix leaves a problem open, and the other question is that problem.</summary>
        LeadsTo,

        /// <summary>The wrong answer just given causes the other question's problem.</summary>
        Repairs,

        /// <summary>The same symptom with another cause.</summary>
        ContrastsWith,

        /// <summary>The same fix in a harder case.</summary>
        Deepens,

        /// <summary>The next problem of the same company.</summary>
        SameCase,
    }

    /// <summary>
    /// A way on from an answered question to another: which one, why, and the line that carries the player across.
    /// It comes with the scored answer only. The line is read before the other question is answered, so the backend
    /// checks that it doesn't give that answer away.
    /// </summary>
    public sealed class QuestionDoor
    {
        public QuestionDoor(string questionId, DoorType type, string line)
        {
            QuestionId = questionId ?? string.Empty;
            Type = type;
            Line = line?.Trim() ?? string.Empty;
        }

        public string QuestionId { get; }
        public DoorType Type { get; }
        public string Line { get; }
    }

    /// <summary>
    /// One act of a campaign: the walk's station with this problem key. The texts come as the round earns them: the
    /// intro once the act before is finished, the outro and the bridge to the next act once this one is.
    /// </summary>
    public sealed class CampaignAct
    {
        public CampaignAct(string station, string title, string intro = null, bool finished = false,
            string outro = null, string bridge = null)
        {
            Station = station?.Trim() ?? string.Empty;
            Title = string.IsNullOrWhiteSpace(title) ? Station : title.Trim();
            Intro = intro?.Trim() ?? string.Empty;
            IsFinished = finished;
            Outro = outro?.Trim() ?? string.Empty;
            Bridge = bridge?.Trim() ?? string.Empty;
        }

        public string Station { get; }
        public string Title { get; }
        public string Intro { get; }
        public bool IsFinished { get; }
        public string Outro { get; }
        public string Bridge { get; }
    }

    /// <summary>The story over a whole board, one per section: a goal, acts, a meter the answers move, and an ending.</summary>
    public sealed class Campaign
    {
        public Campaign(string key, string title, string goal, string opening, string meterName,
            IReadOnlyList<string> meterLevels, IReadOnlyList<CampaignAct> acts, bool finished = false,
            string good = null, string mixed = null, string bad = null)
        {
            Key = key ?? string.Empty;
            Title = title?.Trim() ?? string.Empty;
            Goal = goal?.Trim() ?? string.Empty;
            Opening = opening?.Trim() ?? string.Empty;
            MeterName = meterName?.Trim() ?? string.Empty;
            MeterLevels = meterLevels ?? Array.Empty<string>();
            Acts = acts ?? Array.Empty<CampaignAct>();
            IsFinished = finished;
            Good = good?.Trim() ?? string.Empty;
            Mixed = mixed?.Trim() ?? string.Empty;
            Bad = bad?.Trim() ?? string.Empty;
        }

        public string Key { get; }
        public string Title { get; }
        public string Goal { get; }
        public string Opening { get; }
        public string MeterName { get; }

        /// <summary>The meter's levels, the best first.</summary>
        public IReadOnlyList<string> MeterLevels { get; }

        public IReadOnlyList<CampaignAct> Acts { get; }

        /// <summary>The whole board is scored, so the endings are here.</summary>
        public bool IsFinished { get; }

        public string Good { get; }
        public string Mixed { get; }
        public string Bad { get; }

        /// <summary>The act of a station, or null for a station the campaign doesn't name.</summary>
        public CampaignAct ActOf(string station) =>
            Acts.FirstOrDefault(act => act.Station.Length > 0 && act.Station == station);

        /// <summary>The ending the meter earned: good on its better half, bad on the worse one, mixed between; empty before the end.</summary>
        public string EndingFor(int level)
        {
            var middle = CampaignMeter.StartLevel(MeterLevels.Count);
            return level < middle ? Good : level > middle ? Bad : Mixed;
        }
    }

    /// <summary>
    /// The campaign's meter, counted from the answers in the order given: it starts in the middle, a right answer
    /// moves it one level towards the best (index 0), a wrong one a level away, and it stops at both ends.
    /// </summary>
    public static class CampaignMeter
    {
        public static int StartLevel(int levels) => Math.Max(0, (levels - 1) / 2);

        public static int Step(int level, bool correct, int levels) =>
            Math.Max(0, Math.Min(Math.Max(0, levels - 1), level + (correct ? -1 : 1)));

        /// <returns>The level after all of <paramref name="answers"/> (true: right).</returns>
        public static int Level(IEnumerable<bool> answers, int levels) =>
            answers.Aggregate(StartLevel(levels), (level, correct) => Step(level, correct, levels));
    }

    /// <summary>One way on as the screen offers it.</summary>
    public sealed class DoorOffer
    {
        public DoorOffer(string questionId, int crate, DoorType type, string line, bool isContinue, bool isAnswered,
            bool changesAct)
        {
            QuestionId = questionId;
            Crate = crate;
            Type = type;
            Line = line ?? string.Empty;
            IsContinue = isContinue;
            IsAnswered = isAnswered;
            ChangesAct = changesAct;
        }

        public string QuestionId { get; }

        /// <summary>The question's crate.</summary>
        public int Crate { get; }

        public DoorType Type { get; }

        /// <summary>The line across; empty when nothing says how the two are joined.</summary>
        public string Line { get; }

        /// <summary>The main path's next question; the others are side doors.</summary>
        public bool IsContinue { get; }

        /// <summary>The player has settled it already: going there shows it again.</summary>
        public bool IsAnswered { get; }

        /// <summary>Going on starts the next act.</summary>
        public bool ChangesAct { get; }
    }

    /// <summary>What the game says about a campaign (pure, tested in <c>CampaignTests</c>).</summary>
    public static class CampaignLines
    {
        /// <summary>A door's tag: what joins the two questions, in the player's words.</summary>
        public static string Tag(DoorOffer offer) =>
            !offer.IsContinue ? Tag(offer.Type)
            : offer.ChangesAct ? "NEXT ACT"
            : offer.Type == DoorType.Next ? "CONTINUE"
            : $"CONTINUE \u00b7 {Tag(offer.Type)}";

        public static string Tag(DoorType type) => type switch
        {
            DoorType.LeadsTo => "THIS FIX LEADS TO",
            DoorType.Repairs => "YOUR MISTAKE SHOWS UP HERE",
            DoorType.ContrastsWith => "LOOKS THE SAME, ISN'T",
            DoorType.Deepens => "A HARDER VERSION",
            DoorType.SameCase => "SAME COMPANY, NEXT PROBLEM",
            _ => "NEXT",
        };

        /// <summary>"Act 2/4: Slow and Costly Everywhere", or null without an act in play.</summary>
        public static string Progress(Campaign campaign, StoryWalk walk, int step)
        {
            if (campaign == null || walk == null || step < 0 || step >= walk.StepCount)
                return null;
            return $"Act {step + 1}/{walk.StepCount}: {ActTitle(campaign, walk.Steps[step])}";
        }

        /// <summary>How far an act is: "complete", "now" or "to come", from the answers, not the texts.</summary>
        public static string ActState(BoardRun run, int step) =>
            run.IsActComplete(step) ? "complete" : step == run.CurrentStep ? "now" : "to come";

        public static string ActTitle(Campaign campaign, WalkStep step)
        {
            var title = campaign.ActOf(step.Station)?.Title;
            return !string.IsNullOrEmpty(title) ? title : step.StationTitle.Length > 0 ? step.StationTitle : "More cases";
        }

        /// <summary>The board's line as an act opens: its number and title, then its intro.</summary>
        public static string Opened(Campaign campaign, StoryWalk walk, int step)
        {
            var head = Progress(campaign, walk, step);
            if (head == null)
                return null;
            var intro = campaign.ActOf(walk.Steps[step].Station)?.Intro;
            return string.IsNullOrEmpty(intro) ? head : $"{head}\n{intro}";
        }

        /// <summary>What a click on a sealed crate of a campaign says.</summary>
        public const string Sealed = "Sealed \u00b7 it opens when the path reaches it, or when an answer leads here.";

        /// <summary>"Monthly Bill: Drifting up → Predictable", or without the arrow when the answer left it there.</summary>
        public static string MeterChange(Campaign campaign, int before, int after)
        {
            if (campaign == null || campaign.MeterLevels.Count == 0)
                return string.Empty;
            var now = campaign.MeterLevels[after];
            return before == after
                ? $"{campaign.MeterName}: still \u201c{now}\u201d"
                : $"{campaign.MeterName}: {campaign.MeterLevels[before]} \u2192 {now}";
        }
    }
}
