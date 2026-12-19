# Question-shape patterns: roadmap

The backend labels each question with question-shape patterns (`scripts/classify_patterns.py` in `../exam-explainer-api`): `version-trap`, `near-twin`, `one-clause` (multi-select only), `evident`, `read-the-trace`, `partial` and `real-name-misused`. A pattern names the question's shape, never its fix.

## What the game has today

- Every card carries `patterns`: `{key, title, icon, summary}` in display order, from the backend's `pattern_catalog.py`. `Question.Patterns` (`PatternRef`) reads them leniently, keeps at most 4, and falls back to an older backend's `pattern/*` tags. `Question.Tags` never holds a `pattern/*` tag.
- Each crate shows one small icon per pattern between its title and difficulty bar (`crate__patterns`).
- The question view shows a chip per pattern (icon and title, lavender) at the head of its cast chips at the bottom (`questionEntities`), before answering.
- The legend lists every shape on the board, most common first: its icon, title and summary, and its crates as correct / answered / total.
- `GET /v2/game/tags` gives a pattern tag its `title` and `icon`. The new-board modal's Tag tab already shows that title, and a Tag board of `pattern/x` drills one pattern.
- The classifier's per-question `options` and `why` name wrong answers. They are part of the key and never leave the vault ledger.

## Next iterations

### 1. Pattern drill tab

- Add a **Patterns** tab to `NewBoardView`: one row per pattern with its icon, title, summary and playable count, from the extended `GameTag`.
- It starts a board through the existing `BoardFilter.Tag` with value `pattern/<key>`. That needs no new enum value and no backend change.
- The Tag tab then leaves out `pattern/*`.
- The tray of the capability map could offer "drill this shape" for the patterns of the picked problems.

### 2. Lower weight for `evident`

At least two of an evident question's wrong answers are bad on their face, so the question is easier than its difficulty says.
- `GoldReward.For` gives one difficulty step less for it (never below one step).
- Score, learned status and streak stay as they are.
- A resumed board recomputes gold from its sessions, so a save from before the change shows the new total.
- Optionally the backend leaves evident questions out of the secret-crate pool, which today takes the hardest questions.

### 3. "1 of 2 right"

A multi-select question scores all or nothing, which the backend decides.
- Once scored, count the correct `CountedPicks` against `CorrectIndices`. Show "1 of 2 right" as a debrief line, and optionally on the crate's badge.
- No scoring change.
- It pairs with `one-clause`, whose trap is taking a sensible-looking wrong pick as the second answer after finding the first.

### 4. Results per pattern

The results overlay (and the legend, which already counts them) shows accuracy per pattern on the board, for example "Near twin 1/3". The player then sees which shapes catch them. Over time this could feed mastery per pattern, the way `MapMastery` counts learned questions per problem.
