# a-fidelity-deep — line-by-line audit of the O2Jam fidelity contract

Scope: `docs/o2jam-behaviour.md` read in full, then every documented constant, window, rule and edge
case checked against `client/src/Core/Judgement.cs`, `ScoreState.cs`, `JudgeEngine.cs`, `BeatMap.cs`,
and the call sites that feed them (`GameSession.cs`, `DuoSession.cs`, `Main.cs`, `OjnConverter.cs`,
`Bms/BmsParser.cs`, `charter/generate_from_audio.py`).

The reference clone at `_reference/open2jam/` was re-read directly rather than trusting the doc:
`src/org/open2jam/game/judgment/BeatJudgment.java`, `TimeJudgment.java`, and
`src/org/open2jam/render/Render.java:976-1008` (`check_keyboard`), `1019-1084` (`check_judgment`),
`1136-1210` (`handleJudgment`), `1252-1265` (`nextNoteKey`).

---

## Part 1 — what is CORRECT (verified against the Java source, not just the doc)

These were all checked character by character and match. Recording them so a later round does not
re-litigate them.

| Rule | Doc | Implementation | Verdict |
|---|---|---|---|
| Beat windows 0.2 / 0.5 / 0.8, divided by 0.664 | §1.2 | `Judgement.cs:34-57` | EXACT, incl. `<=` at every boundary |
| ms windows 41 / 125 / 173 | §1.3 | `Judgement.cs:66-83` | EXACT |
| Sign convention (positive = early) | §1.1 | `CalculateHit` = note − press | EXACT |
| `accept` = `hit <= BAD` (signed, no lower bound) | §1.4 | `Judgement.cs:46, 72` | EXACT |
| `missed` = `hit < -BAD` (strict) | §1.4 | `Judgement.cs:48, 74` | EXACT |
| No PERFECT tier | §2 | `JudgementTier` has four members | EXACT (structurally unreachable) |
| One press consumes at most one note, earliest first | §1.4 | `JudgeEngine.NextNote` + cursor | EXACT; matches `nextNoteKey` |
| Combo on COOL/GOOD, break on BAD/MISS | §3.1 | `ScoreState.cs:124-132` | EXACT |
| Pill-converted BAD keeps the combo | §3.1 | conversion happens before the combo block | EXACT (same order as `setNoteJudgment`) |
| Combo shows the FULL count, threshold 2 | §3.1 owner ruling | `GameSession.cs:704, 724` | Correct per LOCKED ruling — leave alone |
| Jam bar limit 50, +2 COOL / +1 GOOD | §3.2 | `ScoreState.cs:27, 68, 75` | EXACT |
| Unpilled BAD and MISS zero the bar **and** the jam chain | §3.2 | `ScoreState.cs:91-92, 99-100` | EXACT — verified `jamcombo_entity.resetNumber()` in both arms of the Java switch |
| Rollover: bar → 0, jam counter +1 | §3.2 | `ScoreState.cs:109-113`, after the score add | EXACT order |
| Pills: 15 consecutive COOLs, max 5, `-= 15` not zeroed | §3.3 | `ScoreState.cs:115-119` | EXACT, including the `pills < 5` gate on the decrement |
| GOOD / BAD / MISS reset the consecutive-COOL counter | §3.3 | all three arms | EXACT |
| Life 12000 × {2,3,4}; COOL +96 / +48 on Hard; GOOD 0; BAD −240; MISS −1440; clamped | §3.4 | `ScoreState.cs:52-54, 70, 92, 102, 143` | EXACT |
| Rank comes from the OJN difficulty index | §3.4 | `Main.cs:1089` `(Rank)slot.OjnDiff` | Correct |
| Score 200 + 10×jam / 100 / 4 / −10 clamped at 0 | §4 | `ScoreState.cs:72, 77, 86, 93, 103` | EXACT, including `score >= 10 ? -10 : -score` |
| LN head and tail each fully judged (two of everything) | §5.1 | `Press` + `Release` both call `Apply` | EXACT |
| Skipped LN = exactly ONE miss | §5.2 | `JudgeEngine.cs:159-163` sets `Done`, tail never judged | EXACT |
| Early LN release judged by how early, not auto-MISS | §5.3 | `JudgeEngine.cs:122-126` | EXACT |
| Hold past tail + BAD → tail MISS | §5.4 | `JudgeEngine.cs:143-151` | EXACT |
| No per-frame re-check between head and tail | §5.5 | only `Release` / overtime touch the tail | EXACT |
| Variable BPM: window follows the BPM *at the note* | §1.2 | `BeatMap` piecewise-linear, STOP = BPM-0 segment | EXACT; `ChartModel.Validate` correctly permits interior BPM 0 and rejects it at either end |
| 1500 ms lead-in, measure = 4 beats | §6 | `OjnConverter.cs:27-28, 49`, `BmsParser.cs:181` | Correct **for OJN and BMS** (see F2 for library charts) |
| Autoplay hits at exactly 0 offset | §6 | `GameSession.cs:247, 254` press at `note.Chart.T` | Correct (untested — see F7) |

