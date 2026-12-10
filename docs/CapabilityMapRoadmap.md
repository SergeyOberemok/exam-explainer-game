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
- The **map comes first**. The existing new-board dialog stays reachable from it ("More options…", once "Choose board…"), so chapters, objectives, sections, tags and freeflow are still available.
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

## Iteration 3: progress and insight layers (done)

- [x] **Mastery per problem**: learned out of served, per problem and per domain, from two scoped fetches of the map (all, and `new_only`), so no backend change. `MapMastery` is learned = all − new; a key the new-only map dropped is wholly learned. Fetched each time the map shows and after a learned reset, hidden without a player or on a failure. A bar along the bottom of each box (absolute, so nothing is measured again), and a mint count on a problem wholly learned.
- [x] **Toggleable layers**: Relations [R] (arcs with an arrowhead at the domain building on the other, labelled), Shared [S] (dashed chords with the count) and Principles [P] (a list that highlights a principle's problems). The geometry is pure (`CapabilityMapLayers`) and computed from the finished layout, so it never moves a box. The choice is kept between launches.
- [x] **Answer-key rule for the layers.** Principles name fixes, and so do some relation labels. While capabilities are hidden, the principles layer is locked and relations show no labels.
- [x] **A domain details panel**, opened by the domain box's "i": problem, question and learned counts, its problems with learned / total, the domains it builds on and leads to, and (outside play) its principles and relation labels. Not the route's `summary`: it names fixes. A key-safe text field from the backend would still be needed for a description.
- [x] **Fixed on the way:** `RadialMapLayout` grew without end at view aspects around 2.3 and 2.9. A capability on the same ray as its only problem kept a fixed distance from it, and near a wide ring's corners the inset along the ray didn't clear the boxes. Insets now also take the box clearance; a sweep test covers aspects 0.8–3.2.

## Iteration 4: polish (done)

- [x] **Pinch zoom.** A second touch during a press turns it into a pinch: the zoom follows the fingers' spread and the point between them stays put, so a pinch pans too. Lifting one finger goes on panning with the other, and a pinch never taps. The maths is pure (`MapView`, with the wheel's zoom and the keyboard's reveal). It isn't tried on a device yet.
- [x] **Keyboard navigation.** The arrows move a ring over the domains and problems, to the nearest box that way on screen (`MapNavigation`); walking the tree reads worse on a radial map. The view pans to keep it in sight, clear of the layer bar and the tray. Space picks, I opens the domain panel, and Esc hides the ring before it leaves the map. A tap moves the cursor without showing it.
- [x] **Animation.** On opening, the branches fade in and the boxes grow in ring by ring from the centre; a picked box pops; fades, mastery bars and the tray ease in. Opacity and scale only, through USS transitions, so the layout never moves.
- [x] **The new-board dialog stays**, behind **More options… [N]**: chapters, objectives, sections, tags, all questions and Freeflow are only there. Its Problem tab stays too, since a `Problems` board opens on it.
- [x] **Docs**: CLAUDE.md covers all four iterations.
