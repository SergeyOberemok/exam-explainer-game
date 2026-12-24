using System;

namespace ExamCards.Exam.Api
{
    // Wire format of the backend's /v2/game routes (pinned by the contract files in Assets/Tests/EditMode/Contract).
    // Public snake_case fields match the JSON keys, because Unity's JsonUtility maps fields by name and ignores
    // properties. The backend sends flat, null-free bodies; a field JsonUtility doesn't find keeps its default.
#pragma warning disable IDE1006 // Naming: these names must match the JSON keys.

    /// <summary>Body of <c>POST /v2/game/rounds</c>.</summary>
    [Serializable]
    public sealed class GameRoundRequestDto
    {
        public int count;

        // Filters; an empty string means any (JsonUtility writes "" for an unset string).
        public string section = string.Empty;
        public string objective = string.Empty;
        public string scenario = string.Empty;

        /// <summary>
        /// Serve the questions in story order rather than at random (with a chapter or problems); with
        /// <see cref="walk"/> <c>"route"</c>, along the chapters' routes, each question's station in the round's
        /// <c>walk</c>. An older backend ignores both and serves at random.
        /// </summary>
        public bool ordered;

        /// <summary>How an <see cref="ordered"/> round walks: "" or "story" stage by stage, "route" station by station.</summary>
        public string walk = string.Empty;

        /// <summary>A problem key from <c>GET /v2/game/problems</c>.</summary>
        public string problem = string.Empty;

        /// <summary>
        /// Several problem keys (the capability map's selection): the questions of any of them. Empty means none
        /// (JsonUtility always writes the array). An older backend ignores it and serves any question.
        /// </summary>
        public string[] problems = Array.Empty<string>();

        /// <summary>
        /// A capability-map domain key: the questions of the problems the map places under it. With <see cref="problem"/>
        /// or <see cref="problems"/> too, only theirs when <see cref="campaign"/> is set; without it they add to the domain.
        /// </summary>
        public string domain = string.Empty;

        /// <summary>A vault tag from <c>GET /v2/game/tags</c>.</summary>
        public string tag = string.Empty;

        /// <summary>
        /// Which kinds of question the round serves: <see cref="GameAssessment.Any"/> mixes single-answer and
        /// multi-select ones; empty leaves multi-select out.
        /// </summary>
        public string assessment_type = GameAssessment.Any;

        /// <summary>The exam (<c>architect</c> or <c>developer</c>); empty means both. The round keeps it for its batches.</summary>
        public string kind = string.Empty;

        /// <summary>How many answer cards the game lays out: the backend serves no question with more.</summary>
        public int max_answers = Question.MaxAnswers;

        /// <summary>
        /// A round with no questions (the freeflow game): the game adds each one with <c>/questions</c>, from either
        /// exam. The count and filters are then ignored, and the round serves no batches.
        /// </summary>
        public bool empty;

        /// <summary>The device's anonymous player id: a correct scored answer in the round marks the question learned.</summary>
        public string player_id = string.Empty;

        /// <summary>Leave out the questions the player has learned, in the round and its batches.</summary>
        public bool new_only;

        /// <summary>
        /// How many crates the board will hold, so its secret crates are counted for the whole board (0: the start's
        /// questions). An older backend ignores it.
        /// </summary>
        public int board_size;

        /// <summary>
        /// Play the domain's campaign, when it has one: its own order, doors with each scored answer and the acts' texts.
        /// With problems of the domain too, only their part of it, as a short campaign.
        /// Only with a <see cref="walk"/> of a <see cref="domain"/>; the backend ignores it otherwise, an older one always.
        /// </summary>
        public bool campaign;

        /// <summary>
        /// Send each card's <see cref="GameCardDto.guide"/>: the game always asks. The round keeps it for its
        /// batches, added questions and state. An older backend ignores it.
        /// </summary>
        public bool guide;
    }

    /// <summary>Response of <c>GET /v2/game/players/{player_id}/learned</c> and of its reset.</summary>
    [Serializable]
    public sealed class GameLearnedDto
    {
        public int total;
        public int architect;
        public int developer;
    }

