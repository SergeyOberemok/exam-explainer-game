using System;
using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The top of a campaign question's debrief: what the answer did to the meter, the close of an act it finished,
    /// and the ways on (<see cref="BoardRun.Offers"/>), the path's next first. Hidden on any other board.
    /// </summary>
    sealed class CampaignThreadView
    {
        const string HiddenClass = "is-hidden";

        /// <summary>The key shown on each door: Continue's, then the side doors'.</summary>
        static readonly string[] DoorKeys = { "Enter", "J", "K" };

        readonly VisualElement _section;
        readonly Label _meter;
        readonly VisualElement _act;
        readonly Label _actTitle;
        readonly Label _actText;
        readonly VisualElement _doors;

        public CampaignThreadView(VisualElement root)
        {
            _section = root.Q("threadSection");
            _meter = root.Q<Label>("threadMeter");
            _act = root.Q("threadAct");
            _actTitle = root.Q<Label>("threadActTitle");
            _actText = root.Q<Label>("threadActText");
            _doors = root.Q("threadDoors");
        }

        /// <summary>A door was clicked.</summary>
        public event Action<DoorOffer> DoorChosen;

        /// <param name="run">The run, or null to show nothing.</param>
        /// <param name="questionId">The question on screen, settled.</param>
        public void Bind(BoardRun run, string questionId)
        {
            _doors.Clear();
            var change = run?.MeterChange(questionId);
            _section.EnableInClassList(HiddenClass, change == null);
            if (change is not { } level)
                return;

            _meter.text = CampaignLines.MeterChange(run.Campaign, level.Before, level.After);
            _meter.EnableInClassList("thread__meter--better", level.After < level.Before);
            _meter.EnableInClassList("thread__meter--worse", level.After > level.Before);

            BindAct(run, run.FinishedAct(questionId));
            var offers = run.Offers(questionId);
            for (var i = 0; i < offers.Count; i++)
            {
                // Without a Continue (every crate settled) the side doors keep their own keys.
                var key = offers[i].IsContinue || offers[0].IsContinue ? i : i + 1;
                _doors.Add(DoorItem(run, offers[i], DoorKeys[key]));
            }
        }

        void BindAct(BoardRun run, int finished)
        {
            var step = finished >= 0 ? run.Walk.Steps[finished] : null;
            var act = step == null ? null : run.Campaign.ActOf(step.Station);
            // The texts arrive a moment after the answer: until then the title alone says the act is over.
            _act.EnableInClassList(HiddenClass, act == null);
            if (act == null)
                return;
            _actTitle.text = $"Act {finished + 1}/{run.Walk.StepCount} complete: {act.Title}";
            _actText.text = Join(" ", run.ActTexts(finished).Outro, run.ActTexts(finished).Bridge);
            _actText.EnableInClassList(HiddenClass, _actText.text.Length == 0);
        }

        VisualElement DoorItem(BoardRun run, DoorOffer offer, string key)
        {
            var item = new VisualElement();
            item.AddToClassList("thread__door");
            item.EnableInClassList("thread__door--continue", offer.IsContinue);
            item.EnableInClassList("thread__door--answered", offer.IsAnswered);

            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.AddToClassList("thread__door-head");
            head.Add(Text($"{CampaignLines.Tag(offer)} [{key}]", "thread__door-tag"));
            var problem = run.Questions[offer.Crate].MainProblem?.Title;
            var place = $"Question {offer.Crate + 1}" + (string.IsNullOrEmpty(problem) ? "" : $" \u00b7 {problem}");
            head.Add(Text(offer.IsAnswered ? place + " \u00b7 played" : place, "thread__door-place"));
            item.Add(head);

            var line = offer.Line;
            if (offer.ChangesAct)
            {
                var act = run.Walk.Steps[run.Walk.StepOf(offer.Crate)];
                line = Join("\n", CampaignLines.ActTitle(run.Campaign, act),
                    line.Length > 0 ? line : run.ActTexts(act.Index).Intro);
            }
            if (!string.IsNullOrEmpty(line))
                item.Add(Text(line, "thread__door-line"));

            // The panel behind takes a click as "give the question the room".
            item.RegisterCallback<ClickEvent>(evt =>
            {
                evt.StopPropagation();
                DoorChosen?.Invoke(offer);
            });
            return item;
        }

        static string Join(string separator, params string[] parts) =>
            string.Join(separator, Array.FindAll(parts, part => !string.IsNullOrEmpty(part)));

        static Label Text(string text, string className)
        {
            var label = new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore };
            label.AddToClassList(className);
            return label;
        }
    }
}
