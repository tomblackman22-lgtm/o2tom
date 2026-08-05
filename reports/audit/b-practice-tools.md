# b — practice tools

Design round, 5 Aug 2026. Brief: propose PRACTICE tooling that does not exist yet. No bug fixes, no
tidying. Every proposal is checked against what is already in the tree first.

Tom's stated goal from the first conversation was *to get better* — "consistent mistakes, particular
notes I'm missing, so we can build training packs". The game measures him beautifully and then hands
him almost nothing to practise **with**.

---

## 0. What already exists (checked, so nothing below duplicates it)

| Practice feature | Status | Where |
|---|---|---|
| Offset calibration wizard | **EXISTS** | `Main.Options.cs`, F8 from menu |
| Error histogram (early/late) | **EXISTS** | `Main.Results.cs:213-228` |
| Per-note hit error over the song | **EXISTS** | `Main.Results.cs:194-211` — ±120 ms marks over the density waveform |
| Per-column accuracy breakdown | **EXISTS** | `Main.Results.cs:280-305`, `StatsAggregator.cs:236-250` |
| LN head-vs-tail, chord-vs-single | **EXISTS** | `StatsAggregator.cs:191-194` |
| Density-band "speed ceiling" | **EXISTS** | `StatsAggregator.cs:284-290` |
| Tilt / cascade rate | **EXISTS** | `StatsAggregator.cs:293-299` |
| Custom difficulty (thin/intensify) | **EXISTS** | `Core/Ojn/ChartRemixer.cs`, `C` on the menu |
| Practice gauge (cannot fail) | **EXISTS** | `GaugeMode.Practice` |
| Endless (whole-song loop) | **EXISTS** | `E` on the menu, `Main.cs:789-798` |
| Replay **recording** | **EXISTS** | `Main.cs:1455-1475` |
| Targeted drill generation | **EXISTS, but see P4** | `charter/analyze_history.py:297-395` |
| **Rate modifier (slow-down)** | **MISSING** | README:32 "pending"; brief §5.2 |
| **Section loop (A–B)** | **MISSING** | README:32 "pending"; brief §5.3 |
| **Replay playback / ghost** | **MISSING** | replays are write-only — see P3 |
| **Lane isolation** | **MISSING** | see P5 |
| **Warm-up** | **MISSING** | see P6 |

Two of those gaps are not merely absent — the game *advises Tom to use them*:

- `StatsAggregator.cs:281` — `"Spread is wide (σ {…} ms) — slow a chart down and groove the rhythm"`
- `StatsAggregator.cs:288` — `"Speed ceiling: accuracy collapses at {…} density — rate-down dense charts and build up"`
- `StatsAggregator.cs:249` — `"{key} column is your weak finger … Drill it."`

The stats screen gives instructions for three tools the game does not have.

---

## 1. The finding that unblocks everything: the rate mod is cheap here

`docs/brief-v3.md:185-187` is why the rate mod was never built:

> Rate modifier — changes actual playback speed. … **Pitch must be preserved.** Rubber Band or
> SoundTouch. Naive resampling is unusable above ~1.1×.

**That requirement does not apply to this library.** Every one of the 714 songs in
`C:\Users\you\Downloads\Music` is an O2Jam `.ojn`/`.ojm` pair, and every OJN path in the client ends
at `_clock = new MonoClock()` (`Main.cs:1153`, `Main.cs:1198`, `Main.cs:1394`). There **is no backing
track**. `KeysoundBank.Play` (`KeysoundBank.cs:222-245`) fires one pooled `AudioStreamPlayer` per
note and per BGM slice; `GameSession.Update` (`GameSession.cs:193-209`) schedules those against song
time. The music is not a stream to be stretched — it is a **schedule of events**.

So a rate change is:

```
MonoClock.CurrentMs advances at   rate × real time
every pooled voice gets           PitchScale = rate
```