    /// <summary>Body of <c>POST /v2/game/players/{player_id}/learned/reset</c>: one exam, or both ("").</summary>
    [Serializable]
    public sealed class GameLearnedResetRequestDto
    {
        public string kind = string.Empty;
    }

    /// <summary>Body of <c>PUT /v2/game/questions/{question_id}/flag</c>: a player's mark on its texts.</summary>
    [Serializable]
    public sealed class GameFlagRequestDto
    {
        public string player_id = string.Empty;

        /// <summary><c>needs_review</c> or <c>needs_update</c>.</summary>
        public string state = string.Empty;
        public string note = string.Empty;
    }

    /// <summary>Response of <c>PUT /v2/game/questions/{question_id}/flag</c>.</summary>
    [Serializable]
    public sealed class GameFlagDto
    {
        public string question_id;
        public string state;
        public string[] fields;
        public string note;
        public string flagged_at;
    }

    /// <summary>Body of <c>PUT /v2/game/rounds/{round_id}/device</c>: the device's board save, as JSON.</summary>
    [Serializable]
    public sealed class GameRoundSaveRequestDto
    {
        public string progress = string.Empty;
    }

    /// <summary>Response of <c>PUT /v2/game/rounds/{round_id}/device</c>.</summary>
    [Serializable]
    public sealed class GameRoundSaveResultDto
    {
        public string round_id;
        public string saved_at;
    }

    /// <summary>One item of <c>GET /v2/game/players/{player_id}/rounds</c>.</summary>
    [Serializable]
    public sealed class GameSavedRoundDto
    {
        public string round_id;
        public string saved_at;
        public string progress;
    }

    /// <summary>Response of <c>GET /v2/game/players/{player_id}/rounds</c>: most recently saved first.</summary>
    [Serializable]
    public sealed class GameSavedRoundListDto
    {
        public GameSavedRoundDto[] items;
    }

    /// <summary>The <c>assessment_type</c> values the game sends.</summary>
    public static class GameAssessment
    {
        /// <summary>Every kind of question, single-answer and multi-select ("Select TWO") mixed.</summary>
        public const string Any = "any";
    }

    /// <summary>Response of <c>POST /v2/game/rounds</c>: the cards without their answer key.</summary>
    [Serializable]
    public sealed class GameCardRoundDto
    {
        public string round_id;

        /// <summary>The round's questions, in play order.</summary>
        public GameCardDto[] items;

        /// <summary>Every playable question the round's filters match.</summary>
        public int total;

        public int fifty_fifty_charges;

        /// <summary>The secret crates' question ids; empty from an older backend and in an empty round.</summary>
        public string[] secret_ids;

        /// <summary>A route walk's place of each item; empty for any other round and from an older backend.</summary>
        public GameWalkStepDto[] walk;

        /// <summary>The campaign the round plays; without a key for any other round.</summary>
        public GameCampaignDto campaign;
    }

    /// <summary>
    /// The campaign of a round (also <c>GET /v2/game/rounds/{round_id}/campaign</c>), with the texts the answers so far
    /// have earned; the others are empty.
    /// </summary>
    [Serializable]
    public sealed class GameCampaignDto
    {
        public string key;
        public string title;
        public string goal;
        public string opening;
        public GameCampaignMeterDto meter;
        public GameCampaignActDto[] acts;
        public bool finished;
        public GameCampaignEndingsDto endings;
    }

    /// <summary>The meter's name and its levels, the best first.</summary>
    [Serializable]
    public sealed class GameCampaignMeterDto
    {
        public string name;
        public string[] levels;
    }

    [Serializable]
    public sealed class GameCampaignActDto
    {
        public string station;
        public string title;
        public string intro;
        public bool finished;
        public string outro;
        public string bridge;
    }

    [Serializable]
    public sealed class GameCampaignEndingsDto
    {
        public string good;
        public string mixed;
        public string bad;
    }

    /// <summary>
    /// Where a scored question of a campaign leads. <c>type</c>: NEXT, LEADS_TO, REPAIRS, CONTRASTS_WITH, DEEPENS or
    /// SAME_CASE. The question may not be on the board.
    /// </summary>
    [Serializable]
    public sealed class GameDoorDto
    {
        public string question_id;
        public string type;
        public string line;
    }

