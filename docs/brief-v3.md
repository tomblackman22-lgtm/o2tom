# o2Tom — Project Brief v3

**Owner:** Tom
**Status:** Private build, personal use. No release planned.
**Purpose:** A 7-key rhythm game replicating O2Jam's gameplay feel and judgement logic, with EZ2-grade visual polish and skin customisation, playing auto-generated charts from a personal music library.

---

## 0. What changed from v2

Scope confirmed and narrowed. The commercial layer is gone; the fidelity layer is expanded.

**Cut (no release planned):**
- IP/licensing architecture. Classic O2Jam skins are used directly. No original default skin needed.
- Steam integration, Workshop, achievements, cloud sync.
- Multiplayer / room design.
- Monetisation, progression, unlock systems.
- Score verification and anti-cheat.
- Course mode and alternative key modes — 7K only.

**Kept, and non-negotiable — these are quality concerns, not commercial ones:**
- **M0 latency gate.** This *is* the O2Jam feel. If input-to-judgement timing is loose, the project has failed at its only real goal.
- Audio-clock timing.
- Difficulty calibration — determines whether generated charts are practisable or noise.
- Skin loader — required regardless, because loading classic skins is an explicit feature.
- Deterministic chart generation.

**Added:**
- §2, a full O2Jam gameplay fidelity spec. This is now the most important section in the document.

**Explicitly excluded from the visual scope:** backgrounds, BGA/video, characters, avatars, stages. Note skins, judgement graphics, combo display, and hit effects only.

---

## 0.1 Amendments — owner rulings after v3 was written

v3 below is kept for its reasoning. Where it disagrees with this block, this block wins.

| v3 said | Now |
|---|---|
| §0/§1/§8 — 7K only, extra key modes deferred | **Widths 3-7 shipped.** Charts fold per width; see `o2jam-behaviour.md` §7-8. |
| §0 — multiplayer cut | **Local 2-player shipped** (one keyboard, player 2 on the numpad). Networked play is still cut. |
| §1 — "single-player" | Two players, two profiles (Tom, Mia) plus a shared 2-player profile. |
| §5.2 — both xMod and cMod | **Neither.** Scroll is beat-relative, scaled to field height, so lead TIME is constant at any window size. LOCKED — do not convert it to pixels-per-second. |
| §5.1 — mirror/random/panic/no-LN/lane cover | **Not built.** Still wanted; nothing depends on them. |
| §5.1 — rate mod | **BUILT** — practice rate 0.60–1.50×, solo only. See the BUILT block in §5.2 for the shipped range, the offset×rate rule, MonoClock's banking, and why a slowed run can never be a record. |
| §5.4 / visual scope | The base playfield is HARDCODED (pitch-black lanes, fixed gauge and hit line). A "theme" changes only the combo number and judgement words. See `visual-direction.md`'s status box. |

Two players, one machine, no release. Anything that makes the game harder for a six-year-old to
sit down in front of loses to anything that makes it easier.

---

## 1. Product definition

A single-player, offline 7-key falling-note game. Point it at a folder of owned music; it generates three difficulties per song and you play them. O2Jam's input and judgement model, EZ2-level presentation quality, modern practice tooling.

| Aspect | Reference |
|---|---|
| Gameplay, judgement, input feel | **O2Jam** — this is the spec, see §2 |
| Visual polish, skin customisation depth | **EZ2** — note themes, hit effects, judgement and combo presentation |
| Practice tooling, mods, calibration | **Etterna / Quaver** — rate mods, looping, offset wizard, error histogram |
| Chart generation | Original — see §6 |

EZ2 contributes presentation only. Its judgement model is deliberately not used; it does not feel as fluid or as accurate as O2Jam's.

---

## 2. Gameplay fidelity spec — O2Jam

This section defines the feel. Get it wrong and nothing else matters.

### 2.1 Ground truth: read the open2jam source

open2jam is an open-source O2Jam emulator (Artistic License 2.0, Java) that has already reverse-engineered the judgement behaviour. **Before implementing anything in §2, extract the actual constants from its source:** judgement window values, gauge drain and gain rates, combo and jam thresholds, score formula, and long-note handling.

Do not guess these numbers or copy them from a wiki. Read the implementation, document what you find in `docs/o2jam-behaviour.md` with source references, and implement against that document. Everything below describes the *shape* of the system; the source supplies the values.

