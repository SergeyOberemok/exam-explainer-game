# Refactor roadmap: feature modules

The goal: each feature can be read, tested and changed in its own folder. The rules for features, views and `Common/`
are in `CLAUDE.md` (**UI modules**).

## Where it started

`PickOneScreen` was one class of 3,729 lines in four partial files. It held every feature's state, requests, keys and
rendering. Each modal had its own copy of the open/close code and of the small element helpers.

## Done

1. **Common module.** One modal base, one key priority list, one request scope, one set of element helpers. The UI is its
   own assembly (`ExamCards.UI`).
2. **Small features:** settings, server, learned, flag, legend, quests, new board, search, answer info, question map.
3. **Big features:** capability map, campaign and story walk, board and saves, question. `CapabilityMapView` is split into
   boxes, opening and cursor.
4. **Coordinator.** `PickOneScreen` (about 670 lines) makes the features, wires them, and starts, loads and ends games.
5. **API layer.** `GameQuestionMapper` has a file per feature; its code is unchanged.
6. **Tests.** `ExamCards.UI.Tests` covers the common module and makes the features over the real UXML.

## Bugs found and fixed on the way

- Saves restored from the server could push newer local ones out of the 20 kept, because trimming went by file time. It
  goes by when the game was played now, and a restored save is swapped in like any other.
- Closing the server window during a connection test left its Test button disabled.
- The score, gold and answered count worked out for every unopened crate whether it was sealed, which walks the whole
  board each time.

## Next, when the code is touched anyway

- `ApiQuestionService` (427 lines) implements eight interfaces. Its save sync, flags and learned questions could be
  their own classes over the shared `GameApiClient`.
- `GameQuestionDtos` (940 lines) could be split by feature like the mapper.
- `NewBoardView` (about 500 lines) could give its list of values its own view.
- `PickOne.uxml` and `PickOne.uss` still hold every feature. They could become a template and a sheet per feature.
- Loading a game (`LoadGame` to `ShowWhereLeft` in `PickOneScreen`) could become its own class, tested without the screen.