    /// <summary>Where a question of a route walk stands: its chapter and the station (problem) it is walked under.</summary>
    [Serializable]
    public sealed class GameWalkStepDto
    {
        public string question_id;
        public string chapter;
        public string station;
        public string station_title;
    }

    /// <summary>
    /// One question as the player meets it before answering: the beat, the briefing item by item, the ask, the
    /// tools (answers) and the map. <c>cast</c> holds every entity the others name by <c>ref</c>.
    /// </summary>
    [Serializable]
    public sealed class GameCardDto
    {
        public string id;
        public string section;
        public string assessment_type;

        /// <summary>The exam: <c>architect</c> or <c>developer</c>; empty from a backend before exams.</summary>
        public string kind;

        /// <summary>Story chapter key; empty for a question without a chapter.</summary>
        public string scenario;

        /// <summary>Key of the chapter's stage; empty until the question has a story record.</summary>
        public string stage;

        /// <summary>Learning-objective keys, the main one first; empty for an untagged question.</summary>
        public string[] objectives;

        /// <summary>1 (easy) to 3 (hard); 0 for an untagged question.</summary>
        public int difficulty;

        /// <summary>How many cards answer it: 1, or the number of correct answers of a multi-select question.</summary>
        public int pick_count = 1;

        /// <summary>Icon key for the question as a whole; empty when none was picked.</summary>
        public string icon;

        /// <summary>One story line to show before the question; empty without a story record.</summary>
        public string beat;

        /// <summary>The full original text.</summary>
        public string question;

        /// <summary><c>question</c> without its scenario paragraph; empty without a chapter.</summary>
        public string stem;

        /// <summary>The question's facts without the ask, in order; empty without a decomposition.</summary>
        public GamePartDto[] briefing;

        public GameAskDto ask;
        public GameCastMemberDto[] cast;
        public GameActionDto[] actions;
        public GameToolDto[] tools;

        /// <summary>The pre-answer flow; empty lists without one.</summary>
        public GameFlowDto map;

        /// <summary>The problems listing the question, in the vault's order; empty when none does.</summary>
        public GameProblemRefDto[] problems;

        /// <summary>The question's vault tags (an older backend also sent its <c>pattern/*</c> tags here).</summary>
        public string[] tags;

        /// <summary>The question's shape patterns, in display order; empty (or missing) from an older backend.</summary>
        public GamePatternDto[] patterns;

        /// <summary>Help before answering; without <c>tests</c> unless the round asked for guides.</summary>
        public GameGuideDto guide;
    }

    /// <summary>The part of <see cref="GameExplainerDto"/> a round with guides sends before answering.</summary>
    [Serializable]
    public sealed class GameGuideDto
    {
        public string cause;
        public string fact;
        public string[] tests;
        public GameTermDto[] terms;
        public string[] ignore;
    }

    /// <summary>A question-shape pattern on a card: key, title, icon key and a generic summary.</summary>
    [Serializable]
    public sealed class GamePatternDto
    {
        public string key;
        public string title;
        public string icon;
        public string summary;
    }

    /// <summary>A problem as a card names it: key, title, its place in the vault's list and its crate colour.</summary>
    [Serializable]
    public sealed class GameProblemRefDto
    {
        public string key;
        public string title;
        public int order;

        /// <summary>The problem's permanent colour slot; -1 when not given yet, or from a backend without colours.</summary>
        public int colour = -1;
    }

    /// <summary>One entry of <c>GET /v2/game/problems</c>.</summary>
    [Serializable]
    public sealed class GameProblemDto
    {
        public string key;
        public string title;
        public int order;

        /// <summary>The problem's permanent colour slot; -1 when not given yet, or from a backend without colours.</summary>
        public int colour = -1;

        /// <summary>Playable questions the problem lists.</summary>
        public int count;

        /// <summary>The capability-map domain that has it; empty when none does, or from an older backend.</summary>
        public string domain;
    }

    [Serializable]
    public sealed class GameProblemListDto
    {
        public GameProblemDto[] items;
    }

