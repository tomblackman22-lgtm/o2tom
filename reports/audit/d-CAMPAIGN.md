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
| D4 | State-machine sweep (State × PauseState × keyboard × mouse; Esc ladders; modals over modals) | ✅ DONE | `bfc5dd8` · findings in `d4-findings.md` · 20 distinct defects, 4 HIGH; 17 fixed, 3 deferred with reasons |
| D5 | Fidelity re-audit vs docs/o2jam-behaviour.md (windows, pills, jam, life, LN, score) | ✅ DONE | `7fa70f9` · findings in `d5-findings.md` · core CLEAN; 2 feature-layer divergences fixed |
| D6 | Charter / Python tooling (analyze_history, similarity index, generators, drills) | ✅ DONE | `b011d30` · findings in `d6-findings.md` · 13 fixed; 1 client-side defect recorded for D8 |
| D7 | Docs accuracy (HOW_TO_TEST.md, brief-v3, behaviour doc vs the code as it is now) | ✅ DONE | `82d0a9c` · findings in `d7-findings.md` · 39 applied + 1 stale CODE comment fixed |
| D8 | Build the top unbuilt proposals (ghost replay, drill-from-results, session card, handicap suggestion, sticker shelf) | READY | all seven audit areas are clean |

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
- **Session 4 (9 Aug, overnight):** **D4 completed** — `bfc5dd8`. Session 3 left D4 marked IN
  PROGRESS with no findings file, so it was re-run from scratch: 64 agents, 0 died, 29 findings,
  **0 killed** — a 0% kill rate against D1-D3's 1/3/4, so every finding was re-checked by hand
  before implementation and the dedup was done by hand too (the lenses converged on the same bug
  from different lines six times, which the automatic file:line key missed every time). 29 raw →
  20 distinct defects; 17 implemented, 3 recorded as decisions rather than misses.
  The headline is one shape repeated: **the keyboard and the mouse disagree about what a modal
  is.** Four of the five overlays are modal to exactly one device. The duo level box blocks the
  mouse and not the keyboard, so P walked out of it into the profile picker with its undo snapshot
  still holding the DUO profile's key widths — and closing it afterwards wrote them into whichever
  player had just been selected. Search blocks the keyboard and not the mouse, so a row click
  started a run in a state no key sequence can reach. The Theme Studio refused to open over a live
  search field but, once open, outranked it — Enter went to its action row and factory-reset the
  theme, saved before the key came back up. Two cost data: Esc at the 2-player ready gate degraded
  into an ordinary pause whose "Enter — end song" banked a 0–0 phantom into the permanent
  head-to-head record, and the practice rate followed you from one song (and one player) to the
  next, silently barring a full-speed run from its own personal best. Nine new harness checks, 138
  unit tests, all five suites, both photo tours, family files byte-identical. D5 started.
- **Session 4 (9 Aug, daytime):** **D5 completed** — `7fa70f9`. The best news of the campaign:
  the judgement core held — three raw findings across four lenses, every constant verified clean.
  The two real divergences were feature-layer: duo never compensated hardware audio latency (the
  documented-fixed solo self-cancelling-offset bug, still alive in 2-player — by-ear COOLs judged
  GOOD in a race), and a section-loop lap ended on a flat 300 ms grace that is shorter than the
  BAD window below ~106 BPM, tearing down a skipped end-note un-judged. D6 started.
- **Session 5 (9 Aug, afternoon):** **D6 completed** — `b011d30`. Two launches: the first lost all
  four finders to a session limit and returned an **empty result**, which is not a clean bill —
  the campaign nearly recorded it as one. The re-run's finders completed; 16 verifiers then died
  on **usage credits**, stranding six findings that were hand-judged rather than dropped. Theme:
  every parity break is a copy that was right when it was written — chord detection pooled across
  runs (so replaying a chart made 100% of its notes "chords"), practice runs dropped from the
  progress list the game keeps them in, RELEASE events filtered on BGM channels the game plays,
  and D3's JSON-null class alive on the Python side. One defect is recorded rather than fixed:
  8-bit keysounds are decoded unsigned by the index and read as SIGNED by Godot in the client —
  the client is the wrong side, and it wants a listen-test, so it is queued for D8. D7 started.
- **Session 5 (9 Aug, evening):** **D7 completed** — `82d0a9c`. 39 doc inaccuracies applied across
  five documents, and — the point of the area — **a stale CODE comment found by a docs audit**:
  `GameSession.cs` claimed Mia moves to the letter row at 4+ keys, directly above the key-hint
  logic, so reconciling it would have "fixed" correct code and left her pressing dead keys. The
  dangerous class was well represented: the Theme Studio doc still described scoping that was
  removed *because* it created dead rows; the behaviour doc's rate-vs-windows row said the
  question did not arise; brief-v3's M5 acceptance demanded a pitch-preservation the design
  deliberately rejects; visual-direction still specified key beams, a playfield progress bar, a
  COMBO label and a left-edge gauge, all overruled. The combo bullet that once recruited two
  agents into re-adding the −1 was fusing a replicated rule with a not-replicated one under one
  banner — now split and separately labelled.
  **Also this session, outside the area:** the 8-bit keysound defect D6 recorded rather than
  fixed was measured (RMS 0.993 vs 0.010 on a real sample; 285 such samples in the first 40 songs)
  and fixed in `bfbb4c7` — every 8-bit sample in the library had been playing as full-scale
  distortion. **All seven audit areas are now clean; D8 is the build round.**
