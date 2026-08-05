# b — expert progression: what Tom's practice is missing

Designer: expert-progression. Scope: Tom only (Mia's side is another lane's). Nothing here is a bug
fix and nothing here changes judgement, note colours, lane rendering or key layouts.

## What I read

- `client/src/Core/PlayLog.cs` — `RunSummary`, `DuoRunSummary`, `ReplayFileModel`, `PlayHistory`
- `client/src/Core/StatsAggregator.cs` — `StatsAggregate.Build`, `BuildInsights`, `DensityBand`
- `client/src/Core/HitRecorder.cs` — `HitRecord` (the raw judgement row)
- `client/src/Game/Main.Results.cs` — `DrawResults`, `OpenStats`, `DrawStats`
- `client/src/Game/Main.Menu.cs` — `BuildMenu`, `LoadBests`, `SortView`, `Similarity`, `ApplyFilter`
- `client/src/Game/Main.cs` — `Activate`, `BeginRun`, `RestartSession`, `SaveRunArtifacts`, clocks
- `client/src/Game/AudioClock.cs`, `client/src/Core/JudgeEngine.cs`
- `charter/analyze_history.py` (all 446 lines), `charter/build_similarity_index.py`
- `docs/brief-v3.md` §5.3 + the M7 milestone row
- `reports/shots/results.png`, `reports/shots/menu.png`, the live `history.jsonl`

## Honest verdict on the analytics as they stand

The analytics are **better than a wall of numbers, but they are lifetime-pooled and difficulty-blind,
and the loop from "here is your weakness" to "here is the thing you played about it" is not closed.**

Three specific findings behind that verdict:

1. **`RunSummary` does not record the chart's level.** Fields are title, difficulty *name*
   (`HX`/`NX`/`EX`/`C34`), keys, judgements, combo, jams, mean, σ, failed. The level number —
   the only thing in a 2,145-chart library that says how hard a chart actually is — is known at play
   time (`DiffSlot.Level`, drawn on every menu row) and is thrown away. Everything downstream then
   has to pretend all charts are equally hard. The clearest symptom is in
   `StatsAggregator.cs:274`, where the trend insight literally asks the player a question it has the
   data to answer: *"Recent accuracy dip: 82% → 78% — fatigue, or charts got harder?"*

2. **The two most actionable insights are silently truncated.** `BuildInsights` can emit nine;
   `DrawStats` renders `s.Insights.Take(7)`. The rules run in a fixed order, so the two that fall off
   the end are always the last two added: the **speed ceiling** ("accuracy collapses at 8-10 nps")
   and the **tilt/cascade** rate. Those are the two an expert would act on. Meanwhile "Timing is
   centred (+0.3 ms) — calibration is good" always survives, and it is the one that never needs
   acting on.

3. **The training packs are a dead end in practice.** They *are* generated and they *do* appear —
   `menu.png` shows `[TRAINING] Drill: Chords (tom)` etc. at the top of the list. But: they only
   exist if Tom remembers to run `python charter\analyze_history.py` in a terminal (the stats screen
   even declines to hint at it — `Main.Results.cs:574`); nothing in game says when they were
   generated or what they target; nothing measures whether drilling the thing moved the thing; and
   the drills are hard-pinned to a 120 BPM 8th-note grid (`analyze_history.py:36-38, 309-320`) — about
   4 nps. If his measured ceiling is 8-10 nps, the drill is not at the speed the weakness lives at.
   `drill_columns` is also documented as "no jacks", so the one pattern most likely to be behind a
   "weak finger" reading is the one pattern never drilled.

Beyond that: **section practice does not exist.** `docs/brief-v3.md` §5.3 lists section looping as
required practice tooling and M7 is "Practice suite: looping, replays, error histogram, per-column
breakdown" — replays, histogram and per-column all shipped; looping did not. `E` (endless) restarts
the *whole* song. Every clock starts at zero (`MonoClock.Start`, `AudioClock.Start`); there is no seek
anywhere in the codebase. For a player who fails one 8-second burst in a 2-minute chart, that is the
single biggest missing tool.

