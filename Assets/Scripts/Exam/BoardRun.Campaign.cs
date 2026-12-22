using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ExamCards.Exam
{
    /// <summary>
    /// The campaign side of a run: a story walk whose crates follow one path (the board's order), whose answers open
    /// doors to related questions, and which counts a meter. Everything follows from the reviews; only the order the
    /// questions were settled in and the trail back are saved.
    /// </summary>
    public sealed partial class BoardRun
    {
        /// <summary>How many ways on an answered question offers besides the path's next.</summary>
        public const int MaxSideDoors = 2;

        // The settled questions in the order settled; brought up to date by SyncSettled.
        readonly List<string> _settled = new List<string>();

        // The questions the player came through to the one on screen, the last one on top.
        readonly List<string> _trail = new List<string>();

        /// <summary>The campaign the board plays, as last read from the round; null for any other board.</summary>
        public Campaign Campaign { get; private set; }

        /// <summary>
        /// A campaign's acts are its stations, whatever chapters their questions are from, so each station gets one
        /// chapter: a change of chapter alone never splits an act.
        /// </summary>
        static IReadOnlyDictionary<string, WalkPlace> PlacesOf(IReadOnlyList<Question> questions, IExamRound round)
        {
            if (round.Campaign == null)
                return round.Walk;
            var chapters = new Dictionary<string, string>();
            var places = new Dictionary<string, WalkPlace>();
            foreach (var question in questions)
            {
                if (!round.Walk.TryGetValue(question.Id, out var place) || place == null)
                    place = new WalkPlace(question.Scenario, question.MainProblem?.Key, question.MainProblem?.Title);
                if (!chapters.TryGetValue(place.Station, out var chapter))
                    chapters[place.Station] = chapter = place.Chapter;
                places[question.Id] = new WalkPlace(chapter, place.Station, place.StationTitle);
            }
            return places;
        }

        /// <summary>The path's next crate: the first one not settled. -1 without a campaign or once all are.</summary>
        public int NextCrate => Campaign == null ? -1 : FirstUnsettled();

        int FirstUnsettled()
        {
            for (var crate = 0; crate < Count; crate++)
            {
                if (!IsCrateSettled(crate))
                    return crate;
            }
            return -1;
        }

        bool IsSealedInCampaign(int crate) =>
            !_sessions.ContainsKey(_questions[crate].Id) && !IsCrateSettled(crate) && crate != FirstUnsettled()
            && !IsBehindOpenDoor(_questions[crate].Id);

        /// <summary>True for a question a settled one leads to. The path's own next step isn't a door: it opens in turn.</summary>
        bool IsBehindOpenDoor(string questionId)
        {
            for (var crate = 0; crate < Count; crate++)
            {
                if (SideDoors(crate).Any(door => door.QuestionId == questionId))
                    return true;
            }
            return false;
        }

        /// <summary>A crate's doors off the path; none until it is settled.</summary>
        IEnumerable<QuestionDoor> SideDoors(int crate) =>
            (SettledReview(crate)?.Doors ?? Array.Empty<QuestionDoor>()).Where(door => door.Type != DoorType.Next);

        /// <summary>The review of an answered crate that is settled; null otherwise.</summary>
        AnswerReview SettledReview(int crate) =>
            crate >= 0 && crate < Count && _sessions.TryGetValue(_questions[crate].Id, out var session)
            && session.IsCurrentAnswered && !session.IsExploring
                ? session.CurrentReview
                : null;

        /// <summary>
        /// The ways on from a settled question: the path's next first, then up to <see cref="MaxSideDoors"/> related
        /// questions, those still to play first. Only questions on the board that can be played. Empty before the
        /// question is settled and without a campaign.
        /// </summary>
        public IReadOnlyList<DoorOffer> Offers(string questionId)
        {
            var from = Campaign == null ? -1 : IndexOf(questionId);
            var review = SettledReview(from);
            if (review == null)
                return Array.Empty<DoorOffer>();

            var offers = new List<DoorOffer>();
            var next = FirstUnsettled();
            if (next >= 0)
            {
                var id = _questions[next].Id;
                // Coming back from a side door, the line is the one the path itself has to its next question.
                var door = review.Doors.FirstOrDefault(d => d.QuestionId == id)
                    ?? SettledReview(next - 1)?.Doors.FirstOrDefault(d => d.QuestionId == id);
                var step = Walk.StepOf(next);
                var changesAct = step > 0
                    && (Walk.Steps[step].First == next || FinishedAct(questionId) == step - 1);
                offers.Add(new DoorOffer(id, next, door?.Type ?? DoorType.Next, door?.Line, true, false, changesAct));
            }
            offers.AddRange(SideDoors(from)
                .Select(door => (Door: door, Crate: IndexOf(door.QuestionId)))
                .Where(to => to.Crate >= 0 && to.Crate != next && !_withdrawn.Contains(to.Door.QuestionId))
                .Select(to => new DoorOffer(to.Door.QuestionId, to.Crate, to.Door.Type, to.Door.Line, false,
                    IsCrateSettled(to.Crate), false))
                .OrderBy(offer => offer.IsAnswered)
                .Take(MaxSideDoors));
            return offers;
        }

        /// <summary>
        /// The lines a campaign's board draws besides its path: from each settled crate to those its answer has led to
        /// and that are still to play.
        /// </summary>
        public IReadOnlyList<(int From, int To)> OpenDoors()
        {
            var lines = new List<(int, int)>();
            if (Campaign == null)
                return lines;
            var next = FirstUnsettled();
            for (var crate = 0; crate < Count; crate++)
            {
                foreach (var door in SideDoors(crate))
                {
                    var to = IndexOf(door.QuestionId);
                    if (to >= 0 && to != next && !IsCrateSettled(to))
                        lines.Add((crate, to));
                }
            }
            return lines;
        }

        // ---------- the way back ----------

        /// <summary>The question the player came from to the one on screen; null when it was opened from the board.</summary>
        public string CameFrom => _trail.Count > 0 ? _trail[_trail.Count - 1] : null;

        /// <summary>The questions the player came through, for the save.</summary>
        public string[] SavedTrail() => _trail.ToArray();

        /// <summary>Notes that the player went on from one question to another; going to where they came from is a step back.</summary>
        public void GoThrough(string fromId, string toId)
        {
            if (CameFrom == toId)
                GoBack();
            else if (IndexOf(fromId) >= 0 && fromId != toId)
                _trail.Add(fromId);
        }

        /// <summary>Takes the last question off the trail and returns it; null when there is none.</summary>
        public string GoBack()
        {
            var from = CameFrom;
            if (from != null)
                _trail.RemoveAt(_trail.Count - 1);
            return from;
        }

        /// <summary>The board is where the player is: nothing to go back to.</summary>
        public void ClearTrail() => _trail.Clear();

        // ---------- the meter ----------

        /// <summary>
        /// Adds the crates settled since the last call. The screen asks after every answer, so more than one is new only
        /// on a resumed board whose save missed them; those count in the board's order.
        /// </summary>
        void SyncSettled()
        {
            for (var crate = 0; crate < Count; crate++)
            {
                if (SettledReview(crate) != null && !_settled.Contains(_questions[crate].Id))
                    _settled.Add(_questions[crate].Id);
            }
        }

        /// <summary>The settled questions in the order settled, for the save; empty without a campaign.</summary>
        public string[] SavedSettledOrder()
        {
            if (Campaign == null)
                return Array.Empty<string>();
            SyncSettled();
            return _settled.ToArray();
        }

        bool IsRight(string questionId) => _sessions[questionId].IsCurrentCorrect;

        /// <summary>The meter's level now (an index into <see cref="Campaign.MeterLevels"/>); -1 without a campaign.</summary>
        public int MeterLevel
        {
            get
            {
                if (Campaign == null)
                    return -1;
                SyncSettled();
                return CampaignMeter.Level(_settled.Select(IsRight), Campaign.MeterLevels.Count);
            }
        }

        /// <summary>The level before and after one settled question's answer; null when it isn't settled.</summary>
        public (int Before, int After)? MeterChange(string questionId)
        {
            if (Campaign == null)
                return null;
            SyncSettled();
            var at = _settled.IndexOf(questionId);
            if (at < 0)
                return null;
            var levels = Campaign.MeterLevels.Count;
            var before = CampaignMeter.Level(_settled.Take(at).Select(IsRight), levels);
            return (before, CampaignMeter.Step(before, IsRight(questionId), levels));
        }

        // ---------- the acts ----------

        bool IsActSettled(WalkStep step) => Enumerable.Range(step.First, step.Count).All(IsCrateSettled);

        /// <summary>The act (a step of the walk) this question's answer finished; -1 when it finished none.</summary>
        public int FinishedAct(string questionId)
        {
            var crate = Campaign == null ? -1 : IndexOf(questionId);
            if (SettledReview(crate) == null)
                return -1;
            var step = Walk.Steps[Walk.StepOf(crate)];
            if (!IsActSettled(step))
                return -1;
            SyncSettled();
            var last = _settled.LastOrDefault(id => step.Contains(IndexOf(id)));
            return last == questionId ? step.Index : -1;
        }

        /// <summary>
        /// The answers have finished an act, or the board, whose closing texts the run doesn't have yet: ask for them
        /// with <see cref="LoadCampaignAsync"/>.
        /// </summary>
        public bool NeedsCampaignTexts =>
            Campaign != null
            && (Walk.Steps.Any(step => Campaign.ActOf(step.Station) is { IsFinished: false } && IsActSettled(step))
                || !Campaign.IsFinished && FirstUnsettled() < 0);

        /// <summary>How many times one <see cref="LoadCampaignTextsAsync"/> asks while it may keep trying.</summary>
        public const int MaxTextAttempts = 5;

        // How many of the round's questions the board was made of.
        int _boardSize;

        bool _loadingTexts;
        bool _askAgain;

        /// <summary>Reads the campaign's texts again. A failure leaves what the run has.</summary>
        public async Task LoadCampaignAsync(CancellationToken cancellationToken = default)
        {
            if (Campaign != null)
                Campaign = await _round.LoadCampaignAsync(_boardSize, cancellationToken) ?? Campaign;
        }

        /// <summary>
        /// Reads the texts the answers have earned, if any are missing. A call made while one is running isn't lost:
        /// the running one asks again, since its reply may be from before the last answer.
        /// </summary>
        /// <param name="keepTrying">Asked after a failure: true to wait and try again, when no later answer will.</param>
        /// <param name="wait">The pause before such a try.</param>
        /// <param name="failed">Told of each failure.</param>
        /// <returns>True when texts were read; false when none were needed, all tries failed or another call is at it.</returns>
        public async Task<bool> LoadCampaignTextsAsync(Func<bool> keepTrying, Func<CancellationToken, Task> wait,
            Action<Exception> failed, CancellationToken cancellationToken = default)
        {
            if (!NeedsCampaignTexts)
                return false;
            if (_loadingTexts)
            {
                _askAgain = true;
                return false;
            }
            _loadingTexts = true;
            var read = false;
            try
            {
                for (var attempt = 1; NeedsCampaignTexts; attempt++)
                {
                    _askAgain = false;
                    var ok = false;
                    try
                    {
                        await LoadCampaignAsync(cancellationToken);
                        read = ok = true;
                    }
                    catch (Exception e) when (!(e is OperationCanceledException))
                    {
                        failed?.Invoke(e);
                    }
                    if (_askAgain)
                        continue;
                    if (ok || attempt >= MaxTextAttempts || !keepTrying())
                        break;
                    await wait(cancellationToken);
                }
            }
            finally
            {
                _loadingTexts = false;
                _askAgain = false;
            }
            return read;
        }

        // ---------- what may be shown ----------

        /// <summary>
        /// True once every crate of an act is settled. The round counts an answer as soon as it is scored, but in
        /// exploration the question may still be being solved, so the run decides what is over, not the round.
        /// </summary>
        public bool IsActComplete(int step) =>
            Campaign != null && step >= 0 && step < Walk.StepCount && IsActSettled(Walk.Steps[step]);

        /// <summary>
        /// An act's texts as far as they may be read: the intro once the act before is complete, the outro and the
        /// bridge once this one is. Empty for those not here yet.
        /// </summary>
        public (string Intro, string Outro, string Bridge) ActTexts(int step)
        {
            var act = Campaign == null || step < 0 || step >= Walk.StepCount ? null : Campaign.ActOf(Walk.Steps[step].Station);
            if (act == null)
                return (string.Empty, string.Empty, string.Empty);
            var complete = IsActComplete(step);
            return (step == 0 || IsActComplete(step - 1) ? act.Intro : string.Empty,
                complete ? act.Outro : string.Empty, complete ? act.Bridge : string.Empty);
        }

        /// <summary>The ending the meter earned; empty until every crate is settled and the text is here.</summary>
        public string Ending => Campaign != null && FirstUnsettled() < 0 ? Campaign.EndingFor(MeterLevel) : string.Empty;

        // The act announced without its intro, which hadn't come yet; -1 without one.
        int _introMissing = -1;

        void NoteMissingIntro(int step) =>
            _introMissing = Campaign?.ActOf(Walk.Steps[step].Station) is { Intro: { Length: 0 } } ? step : -1;

        /// <summary>
        /// The act on play that <see cref="TakeOpenedStep"/> gave before its intro had come, once the intro is here:
        /// announce it again. Once only; -1 when there is none.
        /// </summary>
        public int TakeLateIntro()
        {
            var step = _introMissing;
            if (step < 0 || step != CurrentStep || ActTexts(step).Intro.Length == 0)
                return -1;
            _introMissing = -1;
            return step;
        }

        void RestoreCampaign(IReadOnlyList<string> settledOrder, IReadOnlyList<string> trail)
        {
            if (Campaign == null)
                return;
            foreach (var id in settledOrder ?? Array.Empty<string>())
            {
                if (SettledReview(IndexOf(id)) != null && !_settled.Contains(id))
                    _settled.Add(id);
            }
            _trail.AddRange((trail ?? Array.Empty<string>()).Where(id => IndexOf(id) >= 0));
            SyncSettled();
        }
    }
}
