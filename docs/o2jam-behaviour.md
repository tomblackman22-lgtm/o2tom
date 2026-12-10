# O2Jam behaviour reference

> **If you have landed here cold.** O2Jam was a Korean online rhythm game from 2004: notes fall
> down seven columns, you press the matching key as each one reaches a line near the bottom, and
> the game grades how early or late you were. Its rules were never published. This document
> recovers them — every timing window, rate and formula below was read out of the source of
> **open2jam**, an open-source reimplementation, and written down with a file-and-line reference
> so the claim can be checked. **o2Tom** is the game in this repository, which implements them.
>
> It serves two purposes: it is the specification o2Tom's tests are written against, **and** it is
> the glossary for this project. If a term in [the README](../README.md) or
> [HOW_TO_TEST.md](../HOW_TO_TEST.md) is unfamiliar — *jam*, *pill*, *gauge*, *COOL*, *beat-relative
> judging* — its real definition is in here: jam in §3.2, pills in §3.3, the gauge and its three
> modes in §3.4, and the beat-relative timing model in §1.2.
>
> §7 lists where o2Tom deliberately departs from the original, and §8 the mechanics that have no
> O2Jam counterpart at all.

**Purpose:** the fidelity reference required by [the project brief](brief-v3.md) §2.1. Every
constant below was read from the open2jam source, not guessed and not taken from a wiki. This
document is the spec the o2Tom client implements against.