What I checked and am **dropping because it already exists**: per-column accuracy (results + stats),
error scatter vs time (results density band), early/late split, previous-best comparison and NEW BEST,
per-chart run counts and best/latest accuracy (stats chart table), grade counts, total hours, jam and
best-combo lifetime totals, LN head-vs-tail, chord-vs-single, cascade/tilt, density bands, replay
files, offset wizard, custom difficulty via the remixer, favourites, and audio-similarity "sounds like
this". I am not re-proposing any of them.

---

## P1 — A session card: what to work on tonight

**Problem.** History is a flat list of runs with no notion of a sitting. Tom plays for hours; the
stats screen answers "how have I ever played", never "how did tonight go". And because insights are
emitted in rule order and cut at seven, the ceiling and tilt findings — the two that change what he
does next — are the two that get dropped.

**Proposal.** Sessionise the history (a gap > 30 min starts a new session) and put a **SESSION** block
at the top of the stats screen, above `insights`. Rank insights by measured effect size instead of
rule order, and promote exactly one to a headline "TONIGHT: …".

**Sketch.**
- `StatsAggregate` gains `List<PlaySession> Sessions` (start, end, runs, judged, mean/σ over that
  window's replays, best chart) built by walking `runs` ordered by `PlayedAt`, splitting on a
  30-minute gap. Pure C#, no new data.
- `Insight` gains `double Weight`. Each rule sets it to how far the measurement is from its own
  threshold (e.g. ceiling rule: `ProblemRate - 0.20`; column rule: `worst - best`; bias rule:
  `|mean| / 10`). `Insights` is sorted by `!Positive` then `Weight` descending. `DrawStats` renders
  the top 7 of a ranked list, so the ceiling and cascade findings can no longer be cut by ordering.
- The block reads, at 64px margin above `insights`:
  `SESSION · 14 runs · 1h22m · acc 87.4% (last session 85.1%) · σ 24.3 ms (26.9)`
  then one line in the profile accent: `TONIGHT: accuracy collapses at 8-10 nps — rate-down and build up`.
- Session-over-session comparison uses only charts present in **both** sessions when there is at
  least one; otherwise it prints "no shared charts — not comparable" rather than a misleading delta.

**Why it matters.** He asked for "consistent mistakes… so we can build training packs". A ranked,
sessionised headline is that request answered in one line instead of nine unranked ones. And it is the
only change here that makes the existing analysis land better without collecting anything new.

**Files.** `client/src/Core/StatsAggregator.cs`, `client/src/Game/Main.Results.cs` (`DrawStats`),
`tests/` (new `SessionSplitTests.cs`, `InsightRankTests.cs`).

**Effort: medium. Risk: low.** Pure aggregation over data already loaded; no schema change, no
gameplay path touched.

---

## P2 — Record what the chart was: level, note count, hi-speed (schema 3)

**Problem.** `RunSummary` has no level. Every difficulty-aware question is therefore unanswerable
today: what level can I actually clear; is this week's dip real or did I pick harder charts; what
should I try next. `DiffSlot.Level` is on screen on every menu row and is discarded the moment the run
is saved.

**Proposal.** Bump `RunSummary.Schema` to 3 and add `level` (double), `notes` (int, the chart's note
count) and `hiSpeed` (double). Then add an **accuracy-vs-level** panel to the stats screen with a
fitted ceiling line.

**Sketch.**
- `PlayLog.cs`: three `[JsonPropertyName]` properties, defaulting to `0`/`-1` for schema-1/2 lines.
  `RunSummary.Build` takes `level`, `notes`, `hiSpeed`; `Main.cs:1446` passes
  `_currentSlot?.Level ?? 0`, `_session.Chart.Notes.Count`, `_settings.HiSpeed`.
  `LoadAll` leaves old lines at 0 — every consumer must test `Level > 0` before using it, exactly the
  way `DuoRunSummary.HandicapKnown` already guards its schema-1 lines.
- Stats screen, replacing nothing: a 400×140 scatter under "accuracy per run", x = level 1-60,
  y = accuracy, one 2px mark per run with `Level > 0`. Overlay the **90% line** and label where it
  crosses: `CEILING · you last held 90% at level 31`. Runs with no level are counted in a
  `"n runs before levels were recorded — not plotted"` footnote.
- Results screen: append the level to the existing title line — `Gargoyle HX · Lv 31` — and, when
  there are ≥5 runs at that level, `your median at Lv 31 is 88.2%`. That single line turns a bare
  accuracy into a judgement about whether the run was good *for him*.

**Why it matters.** It is the smallest change with the largest downstream unlock: P3, P7 and any
future "am I improving" question all need it, and every day it is not recorded is a day of history
that can never be re-derived. Nothing in the 715-song library is comparable without it.

**Files.** `client/src/Core/PlayLog.cs`, `client/src/Game/Main.cs` (`SaveRunArtifacts`),
`client/src/Core/StatsAggregator.cs`, `client/src/Game/Main.Results.cs`,
`charter/analyze_history.py` (read the new fields), `tests/PlayLogTests.cs`.

**Effort: small. Risk: low.** Additive JSON fields; the loader already tolerates missing ones.

---

## P3 — Improvement over weeks, difficulty-controlled

**Problem.** "Am I getting better?" is currently answered by one line — first-half vs second-half mean
accuracy across the entire history — and by a 400-point downsampled per-run trend line. Both mix a
level-12 warm-up with a level-38 attempt, so the number moves when his *song choice* moves. Over
weeks that is noise, not progress.

**Proposal.** A **PROGRESS** panel: the last 8 ISO weeks, one row each, with a *paired same-chart*
accuracy delta — the median, over every chart played in both weeks, of (best accuracy this week −
best accuracy that week). Difficulty cancels out because each pair is the same chart at the same width.

**Sketch.**
- `StatsAggregate` gains `List<WeekRow> Weeks` — `{ IsoWeek, Runs, Hours, MedianAccuracy, MedianSigma,
  PairedDeltaVsPrev, PairedChartCount }`. Grouping key is `ISOWeek.GetWeekOfYear(PlayedAt)` +
  year. `PairedDeltaVsPrev` is null when `PairedChartCount < 3`, and the row then prints `—` rather
  than a number built from one lucky chart.
- Drawn as a table on the stats screen, right column, under the density bands:
  ```
  WEEK      RUNS   HRS   ACC    σ      SAME-CHART
  2026-W31   61   4h12  86.9%  25.1    —
  2026-W32   88   6h40  84.2%  23.4   +1.8pp (11 charts)
  ```
  The point of that layout is that `ACC` can fall while `SAME-CHART` rises — which is exactly what a
  good week of pushing into harder material looks like, and today it reads as a regression.
- `TotalPlayMs` is currently derived from replay records only (the last 200 runs). Hours per week
  should come from the history line instead: `notes`/`level` land in P2, and run duration can be
  taken as `last NoteT − first NoteT` per replay when present, else the slot's `DurationSec`. Where
  neither exists, print run counts and omit hours for that row rather than inventing a duration.

**Why it matters.** It is the only honest answer to the question he will actually ask after a month,
and it survives the fact that his song choice changes week to week. It also needs no new capture — it
runs on the history file he already has.

**Files.** `client/src/Core/StatsAggregator.cs`, `client/src/Game/Main.Results.cs`,
`charter/analyze_history.py` (same table in the markdown report), `tests/` (new `WeekProgressTests.cs`).

**Effort: medium. Risk: low.**

---

## P4 — Name the pattern, not just the finger

**Problem.** The analysis vocabulary is: column, LN head, LN tail, chord, single, local density,
cascade. That is enough to say "your K column is weak" but not enough to say *why*. For a 7-key expert
the usual causes are **jacks** (repeats in one column), **trills** (fast alternation between two
columns) and **hand imbalance** — none of which are measured. Worse, `analyze_history.py:302` documents
`drill_columns` as deliberately jack-free, so if jacks are the weakness the generated pack trains
around it.

**Proposal.** Add three pattern classes to `StatsAggregate` (and the Python mirror), and a matching
drill.

**Sketch.**
- In `StatsAggregate.Build`, inside the existing time-ordered walk over `ordered` (which already
  computes local NPS and the cascade window, so this is one more pass over data already in cache):
  - **jack**: previous judged note in the *same* column within 180 ms → count judged/problems.
  - **trill**: this note and the note two back share a column, and the one between is a different
    column, all within 180 ms → judged/problems.
  - **hand balance**: split columns by the played width's left/right halves (`KeyLayout.LabelsFor`
    already gives the row; centre key at odd widths counts to neither) → problem rate per hand.
  - Guard every one on `Keys > 0`, exactly as the existing column insight does — a jack rate pooled
    across widths is meaningless because the fold changes which notes land in one column.
