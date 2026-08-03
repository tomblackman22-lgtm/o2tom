# o2Tom

A private 7-key rhythm game replicating O2Jam's gameplay feel and judgement logic, playing
auto-generated charts from a personal music library. Not for release.

- **Spec:** [docs/brief-v3.md](docs/brief-v3.md) — the governing project brief.
- **Fidelity reference:** [docs/o2jam-behaviour.md](docs/o2jam-behaviour.md) — every judgement,
  gauge, combo/jam, score, and LN constant, extracted from the open2jam source (M1 deliverable).

## Layout

```
charter/          Python. Offline chart generation (audio → charts).
client/           Godot 4 (C#). The game.
format/           Canonical chart format spec + parsers (Python + C#), BMS importer.
docs/             Brief + behaviour reference.
skins/            User-loaded skins. Contents not committed.
_reference/       Cloned third-party source for study (open2jam). Not committed.
```

## Milestone status

| # | Deliverable | Status |
|---|---|---|
| M0 | Latency spike (Godot, audio-clock, <10ms jitter gate) | **audio-clock σ 1.45 ms (machine side passes)**; human tap σ ~21-23 ms measured 1 Aug |
| M1 | `docs/o2jam-behaviour.md` | **done** |
| M2 | Chart format + parsers + BMS importer | **done**: format, C#/Python parsers, OJN/OJM (all 3 encryptions), **BMS/BME importer** |
| M3 | Charter pipeline | **first cut done**: `generate_from_audio.py` (librosa 3-band onsets → EX/NX/HX + constraints + LNs); Demucs stems + calibration pending |
| M4 | Playable client | **playable**: 7K, beat judgement per M1, gauge modes, scoring, **keysound O2Jam songs, covers, pause/countdown, restart-confirm, skin loader + generated default art** |
| M5 | Modifiers | hi-speed only; mirror/random/rate pending |
| M6 | Difficulty calibration | — |
| M7 | Practice suite | offset wizard, error histogram, per-column, raw replays, **history + prev-best + weakness analytics**; looping/replay-playback pending |
| M8 | Batch ingestion | — |

**To try it:** see [HOW_TO_TEST.md](HOW_TO_TEST.md). Validation build 3: 69/69 unit tests,
headless smoke PASS, windowed autotests (library chart + OJN keysound song) all-COOL.