One deliberate, benign divergence worth recording so nobody "fixes" it: open2jam updates
`maxcombo_entity` **inside** `handleJudgment`, i.e. *before* the combo increments
(`Render.java:1203-1206`), so its max combo also runs one behind. `ScoreState.cs:126-127` updates it
after the increment and therefore reports the true maximum. That is the same family as the
`combo − 1` display quirk the owner ruled against in §3.1, and the two must agree. **Leave as is.**

---

## Part 2 — findings

### F1 — a note inside a held long note cannot MISS until the hold resolves

`client/src/Core/JudgeEngine.cs:153`

`Sweep` walks each column from the cursor. When the head of the queue is `Holding` it checks the LN
tail and then `break`s. Every note behind that LN — including notes whose own time has already gone
past the late-BAD edge — is invisible to the sweep for as long as the hold is alive (up to
`tailT + BAD`).

open2jam does not have this: `check_judgment` runs over **every** note entity each frame
(`Render.java:1019-1084`), so a `NOT_JUDGED` note behind an `LN_HOLD` one misses on time.

Reachable on real charts: `OjnConverter.cs:90-96` explicitly emits the warning
`"tap inside open LN, col {col}"` — the pattern exists in genuine O2Jam data and is preserved. It
only survives at 7 keys (at 3-6 keys `DuoChart.ToLanes` drops notes landing inside an active hold,
`DuoChart.cs:107`), so this is Tom's problem, not Mia's.

Observed sequence today: hold an LN from 1000→3000 in column 3 with a tap at 2000 in the same
column. The tap should MISS at ≈2266. Instead the LN tail scores COOL at 3000, and the tap MISSes at
the next frame after that — combo breaks, −1440 life and the MISS word all land a full second late
and *after* a COOL, which reads as the game randomly punishing a note you just hit.

Fix (in `Sweep`, in the `Holding` branch, before the `break`):

```csharp
// the hold pins the cursor; later notes in this column must still be able to MISS on time
List<PlayNote> rest = _columns[col];
for (int i = _cursor[col] + 1; i < rest.Count; i++)
{
    PlayNote later = rest[i];
    if (later.State != NoteState.NotJudged) continue;
    if (!_judge.Missed(_judge.CalculateHit(later.Chart.T, songTimeMs))) break;
    JudgementTier lt = _score.Apply(JudgementTier.Miss);
    later.State = NoteState.Done;
    later.HeadTier = lt;
    (events ??= new List<JudgeEvent>(4)).Add(
        new JudgeEvent(col, lt, double.NaN, IsLnTail: false, songTimeMs, later.Chart.T));
}
break;
```

`NextNote` is untouched, so `Press` still refuses to consume anything while a column is held —
which is what `nextNoteKey` does (it returns the `LN_HOLD` note itself). Test to add: LN 1000→3000
col 2 plus a tap at 2000 col 2, press the head at 1000, `Sweep(2300)` must produce one non-tail
MISS.

---

### F2 — charts generated from Tom's own audio have no 1500 ms lead-in

`charter/generate_from_audio.py:142` (`t=round(o.time_ms, 3)`), `:93` (`first_beat_ms` is accepted
and never used), `:94` (`bpm_map=[BpmPoint(0.0, bpm)]`)