    /// <summary>A problem of <c>GET /v2/game/capability-map</c>.</summary>
    [Serializable]
    public sealed class GameMapProblemDto
    {
        public string key;
        public string title;
        public int order;
        public int colour = -1;
        public int count;
        public string[] principles;
    }

    [Serializable]
    public sealed class GameCapabilityDto
    {
        public string title;
        public GameMapProblemDto[] problems;
    }

    [Serializable]
    /// <remarks>
    /// The route also sends the domain's <c>summary</c>, which names fixes ("<c>auto</c> with a <c>strict</c> tool is
    /// the fix"), so it has no field here: the client never holds it, like a problem's summary.
    /// </remarks>
    public sealed class GameCapabilityDomainDto
    {
        public string key;
        public string title;
        public int order;
        public int problem_count;
        public int question_count;
        public GameCapabilityDto[] capabilities;
    }

    /// <summary><c>target</c> builds on <c>source</c> (domain keys).</summary>
    [Serializable]
    public sealed class GameDomainRelationDto
    {
        public string source;
        public string target;
        public string label;
    }

    [Serializable]
    public sealed class GamePrincipleLinkDto
    {
        public string domain;
        public string principle;
        public int count;
    }

    [Serializable]
    public sealed class GameSharedProblemsDto
    {
        public string source;
        public string target;
        public int count;
    }

    /// <summary>Response of <c>GET /v2/game/capability-map</c>; empty lists before a map is pushed.</summary>
    [Serializable]
    public sealed class GameCapabilityMapDto
    {
        public string root;
        public GameCapabilityDomainDto[] domains;
        public GameDomainRelationDto[] relations;
        public GamePrincipleLinkDto[] principles;
        public GameSharedProblemsDto[] shared;
    }

    /// <summary>One entry of <c>GET /v2/game/tags</c>.</summary>
    [Serializable]
    public sealed class GameTagDto
    {
        public string key;
        public int count;

        /// <summary>A <c>pattern/*</c> tag's title and icon key; empty for other tags and from an older backend.</summary>
        public string title;
        public string icon;
    }

    [Serializable]
    public sealed class GameTagListDto
    {
        public GameTagDto[] items;
    }

    /// <summary>One entry of <c>GET /v2/game/objectives</c>.</summary>
    [Serializable]
    public sealed class GameObjectiveDto
    {
        public string key;
        public string section;
        public string title;
        public string statement;
        public int count;
    }

    [Serializable]
    public sealed class GameObjectiveListDto
    {
        public GameObjectiveDto[] items;
    }

    /// <summary>A chapter of <c>GET /v2/game/story</c> (its stages aren't needed for a board).</summary>
    [Serializable]
    public sealed class GameChapterDto
    {
        public string key;
        public string title;
        public string district;

        /// <summary>The chapter's opening and closing lines, shown as a story walk enters and leaves it (key-free).</summary>
        public string intro;
        public string outro;

        public int count;
    }

    /// <summary>Response of <c>GET /v2/game/story</c>, as far as a board needs it.</summary>
    [Serializable]
    public sealed class GameStoryDto
    {
        public string company;

        /// <summary>The main story's opening line, shown as a story walk begins (key-free).</summary>
        public string intro;

        public GameChapterDto[] chapters;

        /// <summary>
        /// Every playable question the counts cover, with a chapter or without; -1 from an older backend that doesn't
        /// send it.
        /// </summary>
        public int total = -1;
    }

    /// <summary>Response of <c>GET /v2/game/sections</c>: the exact section names.</summary>
    [Serializable]
    public sealed class GameSectionListDto
    {
        public string[] items;
    }

    /// <summary>One briefing item; <c>role</c> is context, current_state, problem, consequence, goal, constraint, background or analogy.</summary>
    [Serializable]
    public sealed class GamePartDto
    {
        public string role;
        public string text;

        /// <summary>The <c>ref</c>s of the cast members the item names.</summary>
        public string[] entity_ids;
    }

    /// <summary>The question itself, word for word.</summary>
    [Serializable]
    public sealed class GameAskDto
    {
        public string text;
        public string[] entity_ids;
    }