- Three new insight rules, weighted per P1:
  `"Jacks are the leak — 21% problems on repeats vs 7% elsewhere. Drill: Jacks"`,
  `"Trills cost you — 18% vs 7%"`,
  `"Right hand is 2.3× the left — 15% vs 6.5%"`.
- `analyze_history.py` gains `drill_jacks` (paced repeats on the two worst columns, tempo ramped
  bar by bar) and a `--include-jacks` note in `drill_columns`.

**Why it matters.** "Weak finger" is often a mislabelled pattern weakness, and a pattern is drillable
in a way a finger is not. This is the difference between the analytics being interesting and being
the thing that tells him what tonight's twenty minutes should contain.

**Files.** `client/src/Core/StatsAggregator.cs`, `client/src/Game/Main.Results.cs` (one more stats
block), `charter/analyze_history.py`, `tests/` (new `PatternDetectionTests.cs`).

**Effort: medium. Risk: low.** Everything runs on `HitRecord` fields that already exist.

---

## P5 — Close the loop on the training packs

**Problem.** The packs are generated out-of-band, are undated, are unexplained, and nothing ever
checks whether they worked. The stats screen deliberately says nothing about them
(`Main.Results.cs:574`). They also run at ~4 nps regardless of the ceiling the same script just
measured.

