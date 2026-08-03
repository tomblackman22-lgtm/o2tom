# o2Tom canonical chart format — v1

Plain JSON, UTF-8, human-diffable. One file per chart (per difficulty). Extension: `.o2t.json`.

Per brief §4: **absolute millisecond timings are the source of truth**; the beat grid is derived
from the embedded BPM map and is required for beat-based judgement (the BPM at every point must be
known). Variable BPM and stops are first-class.

## Top level

```json
{
  "formatVersion": 1,
  "meta": {
    "title": "Test Song",
    "artist": "o2tom",
    "creator": "o2tom-charter",
    "generatorVersion": "0.1.0",
    "seed": 12345,
    "audioFile": "audio/song.wav",
    "audioHashSha256": "hex…",
    "difficulty": { "name": "NX", "rating": 20 }
  },
  "timing": {
    "bpmMap": [ { "timeMs": 0.0, "bpm": 120.0 } ]
  },
  "notes": [
    { "t": 1000.0, "col": 0, "d": 0.0, "layer": "drums", "conf": 1.0 }
  ]
}
```

## Rules

- `timing.bpmMap` — sorted ascending by `timeMs`; first entry MUST be at `timeMs: 0`. Beat 0 is
  at time 0 by definition. A **stop** is encoded as a segment with `bpm: 0` followed by a segment
  restoring a positive BPM (mirrors open2jam's `TimingData`, see
  `docs/o2jam-behaviour.md` §1.2). Beat(t) is piecewise linear:
  `beat(t) = beatAtSegmentStart + (t − segStart) × bpm / 60000`.
- `notes` — sorted ascending by `t`, then `col`.
  - `t` — hit time in ms (head time for long notes).
  - `col` — column 0–6 (0 = leftmost). 7K only for now, but nothing in the format assumes 7.
  - `d` — duration in ms. `0` = tap; `> 0` = long note with tail at `t + d`.
  - `layer` — `"drums" | "melody" | "vocal"` source-layer tag (brief §4; enables layer toggles
    and difficulty re-derivation).
  - `conf` — onset confidence 0–1 from the generator (1.0 for hand-made/test charts).
- Two notes in the same column may not overlap; minimum same-column gap is a generator
  constraint (60 ms), not a format rule — the parser must load whatever it is given and let the
  client validate.
- Unknown fields MUST be ignored by parsers (forward compatibility); `formatVersion` bumps only
  on breaking changes.

## Parsers

- C#: `client/src/Core/ChartModel.cs` (System.Text.Json, no Godot dependency).
- Python: `charter/o2t_format.py` (writer used by the generator and test-chart maker).

Round-trip rule (M2 acceptance): ms values are IEEE doubles end to end; parse → serialise →
parse must be bit-identical on `t`, `d`, and `bpmMap` values. No quantisation anywhere.

## BMS importer

Planned in `format/` (M2). Not part of the MVP build.