    /// <summary>
    /// One entity of the question. <c>type</c>: actor, system, object, knowledge_source, artifact, external_service
    /// or concept. <c>scene</c> is false for one only an answer names.
    /// </summary>
    [Serializable]
    public sealed class GameCastMemberDto
    {
        /// <summary>The entity's id (JSON key <c>ref</c>; the <c>@</c> only escapes the keyword).</summary>
        public string @ref;

        public string name;
        public string type;
        public string[] aliases;

        /// <summary>Icon key; empty when the client should draw its default.</summary>
        public string icon;

        public bool scene;
    }

    /// <summary>One event of the scenario: who (<c>actor</c>) does what (<c>name</c>) to what (<c>target</c>).</summary>
    [Serializable]
    public sealed class GameActionDto
    {
        public string @ref;
        public string name;
        public int sequence;
        public string actor;
        public string target;
        public string[] inputs;
        public string[] outputs;
        public string icon;
    }

    /// <summary>
    /// One answer as a tool: its text, what it proposes in a few words, the cast it is made of and the steps it
    /// performs (drawn key-free; empty lists without).
    /// </summary>
    [Serializable]
    public sealed class GameToolDto
    {
        public int index;
        public string text;
        public string label;
        public string icon;
        public string[] components;
        public GameFlowDto steps;
    }

    /// <summary>A flow chart, flat and null-free; every list is empty when the question has none.</summary>
    [Serializable]
    public sealed class GameFlowDto
    {
        public string primary;
        public string[] secondary;
        public string reason;
        public string trigger;
        public FlowNodeDto[] nodes;
        public FlowEdgeDto[] edges;
    }

    /// <summary><c>type</c>: start, process, decision, input, output, human_review, end; <c>source_status</c>: explicit, inferred, unknown.</summary>
    [Serializable]
    public sealed class FlowNodeDto
    {
        public string id;
        public string type;
        public string label;
        public string[] entity_ids;
        public string icon;
        public string condition_id;
        public string source_status;
        public bool is_question;
        public bool added;
    }

    /// <summary><c>type</c>: next, yes, no, unknown, approved, rejected, custom.</summary>
    [Serializable]
    public sealed class FlowEdgeDto
    {
        public string source;
        public string target;
        public string type;
        public string label;
        public string source_status;
        public bool added;
    }

    /// <summary>Body of <c>POST /v2/game/rounds/{round_id}/batches</c>: batch 0 is the start, so the first call asks for 1.</summary>
    [Serializable]
    public sealed class GameRoundBatchRequestDto
    {
        public int batch_index;
        public int count;
    }

    /// <summary>Response of <c>POST /v2/game/rounds/{round_id}/batches</c>: more questions, none already in the round.</summary>
    [Serializable]
    public sealed class GameCardBatchDto
    {
        public int batch_index;

        /// <summary>Empty when the round has used every question.</summary>
        public GameCardDto[] items;

        /// <summary>Playable questions the round doesn't have yet.</summary>
        public int remaining;

        /// <summary>A route walk's place of each item; empty otherwise.</summary>
        public GameWalkStepDto[] walk;
    }

    /// <summary>Response of <c>GET /v2/game/rounds/{round_id}</c>: a round read back to be played on.</summary>
    [Serializable]
    public sealed class GameRoundStateDto
    {
        public string round_id;

        /// <summary>The round's questions in the order added, without their keys.</summary>
        public GameCardDto[] items;

        /// <summary>The results of the answered questions only.</summary>
        public GameCardAnswerResultDto[] answers;

        /// <summary>Multi-select questions picked but not scored yet: the result of the last pick, key held back.</summary>
        public GameCardAnswerResultDto[] picks;

        public GameRoundEliminatedDto[] eliminated;
        public int fifty_fifty_remaining;
        public int correct_streak;

        /// <summary>How many batches the round has: the next one to ask for.</summary>
        public int batch_count;

        /// <summary>Playable questions the round doesn't have yet.</summary>
        public int remaining;

        /// <summary>The secret crates, the Reveals used and the Reveal charges left (empty and 0 from an older backend).</summary>
        public string[] secret_ids;
        public GameRoundRevealedDto[] revealed;
        public int reveal_remaining;

