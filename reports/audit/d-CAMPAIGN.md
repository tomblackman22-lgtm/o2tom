# Audit campaign D — the weekend deep clean

**Tom's brief (7 Aug):** multiple sessions purely on auditing, optimizing and improving the game
and project. One area at a time so a token limit never loses work; each area is audited, verified,
implemented, validated and **committed before the next begins**. This file is the campaign state —
any session picks up at the first area not marked DONE.

## How to resume (for a future session)
1. Read this file. Find the first area not marked ✅ DONE.
2. Each area runs: multi-agent audit (finders with distinct lenses → adversarial verification)
   → implement confirmed findings in the main lane → full gate → commit → mark the area here.
3. The full gate is: `dotnet test tests/o2Tom.Core.Tests.csproj` plus the five headless suites
   (`--smoke --autotest --autotest-ojn --autotest-duo --autotest-input`, each needs the ` -- `
   separator) and, for visual changes, `--shots` / `--shots-duo` with the duplicate-frame check.
4. Never `| Out-Null` a build. Never SendMessage a completed agent. Lanes own files exclusively.
5. Area findings and decisions land in `reports/audit/d<N>-*.md` as they happen (crash-safe).

## Areas, in priority order

| # | Area | Status | Notes |
|---|------|--------|-------|
| D1 | Adversarial hardening of the round-C features (practice rate, section loop, ready gate, boot-gate fix, studio scoping, list landing) | ✅ DONE | `8063276` · findings in `d1-findings.md` · 11 defects, 4 of them HIGH |
| D2 | Performance & allocation audit (draw paths, per-frame LINQ/strings, caches, redraw policy) | ✅ DONE | findings in `d2-findings.md` · 4 fixed, 3 confirmed-and-deferred with reasons |
| D3 | Data integrity & crash-safety (settings/history/replay/shared-file writes, corruption recovery, migration) | ✅ DONE | `1e27047` · findings in `d3-findings.md` · 4 confirmed + JSON-null class + 2 hand-judged, all fixed |
| D4 | State-machine sweep (State × PauseState × keyboard × mouse; Esc ladders; modals over modals) | IN PROGRESS | |
| D5 | Fidelity re-audit vs docs/o2jam-behaviour.md (windows, pills, jam, life, LN, score) | PENDING | regression check after heavy feature work |
| D6 | Charter / Python tooling (analyze_history, similarity index, generators, drills) | PENDING | |
| D7 | Docs accuracy (HOW_TO_TEST.md, brief-v3, behaviour doc vs the code as it is now) | PENDING | stale docs actively recruit agents into re-breaking things |
| D8 | Build the top unbuilt proposals (ghost replay, drill-from-results, session card, handicap suggestion, sticker shelf) | PENDING | only when audit areas are clean |

## Session log
- **Session 1 (7 Aug, overnight):** campaign created. D1 started.
- **Session 2 (8 Aug):** D1 re-run from scratch (session 1 left no findings file) and **completed**
  — `8063276`. 35 agents, 15 findings, 1 killed, 11 distinct defects fixed. The headline: the
  practice-rate guard added in 5b7c161 lived in a method no client code has ever called, so a
  slowed run was the personal-best bar for every full-speed attempt; the tested code was not the
  running code. Nine new assertions, 137 unit tests, all five suites, both photo tours. Also
  proved the gate no longer rewrites `user://o2tom_library.json` (Tom's 33.3 ms calibration and
  the last-played stamp were byte-identical before and after a full run). D2 started.
- **Session 2 (8 Aug), continued:** **D2 completed.** 35 agents, 15 findings, 3 killed. The
  headline: pausing sets `_pause` and never `_state`, so a paused song kept the in-song 1000 fps
  cap and redrew the whole playfield indefinitely — a core pinned for an image that cannot change.
  Also the offset wizard's per-frame LINQ at 1000 fps, a text-measurement memo for every key hint
  on every screen, and the results screen's frozen strings (one of which formatted `DateTime.Now`
  per frame and so relabelled a run's date at midnight). Three real findings were deliberately
  **not** changed — the immediate-mode `Zone()` closures and `DrawStats`' LINQ — with reasons
  recorded in `d2-findings.md` so they read as decisions rather than misses. D3 started.
- **Session 3 (8 Aug, daytime):** **D3 completed** — `1e27047`. 28 agents (5 died at a session
  limit; their two orphaned findings were hand-judged and both implemented). Headlines: a picker
  key-nudge could factory-reset a quarantined profile over its live `.bak`; `--autotest` ran with
  saves enabled and wrote the test chart into Tom's real settings on quit — the gate now proves
  every suite leaves the family's files byte-identical by hash. The realism verifiers killed four
  findings individually ("no writer can produce that byte pattern") that were one class —
  .NET 8 assigning JSON `null` over non-nullable initializers — and the class was closed at every
  load boundary instead. D4 started.