**Proposal.** Three things, all small: a manifest, an in-game panel, and drills that scale to the
measurement.

**Sketch.**
- `analyze_history.py:write_drills` also writes `client/charts/training/manifest_<profile>.json`:
  ```json
  {"generatedAt":"2026-08-05T01:12:00","profile":"tom","keys":7,
   "drills":[{"file":"drill_columns_tom.o2t.json","targets":"columns J+K",
              "measuredAt":{"J":0.141,"K":0.118},"nps":6.0}]}
  ```
- Stats screen gains a **TRAINING** block (left column, under `insights`):
  ```
  TRAINING          generated 12 days ago
  Keys J+K   was 14.1% → now 8.3%   best 91.2%   ×6
  LN releases was 19.0% → now 18.4%  best 84.0%   ×2
  Chords      —                      never played
  ```
  "now" is the current pooled rate for the same measurement; "best/×n" comes straight from `_bests`
  keyed by the drill's chart key. A manifest older than 14 days, or one whose `keys` no longer matches
  the profile's width, prints `stale — re-run charter/analyze_history.py` in muted text. That is the
  honest version of surfacing it: the game states the fact, it does not pretend to a button it does
  not have.
- Press `D` on the stats screen → return to the menu with `_searchQuery = "[TRAINING]"` and
  `ApplyFilter()`. That is a two-line reuse of the existing search path and it is the whole
  discoverability fix.
- Drill tempo: `write_drills` picks BPM from the measured ceiling instead of the constant 120 —
  target notes/sec = the first band where the problem rate exceeded 20%, so an 8-10 nps ceiling
  generates an 8th-note drill at 240 BPM rather than 120. The generator already writes its own
  `bpm_map`, and the drills are keysound-free (they borrow `audio/song.wav`), so the only constraint
  is that the audio is a bed, not a click track — document that the drill audio does not follow the
  chart tempo, or generate silence for the higher tempos.