Doc §6: charts start with a fixed **1500 ms** delay before beat 0 (`DELAY_TIME`, `Render.java:76`).
`OjnConverter.cs:28,49` honours it (`DelayTimeMs = 1500`, `timer` starts there) and
`Bms/BmsParser.cs:181` honours it (`leadInMs = 1500`), and both are covered by tests
(`OjnTests.cs:42`, `BmsTests.cs:35`). The audio generator does not: it writes raw librosa onset
times, and `shutil.copy2` copies the source audio verbatim, so chart time == audio position from
sample zero.

Consequence at the default settings: the field's lead distance is `_judgeY / (130 × HiSpeed)` beats
(`GameSession.cs:40, 500`), ≈4.8 beats ≈2.4 s at 120 BPM and HiSpeed 1.0. Every onset earlier than
that spawns already below the top of the field; an onset at 200 ms is drawn ~50 px above the judge
line on the very first frame and has to be hit 200 ms later. Solo never gets a countdown
(`Main.cs:935`), so there is nothing else covering the start. The opening of every song made from
Tom's or Mia's own music is a handful of free MISSes.

Fix (charter only, no sync risk — the audio is *not* shifted, so nothing desyncs): drop onsets
inside the run-up rather than fabricating one.

```python
LEAD_IN_MS = 1500.0   # docs/o2jam-behaviour.md §6 — OJN and BMS both start here

# in build_chart, first line of the per-onset loop:
if o.time_ms < LEAD_IN_MS:
    continue
```

Then delete the dead `first_beat_ms` parameter and its caller argument, or use it. Regenerate the
library afterwards. If a true run-up is ever wanted instead, it has to move the audio too (write the
copy with 1500 ms of leading silence and add 1500 to every `t`), which is the bigger change.

---

### F3 — the jam count written to results and history is the resettable chain, not the total earned

`client/src/Core/PlayLog.cs:75` (`Jams = score.JamCount`), `client/src/Game/Main.Results.cs:121, 447`

`JamCount` is correct as a live value — §3.2 says an unpilled BAD or MISS zeroes it, and the Java
source agrees (`jamcombo_entity.resetNumber()` in both arms). It is also correct that the in-song
`JAM ×N` readout resets: that is what O2Jam shows.

But the *record* of the run uses the same field. A run that earns 14 jams and then misses one note
in the last bar is written to `PlayLog` as `jams: 0`, printed on the results screen as `JAM ×0`, and
summed into the lifetime `TotalJams` line on the stats screen (`Main.Results.cs:447`) as zero.
Nothing anywhere records how many jams were actually earned. `MaxCombo` already demonstrates the
right pattern — a separate high-water field next to the resettable one.

The doc does not require this: §3.2 governs the live counter, and §4 needs the live value for
`200 + jam×10`. So the score maths must keep reading `JamCount`.

Fix, in `ScoreState`:

```csharp
/// <summary>Jams earned across the whole run — never reset. JamCount is the live CHAIN
/// (zeroed by BAD/MISS, §3.2) and stays the one the score formula and the HUD read.</summary>
public int TotalJams { get; private set; }
```

increment it beside `JamCount++` at `ScoreState.cs:112`, then `PlayLog.cs:75` →
`Jams = score.TotalJams`, and `Main.Results.cs:121` → `("JAM", $"×{s.TotalJams}")`. Leave
`GameSession.cs:656` (`_jamText`) on `JamCount` so the in-song readout stays authentic. Test:
25 COOLs, one MISS, 25 COOLs → `JamCount == 1`, `TotalJams == 2`.

---

### F4 — a keypress can be judged MISS, which §1.4 says is impossible

`client/src/Core/JudgeEngine.cs:91-94`

`Accept` only rejects *too early*; §1.4 relies on the per-frame `missed()` sweep having already
removed anything too late, so "pressing outside ±BAD does nothing to the note". In o2Tom the two
clocks differ by design: the sweep runs at `_clock.CurrentMs` (frame boundary, `Main.cs:738`) while
a press is judged at `_clock.NowMs` (live, `Main.cs:1269`), and `NowMs >= CurrentMs` always
(`AudioClock.cs:173-174`). That gap — up to one frame — is a band in which a press lands beyond the
late-BAD edge, `Accept` passes, `Judge` returns `Miss` and `Apply(Miss)` charges the full −1440 life
and −10 score for a key the player *did* press.