### 2.2 Beat-based judgement — the critical detail

**O2Jam judges notes in beats, not milliseconds.** open2jam exposes millisecond-based judgement as an explicitly *alternative*, opt-in mode, which confirms beat-relative windows are the original behaviour.

The consequence: judgement windows scale inversely with BPM. At 200 BPM the real-time window is half what it is at 100 BPM. This is a large part of why O2Jam feels different from osu!mania, DJMax, and EZ2 — high-BPM charts are genuinely tighter, not just denser.

**Implement beat-based as the default.** Offer millisecond-based as an option (open2jam does), but the default must be the original model.

**Interaction with rate modifiers (§5.2):** at a changed rate, effective BPM changes, so beat-based windows automatically scale in real time. Decide explicitly whether that is desired — it means 1.5× rate is harder than the note density alone suggests. Document the decision; do not let it happen by accident.

### 2.3 Judgement tiers

O2Jam uses four: **COOL / GOOD / BAD / MISS**. Note the absence of a top-tier "perfect/marvellous" split — the flatter ladder is part of the feel. Do not add extra tiers.

Windows, gauge effects, and score values per tier come from §2.1.

### 2.4 Combo and Jam

- Combo increments on COOL and GOOD, breaks on BAD and MISS (verify BAD behaviour against source).
- **Jam:** every N combo (50 in the original — verify) triggers a "Jam" event, displayed prominently and tracked separately from combo.
- Jam count feeds the score multiplier. This escalation is central to O2Jam's tension curve and must be visually loud.

### 2.5 Long notes

O2Jam LNs judge **both head and tail**. Early release is penalised. Verify against source whether the tail has its own window and whether an early release converts the whole note to a miss or a lower tier.

### 2.6 Gauge

Drains on BAD/MISS, refills on COOL/GOOD. Rates from §2.1.

Offer three modes:
- **Classic** — original drain, fail ends the run
- **Survival** — gauge shown, song always plays to completion, failure recorded not enforced
- **Practice** — no gauge

Default to **Survival**. Ending a practice attempt at 40% through the song is the single most-complained-about behaviour in the original.

All three modes are offered on Tom's profile only. Mia's profile defaults to **Practice** and has no gauge row at all, and the 2-player profile drops the row because `DuoSession` always builds both sides on the Practice gauge — a race nobody gets knocked out of. Offering a switch that changes nothing is the fault this project keeps finding; these rows are absent, not inert.

### 2.7 Input path

- Poll input on a dedicated high-priority path, timestamped at the earliest available point — never at frame boundaries.
- Key state must be sampled, not edge-triggered off the UI event loop.
- Judgement compares input timestamp against the audio clock, corrected by the user's calibrated offset (§5.3).
- No input buffering, no auto-snapping to the nearest note. O2Jam's snappiness comes from the absence of leniency.

---

## 3. Architecture

```
o2tom/
├── charter/          # Python. Offline chart generation.
├── client/           # Godot 4 (C#). The game.
├── format/           # Canonical chart format spec + parsers for both languages
├── docs/
│   └── o2jam-behaviour.md   # §2.1 output — the fidelity reference
└── skins/            # Generated first-party packs (charter/make_skins.py) ARE committed.
                      # Third-party/classic O2Jam skins are user-supplied and must not be.
```

### 3.1 Client engine — Godot 4, C#

MIT licence, mature, good low-level audio access, C# for the timing-critical path.

**Godot's default audio path is not accurate enough for a rhythm game out of the box.** Timing must be driven from an audio clock (`AudioServer.GetTimeSinceLastMix()` and `GetOutputLatency()`, or a custom mixer callback), never from frame delta. This is validated in M0 before anything else is built.

---

## 4. Canonical chart format

Plain JSON, human-diffable, version-stamped.

- **Absolute millisecond timings** as source of truth, with a beat grid stored alongside. The beat grid is not optional — beat-based judgement (§2.2) requires knowing the BPM at every point in the chart.
- Per-note: column, duration, source layer (drums/melody/vocal), onset confidence.
- Per-chart: computed difficulty rating, generation seed, generator version, audio file hash, full BPM map.
- Explicit variable-BPM support.

Source-layer tagging enables layer-toggle mods and difficulty re-derivation. Keep it.