**Why it matters.** The packs are the concrete thing he asked for and right now they are the least
visible feature in the game. "was 14.1% → now 8.3%" is the only place in the whole product where the
game would tell him that practice worked.

**Files.** `charter/analyze_history.py`, `client/src/Game/Main.Results.cs` (`DrawStats`,
`OpenStats`), `client/src/Game/Main.Menu.cs` (the `D` jump), `charter/tests/test_analyze_history.py`.

**Effort: medium. Risk: low.** The stale-manifest path and the missing-manifest path both have to
degrade to "nothing drawn", which is the same shape as the existing `_audioSimilar` null handling.

---

## P6 — Practise the twelve seconds you actually failed

**Problem.** The brief calls for section looping (`docs/brief-v3.md` §5.3, M7); it is the one item of
the practice suite that never shipped. `E` loops the whole song. There is no seek in the codebase —
`MonoClock.Start` sets the epoch to now and `AudioClock.Start` calls `_player.Play()` with no offset —
so a two-minute chart with one bad burst costs two minutes per attempt. This is the tool a serious
player uses more than every screen in this document combined.

**Proposal.** **Loop the worst window.** On the results screen, one key re-enters the same chart
looping a time range with a two-bar lead-in, at his current hi-speed, not scored and not written to
history. The range is picked automatically from the run that just ended, and is nudgeable.

**Sketch.**
- Window selection needs no new data: `_session.Recorder.Records` is in memory and carries `NoteT`
  and `Tier`. Slide a 12-second window over it and take the one with the most `Bad|Miss`; snap the
  start back to the nearest beat via `Chart.Timing.BpmMap`, and back off two further bars for the
  run-in. Show it on the results density band as a bracket under the existing scatter — the band is
  already time-proportional (`xFrac`), so the bracket is two `DrawRect` calls.
- Playback: add `Start(double fromMs)` to `IClock`. `MonoClock` sets
  `_startUsec = Time.GetTicksUsec() - (ulong)(fromMs*1000)`. `AudioClock` calls
  `_player.Play((float)(fromMs/1000))` — the preview path at `Main.Menu.cs:680` already proves seek
  works on this player.
- Chart state: before the first tick, walk `Engine.AllNotes` and set `State = NoteState.Done` on
  every note with `Chart.TailT < fromMs`, without emitting a `JudgeEvent`. `JudgeEngine`'s per-column
  cursor (`JudgeEngine.cs:74`) and `GameSession`'s `_drawStart` (`GameSession.cs:439`) both already
  skip a leading run of `Done`, so nothing else changes. Fast-forward `_bgmIndex` past BGM events
  before `fromMs` the same way.
- Loop: when `judgedTimeMs > endMs`, `_keysoundBank.StopAll()`, rebuild the session from the retained
  `_keysoundPlayable` exactly as `RestartSession` already does, and start again at `fromMs`. Keep a
  rolling strip of the last 8 laps' accuracy in the corner. **No history line, no replay file, no
  personal best** — `SaveRunArtifacts` is simply not called, which is the same gate `Autoplay`
  already uses.
- Keys: results screen `L` = loop worst window; in-loop `[`/`]` move the window a bar, `+`/`-` grow
  and shrink it, `Esc` back to results.

**Why it matters.** It converts every failed run into a targeted drill *on the actual music*, which
is strictly better than a synthetic 120 BPM pack — and it is the reason a player with 715 songs and
hours to spend improves at a specific chart rather than just re-rolling it.

**Files.** `client/src/Game/AudioClock.cs` (`IClock.Start(double)`), `client/src/Core/JudgeEngine.cs`
(a `SkipBefore(double)` helper), `client/src/Game/GameSession.cs` (BGM index fast-forward, lap strip),
`client/src/Game/Main.cs` (`BeginRun` offset, the loop tick, the no-save gate),
`client/src/Game/Main.Results.cs` (bracket + `L` action), `tests/` (new `SectionLoopTests.cs` —
`SkipBefore` marks exactly the right notes and emits no judgements).

