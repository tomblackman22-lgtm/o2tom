# D5 — fidelity re-audit vs docs/o2jam-behaviour.md

**Method.** Four finder agents (windows/timing; score/jam/pills; life/gauges; long notes) compared
the behaviour doc — every constant extracted from the open2jam source — against the Core engine
and every Game-layer path feeding it, with specific attention to the features landed since the
last fidelity pass (practice rate, section loop, key-width folding, remixer, duo, ready gate).
Verification pairs: one skeptic re-deriving the arithmetic, one asking whether the divergence
changes anything a player can observe (immaterial divergences are killed as such).

**The result is the best news of the campaign: the judgement core held.** Three raw findings in
total across all four lenses; every window constant, the jam bar, the pill mechanics, the score
formula, the life table and the LN rules verified clean. Both real divergences were in feature
layers, not the engine.

---

## Confirmed, fixed in this pass

### 1. Duo never compensated hardware audio latency — the calibration self-cancelled (MEDIUM)
`DuoSession.cs` `Update`. Solo's `GameSession.Update` emits sound AHEAD of the judged clock by
the calibration offset, and its `AudioLeadMs` doc block records exactly why: the judged clock
already has the offset subtracted, so emitting ON it puts the offset on both sides of the
ear-to-press loop and cancels it. That documented, fixed solo bug was still alive in 2-player —
duo advanced its whole audio schedule against the judged clock with no lead term anywhere. The
wizard-measured ~36 ms had zero net effect in a race: sound for note T was heard at T + latency,
and a by-ear-perfect press judged late by the full latency. At 200 BPM the COOL window is
±39.8 ms, so identical hands scored COOL in solo and GOOD in duo — jam +1 instead of +2, the
pill counter reset, 100 points instead of 200+10×jam, and accuracy (which DECIDES the race)
depressed on both sides. Fixed exactly as solo does it: schedule advanced on
`judgedTimeMs + AudioOffsetMs`, judgement untouched. (Duo's rate is pinned to 1.0, so no rate
term.) The verifiers also corrected the finder's life-delta consequence: void, because duo pins
the practice gauge and life never moves there.

### 2. A section-loop lap ended before the sweep's MISS boundary below ~106 BPM (LOW)
`SectionSlice.LapEndMs` + the `LoopLap` caller. The lap's fixed 300 ms tail grace is shorter
than the beat-mode BAD window whenever BPM < ~106 (398 ms at 80 BPM), so a note skipped right at
the section end was torn down un-judged — the drill's counts omitted a MISS the full song banks
for the same inputs. A drill that under-counts misses teaches the wrong lesson. `LapEndMs` now
takes the BAD window at the lap's end (beat- or ms-mode) and uses whichever of grace/window is
longer. New Core test pins both directions (slow chart: window wins; fast chart: the 300 ms
breath never shrinks).

## Rejected (agreed)

- **OJN BPM-0 events dropped instead of entering the timing map** — the finder's premise about
  the reference was wrong: open2jam's parser filters zero-BPM events before
  `construct_velocity_tree` ever sees them, so both programs agree. STOP segments in our chart
  format remain legal and handled by BeatMap; the OJN importer matching open2jam's filter IS the
  fidelity behaviour.

## Verified clean (worth recording)

Window fractions 0.2/0.5/0.8 of 0.664 beats and the ms-mode 41/125/173; the sweep's miss
boundary; jam = 50 points (+2/+1, zeroed on BAD/MISS); pills at 15 consecutive COOLs, overflow
carried, cap 5, converting BAD→GOOD before combo/score/life; COOL = 200 + 10×jam; life 12000×rank
with GOOD healing nothing; skipped LN = exactly one MISS; head and tail each fully judged; folds,
remixes and slices keep original times so the beat judge sees identical windows everywhere; the
practice rate leaves song-time windows untouched (the real-time widening is the documented,
intended trade).