(The direction of the gap is otherwise a good property: because `NowMs` is never behind the last
sweep, no genuine hit is ever dropped by a note the sweep already retired. Keep that.)

Second-order effect: this MISS carries a finite `DeltaMs`, so unlike a sweep MISS it is clamped to
−60 ms and folded into the rolling TIMING mean (`GameSession.cs:220-226`), dragging the calibration
readout Tom uses to set his offset.

Fix, in `Press`, immediately after the `Accept` check:

```csharp
// §1.4: a note past the late window belongs to the sweep, not to a press. Without this the
// one-frame gap between NowMs (press) and CurrentMs (sweep) lets a press book its own MISS.
if (_judge.Missed(hit)) return null;
```

The note stays queued and the next `Sweep` retires it as a MISS with `DeltaMs = NaN`, exactly as if
the frame boundary had fallen a hair earlier. LN heads behave the same either way (one MISS, whole
note dies), so the `tier != Miss` branch at `JudgeEngine.cs:97` becomes dead and can be simplified.

---

### F5 — pressing a key with nothing left in that lane is silent

`client/src/Game/GameSession.cs:200-202`

`Press` plays a keysound only when `PeekNext(col)` returns a note in state `NotJudged`. open2jam
always makes a noise: when `nextNoteKey(c)` returns null it plays the column's **last** sample as an
extra (`Render.java:970-974`, `last_sound.get(c).extrasound()`), and when the note is held it
re-plays the LN's own sound. Doc §1.4 describes the same mechanism for rejected presses ("those play
the keysound as an *extra sound*").

o2Tom gets the too-early case right — the sound is played before the accept gate, and
`KeysoundBank.Play` pools voices (`KeysoundBank.cs:192-207`) so it layers rather than cutting the
real hit. What is missing is the empty-lane and held-lane cases: once a column has been exhausted,
that key is dead silent for the rest of the song. On a keysound song (every real OJN) that is the
difference between an instrument you are playing and a button that sometimes works — and Mia
mashes.

Fix, in `GameSession`:

```csharp
private readonly KeysoundRef?[] _lastSound = new KeysoundRef?[JudgeEngine.Columns];
```

set it in `PlayKeysound` whenever a sample is resolved, and in `Press` fall back to it:

```csharp
PlayNote? upcoming = Engine.PeekNext(col);
if (upcoming is not null && upcoming.State == NoteState.NotJudged) PlayKeysound(upcoming.Chart);
else if (_lastSound[col] is { } echo) _ojnAudio?.Bank.Play(echo.SampleId, echo.Volume);
```

Duo is deliberately different (its keysounds come off the master schedule, `DuoSession.cs`), so
leave that side alone.

---

### F6 — only one latency offset exists; the doc specifies two

`client/src/Game/Settings.cs:97` (`AudioOffsetMs`), `Main.cs:738` (judgement), `Main.cs:1269`
(input), `GameSession.cs:329-330, 499-500` (render)

Doc §6: "audio latency and display latency are two *separate* user-calibrated offsets
(`Render.java:737-739`), applied to the judgement clock and the render position respectively.
o2Tom keeps that separation (brief §5.3)." It does not. `AudioOffsetMs` is subtracted once, and the
resulting `judgedTimeMs` is stored as `_songTimeMs` and then used *both* to judge and to place every
note on screen. There is no way to say "my monitor is 20 ms behind my headphones", and the calibrate
wizard can only produce the one number.

Impact is real but modest on one machine with one screen — it is why this ranks below F1-F5. It is
listed because it is a contract clause with no implementation and no test.

Fix: add `[JsonPropertyName("displayOffsetMs")] public double DisplayOffsetMs { get; set; }` to
`Settings` (machine-wide alongside `AudioOffsetMs`, per the LOCKED rule that calibration is shared),
pass it into `GameSession`/`DuoSession`, and use `_songTimeMs + _displayOffsetMs` for the two render
reads only — `songBeat` (`GameSession.cs:330`) and the `BeatToY` call sites — leaving
`Engine.Press/Release/Sweep` on the judged clock. Add an Options row next to "Audio offset".