**Effort: large. Risk: med.** It touches the clock and the judge, which is where all 128 tests live —
so the honest first slice is **keysound (OJN) songs only**, where `RestartSession` already rebuilds
from a retained bank and the clock is a `MonoClock` with no hardware seek to get wrong. Library/BMS
songs (which need a real `AudioClock` seek) come second, and if the seek proves unreliable that half
can be dropped without losing the feature for the songs he actually plays.

---

## P7 — "Play this next": a chart queue built from the ceiling, not from the alphabet

**Problem.** 715 songs, 2,145 charts, and the menu's answer to "what now" is seven sort orders and a
search box. The `S` similarity key sorts by how songs *sound* (`reports/similarity.json`) — a lovely
listening tool, and useless for practice: it will happily put a level-8 chart next to a level-40 one
because the timbre matches. There is no way to ask "something a bit harder than what I can hold" or
"something that stresses the thing I'm bad at".

**Proposal.** A **PRACTICE** difficulty tab (a fifth tab beside EX/NX/HX/CUSTOM, Tom only) that
reorders the library by *practice fit* rather than title, using data already parsed at `BuildMenu`.

**Sketch.**
- Every `OjnChartInfo` already carries `Level`, `NoteCount` and `DurationSeconds`
  (`OjnParser.cs:120-122`), so **average notes/sec = `NoteCount / DurationSeconds`** is free for all
  2,145 charts — no new index, no extra parse. Store it on `DiffSlot` as `Nps` at build time.
- Fit score, computed once per `ApplyFilter`:
  - **level band**: prefer `ceilingLevel .. ceilingLevel + 3`, where `ceilingLevel` is the highest
    level with ≥3 runs at ≥90% (from P2). Falls back to "the level of your best-ever run" when P2's
    field is still empty on every line.
  - **density fit**: prefer charts whose `Nps` sits just above the measured comfort band and below
    the collapse band (the `DensityBand` figures the stats screen already computes).
  - **novelty**: charts with no entry in `_bests` for this width score higher; charts played in the
    last 7 days score lower, so the tab does not just hand back tonight's rotation.
- The row's data column (which already re-labels itself per sort mode, `Main.Menu.cs:1359-1365`)
  shows `nps` in this tab, and the detail pane gains one line: `fit · +2 levels · 7.1 nps · unplayed`.
- The `S` key is untouched. Where it becomes useful for practice is one extra line in the detail
  pane when a similar-sort is active: `same sound · Lv 34 (+3) · 9.2 nps — above your ceiling`, so a
  timbre recommendation at least declares whether it is playable tonight.

**Why it matters.** It is the difference between a music library and a training library. The data is
already in memory; the only thing missing is the question. And it directly answers the thing that
actually limits an expert with a huge collection — not "can I play this", but "which of these 2,145
is worth the next twenty minutes".

**Files.** `client/src/Game/Main.Menu.cs` (`DiffSlot.Nps`, a `PracticeTab`, `SortView`/`ApplyFilter`,
the detail pane), `client/src/Game/Main.cs` (`TabCount` — Mia must not get this tab, same guard the
CUSTOM tab already uses), `client/src/Core/StatsAggregator.cs` (expose `ComfortNps`/`CeilingNps`),
`tests/` (new `PracticeFitTests.cs`).

**Effort: medium. Risk: low.** Depends on P2 for the level band to be exact; degrades to a
density-only ranking without it.

---

## Sequencing

P2 first and today — every day it is not recording levels is history that cannot be reconstructed.
Then P1 (makes the existing analysis land), P4 (names the real weakness), P3 (the weeks view), P5
(closes the loop on the packs). P6 is the biggest win and the biggest job; it is worth starting once
the cheap ones are in, and worth slicing to OJN-only first. P7 last, because it reads best once P2 has
a few weeks of levelled runs behind it.