**Source:** [open2jamorg/open2jam](https://github.com/open2jamorg/open2jam), Artistic License 2.0.
Local clone at `_reference/open2jam/`, commit `11384b3ca957828ae66a72c9e28edd42c97952d5`
(2013-09-14, current HEAD of master). All file/line references below are against that commit.

File paths are abbreviated: `src/` = `_reference/open2jam/src/org/open2jam/`.

open2jam is **not** included in this repository — only cited. To follow the references, clone it
alongside and check out the commit above:

```bash
git clone https://github.com/open2jamorg/open2jam _reference/open2jam
git -C _reference/open2jam checkout 11384b3ca957828ae66a72c9e28edd42c97952d5
```

---

## 1. Judgement strategies

Two strategies exist behind one interface (`src/game/judgment/JudgmentStrategy.java`):

| Strategy | File | Selected when |
|---|---|---|
| **BeatJudgment** (beat-relative) | `src/game/judgment/BeatJudgment.java` | **Default** |
| TimeJudgment (millisecond) | `src/game/judgment/TimeJudgment.java` | Only if the "timed judgment" checkbox is ticked |

Selection: `src/gui/parts/MusicSelection.java:1164-1166` —
`r.setJudge(jc_timed_judgment.isSelected() ? new TimeJudgment() : new BeatJudgment())`.
The checkbox is unchecked by default, confirming §2.2 of the brief: **beat-based is the original
behaviour; ms-based is the opt-in alternative.**

### 1.1 Sign convention and shared plumbing

`NoteEntity.java` (`src/render/entities/NoteEntity.java:73-81`):

```java
public void updateHit(double now, double effectiveSpeed) {
    setHitTime(testTimeHit(now) / effectiveSpeed);
}
public double testTimeHit(double now) {
    return getTimeToJudge() - now;   // note time minus press time, in ms
}
```

- `hitTime` is a **signed ms delta: positive = early, negative = late**.
- It is divided by `effectiveSpeed` (the haste/rate pitch factor, `Render.java:854-855`), so at a
  changed playback rate the stored delta is normalised back into song-time — judgement windows
  scale with rate in *both* strategies. This answers the brief's §2.2 rate question for the ms
  mode; beat mode additionally scales with BPM (below).

### 1.2 BeatJudgment — the default (`BeatJudgment.java:13-42`)

```java
private static final double BAD_THRESHOULD  = 0.8;
private static final double GOOD_THRESHOULD = 0.5;
private static final double COOL_THRESHOULD = 0.2;

private double calculateHit(NoteEntity note) {
    double noteTime = note.getTimeToJudge();
    double hitTime  = note.getTimeToJudge() - note.getHitTime();  // reconstructed press time
    double noteBeat = timing.getBeat(noteTime);
    double hitBeat  = timing.getBeat(hitTime);
    return (noteBeat - hitBeat) / 0.664;                          // signed, positive = early
}

public boolean accept(NoteEntity note)  { return calculateHit(note) <= BAD_THRESHOULD; }
public boolean missed(NoteEntity note)  { return calculateHit(note) <  -BAD_THRESHOULD; }

public JudgmentResult judge(NoteEntity note) {
    double hit = Math.abs(calculateHit(note));
    if (hit <= COOL_THRESHOULD) return JudgmentResult.COOL;
    if (hit <= GOOD_THRESHOULD) return JudgmentResult.GOOD;
    if (hit <= BAD_THRESHOULD)  return JudgmentResult.BAD;
    return JudgmentResult.MISS;
}
```

**Critical detail — the 0.664 normalisation constant.** The beat distance is divided by `0.664`
*before* comparison against 0.2/0.5/0.8. The effective symmetric windows are therefore:

| Tier | Threshold (normalised) | Effective window (beats) |
|---|---|---|
| COOL | ≤ 0.2 | ±0.1328 |
| GOOD | ≤ 0.5 | ±0.3320 |
| BAD  | ≤ 0.8 | ±0.5312 |
| MISS | > 0.8 | beyond ±0.5312 |

Do **not** implement the windows as 0.2/0.5/0.8 beats — that is 1.5× too generous. Implement
`abs(beatDelta) / 0.664` against 0.2/0.5/0.8, or equivalently `abs(beatDelta)` against the
effective values. The derivation of 0.664 is not recorded anywhere in the source; treat it as an
empirical constant reverse-engineered from the original client, and keep it verbatim.

Real-time equivalents (window = effective_beats × 60000/BPM):

| BPM | COOL | GOOD | BAD |
|---|---|---|---|
| 80  | ±99.6 ms | ±249.0 ms | ±398.4 ms |
| 120 | ±66.4 ms | ±166.0 ms | ±265.6 ms |
| 160 | ±49.8 ms | ±124.5 ms | ±199.2 ms |
| 200 | ±39.8 ms | ±99.6 ms  | ±159.4 ms |
| 240 | ±33.2 ms | ±83.0 ms  | ±132.8 ms |

**Variable BPM:** `timing.getBeat(ms)` maps time→beat through the full BPM map
(`src/game/TimingData.java:63-79`, piecewise-linear over velocity changes; STOPs are encoded as
BPM-0 segments, `Render.java:1471-1479`). So the window tightness follows the BPM *at the note*,
automatically, including mid-song changes.

### 1.3 TimeJudgment — the opt-in ms mode (`TimeJudgment.java:12-14`)

| Tier | Window |
|---|---|
| COOL | ±41 ms |
| GOOD | ±125 ms |
| BAD  | ±173 ms |
| MISS | beyond ±173 ms |

(For reference: these equal the beat-mode windows at ~194 BPM COOL / ~159 BPM GOOD / ~184 BPM BAD;
they are not a single-BPM snapshot of the beat windows.)

### 1.4 `accept()` vs `judge()` — the press gate

On key press (`Render.java:976-991`) the note is only consumed if `judge.accept(e)` passes.
`accept` is a **signed** check (`hit <= 0.8`): it rejects presses *too early* (more than the BAD
window before the note) — those play the keysound as an "extra sound" and leave the note alone.
There is **no lower bound** in `accept` because a note more than the BAD window *late* has already
been removed by the per-frame `missed()` check (`Render.java:1025-1031`). Net effect: pressing
outside ±BAD does nothing to the note; there is no way to hit a MISS by pressing except LN edge
cases (§5). **No input buffering, no snapping — one press consumes at most one note, the earliest
un-judged note in the column** (`nextNoteKey`, `Render.java:1252-1265`).

---

## 2. Judgement tiers

`src/game/judgment/JudgmentResult.java:8-9`:

```java
public enum JudgmentResult { PERFECT, COOL, GOOD, BAD, MISS; }
```

`PERFECT` exists in the enum (skins carry a counter slot for it) but **neither strategy ever
returns it** — the ladder in play is exactly **COOL / GOOD / BAD / MISS**, confirming brief §2.3.
o2Tom should not implement PERFECT at all.

---

## 3. Combo, Jam, pills

All in `Render.java`.

### 3.1 Combo

- Increments on COOL and GOOD, resets on BAD and MISS — `shouldIncreaseCombo`,
  `Render.java:1128-1134`. **BAD confirmed to break combo** (brief §2.4's open question).
- A pill-converted BAD (§3.3) is re-labelled GOOD *before* the combo update
  (`Render.java:1086-1123`), so it **keeps the combo alive**.
- Max combo is tracked separately (`Render.java:1203-1206`).
- Display, two rules that must not be read as one:
  - Display **threshold 2** — the number appears from 2, not 1 (`Render.java:505`). **Replicated**
    (`GameSession.cs`, `DuoSession.cs`).
  - Display **`combo − 1`** (`ComboCounterEntity.java:84-91`) — O2Jam shows "consecutive hits after
    the first". **DOCUMENTED BUT DELIBERATELY NOT REPLICATED.** Internal count is the plain
    consecutive-hit count.
  **Owner ruling (Tom, build 16, re-affirmed round 3): we show the FULL count.** A number one behind
  the hit you just made reads as a bug to a modern player; an audit raised it as an off-by-one before
  we confirmed it was authentic, and the call was made then. Solo and duo must agree — they appear on
  screen together in 2-player. This is cosmetic, so fidelity does not govern it.
  *Reviewers: do not "restore" this. Two separate lanes implemented it in one round because the line
  below used to read "Replicate".*

### 3.2 Jam

- Jam bar limit **50** (`Render.java:498`), fills **+2 per COOL, +1 per GOOD**
  (`Render.java:1142-1153`).
- BAD (unpilled) and MISS **reset the jam bar to 0 AND reset the jam chain counter to 0**
  (`Render.java:1166-1177`). A jam chain only survives perfect COOL/GOOD play.
- Bar reaching the limit: bar resets to 0, jam counter +1 (`Render.java:1189-1193`).
- So a jam = 50 points of COOL/GOOD ≈ 25 COOLs; the brief's "every N combo (50)" is *approximately*
  right but mechanically wrong — **it is a points bar, not a combo threshold**. 25 COOLs jam; 50
  GOODs jam; mixes in between.
- Jam count drives scoring (§4) and must be displayed prominently (brief §2.4).

### 3.3 Pills

`Render.java:208, 1144, 1155-1163, 1195-1201`:

- **15 consecutive COOLs** earn a pill, up to **5** held; the consecutive-COOL counter is
  *decremented by 15* (not zeroed), so overflow carries toward the next pill.
- A GOOD, BAD, or MISS resets the consecutive-COOL counter to 0.
- When a BAD occurs while holding ≥1 pill: one pill is consumed and the BAD **becomes a GOOD** —
  +1 jam bar, score as GOOD (source comment flags the score value "not sure"), combo continues, no
  life penalty.

### 3.4 Life bar (gauge)

`initLifeBar` (`Render.java:671-684`) and `handleJudgment` (`Render.java:1136-1210`).
Rank = the Easy/Normal/Hard chart selection (0/1/2), from the song-select UI.

| | Easy (rank 0) | Normal (rank 1) | Hard (rank ≥2) |
|---|---|---|---|
| Max life (starts full) | 24,000 (12000×2) | 36,000 (12000×3) | 48,000 (12000×4) |
| COOL | +96 | +96 | **+48** |
| GOOD | ±0 | ±0 | ±0 |
| BAD (unpilled) | −240 | −240 | −240 |
| MISS | −1440 | −1440 | −1440 |

- The bar clamps to [0, max] (`BarEntity.java:37-55`).
- **GOOD gives no life back.** Only COOLs heal.
- **open2jam implements no fail-out**: life reaching 0 has no gameplay consequence in this source
  (it only feeds the haste-mode speed cap, `Render.java:863`). The original O2Jam ends the run at
  0. Consequence for o2Tom: the *drain/gain rates* above are sourced; the *fail condition itself*
  is ours to implement per brief §2.6 (Classic = fail at 0 ends run; Survival = record, keep
  playing; Practice = no gauge).

---

## 4. Score

`handleJudgment`, `Render.java:1138-1187`:

| Result | Score delta |
|---|---|
| COOL | **200 + (jamCount × 10)** — jam count *at the moment of the hit* |
| GOOD | +100 |
| BAD (pill-converted to GOOD) | +100 (source comment: "TODO: not sure") |
| BAD | +4 |
| MISS | **−10**, clamped so total never goes below 0 (`Render.java:1182-1183`) |

Score is integer, starts at 0, no end-of-song bonuses in this source.

---

## 5. Long notes

State machine in `NoteEntity.State` (`NoteEntity.java:20-26`):
`NOT_JUDGED → LN_HEAD_JUDGE → LN_HOLD → JUDGE → TO_KILL`.
Driver: `check_keyboard` (`Render.java:976-1008`) + `check_judgment` (`Render.java:1019-1084`).
Key mechanism: `LongNoteEntity.getTimeToJudge()` (`LongNoteEntity.java:72-76`) returns the **head
time** until the head is judged, then the **tail time** — the same judge code serves both ends.

Behaviour, answering brief §2.5's open questions:

1. **Head and tail are each judged fully and independently** — an LN contributes **two**
   judgements: two combo increments, two jam-bar additions, two score deltas, two counter ticks.
2. **Head:** press within `accept` → keysound, `LN_HEAD_JUDGE`; judged against head time with the
   normal windows. Non-MISS → long-flare effect + `LN_HOLD`. Head timeout (never pressed) → MISS,
   and the **whole note dies** (`TO_KILL`) — the tail is never judged, so a skipped LN costs one
   MISS, not two.
3. **Tail (release):** releasing during `LN_HOLD` judges the release instant against the tail time
   with the full COOL/GOOD/BAD/MISS windows (`Render.java:1003-1007`). **An early release does not
   auto-convert the note to MISS** — it is judged by how early it is; release more than the BAD
   window early → MISS (the note stops its sound, `setNoteJudgment` → `ne.missed()`).
4. **Hold past the tail:** holding more than the BAD window past the tail time → tail MISS
   (`Render.java:1042-1050`), long-flare killed.
5. There is no per-frame "is it still held" re-check between head and tail; only the release (or
   overtime) event triggers tail judgement.

---

## 6. Input path notes (informative, feeds brief §2.7)

- open2jam polls raw key state per frame (`Keyboard.poll()` + `isKeyDown`, `Render.java:746-747`,
  `950`), edge-detecting against its own previous-state map — not UI event driven. Its judgement
  clock is `gameTime`, accumulated from a high-res system timer and compared against the note's
  chart time; audio latency and display latency are two *separate* user-calibrated offsets
  (`Render.java:737-739`), applied to the judgement clock and the render position respectively.
  o2Tom keeps that separation (brief §5.3) but must do better than frame-boundary polling
  (brief §2.7: timestamp at the earliest available point).
- Autoplay hits at exactly 0 offset (`AUTOPLAY_THRESHOLD = 0`, `Render.java:81`).
- Lead-in: charts start with a fixed **1500 ms** delay before beat 0 (`DELAY_TIME`,
  `Render.java:76`); a measure is 4 beats (`BEATS_PER_MSEC = 4*60*1000`, `Render.java:74`).

---

## 7. Decisions for o2Tom (delta between source and our spec)

| Topic | Source behaviour | o2Tom decision |
|---|---|---|
| Judgement default | Beat-based, `/0.664`, 0.2/0.5/0.8 | Same, verbatim; ms mode (41/125/173) as labelled option |
| PERFECT tier | In enum, never awarded | Not implemented at all |
| Jam | 50-point bar, +2/+1, reset on BAD/MISS | Same |
| Pills | 15 consecutive COOLs, max 5, BAD→GOOD | Same (it's part of the feel) |
| Score | 200+10×jam / 100 / 4 / −10 clamped | Same |
| Life | 12000×{2,3,4}, +96/+48, 0, −240, −1440 | Same rates; fail condition added per gauge mode (§2.6 of brief: Classic/Survival/Practice, default Survival) |
| Fail at 0 | Not implemented | Classic mode only |
| Rate mods vs windows | ms-delta divided by rate factor (windows scale) | **Implemented** — practice rate 0.60–1.50× (`MonoClock.MinRate/MaxRate`), 0.05 steps on `,`/`.`, solo only (duo is pinned to 1.0). o2Tom needs **no divide-by-rate term**: the clock advances SONG time at rate × real time, and judgement runs entirely in song time, so the song-time windows are identical at every rate and the REAL-time windows scale by 1/rate by construction — the same result open2jam reaches by dividing. The one term that is NOT song time is the calibration offset, a real-hardware constant, which is multiplied by the rate at every point of use (`Main.OffsetMs`, `GameSession.AudioLeadMs * Rate`). **The real-time tables in §1.2/§1.3 are only real-time at rate 1.0.** HiSpeed remains scroll-only and never touches judgement. |
| LN | Head+tail each fully judged; skipped LN = 1 MISS | Same |
| Combo display "−1" | Displays consecutive−1 from 2 | **DO NOT replicate** — owner ruling, show the full count (§3.1) |
| Key widths | 7K only | **3-7 supported.** Charts fold 7→N per hand-tuned map (`DuoChart.Fold4/5/6`). A chord collapsing onto one lane keeps the first arrival; a note inside an active hold on its lane is dropped. Deterministic. Judgement, gauge, score and jam are untouched — only the note set changes. |

Anything above found to disagree with the actual O2Jam client during play-testing gets corrected
*here first*, then in code.

---

## 8. o2Tom-only mechanics (no open2jam counterpart)

These have no fidelity question to answer — open2jam has nothing to compare against. Recorded
here so they are not mistaken for drift.

1. **Key widths 3-7.** See §7. Personal bests are keyed by (title, difficulty, width) —
   `RunSummary.KeyOf` — so a 3-key fold can never own a 7-key record.
1b. **Practice rate 0.60–1.50×** (§7's rate row). A slowed run is logged in full — it is still
   practice worth seeing — but can neither BE a record nor be measured against one:
   `RunSummary.Rate` (schema 3, absent = 1.0), `AtFullRate` gates `BestOf`, `MergeBest` and the
   NEW BEST test, and the results verdict says "practice, not a record" instead of a margin.
   Judgement itself is untouched; see §7 for why no window term is needed.
1c. **Section loop (A–B).** `L` while PAUSED marks A, then B, and the laps begin (`Shift+L`
   clears). It is paused-only because `L` is a LANE key at 6 and 7 wide, and solo-only. A lap
   replaces the session with a `SectionSlice` of the chart at its ORIGINAL times — never rebased,
   because the beat judge is anchored to song time — with everything outside the window demoted to
   BGM. A long note whose head precedes the window is dropped whole rather than clipped: a tail
   with no head is a MISS nobody could avoid. The lap outlives the BAD window at its end, so a
   note skipped at the section edge is still judged. Laps write no history line and no replay.
2. **Kid thinning.** `DuoChart.Thin` reduces a folded chart to one note at a time, ≥350 ms
   apart, holds preferred, chords resolved onto the least-recently-played lane. Deterministic.
3. **2-player, one keyboard.** Two independent `JudgeEngine`s, one clock. Player 2 is
   numpad-only at every width, which is what makes collision impossible. Both sides show the
   FULL combo count — §3.1 is a *display* ruling and the two counters sit side by side. Duo
   hard-codes `GaugeMode.Practice` for BOTH sides whatever either profile is set to — a party
   mode nobody gets knocked out of — which is why the gauge and endless rows are absent from the
   2-player settings list rather than present and inert. Duo also emits its audio at
   `judged + AudioOffsetMs`, exactly as solo does: scheduling on the judged clock put the
   calibration on both sides of the ear-to-press loop and cancelled it, so a by-ear-perfect
   press judged late by the whole hardware latency.
4. **Mia's gauge defaults to Practice** (`Settings.ApplyMiaDefaults`) — she cannot fail. This
   is a profile default, not a change to the gauge rates in §3.4.
5. **Scroll rate scales with field height** — `PxPerBeat = 130 * (judgeY / referenceJudgeY)`,
   so lead TIME is constant at any window size. Not open2jam's model, and deliberately not
   pixels-per-second.