        /// <summary>A route walk's place of each item, as the round stored it; empty otherwise.</summary>
        public GameWalkStepDto[] walk;

        /// <summary>The campaign the round plays, as far as its answers go; without a key for any other round.</summary>
        public GameCampaignDto campaign;
    }

    /// <summary>The correct answer a Reveal showed on one question of a round.</summary>
    [Serializable]
    public sealed class GameRoundRevealedDto
    {
        public string question_id;
        public int revealed_index;
    }

    /// <summary>What the 50/50 removed from one question of a round.</summary>
    [Serializable]
    public sealed class GameRoundEliminatedDto
    {
        public string question_id;
        public int[] eliminated_indices;
    }

    /// <summary>Body of <c>POST /v2/game/rounds/{round_id}/answers</c>.</summary>
    [Serializable]
    public sealed class GameAnswerRequestDto
    {
        public string question_id;
        public int answer_index;
    }

    /// <summary>Response of <c>POST /v2/game/rounds/{round_id}/answers</c> and <c>GET …/answers/{question_id}</c>.</summary>
    [Serializable]
    public sealed class GameCardAnswerResultDto
    {
        public string question_id;
        public int answer_index;
        /// <summary>
        /// The question's result once scored. Before the scoring pick of a multi-select question, only whether
        /// this card is one of the correct ones.
        /// </summary>
        public bool is_correct;

        /// <summary>The first correct answer; -1 before a multi-select question is scored.</summary>
        public int correct_index;

        /// <summary>Every correct answer once scored; empty before (and from an older backend).</summary>
        public int[] correct_indices;

        /// <summary>The picks so far in order (<c>[answer_index]</c> for a single answer), and the correct ones among them.</summary>
        public int[] picked;
        public int[] found;

        /// <summary>How many picks are scored (1 for a single answer).</summary>
        public int needed = 1;

        /// <summary>False before the scoring pick of a multi-select question: the key is then held back.</summary>
        public bool scored = true;

        /// <summary>Every correct answer has been picked.</summary>
        public bool solved;

        /// <summary>The round's 50/50 charges after this answer; -1 from a backend that doesn't send them.</summary>
        public int fifty_fifty_remaining = -1;

        /// <summary>Correct answers in a row towards the next charge; -1 from a backend that doesn't send it.</summary>
        public int correct_streak = -1;

        /// <summary>The round's Reveal charges after this answer; -1 from a backend that doesn't send them.</summary>
        public int reveal_remaining = -1;

        /// <summary>The question is a secret crate whose skill has been earned.</summary>
        public bool skill_earned;

        /// <summary>What <see cref="answer_index"/> leads to.</summary>
        public GameOutcomeDto outcome;

        /// <summary>Every answer's outcome by index; empty from a backend that sends only <see cref="outcome"/>.</summary>
        public GameOutcomeDto[] outcomes;

        /// <summary>The line that finishes the briefing's analogy; empty without one and before the scoring pick.</summary>
        public string analogy;

        /// <summary>A campaign's ways on for this answer, the path's next first; empty before the scoring pick and elsewhere.</summary>
        public GameDoorDto[] doors;

        /// <summary>The question in simple words; without <c>tests</c> when it has none and before the scoring pick.</summary>
        public GameExplainerDto explainer;

        public GameReviewDto review;
    }

    /// <summary>The question in simple words, for after the answer. Part of the key.</summary>
    [Serializable]
    public sealed class GameExplainerDto
    {
        public string cause;
        public string fact;

        /// <summary>Yes/no questions asked of every answer.</summary>
        public string[] tests;

        /// <summary>One per answer.</summary>
        public GameExplainedAnswerDto[] options;
        public GameTrapDto trap;
        public GameTermDto[] terms;
        public string[] ignore;
        public string rule;

        /// <summary>Every answer's <c>then</c> explains it in plain words; false from an older backend.</summary>
        public bool plain;
    }

    /// <summary>One answer's result per test, and what is said of it (see <see cref="GameExplainerDto.plain"/>).</summary>
    [Serializable]
    public sealed class GameExplainedAnswerDto
    {
        public int index = -1;
        public GameTestResultDto[] results;
        public string then;
    }