That is an exact tape slowdown. Nothing needs time-stretching, because slices lengthen by the same
factor as the gaps between them — so there are **no gaps at any slice length**, which is the one
artefact I was worried about (`KeysoundBank.cs:12` describes BGM as "overlapping multi-second
slices"). Pitch drops, exactly as `0.7× no-pitch-correction` does in Etterna and osu!, which is what
players overwhelmingly use for practice anyway.

And the backing-track path gets it nearly free: `AudioClock.RawMs()` reads
`_player.GetPlaybackPosition()`, which already advances at `PitchScale × real time`, so setting
`_player.PitchScale` scales the clock as a side effect. (Two terms in that expression are *real*
time and must be scaled by hand: `GetTimeSinceLastMix()` and `GetOutputLatency()`.)

**The honest cost.** `JudgeEngine` is untouched — it never sees a rate, the same 128 tests pass
unchanged, and `BeatJudge`'s windows come from the chart's own BPM map, which is also untouched. But
song time is now slower than wall time, so a press that is Δ *real* ms off a note reads as `Δ × rate`
ms off in song time: **the effective real-time windows widen by 1/rate**. That is inherent to any
rate change in any game. It means a rate ≠ 1.0 run is not comparable to a 1.0 run and must not
silently own a personal best. See P1's sketch for the containment.

---

## 2. Proposals

### P1 — Rate slider (tape slowdown), 0.60–1.50× in 0.05 steps
**For:** both (Tom's numeric surface here, Mia's word surface in P7)

**Problem.** The stats screen tells Tom to slow charts down twice, in two different insights, and
there is no way to do it. His only lever for a chart that is too fast is `C` (custom level), which
*deletes notes* — the exact opposite of what "groove the rhythm" means. At hi-speed 4-5 on HX charts,
the pattern he cannot read at 100% is one he could read perfectly at 75%.

**Proposal.** `[` `]`… no — those are taken by combo styles. Use `,` / `.` in-song (free) to step the
rate, `Shift+,` / `Shift+.` to jump to 0.75× / 1.00×. HUD gets one line under `SPEED 4.0×` in the
left strip: `RATE 0.75×` — and it is drawn in the accent, not muted, whenever it is not 1.00, because
a rate you forgot you set is a corrupted practice session.

**Sketch.**
- `MonoClock` gains `Rate` with accumulate-on-change so time stays monotonic:
  `_baseMs += (now − _epoch)/1000 × _rate; _epoch = now; _rate = r;` and
  `CurrentMs => _baseMs + (now − _epoch)/1000 × _rate`.
- `KeysoundBank.SetRate(float r)` writes `PitchScale = r` on all 112 pooled players and stores `r` so
  `Play()` sets it on voices it stole. `AudioClock` sets `_player.PitchScale` and divides
  `GetTimeSinceLastMix()`/`GetOutputLatency()` back out.
- `Main.cs:1345` — `double judged = _clock.NowMs - _settings.AudioOffsetMs;` — the offset is a *real*
  ms hardware constant against a now-scaled clock, so it becomes `AudioOffsetMs * rate`. Missing this
  is a silent 33.3 ms → 25 ms offset error at 0.75×, i.e. more than the whole COOL window at high BPM.
- `RunSummary` gains `[JsonPropertyName("rate")] double Rate = 1.0` (schema 3; absent = 1.0 on every
  existing line, same pattern `Keys` already uses at `PlayLog.cs:41-42`).
- `PlayHistory.PreviousBest` (`PlayLog.cs:220-225`) filters `s.Rate == 1.0`. `_newBest`
  (`Main.cs:1486`) can then never fire off a slowed run.
- Results SESSION line (`Main.Results.cs:252-255`) prints the rate; at ≠1.0 the hero adds
  `practice rate — not a record`.
- `analyze_history.py`: exclude `rate != 1.0` runs from the column/timing tables (they'd bias the
  early/late mean toward zero) but keep them in the per-chart progress list.

**Why it matters.** It is the single most-used practice tool in every serious rhythm game, the brief
already asked for it, and the reason it was deferred turns out not to apply to Tom's library.

**Files.** `client/src/Game/AudioClock.cs`, `client/src/Game/KeysoundBank.cs`,
`client/src/Game/Main.cs` (PlayingInput, BeginRun, SaveRunArtifacts), `client/src/Game/GameSession.cs`
(HUD line + shortcuts card), `client/src/Core/PlayLog.cs`, `client/src/Game/Main.Results.cs`,
`charter/analyze_history.py`, `tests/PlayLogTests.cs`.
**Effort:** medium. **Risk:** low–med (the offset-scaling term is the one that bites).

---

### P2 — Section loop (A–B), the thing a rhythm player uses most
**For:** Tom

**Problem.** Gargoyle HX is 1539 notes. If the twelve bars at 1:40 are the ones costing him the
chart, his options today are: play from the top (110 s to reach the section, one attempt), or turn on
Endless, which replays the *whole song* (`Main.cs:789-798`). Both cost about a hundred seconds of
material he already plays clean for every four seconds of the material he cannot. That ratio is why
he is not improving on it.

**Proposal.** Loop points are set **from the pause overlay**, which is exactly where Tom already is
at the moment he decides "I need to loop this bit" — `Ctrl` pauses and freezes the playhead, `L` marks
start, `Ctrl`-resume, `Ctrl`-`L` again marks end and drops into the loop; `Shift+L` clears. Each lap
starts `leadIn` (2 bars, computed from the BeatMap) before the start point, reusing the existing 3-2-1
countdown overlay. Loop laps write **no** history line and **no** replay — they are not runs.
Composes with P1: loop at 0.75×, then 0.9×, then 1.0×.

> **Key choice matters here.** `L` is a *gameplay* key at 6 and 7 widths (`KeyLayout.Keys7`), so it
> cannot be a live in-song binding. Gating it on the pause state — `case Key.L when _pause ==
> PauseState.Paused:` — is the pattern `Main.cs:1284` and `:1288` already use for Enter, and it
> removes the collision entirely rather than working around it. `,` and `.` (P1's rate steps) are
> free at every width and are confirmed unused anywhere in `client/src`.

**Sketch.**
- New `client/src/Core/SectionSlice.cs` — pure Core, no Godot:
  `Slice(OjnPlayableChart src, double fromMs, double toMs)` → a new `OjnPlayableChart` where
  - notes with `T` in `[fromMs, toMs]` are kept **with their original times** (do not rebase — the
    BPM map and the beat-based judge must stay honest);
  - an LN whose head is before `fromMs` is **dropped whole**, not clipped (a clipped LN would be a
    tail the player is asked to release without ever having pressed the head — `JudgeEngine.Release`
    at `JudgeEngine.cs:121-125` returns null for it and the sweep would then bank a phantom MISS);
  - notes outside the window are demoted to `BgmEvent`, precisely as `ChartRemixer.ThinNotes`
    (`ChartRemixer.cs:87-90`) already does, so the music before and after the section still plays;
  - BGM events are kept in `[fromMs − leadIn, toMs]`.
- `MonoClock.StartAt(double ms)` — one line: set `_baseMs = ms` instead of 0.
- `Main.cs` gains `_loopFrom/_loopTo` and a `LoopLap()` that calls the existing `RestartSession()`
  machinery with the sliced playable. Nothing new is loaded: `_keysoundPlayable` and `_keysoundBank`
  are already resident, which is why the restart path at `Main.cs:1384-1396` is the right hook.
- Draw: the right HUD block already has a density sparkline with a playhead
  (`GameSession.cs:734-755`). The loop region is two 1 px accent verticals plus a 1 px accent
  underline between them on that same rect — about six lines, no new layout.
- `Main.Harness.cs` gains `--autotest-loop`: set a loop over a known 4-bar window of the test chart,
  run three laps headless, assert the note count judged per lap is identical and that no history line
  was appended.
- Kid-proofing: `L` joins the `A B E G V` denylist for Mia.

**Why it matters.** It converts a 110-second attempt cycle into a 6-second one on the only bars that
matter. Nothing else in this list changes practice throughput by an order of magnitude.

**Files.** new `client/src/Core/SectionSlice.cs`, new `tests/SectionSliceTests.cs`,
`client/src/Game/AudioClock.cs` (`StartAt`), `client/src/Game/Main.cs`,
`client/src/Game/GameSession.cs`, `client/src/Game/Main.Menu.cs` (denylist),
`client/src/Game/Main.Harness.cs`, `HOW_TO_TEST.md`.
**Effort:** medium. **Risk:** med — the LN boundary rule is the whole risk and the "drop whole" rule
retires it.

---

### P3 — Beat your ghost: read the replays back
**For:** Tom

**Problem.** There are six replay files on this machine right now, each holding every judged note's
column, tier, chart time and signed delta (`HitRecorder.cs:6-16`). **Nothing ever plays them back.**
`ReplayFileModel.FromJson` has exactly one caller — `Main.Results.cs:430`, which pools them into
lifetime averages. The comparison against a previous run is one grey line of four numbers
(`Main.Results.cs:233-237`) shown *after* the attempt is over. While Tom is playing, he has no idea
whether he is ahead of his best; and afterwards he knows he lost 14 notes but not **where**.

**Proposal.** Two halves, one data source.

1. **Live.** Under the density sparkline: `vs BEST +14` / `−6`, in accent for ahead and muted for
   behind. The number is *this run's judged-COOL-equivalent count minus the ghost's at the same chart
   position* — one cursor walk, no re-simulation, no second engine.
2. **After.** The results waveform (`Main.Results.cs:194-211`) already plots this run's error marks.
   Overlay the ghost's BAD/MISS positions as muted grey ticks pinned to the top of the same rect.
   Where Tom's coloured marks are clean and the grey ticks are dense, he improved; where both are
   dense, that is the section to hand to P2.

**Sketch.**
- `PlayLog.cs` gains `GhostTrack.Build(ReplayFileModel) → (double[] noteT, byte[] tier)` sorted by
  `noteT`, plus a running `double[] cumulativeScoreEquivalent`.
- Ghost eligibility is strict and already fully recorded: same `ChartKey` (which is
  `title|difficulty|NK` — `PlayLog.cs:38-39`, so width is included), `Rate == 1.0` (P1), not
  autoplay. If nothing qualifies, the line simply is not drawn — no placeholder.
- Loaded in `BeginRun` (`Main.cs:972`) beside the existing `_prevBest` fetch at `Main.cs:1223`, which
  already finds the right run; add `.ReplayFile` resolution against `user://replays`.
- Ghost advance is a single `while (gi < n && ghostT[gi] <= songMs) gi++;` in `GameSession.Update`.

**Why it matters.** The data has been on disk since August 1st and has never once been shown to the
player who generated it. This is the highest value-per-line item in the list — a live PB race and a
where-did-I-lose-it map, both from a file that already exists.

**Files.** `client/src/Core/PlayLog.cs`, `client/src/Game/Main.cs`,
`client/src/Game/GameSession.cs`, `client/src/Game/Main.Results.cs`, `tests/PlayLogTests.cs`.
**Effort:** medium. **Risk:** low.

---

### P4 — "Drill this song" from the results screen
**For:** Tom

**Problem.** The drill generator is genuinely thoughtful — it folds source columns correctly per key
width (`analyze_history.py:53-72`), it refuses to name a weak lane it has not measured
(`worst_columns`, :282-294), and it balances the filler cycle so 3-key drills do not hand half the
drill to the strong lane (:297-320). But:

1. **It lives outside the game.** Tom must alt-tab, run `python charter/analyze_history.py`, then F5
   in the menu (`analyze_history.py:442`). Nobody does that between attempts.
2. **Every drill is 120 BPM eighths over `charts/audio/song.wav`** (`analyze_history.py:36-37`, 386-389).
   Steady eighths against a synthetic click share nothing with Mad Moon Sonata at its real tempo. The
   *pattern* Tom is failing is not "the F lane" in the abstract — it is a specific shape at a
   specific tempo in a specific hand position.

**Proposal.** `D` on the results screen: **drill this song**. Take the run that just finished, find
the worst four 4-bar windows by problem rate straight out of `_session.Recorder.Records` (already in
memory, no file read), and build one playable chart that is **those windows, from this song, with
this song's keysounds**, each repeated twice with two bars of rest between. Then start it.

**Sketch.**
- New `client/src/Core/DrillBuilder.cs`: `FromRun(OjnPlayableChart src, BeatMap map,
  IReadOnlyList<HitRecord> records, int windows = 4)`. Bucket records into 4-bar windows via
  `BeatMap.GetBeat`, rank by `(miss + bad) / total` with a minimum of 8 judged notes per window (the
  same "don't report an unmeasured lane" discipline `worst_columns` already applies), take the top N
  in **chart order**, and concatenate them using `SectionSlice` from P2. Deterministic: same records
  in, same drill out.
- Not recorded to history (it is not the chart). Header reads `DRILL — <song> <diff>` so it can never
  be mistaken for a run in the results screen.
- The existing Python drills stay. They are the right tool for a *cold* weakness across every song;
  this is the right tool for the song in front of you.

**Why it matters.** It closes the loop the whole analytics stack was built for, in the two seconds
after the run, without leaving the game — and it practises the real music, which is the difference
between a drill Tom uses and a drill Tom reads about.

**Files.** new `client/src/Core/DrillBuilder.cs`, new `tests/DrillBuilderTests.cs`,
`client/src/Game/Main.Results.cs`, `client/src/Game/Main.cs`.
**Depends on:** P2 (`SectionSlice`).
**Effort:** medium–large. **Risk:** med.

---

### P5 — Lane isolation: play a real chart with only the weak fingers
**For:** Tom

**Problem.** `StatsAggregator.cs:249` says *"F column is your weak finger — 14% problem rate. Drill
it."* The only thing that word "drill" can currently mean is the synthetic 120 BPM sweep from P4's
complaint. There is no way to play **a real chart** with only the weak lanes live. Left-hand-only and
single-lane runs are standard practice everywhere and the demotion machinery to do it is already
written.

**Proposal.** One row on the pause overlay: `LANES — all / left hand / right hand / weakest two`.
Choosing anything but `all` restarts the run with the unselected lanes' notes **demoted to BGM** —
so the song still sounds complete, and only the chosen lanes are Tom's to hit. "Weakest two" reads
the same `worst_columns` ranking the stats screen already computes.

**Sketch.**
- `ChartRemixer.ThinNotes` (`ChartRemixer.cs:74-94`) already contains the entire mechanism: keep a
  note, or push `new BgmEvent(note.T, sound.SampleId, sound.Volume, sound.Pan)` and drop it. A
  sibling `KeepLanes(OjnPlayableChart src, bool[] lanes)` is that loop with `lanes[note.Col]` as the
  predicate — about 20 lines, no new concepts.
- `BeginSession` already rebuilds a session from a modified playable (custom level does exactly this
  at `Main.cs:1136-1152`), so the restart path needs no new plumbing.
- Lane masks are per *fold width*: at 3 keys "left hand" is lane 0 alone. Resolve against
  `_settings.Keys`, after the fold, using `KeyLayout.LabelsFor` for the label so the overlay names
  keys the player actually has.
- Not recorded to history — a half-lane run is not the chart.

**Why it matters.** It is the smallest, most certain item here: it reuses an existing, tested
demotion path and it makes the game's own top insight actionable for the first time.

**Files.** `client/src/Core/Ojn/ChartRemixer.cs` (new `KeepLanes`), `tests/RemixerTests.cs`,
`client/src/Game/Main.cs` (pause overlay row + restart), `client/src/Game/GameSession.cs` (a
`LANES: S D` chip in the left strip so an isolated run can never be mistaken for a full one).
**Effort:** small. **Risk:** low.

---

### P6 — Warm-up ladder before a serious attempt
**For:** Tom

**Problem.** `StatsAggregator.cs:274` already fires `"Recent accuracy dip: {…} — fatigue, or charts
got harder?"` and cannot tell which — it has no notion of *where in a session* a run sat. Meanwhile
the first chart of every session is played on cold hands, and σ is the statistic that shows it: the
four runs in `history.jsonl` go 60.3 → 73.7 → 23.6 → 43.7 ms, a spread of 3× across one evening on
one machine at one offset. Burning a PB attempt on a cold hand is a wasted evening.

**Proposal.** `W` on the menu: a three-chart warm-up ladder built from Tom's own history — one chart
he has already S-ranked (confidence), one at the density band the stats call comfortable
(`DensityBands`, `StatsAggregator.cs:285`), one at the band they call the ceiling (:284). 60 seconds
of each, taken from the densest part of the chart, then one screen with **one number**: σ over the
ladder against lifetime σ, and a plain sentence — *"hands are warm"* or *"still cold — one more"*.

**Sketch.**
- 60-second excerpt = `SectionSlice` (P2) centred on `argmax` of the existing
  `ChartAnalysis.DensityCurve` (`ChartAnalysis.cs:10`), which every chart already computes on load.
- Selection is pure and testable: `WarmUp.Pick(List<RunSummary>, StatsAggregate) → ChartKey[3]`.
  Needs ≥10 runs with replays; below that the menu row is drawn but greyed with *"needs more play
  history"* rather than silently picking badly.
- Not recorded to history.

**Why it matters.** It answers the one question the trend insight can raise but not resolve, and it
stops the first attempt of the evening from being the throwaway one.

**Honest note.** This is the softest proposal in the set. The problem is real and measured; the
specific ladder shape (3 charts, 60 s, these three criteria) is a design invention and should be
treated as a first draft Tom will want to change.

**Files.** new `client/src/Core/WarmUp.cs`, new `tests/WarmUpTests.cs`,
`client/src/Game/Main.Menu.cs`, `client/src/Game/Main.cs`, `client/src/Game/Main.Results.cs`.
**Depends on:** P2 (`SectionSlice`).
**Effort:** medium. **Risk:** med.

---

### P7 — Mia: "how fast the song goes"
**For:** Mia

**Problem.** Mia has exactly one lever when a song she loves is too fast for her: play a lower
difficulty, which **takes her notes away**. `ChartRemixer.ThinNotes` demotes the melody she is trying
to play into the background — she hears the tune she wanted to hit and does not get to hit it. She is
six; "this song is too fast" is the most likely reason she stops playing one, and the game currently
answers it by giving her less of the song.

**Proposal.** P1's rate scale, on her options screen, in her words. One row beside the existing
`"How fast the notes fall"` (`Main.Options.cs:562`):

> **How fast the song goes** — `normal` · `a bit slower` · `much slower` (1.00 / 0.85 / 0.70)

Nothing else changes: every note is still there, the real music still plays, stars still work
(`StarsFor`, `Main.Results.cs:321-322` — accuracy thresholds, and she cannot fail regardless). The
pitch drops when it slows, which for a six-year-old is *funny*, and worth leaning into rather than
apologising for.

**Sketch.**
- Add `"How fast the song goes"` to `KidOptionRows`; `OptionValue` returns the word, left/right steps
  through the three values, stored as `Settings.Rate` per profile.
- Tom's numeric slider and her word row write the same field.
- It must **not** appear on her duo race screen: a race where one side is at 0.7× is not a race, and
  `DuoRunSummary.MatchedLevels` (`PlayLog.cs:122`) is the existing precedent for refusing to call
  unlike things comparable. Force rate 1.0 in duo, or record it per side and let the results card say
  the race was uneven — the code already knows how to say that.

**Why it matters.** It is the only lever that makes a song easier for her **without deleting the part
she wants to play**, and it turns her favourite-song wall from "pick something else" into "let's slow
it down".

**Files.** `client/src/Game/Settings.cs`, `client/src/Game/Main.Options.cs`,
`client/src/Game/Main.Duo.cs` (duo guard).
**Depends on:** P1.
**Effort:** small. **Risk:** low.

---

## 3. Suggested order

`P1 → P2 → P3` are independent of each other and are the three the README already calls pending.
`P5` is the cheapest thing on the list and can land any time. `P7` is a small surface on P1. `P4` and
`P6` both sit on P2's slicer and should wait for it.

`P1`, `P2`, `P3`, `P5` between them are the whole of brief §5.3's outstanding list, and none of them
touch `JudgeEngine`, `ScoreState`, `Judgement`, lane colours, layout or the hit-line structure.