**BMS importer.** `format/` holds the canonical chart-format SPEC only (`chart-format.md`); parsers live with their consumers — `charter/o2t_format.py` (Python), `client/src/Core/ChartModel.cs` (C#), and the BMS/BME importer at `client/src/Core/Bms/BmsParser.cs`. Exporter is optional.

---

## 5. Client features

### 5.1 Modifiers

Each is a pure transform applied to the loaded chart before play, carrying a recorded seed.

| Mod | Behaviour |
|---|---|
| **Mirror** | Reverse column order |
| **Random** | Shuffle column mapping once, consistent for the whole song |
| **Panic / Ring** | Re-shuffle column mapping every N measures |
| **Layer toggle** | Mute a source layer (drums-only, melody-only) |
| **No LN** | Convert long notes to single hits |
| **Lane cover** | Sudden / hidden / lift — visual only |

**Seed every shuffle and record it.** Cheap to do, and without it you can't reproduce a run you liked or debug a chart that felt wrong.

**Re-validate constraints after shuffling.** A random remap can create thumb jacks and column anchors that the generator explicitly avoided (§6). Re-roll on hard-constraint violation, capped at N attempts.

### 5.2 Speed — two separate systems

**Scroll speed (hi-speed)** — visual only, judgement unaffected.
- *BPM-scaled* (`xMod`): scroll rate multiplies with BPM. Classic O2Jam behaviour.
- *Constant* (`cMod`): fixed pixels-per-second. Essential for variable-BPM charts.
- Both supported, adjustable mid-song, persisted per-profile.

**Rate modifier** — changes actual playback speed. Audio time-stretched, chart timings scaled. 0.7×–2.0× in 0.05 steps.
- ~~**Pitch must be preserved.** Rubber Band or SoundTouch. Naive resampling is unusable above ~1.1×.~~
- Best practice tool available and almost no commercial rhythm game implements it. Worth building properly.
- See §2.2 for the interaction with beat-based judgement.

> **BUILT (Aug 2026), and the pitch requirement turned out not to apply.** This library is
> `.ojn`/`.ojm` — there is no backing track to stretch. The music is a *schedule of events* fired
> through a voice pool, so scaling the clock and every voice by the same factor is an exact tape
> slowdown: slices lengthen by the same factor as the gaps between them, no gaps open, and no
> time-stretching library is needed. Pitch drops, which is what practice players use anyway.
>
> Shipped as 0.60–1.50× on `,` / `.` (Shift jumps to 0.75× / 1.00×), solo only. Three things had
> to travel with it, and each was a silent-wrong-answer bug if missed:
> - **The calibration offset is real-hardware ms** read against a clock that now runs slow, so
>   every site subtracting it uses `AudioOffsetMs × rate`. At 0.75× the raw value is a 25 ms error
>   — wider than the whole COOL window on a fast chart. The wizard forces 1.0 before measuring.
> - **`MonoClock` banks elapsed song time on each rate change**, or re-reading elapsed real time
>   at the new rate rewrites the past and hands the sweep a time it has already judged.
> - **A slowed run cannot own a record.** `RunSummary.Rate` (schema 3, absent = 1.0) keeps it in
>   the history as practice while `PreviousBest` and `_newBest` ignore it.

### 5.3 Practice tooling

- **Offset calibration wizard** — separate audio and visual offset, measured not guessed. Required, not optional; beat-based judgement makes miscalibration worse at high BPM.
- **Section looping** — bar range, optionally at reduced rate.

  > **BUILT (Aug 2026).** A–B loop on `L`, bound only while PAUSED (`L` is a lane key at 6 and 7
  > wide) and solo-only, on library songs. The marks are playhead times; each lap enters two bars
  > early, plays only the notes in the window with everything outside demoted to BGM, and outlives
  > the BAD window at the section end so a skipped edge note is still judged. A long note whose
  > head precedes the window is dropped whole — a tail with no head is an unavoidable MISS. Laps
  > write no history line and no replay. Composes with the practice rate, as this line asked.
- **Error histogram** — early/late distribution. Cheap, disproportionately useful.
- **Per-column accuracy breakdown** — shows which finger is failing.
- **Replay recording** — inputs, seeds, mods. Deterministic playback.

Store raw hit deltas, not just final scores, so anything can be recomputed later.

### 5.4 Skins

Directory of images plus a manifest. Scope is deliberately narrow:

- Note graphics per column (normal + long note head/body/tail)
- Hit line / judgement line
- Judgement tier graphics (COOL/GOOD/BAD/MISS)
- Combo and Jam display, including escalation states
- Key beam / lane lighting on press
- Hit burst effects
- Lane dimensions and positions

**Not in scope:** backgrounds, BGA, video, characters, avatars, stage art. Background is a flat colour or a dimmed solid.

Classic O2Jam skins load as user content from a local skins directory. Nothing is committed to the repo.

---

## 6. Charter component

Unchanged from v1 in approach. Python, offline, invoked by the client or run standalone.

Pipeline: resolve audio → decode/normalise → Demucs stem separation → madmom BPM/downbeat → per-stem onset + pitch extraction → layered generation → constraint filtering → difficulty calibration → export canonical format.

**Layering** produces difficulty: EX = drums only; NX = drums + melody; HX = drums + melody + vocal/lead. Never thin notes randomly.

**Column assignment:** monotonic pitch→column mapping (low left, high right); fixed drum anchors rotating per section; chord size from onset intensity.

**Hard constraints:** no jacks on column 3 (thumb); hand balance within 15% over any 4-bar window; no column repeating >4 times in a 16-note window; jacks only from identical source onsets; 60ms minimum same-column spacing; long notes only from sustained envelopes.

**Difficulty calibration:** compute an internal rating from chart structure (NPS, pattern complexity, hand strain, peak-vs-average density), fit a regression against difficulty levels parsed from a corpus of existing `.ojn` headers, then generate → measure → regenerate until within ±3 of target. Reading OJN is in scope; writing it is not.

**Target:** three charts per song across a 15–60 range, ≥80% landing within ±3 of target on a 20-song test set.

---

## 7. Milestones

| # | Deliverable | Acceptance |
|---|---|---|
| **M0** | **Latency spike.** Bare scrolling-note prototype, audio-clock timing, offset wizard | Input-to-judgement jitter under 10ms and stable. **Go/no-go — if this fails, the engine choice is wrong and everything after it is wasted** |
| **M1** | `docs/o2jam-behaviour.md` — judgement windows, gauge rates, combo/jam thresholds, scoring, LN handling, extracted from open2jam source with references | Every constant sourced, none guessed |
| **M2** | Chart format spec + parsers + BMS importer | Round-trips a known BMS chart with zero timing drift |
| **M3** | Charter pipeline end to end | Generated chart loads in the M0 prototype and holds sync for a full song |
| **M4** | Playable client: 7K gameplay, beat-based judgement per M1, gauge modes, scoring, skin loader | A classic O2Jam skin loads and a full song plays and scores correctly |
| **M5** | Modifiers: mirror, random, panic, lane cover, both scroll systems, rate modifier | Seeded random reproduces identically; the rate mod scales the clock and the voice pool exactly (see §5.2) — **pitch drops by design**, and a run at any rate other than 1.00× can never own a record |
| **M6** | Difficulty calibration | Meets §6 acceptance |
| **M7** | Practice suite: looping, replays, error histogram, per-column breakdown |  |
| **M8** | Batch library ingestion, resume-on-failure | 100-song library processes unattended |

M0 and M1 before any gameplay code. The first establishes whether the feel is achievable; the second defines what the feel actually is.

---

## 8. Deferred

Not built, but don't architect them out:

- Additional key modes — keep the generator key-count-parametric, it's nearly free
- Course mode
- Style-transfer chart generation (fit a specific charter's column-transition distributions as a sampling prior)
- Room-based multiplayer

---

## 9. Conventions

- **Offline-first.** No network dependency anywhere in the core path.
- **Audio-clock timing.** Never derive gameplay timing from frame delta.
- **Determinism.** Seeds, mods, and versions recorded. Chart generation reproducible from `meta.json`.
- **Store raw, compute derived.** Hit deltas not scores; onsets not just notes.
- **No third-party assets committed.** Skins live in a user directory.
- **Fail loudly per-track.** A skipped song is fine; a desynced one is not.
- Python: type hints throughout. C#: nullable enabled. (No `mypy` gate is configured — there is
  no `mypy.ini`/`setup.cfg`/`pyproject.toml` in the repo. `charter/` is exercised by the
  analyser's own end-to-end checks rather than a unit suite.)
