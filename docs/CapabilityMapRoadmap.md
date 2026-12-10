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

## Iteration 2: choose and play (done)

- [x] **Picking.** A tap toggles a problem, and a domain node picks all of its problems (or drops them when all are picked). `CapabilityMapPanZoom.Tapped` reports a press that didn't drag, so a drag never picks. Picked boxes only change colour (`capmap__node--selected`, a domain partly picked `--partial`, the rest faded by `capmap__canvas--picking`), so the layout stays. A tray (`CapabilityMapTray`) shows:
  - the selection, and how many questions it holds;
  - the game type (Classic / Exploration, T);
  - every question or new only (L, when the player can learn);
  - the crate count;
  - Clear (Esc) and Start (Enter).

  The exam is the map's own (the bar's chips), and switching it drops the pick.
- [x] **Backend.** `GameRoundRequest` has two new filters:
  - `problems: list[str]`: the union of `ids_for_problem` with the old `problem`, skipping unknown keys (404 only when none is known), kept in `filters.ids` and intersected with `tag`;
  - `domain: str`: the problems the map places under that domain, through `map_placement`, the walk the map route uses too. So a domain round's `total` is the node's `question_count`.

  Tests are in `test_game_v2.py`, and the contract files are `v2_round_problems.json` and `v2_round_domain.json`.
- [x] **Counting a selection.** The count is exact for one problem or one whole domain, and "up to N" otherwise (the sum, since `shared` overlaps them) and for new only.
- [x] **Game.** `BoardFilter.Problems` and `BoardFilter.Domain`, appended at the end of the enum, because saves hold its number:
  - several keys go in `Value`, joined by commas, each once (`BoardRequest.ProblemKeys`);
  - they need no new serialized part, so they round-trip through `BoardProgress`, and older 4–8 part lines still parse;
  - `MapSelection` makes the request: one problem is the old `Problem` filter (the `problem` field), exactly one whole domain is `Domain`, anything else is `Problems`. It never names a capability.
  - The new-board modal opens a `Problems` board on the Problem tab at its first problem, and a `Domain` board on All.
- An older backend ignores `problems` and `domain` (pydantic drops unknown fields) and serves a board of any question.

## Iteration 3: progress and insight layers

- **Mastery per problem**: learned out of served. It comes either from two scoped fetches (all and `new_only`) or from a new per-problem learned count on the route.
- **Toggleable layers**: domain relations (labelled arcs), principles, and shared-question links.
- **A domain details panel**: its problem and question counts. Not the route's `summary`: it names fixes ("`auto` with a `strict` tool is the fix"), so the client doesn't read it. A panel text needs a key-safe field from the backend first.

## Iteration 4: polish

- **Input**: pinch zoom on Android, and keyboard navigation of the nodes.
- **Animation**: on opening and on selection.
- **The new-board dialog**: decide whether its other filters stay behind "More options…" or go.
- **Docs**: CLAUDE.md sections for everything above.
