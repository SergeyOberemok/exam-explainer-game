# Capability map: roadmap

The backend serves the vault's "Claude capability map" at `GET /v2/game/capability-map`
(`../exam-explainer-api/src/claude_exam/api/routers/game_v2.py`). It sends:

- a root ("Claude") and 13 **domains**: `key`, `title`, `summary`, `order`, `problem_count`, `question_count`
- their **capabilities** (`title`), each with its **problems**: `key`, `title`, `order`, `colour` (the crate colour slot), `count` (served questions) and `principles`
- `relations` (domain → domain, labelled), `principles` (domain × principle counts) and `shared` (problem pairs that list the same questions)

It takes the same scope query as `/problems`: `assessment_type`, `kind`, `max_answers`, `player_id` and `new_only`.

**Answer-key caveat.** Capability titles name the fix. Show the map only outside play: never show the capabilities while a question they cover is unanswered.

**The goal.** Opening the game, or starting a new one, shows this map as a full page. The player picks one or more domains or problems, and a game type (Classic "exam" or Exploration), and goes to a board of those questions.

**Decisions taken:**

- The map is **radial**, like the wiki's mindmap: "Claude" in the centre, domains on a ring, capabilities and problems fanned outwards. Problems take their crate colours.
- The **map comes first**. The existing new-board dialog stays reachable from it ("Choose board…"), so chapters, objectives, sections, tags and freeflow are still available.
- **Every launch shows the map.** When a board save exists, the map has a **Resume board** button.
- **Capability titles are hidden while a board is unfinished**, whether the board is loaded or saved for resuming. Domains and problems still show.
- **Rounds will take several problems or a domain.** This is a backend change in iteration 2.

## Iteration 1: depict the map (done)

- [x] Backend: `v2_capability_map.json` synced into `Assets/Tests/EditMode/Contract/`. The existing fake has 2 domains, a relation, a principle and a problem with no question. Adding a shared pair would give Q1 a second problem and change every card fixture, so `shared` and colour -1 are covered by hand-built DTOs in `CapabilityMapTests`.
- [x] Domain:
  - the `CapabilityMap` model, and `ICapabilityMapSource`, an opt-in interface on the question services;
  - `CapabilityMapVisibility`, the answer-key rule;
  - `RadialMapLayout`, a pure radial tidy tree that grows until no boxes overlap.
- [x] API client: the DTOs, the lenient mapper `GameQuestionMapper.ToCapabilityMap`, and `ApiQuestionService.GetCapabilityMapAsync`. The mock service builds a small map from its catalog.
- [x] UI: the `capabilityMapView` page (`capmap__*` classes) with a Painter2D edge layer, pan (drag), zoom (wheel, + / − / 0) and Fit.
- [x] Screen:
  - launch opens the map; Resume board runs today's resume path;
  - New Game opens the map, and Choose board… opens the existing dialog;
  - on the map, Esc goes back to a loaded board and E switches the exam;
  - saving a server refetches the map.
- [x] Tests: mapper and contract, layout (no overlaps on a full-size synthetic map), URL and query, the visibility rule.
- [x] CLAUDE.md: a section on the capability map page.

## Iteration 2: choose and play

- **Picking.** A click toggles a problem, and a domain node selects all of its problems. A tray shows:
  - the selection;
  - the exam;
  - the game type (Classic / Exploration, T);
  - the crate count;
  - Start.
- **Backend.** `GameRoundRequest` gets two new filters:
  - `problems: list[str]`: the union of `ids_for_problem`, stored in `filters.ids` as today and intersected with `tag`;
  - `domain: str`: the map's problems under that domain.

  Contract tests cover both.
- **Counting a selection.** The tray can't add problem counts together, because `shared` overlaps them. Either the map route counts a selection, or the round's `total` is used and the tray says "up to N".
- **Game.** `BoardFilter.Problems` and `BoardFilter.Domain`:
  - several keys go in `Value`, joined by commas (keys are kebab-case);
  - it must round-trip through `BoardProgress` resume, and older 4–8 part lines must still parse;
  - one problem still sends the old `problem` field.

## Iteration 3: progress and insight layers

- **Mastery per problem**: learned out of served. It comes either from two scoped fetches (all and `new_only`) or from a new per-problem learned count on the route.
- **Toggleable layers**: domain relations (labelled arcs), principles, and shared-question links.
- **A domain details panel**: its problem and question counts. Not the route's `summary`: it names fixes ("`auto` with a `strict` tool is the fix"), so the client doesn't read it. A panel text needs a key-safe field from the backend first.

## Iteration 4: polish

- **Input**: pinch zoom on Android, and keyboard navigation of the nodes.
- **Animation**: on opening and on selection.
- **The new-board dialog**: decide whether its other filters stay behind "More options…" or go.
- **Docs**: CLAUDE.md sections for everything above.
