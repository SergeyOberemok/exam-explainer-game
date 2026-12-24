using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam.Api
{
    /// <summary>The story: a walk's places, a campaign and its doors, the catalog.</summary>
    public static partial class GameQuestionMapper
    {
        /// <returns>
        /// A route walk's places by question id, leniently: an entry for a question the response doesn't have, a
        /// second one for a question, or one without a station is dropped.
        /// </returns>
        public static IReadOnlyDictionary<string, WalkPlace> ToWalk(GameWalkStepDto[] walk,
            IReadOnlyList<Question> questions)
        {
            var known = new HashSet<string>((questions ?? Array.Empty<Question>()).Select(question => question.Id));
            var places = new Dictionary<string, WalkPlace>();
            foreach (var step in walk ?? Array.Empty<GameWalkStepDto>())
            {
                if (step == null || string.IsNullOrEmpty(step.question_id) || !known.Contains(step.question_id)
                    || string.IsNullOrWhiteSpace(step.station) || places.ContainsKey(step.question_id))
                    continue;
                places[step.question_id] = new WalkPlace(step.chapter, step.station, step.station_title);
            }
            return places;
        }

        /// <summary>
        /// A scored answer's doors, leniently: one without a question, to the question itself, or to one named before
        /// is dropped, and an unknown type reads as <see cref="DoorType.Next"/>.
        /// </summary>
        static IReadOnlyList<QuestionDoor> ToDoors(GameDoorDto[] doors, string questionId)
        {
            var targets = new HashSet<string> { questionId };
            return (doors ?? Array.Empty<GameDoorDto>())
                .Where(door => !string.IsNullOrEmpty(door?.question_id) && targets.Add(door.question_id))
                .Select(door => new QuestionDoor(door.question_id, ToDoorType(door.type), door.line))
                .ToArray();
        }

        static DoorType ToDoorType(string value) => value switch
        {
            "LEADS_TO" => DoorType.LeadsTo,
            "REPAIRS" => DoorType.Repairs,
            "CONTRASTS_WITH" => DoorType.ContrastsWith,
            "DEEPENS" => DoorType.Deepens,
            "SAME_CASE" => DoorType.SameCase,
            _ => DoorType.Next,
        };

        /// <returns>
        /// The round's campaign, or null without a usable one (no key, title, meter or act: an older backend, or a round
        /// that plays none), and the board is then an ordinary story walk.
        /// </returns>
        public static Campaign ToCampaign(GameCampaignDto dto)
        {
            var levels = (dto?.meter?.levels ?? Array.Empty<string>())
                .Where(level => !string.IsNullOrWhiteSpace(level)).Select(level => level.Trim()).ToArray();
            var acts = (dto?.acts ?? Array.Empty<GameCampaignActDto>())
                .Where(act => !string.IsNullOrWhiteSpace(act?.station))
                .Select(act => new CampaignAct(act.station, act.title, act.intro, act.finished, act.outro, act.bridge))
                .ToArray();
            if (string.IsNullOrWhiteSpace(dto?.key) || string.IsNullOrWhiteSpace(dto.title) || levels.Length < 2
                || string.IsNullOrWhiteSpace(dto.meter.name) || acts.Length == 0)
                return null;
            return new Campaign(dto.key.Trim(), dto.title, dto.goal, dto.opening, dto.meter.name, levels, acts,
                dto.finished, dto.endings?.good, dto.endings?.mixed, dto.endings?.bad);
        }

        /// <summary>The story's chapters, every one the backend lists (a count of 0 included), without a bad key.</summary>
        public static StoryCatalog ToStoryCatalog(GameStoryDto story) =>
            new StoryCatalog((story?.chapters ?? Array.Empty<GameChapterDto>())
                .Where(chapter => chapter != null && EntityIconResolver.CleanKey(chapter.key) != null)
                .Select(chapter => new StoryChapter(EntityIconResolver.CleanKey(chapter.key), chapter.title,
                    chapter.district, chapter.intro, chapter.outro)), story?.intro);
    }
}