---

### F7 — documented rules with no test

`tests/ScoreStateTests.cs`, `tests/JudgeEngineTests.cs`

Coverage is genuinely good — 118 green, and every window boundary, LN edge case and pill rule above
is exercised. These are the gaps found by walking the doc clause by clause:

1. **Life clamps at the top** (§3.4, `BarEntity.java:37-55`). `ScoreState.cs:143` clamps to
   `[0, MaxLife]` but no test heals above full. Add: `new ScoreState(Rank.Easy)`, 5 COOLs,
   `Assert.Equal(24000, s.Life)`.
2. **MISS resets the consecutive-COOL counter** (§3.3). GOOD is tested
   (`GoodResetsCoolStreak_...`), BAD is implicit, MISS is not tested at all. Add: 14 COOLs, MISS,
   15 COOLs → `Pills == 1`, not 2.
3. **Plain GOOD scores +100** (§4). Only the *pill-converted* GOOD asserts +100
   (`Pill_ConvertsBadToGood_...`). One line: `s.Apply(Good); Assert.Equal(100, s.Score);`
4. **Autoplay hits at exactly 0 offset** (§6, `AUTOPLAY_THRESHOLD = 0`). `GameSession.AutoplayStep`
   presses at `note.Chart.T` exactly, which is right, but it lives in the Godot layer and nothing
   asserts it. Cheapest check is in the harness: an `--autotest` autoplay run must end with
   `CountOf(Miss) == 0 && CountOf(Bad) == 0 && CountOf(Good) == 0`.
5. **Rate scaling** (§1.1, §7 "Rate mods vs windows"). There is no playback-rate/haste feature in
   o2Tom at all — `HiSpeed` is scroll only. The clause is therefore unimplementable as written.
   Either mark it "not applicable — no rate mods in o2Tom" in §7 of the doc, or drop it. Right now
   it reads as an implemented behaviour.

Risk of all five: none. They are assertions and one doc edit.

---

### F8 — the tempo octave guard is wider than an octave, so half the errors survive

`charter/generate_from_audio.py:169-172`

```python
while bpm < 90:      # octave-error guard: beat-based judgement windows depend on BPM
    bpm *= 2
while bpm > 220:
    bpm /= 2
```

The intent is right and the comment names exactly the right reason. But `[90, 220]` spans more than
a factor of two (90 × 2 = 180 < 220), so for any true tempo in 90-110 **both** the correct value and
its double sit inside the band and the guard never fires. librosa's `beat_track` doubles in that
range routinely.

Because the generator places notes at raw onset times rather than on the beat grid, the single
`bpmMap` entry does nothing except set the beat-judgement window width (`BeatJudge.CalculateHit`)
and the scroll rate. A song truly at 100 BPM detected as 200 gets COOL ±39.8 ms instead of
±79.7 ms — half the window, permanently, with no indication anywhere in the UI. That is the
difference between a chart Mia can pass and one she cannot, decided by a tempo estimate.

Fix: make the band exactly one octave and print the correction so a wrong guess is visible.

```python
LO = 95.0                      # one octave: [95, 190)
while bpm < LO:   bpm *= 2
while bpm >= LO * 2: bpm /= 2
```

and include the final BPM in the per-difficulty print line that already exists at `:207`. Charts
already in the library keep whatever BPM they were written with, so this only affects new
generations — regenerate to pick it up. `charter/` has no tests at all, which is why this survived.

---

## Summary

| # | Area | Impact | Risk |
|---|---|---|---|
| F1 | Notes behind a held LN never miss on time | high | low |
| F2 | No lead-in on charts made from own audio | high | low |
| F3 | Recorded jam total is the resettable chain | med | low |
| F4 | A press can book its own MISS (§1.4 says it cannot) | med | low |
| F5 | Empty/held lane presses are silent | med | low |
| F6 | No display-latency offset (contract says two) | med | med |
| F7 | Five documented rules with no test | low | low |
| F8 | Tempo guard band wider than an octave | med | low |

Nothing above touches the LOCKED items: the combo full-count ruling, the pitch-black lanes, the note
colours, the key layouts, the scroll-rate scaling, the kid denylist or the machine-wide calibration
are all untouched by every fix listed.
