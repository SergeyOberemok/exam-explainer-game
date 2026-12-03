# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

ExamCards is a Unity 6 (`6000.6.3f1`, URP 2D) quiz game. The first view is the **board**: a 2D tile map with one crate per question, opened in any order (free practice). The player chooses what a board holds (all questions, or one problem, chapter, objective, section or tag, and how many), and each crate shows its question's problem, exam domain, difficulty, icon and lead. The player meets each exam question as the backend composes it: a story beat, the briefing (the scenario's facts) item by item, the ask, and the answers as cards ("tools"), exactly one of them correct. After answering, every card shows what its answer leads to. A **search** modal (header button or `/`) finds any question by text and plays it right away. Questions come from a FastAPI backend (`/v2/game` routes, `http://127.0.0.1:8000` by default) in both the Editor and player builds. The game never talks to the database, and the backend, not the game, decides whether an answer is right. The UI is built with **UI Toolkit** (UXML/USS), not uGUI. It started from the Figma file "ExamCards" (`yklzlKknayD83RhAn8BCRM`), page **PickOne** (root frame `4:2`, 1280×1024), and has since been reworked for long, text-only questions. The board is that file's page **MainMap** (canvas `9:50`). In code it is always the "board": "map" means a question's flow chart.

## Architecture

- **Domain — `Assets/Scripts/Exam/`** (asmdef `ExamCards.Exam`, `noEngineReferences: true`, so it is plain C# and unit-testable):
  - **The client never holds the answer key.** `Question` is the backend's composed card without the key:
    - `Text` is the whole original. `Tools` are the answers in index order (`AnswerTool`: `Index`, `Text`, `Label` (what it proposes, unjudged), `Icon`, `ComponentRefs`), and `Answers` are their texts.
    - `Briefing` is the facts without the ask, in order (`QuestionPart`: `PartRole` context/current_state/problem/consequence/goal/constraint, `Text`, `EntityRefs`). `Ask` is the question itself as a `QuestionPart` (null without a decomposition).
    - `Cast`, `Actions` and `Flow` (the map) are described below, along with `Icon`, `Objectives`, `Difficulty`, `Scenario`, `Stage`, `Stem` and `Beat`.
  - **After answering**, the key arrives as an `AnswerReview`:
    - `CorrectIndex` and `Review` (a `PromptReview`: the source's `Explanation` and one `Feedbacks` entry per answer).
    - `Resolution`, `StoryLine` (the chapter's win or fail line for the answer that counts), and `AnsweredIndex` (the answer that counts: the one sent, or an earlier one the round had already recorded; null only in hand-built reviews).
    - `MisconceptionFor(i)` is that answer's misconception (empty for the correct one).
  - `IExamRound` is one round held by whoever has the key. It has:
    - its starting `Questions`, `FiftyFiftyCharges` and `HasMore`
    - `SubmitAnswerAsync(questionId, index)` → `AnswerReview`
    - `EliminateAsync(questionId)` → `FiftyFiftyResult` (removed indices and the round's charges left)
    - `FetchMoreAsync()` → the next batch of questions it hasn't had (empty when used up)

    Each question is answered once. The same answer (or 50/50) again repeats the result, and a *different* answer returns the one recorded first, so a lost response can't leave a question stuck.
  - `IExamRound.AddQuestionAsync(questionId)` adds a question (a search result) to the round so it can be answered there; adding one it already has returns it again. `Questions` stays the starting list.
  - **Cast** (`Cast.cs`): `Question.Cast` holds every entity the question names. The briefing, the ask, the tools, the actions and the flow nodes refer to it by `Ref`.
    - A `CastMember` has `Ref`, `Name`, a `CastType` (actor, system, object, knowledge_source, artifact, external_service, concept; an unknown type reads as object), `Aliases`, `Icon` and `InScene`.
    - `InScene` is false for a member only an answer names. It then shows only on that answer's card, so the question doesn't give the answer away.
    - `SceneCast` is the question's own chips. `ToolCast(i)` is the members answer `i` is made of that the scene doesn't have. `ToolComponents(i)` is all of them, those first, which the card shows. `CastFor(refs)` and `FindCast(ref)` look members up and skip unknown refs.
    - `Question.Actions` (`QuestionAction`: `Ref`, `Name`, `Sequence`, `ActorRef`, `TargetRef`, `InputRefs`, `OutputRefs`, `Icon`) are the scenario's events in order. They are data for the planned interactive icons; nothing shows them yet.
  - **Icon keys:** the backend, not the game, decides which icon fits.
    - It picks from its icon catalog (`../exam-explainer-api/src/claude_exam/api/icon_catalog.py`) and sends provider-neutral keys (`subagent`, `config-file`): `CastMember.Icon`, `QuestionAction.Icon`, `Question.Icon` (the question as a whole) and `AnswerTool.Icon` / `IconForAnswer(i)` (what each answer proposes). Any of them can be null.
    - `EntityIconResolver.Resolve(member)` returns the member's key, or else the key of its type: `actor` for actors, `object` for every other type, because the catalog has no keys for the others yet. `Resolve(action)` falls back to `action`.
    - `CleanKey` accepts only lower-case words joined by hyphens, because a key is used as a resource name. `DefaultIcon` is for a question or answer without a key.
  - **Learning objectives:** the backend tags questions from its objective catalog (`../exam-explainer-api/src/claude_exam/api/objective_catalog.py`).
    - `Question.Objectives` holds the keys (main one first, empty when untagged), and `Question.Difficulty` is 1–3 (0 when untagged).
    - Each answer's outcome carries a misconception: one sentence on what picking it suggests the player got wrong (empty for the correct answer). Like the rest of the key, it only arrives after answering.
    - The mapper drops anything that isn't a key instead of failing a round.
    - The screen shows a difficulty chip (`QuestionLabels.Difficulty`). Only after answering does it show the main objective (`QuestionLabels.Objective`; the key shown as text, since a key can name the answer) and, in the debrief, the misconception of the answer that counts. The rest is data for mastery tracking.
    - `GET /v2/game/objectives` (catalog with playable counts) and the `objective` filter of `POST /v2/game/rounds` are what the new-board modal's Objective tab uses. Choosing an Objective (or Tag) board shows that objective in the header before any of its questions is answered. That is deliberate: the player picked it to study that objective, and the crates themselves still show no objective.
  - **Story:** the backend frames the bank as one story (`../exam-explainer-api/src/claude_exam/api/scenario_catalog.py`): one company, a chapter per exam scenario, the same stages in each.
    - `Question.Scenario` and `Question.Stage` are the chapter and stage keys. `Question.Beat` is one line to show before the question. `Question.Stem` is the original text without the scenario paragraph the source repeats in every question of a chapter. All are empty when the backend has none.
    - `Question.OriginalText` is what to show for the original: the stem, or the whole `Text` without one.
    - `AnswerReview.StoryLine` is the chapter's line after the answer that counts, and each answer's outcome has its own `Consequence`.
    - The mapper trims the lines and drops a key that isn't one.
    - `GET /v2/game/story` (chapters and stages with counts) and the `scenario` filter of `POST /v2/game/rounds` are what the new-board modal's Chapter tab uses. The `stage` / `ordered` fields aren't used yet, and the story map that would use them is planned.
  - **Problems and tags** (`ProblemRef.cs`): the vault groups questions by the problem they pose (`../claude-exam-questions/Wiki/Synthesis/Problems across questions.md`, pushed into the backend's `problems` and `question_findings` collections).
    - `Question.Problems` are its problems (`ProblemRef`: `Key`, `Title`, `Order`, the main one first; `MainProblem`) and `Question.Tags` its findings tags (kebab words, `/` allowed). Both are empty when the backend has none.
    - **Answer-key safety:** a problem's summary, synthesis and "see" and a finding's title name the fix, so the backend never sends them to the game; only a problem's key, title, order and count, and the tags. Keep it that way: never add them to a DTO.
    - `GET /v2/game/problems` and `GET /v2/game/tags` list them with playable counts; `problem` and `tag` filter `POST /v2/game/rounds`.
    - The mapper drops a ref without a key or title, a duplicate, and a tag that isn't one (`GameQuestionMapper.CleanTag`).
  - **What a crate shows** (pure, tested in `BoardChoiceTests`):
    - `BoardPalette.HueOf(problem)` is the main problem's `Order % 10` (one of ten `--hue-N` colours, -1 without a problem) and `ToneOf` its deeper tone for orders 10–19, so a problem keeps its colour on every board. That makes `DistinctProblemColours` (20) colours; the vault has 19 problems, and `PickOneScreen` logs a warning when the options list a problem past order 19, which would repeat a colour.
    - `Question.Domain` (`DomainOf(section)`) is the exam domain parsed from a "Domain N: …" section (1–5, else 0); the crate's corner triangle has its colour (`crate__corner--dN`, literal colours in USS).
    - `BoardPalette.DifficultyBars` is the difficulty as 0–3 filled bars.
    - `QuestionLead.For(question)` is the crate's title: the scene member that acts most in `Actions` (a tie goes to who acts first), else the first scene actor, else the first scene member. Never a member only an answer names. A question without a cast gets no title.
  - **Flows and outcomes** (`DecisionFlow.cs`, `Resolution.cs`): `Question.Flow` is the pre-answer map (`DecisionFlow`: `Nodes` with `FlowNodeType`, `IsQuestion` on the decision the answer cards hang on, and `Edges`; `IsEmpty` without one).
    - After answering, `AnswerReview.Resolution` (part of the key) has `AnswerRequirements`, `Flow` (the map continued with steps marked `Added`), and one `AnswerOutcome` per answer.
    - An `AnswerOutcome` has `IsCorrect`, `Impact` (Success/Partial/Failure), `Consequence`, `Misconception`, `Reason`, `Gaps` and `SupportedRequirements`, plus the answer played out: `Beats` (`PlayoutBeat`: Action/Effect/Signal and a text), `Finding` and `NextMove` (all empty before the backend has played the question out; the mapper drops a beat without text or with an unknown kind). `ForAnswer(i)` is null when it is missing. A one-line `Rule` comes with them.
    - The backend names supported requirements by their text, so `RequirementsMetBy(i)` / `MetCount(i)` match them by trimmed text and ignore any that isn't one.
    - `HasRequirementMatches` is false when no answer names any (documents composed before the backend sent them), and the screen then hides the counts.
    - Node ids are only unique within one flow: a resolution can drop the decision and give its id to a new step, so its steps are told apart by `Added`, never by comparing ids with the question's flow.
  - **Map** (`FlowMapModel.cs`, `FlowLayout.cs`): what the map modal draws. The game draws these structured flows itself; it doesn't use the decomposition's `mermaid` strings (those aren't in the game payload, and Unity can't render mermaid).
    - `FlowMapModel.ForQuestion(question, isEliminated)` is the flow plus an answer box per tool (its `Label` and icon) hanging off the `IsQuestion` node by a dashed edge, with 50/50 answers dimmed. It shows only `InScene` cast members on the nodes, so the map can't give the answer away.
    - `ForResolution(question, review)` is `Resolution.Flow` with every cast member, `Added` steps highlighted and the `Rule` as the caption.
    - `MapEdge.Style` is `Added`, `Inferred` (`FlowStatus.Inferred`), `Answer` or `Normal`. An edge without a label shows its branch type (yes/no/approved/rejected).
    - `FlowLayout.Compute(nodes, links, size)` lays out top to bottom (like mermaid's `flowchart TD`):
      - ranks by longest path, ignoring the links that close a cycle;
      - gives a link that skips ranks a lane in each rank it passes;
      - orders each rank by barycenter sweeps;
      - centres each node under its parents and each root over its children. Neighbours that would overlap move as a block centred on what they want, so the answers fan out under the decision;
      - routes a link that closes a cycle upwards: from its source's top through the rank gaps and a column right of every node it passes, into its target's bottom.

      It returns a rect per node, a point path per link (an empty one for a link it can't draw), and a label centre per labelled link (`FlowLink.LabelSize`). A label goes in the gap below its source, never in a lane beside other nodes; a link going up gets its label in its column, made wide enough for it. It is plain C# with its own `FlowPoint`/`FlowRect`, tested in `FlowLayoutTests` on the headless-sessions question's map.
    - A node's `Icon` is the backend's key for the step (null when it sends none or a bad one); the box shows it as its glyph when the game ships it, else a glyph for its `FlowNodeType`, and the cast's icons below, since the "first ref" isn't reliably what a node is about.
  - `IQuestionSearch.SearchAsync(text)` finds playable questions as whole cards, without the key. `QuestionSearchText.Normalize` collapses whitespace and line breaks, trims, and allows 2 to 2000 chars, so a whole pasted question fits. The API and mock services implement it.
  - `IQuestionService.StartRoundAsync()` starts a round of any questions, and `StartRoundAsync(BoardRequest)` one of the questions a board asks for; both throw `NoQuestionsException` when nothing is playable. `GetBoardOptionsAsync()` returns the `BoardOptions` the new-board modal offers. `QuestionServices.Create()` picks the service: `Factory` if set (the API assembly sets it), otherwise `MockQuestionService`, which EditMode tests use. A round can't be replayed, so Play Again starts a new one.
  - `LocalExamRound` is an `IExamRound` over `KeyedQuestion`s with the same rules as the backend; the mock and the tests use it.
    - A `KeyedQuestion` is a question plus its review, `Win` and `Fail`. `ReviewFor(i)` gives the review the backend would send for answer `i`.
    - Its optional `catalog` holds questions `AddQuestionAsync` may add (the mock's search finds two extra questions there).
    - `more` (with `batchSize`) feeds `FetchMoreAsync`, skipping anything already in the round.
  - `QuestionValidator` checks questions (1..`Question.MaxAnswers` (4) answers, tool indices 0..n-1), reviews (correct and recorded index in range, one feedback per answer) and 50/50 results, throwing `FormatException` that names the question.
  - `Api/GameQuestionDtos.cs` mirrors the backend's `/v2` JSON as `[Serializable]` classes with snake_case public fields, as `JsonUtility` needs. `Api/GameQuestionMapper` splits strict from lenient:
    - **Strict (what decides play):** tools are ordered by `index` and must be 0..n-1. It rejects duplicate questions, a batch for another index, an added question that isn't the one asked for, an answer response for another question, one whose `is_correct` contradicts `correct_index`, and one without a review (`JsonUtility` turns missing fields into defaults instead of failing).
    - **Lenient (what only describes a question):** it drops cast members without a ref or name, refs that name no member, unknown briefing roles and flow types, dangling edges, and icons that aren't keys. It also drops bad outcomes, and all of them when a verdict contradicts `correct_index`.
    - Outcomes come from `outcomes`, or from the answer's own `outcome` when a backend sends no list.
  - `ExamSession(round)` walks the questions and keeps score and lives (`MaxLives` 3; a wrong answer costs one, a partial one too, since impact is only visual for now; the exam ends after the question that uses the last).
    - **One round goes on in batches:** `NeedsMore` is true when the current question is answered, is the last one loaded, and the round `HasMore`. `LoadMoreAsync()` then appends the round's next batch (never a question already played or added by search), and `MoveNext()` continues. So the exam runs until the lives or the questions run out (`IsLastQuestion`). `MoveNext()` throws while `NeedsMore`.
    - The answer that counts is `review.AnsweredIndex ?? the pick`. The 50/50 count is taken from the round.
    - `AnswerAsync(index)` and `EliminateAsync()` go through the round. Only one runs at a time (`IsBusy`), and a failure leaves the question unchanged so the player can try again. `CurrentReview` holds the review.
    - `MoveNext()` throws if the current question is unanswered or a request is running. At the end it returns false and sets `IsFinished`.
  - **Board time** (`BoardClock.cs`): the header's timer counts up from the moment a loaded board shows until its last crate is answered, then holds; a new board starts it from 0. It is wall time (`Time.realtimeSinceStartupAsDouble`), so it runs under modals and in the background, and it isn't saved.
  - **The board** (`BoardRun.cs`, `CrateBoardLayout.cs`, `BoardRequest.cs`) is how the game plays today. The linear parts above (lives, `LoadMoreAsync`, `PlayNowAsync`, results out of lives) are kept and tested, but nothing starts such an exam now.
    - A `BoardRequest` is what a board holds: a `BoardFilter` (All, Problem, Chapter, Objective, Section, Tag), its value, a count (`CountChoices` 12/24/48, or `AllQuestions` (0), which `Target`s `BoardRun.MaxQuestions`, 200) and a title for `Describe()`. `Serialize`/`TryParse` keep it between launches.
    - `BoardOptions` lists a `BoardOption` per value of each filter (title, playable count, detail, a problem's `Order`) and the total; `ToRequest(count)` makes the request. `Unavailable` names the filters whose list failed to load (`IsComplete` without any), so an empty list there isn't the server's answer.
    - `ApiQuestionService.GetBoardOptionsAsync` requests the five lists at once and doesn't retry them, so an unreachable server fails within one timeout. A 404 (older backend without the route) is an empty list; any other failure marks the filter unavailable; all five failing throws.
    - `BoardRun.LoadAsync(round, target)` takes the round's questions and then its next batches up to the target (trimmed to it). A later batch that fails leaves a smaller board and sets `LoadError`. The API round asks for `min(50, target)` questions per request, so an all-questions board of 60 takes two.
    - `Open(index)` returns one `ExamSession` per question, over a one-question view of the shared round, and keeps it, so reopening shows the review or what 50/50 removed. Such a session is never moved on. The 50/50 charges and the streak (`CorrectStreak`) are shared (`ExamSession.SyncFiftyFiftyCharges`); a crate's answer updates the run's. There are no lives; `Score`, `Gold`, `AnsweredCount` and `StateOf(i)` (Unopened/Right/Wrong) come from the sessions. `Gold` sums `GoldReward.For` (10 per difficulty step, 10 when untagged) over the crates answered correctly; the header's gold stat shows it, and it starts at 0 with each board.
    - `OpenQuestionAsync(id)` (search) opens the question's crate, or adds it to the round and plays it off the board, where it doesn't count.
    - `CrateBoardLayout.Compute(questions, areaAspect)` sizes the grid from the area's shape and the crate count (16×8 for the design's 24 crates; fewer crates get proportionally fewer cells, at least 12; more get 4 cells each) and scatters the crates deterministically in reading order, apart where there is room. It never depends on the key. `Coordinate(col, row)` names cells (A1, AA1…).
  - `PlayNowAsync(questionId)` makes a question current. One later in the exam moves up; a new one is added through the round first and counts towards `Total`. An answered current question stays put; an unanswered one is shown again right after. It returns `AlreadyCurrent`/`AlreadyAnswered` without changes, and throws when `!CanPlayNow` (busy, finished or out of lives). `IndexOf(id)` tells where a question is in play order.
  - **50/50** removes two wrong answers (`EliminatedPerUse`) from the current unanswered question, once per question, within the round's charges (3 at the start, never more). `ExamSession.StreakForCharge` (3) correct answers in a row, in the order answered, give one back; a wrong or partial answer restarts the streak, and with the charges full it restarts without saving anything up. The round counts both and every `AnswerReview` carries them (`FiftyFiftyRemaining`, `CorrectStreak`; null from a backend that doesn't send them, which changes nothing), and the header shows the streak. The round picks the removed answers, because only it knows which are wrong. Eliminated answers are kept per question id, so a question skipped by `PlayNowAsync` keeps them.
- **Backend API — `Assets/Scripts/Exam.Api/`** (asmdef `ExamCards.Exam.Api`, all platforms):
  - All paths start with `ApiQuestionService.Prefix` (`/v2`).
    - `ApiQuestionService.StartRoundAsync` sends one `POST /v2/game/rounds {"count": N}`, which returns the composed cards without the answer key. `HasMore` is set when the backend's `total` exceeds them.
    - `ApiExamRound` then posts to `/v2/game/rounds/{round_id}/answers` (all outcomes come back), `/fifty-fifty`, `/questions` (add a search result) and `/batches {batch_index, count}` (`FetchMoreAsync`). The batch index only advances on a non-empty batch, so a retry gets the same batch.
    - On 409 `already_answered` it reads the recorded answer from `GET …/answers/{question_id}`.
    - `SearchAsync` sends `POST /v2/search/game-questions {q, limit}`; a body, because a pasted question can pass a URL limit.
    - Rounds expire on the server after a day.
    - `/v2/game/questions`, `/sections` and GET search exist, but play doesn't need them.
  - HTTP goes through `IHttpTransport`: `UnityWebRequestTransport` in the game, and a fake in the tests. `UnityWebRequestTransport` runs on the main thread only and is awaited with `Awaitable.FromAsyncOperation`; cancelling the token aborts the request, so cancel on the main thread.
  - `GameApiClient` sends JSON (`PostAsync`, `GetAsync`). It throws `ApiException` (method, URL, status, the backend's `detail` and `Code`, e.g. `ApiErrorCodes.AlreadyAnswered`) or `FormatException` for a bad body.
  - An idempotent request (everything except starting a round) is retried once after `DefaultRetryDelaySeconds` (0.5 s, via `Awaitable.WaitForSecondsAsync`) on a transient failure: no response, 5xx or `round_changed`.
  - Round and search routes are rate-limited. A 429 is `ApiException.IsRateLimited`; it isn't retried, and the screen asks the player to wait a moment.
  - `ApiQuestionService` registers itself as `QuestionServices.Factory` in `[RuntimeInitializeOnLoadMethod(BeforeSceneLoad)]`.
  - `ExamApiSettings` (ScriptableObject at `Assets/Resources/ExamApiSettings.asset`, created by the setup menu) holds:
    - the base URL
    - questions per round and per later batch (10, max 50)
    - crates on the first board, before the player chooses one (24, max 200)
    - search results per query (8, max 50)
    - the request timeout

    Without the asset the code defaults apply. `TryValidateBaseUrl` requires an absolute http(s) URL; `OnValidate` warns in the Inspector.
  - Plain `http://` is allowed only in the Editor and development builds (`PlayerSettings.insecureHttpOption = DevelopmentOnly`). `Assets/Editor/ExamApiBuildCheck.cs` fails a build with an invalid URL, and a release build whose URL isn't `https://`.
  - **The player can set the backend URL on the device** (needed on Android, where `127.0.0.1` is the phone). `ApiEndpointStore` keeps it in `PlayerPrefs` (`examcards.apiBaseUrl`); `Resolve(settings)` returns it when valid, else the baked `ExamApiSettings.BaseUrl`. `QuestionServices.Factory` resolves it on every call, and `PickOneScreen` drops its cached service on save, so the next round uses it. `CheckAsync` tests a URL with `GET /openapi.json`.
  - The **Settings** header button (gear) opens a dropdown (`settingsMenu`, `SettingsMenuView`) with the font size steps and an **API server…** row; the row opens the server modal. A click on the backdrop or Esc closes it, and while it is open the question shortcuts are off.
  - **Font size** (`FontScaleStore`, `PlayerPrefs` `examcards.fontStep`): Normal, Large, Extra large. A step is a class (`font--large`, `font--xlarge`) on `screen` that redefines the `--fs-*` variables of `PickOne.uss`; only reading text uses them (question, briefing, story, debrief, card text, requirements, search, map and results text). Header, chips (the cast chips too), buttons and the card letter keep literal px, since they sit in fixed boxes. A new reading size needs an `--fs-N` variable in `:root` and in both classes.
  - The server modal (`serverOverlay`, `ServerSettingsView`: URL field, Test connection, Save, Use default; it reuses the search modal's classes). On a device with no saved URL and a loopback default it opens by itself on launch; a failed load also points to it.
  - **Android build:** `Tools ▸ ExamCards ▸ Apply Android Settings` / `Build Android APK` (`Assets/Editor/AndroidBuild.cs`) set package `com.examcards.game`, IL2CPP, ARM64, landscape, and `insecureHttpOption = AlwaysAllowed` (the APK must reach a LAN `http://` backend), then write `Builds/ExamCards.apk`. `ExamApiBuildCheck` lets an http:// default through when http is always allowed. Needs the Editor's Android module (SDK, NDK, JDK). Run the backend with `--host 0.0.0.0`.
  - The backend's OpenAPI spec is at `<base URL>/openapi.json` (docs at `/docs`). Its source is the sibling repo `../exam-explainer-api`: `src/claude_exam/api/routers/game_v2.py`, with the cards composed by `compose.py`.
- **Board — `Assets/UI/Board/`** (Assembly-CSharp):
  - `CrateBoard` (MonoBehaviour on the scene's `CrateBoard` object) draws the floor: a floor `Tilemap` over a line-coloured backing sprite, seen by the main camera behind the UI. `Fit(area, panelSize)` maps the UI's board area (panel units) to world space: `Grid.cellSize`/`cellGap` fill it, and the tilemap's custom `orientationMatrix` stretches the floor tiles. It has no input and no physics.
  - `BoardView` is the UI side (`boardView` in `PickOne.uxml`): the frame, and over the tiles the cell names, dots, crates, right/wrong badges and hover frame, placed by percentage. Clicks and hover come from UI Toolkit (`CrateBoardLayout.TryGetCell`), so modals block the board by themselves. It also shows the loading message and the failure with Retry.
    - A **crate** (`.crate.brutal`) is UI Toolkit, not a tile: a `.crate__body` coloured by `crate__body--hue-N` (+ `--tone-2`, or `--none`), a `CornerTriangle` (`[UxmlElement]`, Painter2D, colour from the USS property `--corner-color`, set by `crate__corner--dN`), the question's icon, the lead's name and a 3-segment difficulty bar. An answered crate is faded with its badge.
    - `Bind` builds the grid once per layout (a board can have 800 cells). Back on the board, `Refresh(layout, stateOf)` only updates each crate's `crate--opened` class and badge; it returns false when the view shows another layout, and the screen binds then.
    - The grid gets `board__grid--compact` (no title), `--tiny` (colour and corner only) or `--large` (bigger icon and title) from the cell's size.
  - **Legend modal** (`legendOverlay`, `LegendView`, in the criteria modal's frame): the header's info button (`legendButton`, "i") opens it from either view. It lists a swatch, title and count for each problem on the board, then the domains' corners. It only informs; nothing in it chooses a board. Esc, its close button or the backdrop close it, and the other shortcuts are off meanwhile.
  - **New-board modal** (`newBoardOverlay`, `NewBoardView`, in the search modal's frame): filter tabs (←/→), the filter's values with their counts (↑/↓; a click chooses, a second click on a row the player chose starts; the row preselected on opening needs choosing first), the crate count chips and Start (Enter). It opens from the header's **New Game** button (`newGameButton`; in the question view it goes back to the board first, so not while a request runs), N on the board, Play Again and Enter on a finished board; Esc, N or the backdrop close it, and the question shortcuts are off meanwhile. `PickOneScreen` loads its options once per question service (again after a new server, and on the next open while any list is `Unavailable`). A failure, or a tab whose list failed, turns Start into **Try again**, so it works without a keyboard.
  - The player's choice is kept in `PlayerPrefs` (`BoardChoiceStore`, `examcards.board`), so the next launch starts the same kind of board; the first launch is all questions with `ExamApiSettings`' crate count. A choice nothing matches says so and points to N.
  - `PickOneScreen.Board.cs` switches the two views with classes (never by disabling the component, which would drop the run). In the board view `screen--board` makes the screen transparent so the camera shows through. A crate opens the question view; Next ("Back to Board"), the HUD's board button or Esc return, but not while a request runs. The header's progress is the run's answered count and score. When every crate is answered the results overlay offers Play Again, which opens the new-board modal. The layout is computed once per run; a resize only refits it. Only the board choice is saved across launches, not its progress.
  - Art: the floor tiles use a white 4×4 sprite tinted per tile, imported by `Assets/Editor/BoardSpriteImport.cs` (4 pixels per unit); `Tiles/*.asset` are made by the setup menu. The Figma crate sprites (CRATE/SEALED/TARGET/BONUS) were retired when crates started showing their question; the faded crate with a badge for an opened one is a placeholder, the design has none.
- **UI — `Assets/UI/PickOne/`** (lives in Assembly-CSharp):
  - `PickOne.uxml` is the whole screen. `AnswerCard.uxml` is the per-answer card template, instantiated from code into `cardsRow`.
  - `PickOne.uss` holds all styles. The palette lives as `:root` variables.
  - **Safe area:** everything on `screen` sits in `safeArea`, whose edges `SafeAreaView` moves in past a phone's cutout, rounded corners and system bars (`SafeAreaInsets` in the domain converts `Screen.safeArea`, bottom-left pixels, to panel units). `screen`'s background and the camera still fill the display. `PickOneScreen.Update` polls it, since flipping between the landscape sides resizes nothing. New elements go inside `safeArea`. The player window is resizable, and `androidRenderOutsideSafeArea` stays on.
  - `PickOneScreen` (MonoBehaviour on the `UIDocument` GameObject) starts a round, fills the board and handles input: card picks (click or keys 1–4; once answered they flip the card), 50/50 (click or F), Q (debrief/question tab), M (map), and Next, Play Again and Retry (click, Enter or Space). At the end it shows the results overlay.
    - It creates the question service inside the load, so a bad setting ends in the failure message too.
    - A failed or empty load (including `NoQuestionsException`) shows a message and the Retry button. In a player build a missing service factory is logged as an error instead of quietly serving mock questions.
    - Next on the last loaded question loads the round's next batch (`LoadMoreAndAdvance`, status "Loading more questions…"; Next retries a failure). The results show the score out of answered questions.
    - A failed answer or 50/50 shows `statusText` (in the question's chip row) and leaves the question playable.
    - `RenderPrompt()` draws the current text and state. It runs for a new question, an answer, a 50/50 and a scenario toggle.
    - Cancelling `_roundCancellation` (on disable and on each new round) drops any request still running.
  - **The question, item by item, typed out:** for a new question `RenderPrompt()` types `storyBeat`, then each briefing row, then the ask, one after another, like someone writing the player instructions.
    - The briefing rows are `QuestionPartsView` rows in `questionParts`: a role chip, the text, and compact icons for the cast members the fact names. `Bind(…, forTyping: true)` builds them empty and exposes them as `Steps`.
    - `TypingSequence` (UI) plays the steps on one scheduled tick, with the timing from `TypewriterSequence` (domain, unit-tested; built on `TypewriterTimeline`). Each part is capped on its own (`QuestionTyping`: 110 cps, 2.5 s max), with 0.25 s between parts.
    - A row not reached yet is hidden (`question-part--pending`). While its text types it has `question-part--typing`, which hides its icons; they fade in once the text is done. Each step scrolls into view as it starts.
    - Without an ask, the stem (`OriginalText`) types alone after the beat.
    - Enter/Space or a click on the question panel finishes the typing at once. A redraw while typing with the same text (50/50, busy) leaves it alone; an answer or a text change shows everything at once.
    - The panel scrolls back to the top only when what it shows changes (new question, debrief/question tab, scenario text).
  - **Layout:** the question panel (`.question-section`, `flex-grow`, min 300 px) takes the room the cards don't need. `cardsRow` has a fixed height of 300 px before and after answering, so a flip never moves it; a face longer than its card scrolls in `cardScroll`.
    - `chapterChip` (chapter and stage, hidden without a chapter) toggles the whole `Text` with its scenario paragraph for the current question (`_showScenario`, reset per question).
  - **Debrief:** once answered, the panel's `panelTabs` (DEBRIEF / QUESTION, or Q) switch it between the question and the debrief (`explanationSection`). An answer opens the debrief (`_showQuestionAfterAnswer`, reset per question); the chapter chip switches to the question. The debrief shows, in order:
    1. `storyOutcome` (the story line)
    2. `resolutionRule`
    3. the misconception of the answer that counts ("Why it was tempting", wrong answers only)
    4. the requirements, with a ✓/✗ for the answer that counts (only with `HasRequirementMatches`)
    5. the explanation

    Each answer's source feedback is on its own card's back, not in the debrief. Sections without data are hidden.
  - `SearchPanelView` is the search modal (`searchOverlay`): a debounced text field (300 ms), a status line, result rows built in code, and arrow-key selection.
    - Each row has a section chip, a NEW / IN THIS ROUND / CURRENT QUESTION / ANSWERED chip, the `OriginalText` and the answers, never the correct one.
    - The text field is multiline only so long text wraps (it grows to 160 px, then scrolls). A trickle-down `KeyDownEvent` handler keeps Enter and ↑/↓ from the field, so they only play / move the highlighted result. Pasted line breaks become spaces.
    - Its `max-length` (8000) is above `MaxTextLength` on purpose, so whitespace is collapsed before `Normalize` cuts the text.
    - `PickOneScreen` runs the search (cancelled by the next one, by closing and on disable) and plays the chosen result via `ExamSession.PlayNowAsync(id)`. A failure keeps the modal open with a message.
    - While the modal is open, `Update` hands keys to it (Esc, ↑/↓, Enter) and the question shortcuts are off.
  - **Map modal** (`mapOverlay`, `FlowMapView`): the `mapButton` chip (MAP [M], next to the panel tabs in `meta-actions`) opens it while the current question has a flow.
    - Before answering it shows the question's map. After answering it opens on the resolution, and the QUESTION / RESOLUTION tabs (or ←/→) switch between them.
    - While it is open, `Update` hands it the keys (Esc or M close it, ←/→ switch) before any other shortcut, and the question's typing is finished.
    - It closes on a new question, a new round and the results. An answer or a 50/50 that lands while it is open rebinds it (`RefreshMap`). The view keeps its layout while the bind key (question, map, eliminated answers) is the same; a new round calls `FlowMapView.Reset`, since a question there can have the same id and a different map.
    - Laying out takes two passes. `Bind` builds the boxes (`.flow-node`, absolute, fixed width) and edge labels hidden under `map__canvas--measuring`. Once the modal is open and every box and label has a size, it runs `FlowMapModel.Layout`, then sets the boxes' and labels' `left`/`top`, the canvas size and its centring margin. A hidden element gets no layout, so the second pass waits for the modal to open. It polls every 16 ms, at most 30 times; after that, anything still unsized takes a stand-in size so the map still shows.
    - `FlowEdgeLayer` (first child of the canvas) draws the edges with Painter2D: vertical beziers through the layout's points, an arrowhead at the target, added edges thicker and green, inferred and answer edges muted, answer edges dashed (`SetDashPattern`, reset per path). Its colours are the USS custom properties `--flow-edge-*` on `.flow-edges`. Edge labels are absolute `Label`s centred on the layout's label points.
  - **Outcomes on the cards:** once answered, a card's back shows the `Consequence` of its `AnswerOutcome` (or, without an outcome, its source feedback), via `AnswerCardView.BindResolution(outcome)`. The impact chip (WORKS / PARTLY WORKS / FAILS, `card__impact--success|partial|failure`) and the **info button** (`infoButton`, "i") are in the card's header, so they show on both faces once answered; before that they are hidden. The cards show no key hints, but the keys 1–4 still work. The card also gets `answer-card--impact-*`; a picked partial answer is tinted gold and labelled "Partly works".
  - **Answer modal** (`answerInfoOverlay`, `AnswerInfoView`): the info button raises `AnswerCardView.InfoRequested`, and `PickOneScreen.OpenAnswerInfo` opens the full explanation of that answer in the criteria modal's frame, widened to 920 px: the impact chip and sections for the answer, its consequences (the `Consequence`, the beats as tagged rows, then the finding and next move), why (`Reason`), the source feedback, "Meets n of m requirements" (with `HasRequirementMatches`), "Missing" (`Gaps`, wrong answers) and the misconception ("Why it was tempting"). Sections without text are left out. The click doesn't flip the card. Esc or a click on the backdrop closes it; while it is open the question shortcuts are off. It closes on a new round, the results and the other modals, and refreshes (keeping its scroll) when the question re-renders.
  - **Card flip:** a card has two faces in `cardScroll`. `cardFront` holds the answer (and the cast chips show only on the front). `cardBack` holds the feedback or `outcomeSection`.
    - When the question is answered, `SetState` flips every card that has a back. The answer that counts goes first, and each next card waits `FlipStaggerMs` (90 ms). Afterwards a click on the card or its key 1–4 (`Toggle`) flips it again.
    - UI Toolkit has no 3D rotation, so the flip is a USS `scale` transition. `answer-card--flip-out` squashes the card to `scale: 0 1`. After `FlipHalfMs` (140 ms, matching the USS duration) the faces swap and the class comes off. A flip asked for while one runs only changes the side it lands on.
    - A new answer text in `Bind`, or an unanswered state, puts the card back on its front at once. The click that answers doesn't also flip back, because the card notes on `PointerDown` (trickle-down) whether it was already answered.
  - `AnswerCardView` binds one card's text and switches state only through USS classes (`answer-card--interactive|correct|wrong|dimmed|eliminated`). `Bind` doesn't touch state.
  - **Large icons** (`.hero-icon`): `questionIcon` in the question's chip row shows `Question.Icon`, and `cardIcon` in each card's header (`AnswerCardView.BindIcon`) shows `IconForAnswer(i)`. A question or tool without a key shows `DefaultIcon`. USS tints a card's icon by its state class.
  - `EntityStripView` fills a container with cast chips: icon + name, or icon only with `compact`. Type colours come from `entity--actor|object|concept`; `entity--action` stays for actions.
    - `RenderPrompt()` fills `questionEntities` (up to 8) with `SceneCast`, and each card's `cardEntities` (up to 4, in the header) with `ToolComponents(i)`.
    - Runtime panels show no tooltips, so compact icons have no visible name.
    - `EntityIcons` loads `Resources/EntityIcons/<key>` with a cache. `For(member)` falls back to the type; `For(key)` / `Show(element, key)` fall back to `DefaultIcon`. The icon's `background-image` is the other data-driven inline style.
  - **Icon files:** `Assets/Resources/EntityIcons/<key>.svg`, one per key of the backend's catalog. Today they are Lucide glyphs (ISC, `LICENSE.txt` there, v1.69.0) with the stroke in white so the importer has a colour and USS tints them. Don't add them by hand: add the key to the backend's `icon_catalog.py`, run its `scripts/export_game_icons.py` (writes the SVGs here) and `UPDATE_CONTRACT=1` for `tests/test_contract.py` (writes `Contract/icon_catalog.json`). `Assets/Editor/EntityIconImport.cs` imports them as `VectorImage`, and `EntityIconResolverTests` checks every catalog key loads. A key the game doesn't ship only falls back, so the backend can add keys before the game does. Changing the icon set means replacing these files under the same names.
  - `GradientElement` is a `[UxmlElement]` that draws gradients with vertex colors, because USS has no gradients.
  - Lives (`hearts`) follow `ExamSession.Lives`.
  - The header nav's other links and the other two power-ups (Freeze, Codex Lore) are **static placeholders**; they are not wired up yet.
- **Scene setup**: the menu **Tools ▸ ExamCards ▸ Setup PickOne Scene** (`Assets/Editor/PickOneSceneSetup.cs`) creates `Assets/Resources/ExamApiSettings.asset` if missing and `Assets/UI/PanelSettings.asset` (uses theme `Assets/UI/ExamTheme.tss`, scale-with-screen 1280×1024) wires the `PickOneUI` GameObject into `SampleScene`, and (`CrateBoardSetup.cs`) creates the board's tile assets and `CrateBoard` hierarchy and sets up the main camera (page colour, no HDR, no post-processing). Re-run it after changing serialized references instead of editing the scene YAML.

## UI Toolkit conventions in this project

- USS has no `box-shadow`, `gap`, or gradients. The neo-brutal hard shadows are done two ways:
  - **1–2 px offsets:** thicker right/bottom borders.
  - **3–4 px offsets:** a `.brutal.brutal--s3|s4` wrapper whose first child is an absolute `.brutal__shadow`, translated under the real `.box`.
- `name` attributes are camelCase; classes are BEM-style kebab-case. Avoid inline `style` in UXML; the only inline styles set from C# are data-driven values (progress width, an entity's icon, a map box's or edge label's position, the map canvas's size and margin, a board cell's position and size, and `safeArea`'s edges). Crate and legend colours are classes over `:root` variables, never inline.
- Labels showing exam data set `enable-rich-text="false"`, because the text can contain literal tags such as `<example>`.
- Buttons are `focusable="false"`, so Enter and Space only act through `PickOneScreen`'s key handling and don't also trigger a focused button.
- SVG icons in `Icons/` import as `VectorImage` and are referenced from USS via `url("project://database/...")`.
- Fonts: the design uses Outfit and Nunito Sans, but the project currently uses Unity's default font.

## Working with the Editor

- A running Editor can be driven with the Unity CLI: `unity status`, `unity recompile`, `unity command eval '<C#>'`, `unity command capture game_view -- --source screen --save_path ...` (the path is relative to `Assets/`, so delete what you capture), `unity command editor.playmode start|stop`, `unity command console get -- --tail 20 --level warn`, and `unity command editor invoke_menu --path "Tools/ExamCards/Setup PickOne Scene"`.
- Tests: `unity command test run --mode EditMode --filter ExamCards`, or Window ▸ General ▸ Test Runner. The EditMode tests are in `Assets/Tests/EditMode/` (asmdef `ExamCards.Exam.Tests`). `ContractTests` parse real backend responses from `Assets/Tests/EditMode/Contract/*.json`; those files are written by the backend's `tests/test_contract.py` (`UPDATE_CONTRACT=1`), which also fails when they drift, so don't edit them by hand.
- An EditMode test runs on the main thread: blocking on a task (`GetAwaiter().GetResult()`) that awaits a delay deadlocks the Editor, so use `new MockQuestionService(latencyMs: 0)` there.
- The active input handler is the Input System only (`Keyboard.current`), not legacy `Input`.

## Looking things up in the study vault (MCP)

`.mcp.json` starts the backend's `claude-exam-vault` MCP server, which reads the study vault `../claude-exam-questions` (built from the backend's database) through its search index. It is read-only here, and it needs `../exam-explainer-api` checked out next to this repo with `uv`. Run Ollama for meaning search; without it, searches use keywords only.

- **What to use it for:**
  - Real question content for mock data, fixtures and checking the UI on long or unusual questions.
  - What a question's briefing, map, strategies and resolution look like.
  - The story catalog (company, chapters in play order, stages) and the learning objectives (`catalog`).
  - Misconceptions that recur across questions (`groups`).
- **How:**
  - `search` first. It returns one hit per note, with filters `kind`, `chapter`, `objective` and `wrong_only`.
  - Then `get_note(path, sections=["Play-through"])` reads a note or just part of it. `similar` finds questions like one.
- **Caution:** question notes contain the answer key: the correct answer, the explanation, why each answer is wrong, the win/fail lines. Never put those into pre-answer data such as `Question` fixtures; the client must not hold the key. The game's own contract is still the backend's `/v2/game` JSON (`Assets/Tests/EditMode/Contract/`), not the vault's Markdown.
- Problem hubs reach the game only as key, title, order and count (see **Problems and tags**); their summaries and syntheses, and the findings' titles, stay in the vault and the study routes because they name the fix.
- If a response's `index.pending` is not empty, the index is behind the vault. Update it from the vault's session, or run `uv run --extra rag python -m claude_exam.rag index` in `../exam-explainer-api`.

## Conventions for editing

- Every file and folder under `Assets/` has a paired `.meta` file holding its GUID. Never delete or recreate a file without its `.meta`. Move or rename files so the `.meta` goes with them, ideally inside the Editor.
- `Library/`, `Temp/`, `obj/`, `Logs/`, and `UserSettings/` are generated and should not be touched or committed.