    [Serializable]
    public sealed class GameTestResultDto
    {
        public bool passes;
        public string result;
    }

    /// <summary>The wrong answer nearest to a correct one; index -1 for none.</summary>
    [Serializable]
    public sealed class GameTrapDto
    {
        public int index = -1;
        public string shared;
        public string difference;
    }

    [Serializable]
    public sealed class GameTermDto
    {
        public string term;
        public string meaning;
    }

    /// <summary>
    /// What one answer leads to. <c>verdict</c>: correct, incorrect; <c>impact</c>: success, failure. The backend still
    /// sends empty <c>consequence</c>, <c>misconception</c>, <c>reason</c>, <c>gaps</c>, <c>supported_requirements</c>,
    /// <c>beats</c>, <c>finding</c> and <c>next_move</c> (its resolve and play-out steps are off since 2026-12-20);
    /// the game doesn't read them.
    /// </summary>
    [Serializable]
    public sealed class GameOutcomeDto
    {
        public int index;
        public string verdict;
        public string impact;
    }

    /// <summary>Feedback per answer and the explanation of an answered question.</summary>
    [Serializable]
    public sealed class GameReviewDto
    {
        public string explanation;
        public string[] feedbacks;
    }

    /// <summary>Body of <c>POST /v2/game/rounds/{round_id}/fifty-fifty</c>.</summary>
    [Serializable]
    public sealed class GameFiftyFiftyRequestDto
    {
        public string question_id;
    }

    /// <summary>Response of <c>POST /v2/game/rounds/{round_id}/fifty-fifty</c>.</summary>
    [Serializable]
    public sealed class GameFiftyFiftyResultDto
    {
        public string question_id;
        public int[] eliminated_indices;
        public int fifty_fifty_remaining;
    }

    /// <summary>Body of <c>POST /v2/game/rounds/{round_id}/reveal</c>.</summary>
    [Serializable]
    public sealed class GameRevealRequestDto
    {
        public string question_id;
    }

    /// <summary>Response of <c>POST /v2/game/rounds/{round_id}/reveal</c>.</summary>
    [Serializable]
    public sealed class GameRevealResultDto
    {
        public string question_id;
        public int revealed_index = -1;
        public int reveal_remaining;
    }

    /// <summary>Body of <c>POST /v2/game/rounds/{round_id}/questions</c>.</summary>
    [Serializable]
    public sealed class GameRoundQuestionRequestDto
    {
        public string question_id;
    }

    /// <summary>Response of <c>POST /v2/game/rounds/{round_id}/questions</c>: the added question, without its key.</summary>
    [Serializable]
    public sealed class GameCardRoundQuestionDto
    {
        public GameCardDto item;
    }

    /// <summary>
    /// Body of <c>POST /v2/search/game-questions</c>. A body rather than the GET's query string, because a pasted
    /// question, percent-encoded, can pass the URL limit of a server or proxy.
    /// </summary>
    [Serializable]
    public sealed class GameSearchRequestDto
    {
        public string q;
        public int limit;

        /// <summary>Which kinds of question to find; see <see cref="GameRoundRequestDto.assessment_type"/>.</summary>
        public string assessment_type = GameAssessment.Any;

        /// <summary>See <see cref="GameRoundRequestDto.max_answers"/>. The search sends no exam, so it finds both.</summary>
        public int max_answers = Question.MaxAnswers;

        /// <summary>The player, so the response names the results they have learned.</summary>
        public string player_id = string.Empty;
    }

    /// <summary>Response of <c>POST /v2/search/game-questions</c>: playable matches, best first, without their key.</summary>
    [Serializable]
    public sealed class GameCardListDto
    {
        public GameCardDto[] items;
        public int total;

        /// <summary>A search with a player: the ids of the results they have learned (none from an older backend).</summary>
        public string[] learned_ids;
    }

    /// <summary>The backend's error body: a message and a machine-readable <c>code</c> such as <c>already_answered</c>.</summary>
    [Serializable]
    public sealed class ApiErrorDto
    {
        public string detail;
        public string code;
    }

#pragma warning restore IDE1006
}
