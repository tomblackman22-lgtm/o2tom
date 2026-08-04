"""Writer for the o2Tom canonical chart format v1 (format/chart-format.md)."""
from __future__ import annotations

import hashlib
import json
import math
from dataclasses import dataclass, field
from pathlib import Path


@dataclass
class Note:
    t: float          # hit time ms (head for LNs)
    col: int          # 0-6, 0 = leftmost
    d: float = 0.0    # duration ms; >0 = long note
    layer: str = "drums"
    conf: float = 1.0


@dataclass
class BpmPoint:
    time_ms: float
    bpm: float


@dataclass
class ChartMeta:
    title: str = ""
    artist: str = ""
    creator: str = "o2tom-charter"
    generator_version: str = "0.1.0"
    seed: int = 0
    audio_file: str = ""
    audio_hash_sha256: str = ""
    difficulty_name: str = "NX"
    difficulty_rating: float = 0.0


@dataclass
class ChartFile:
    meta: ChartMeta = field(default_factory=ChartMeta)
    bpm_map: list[BpmPoint] = field(default_factory=lambda: [BpmPoint(0.0, 120.0)])
    notes: list[Note] = field(default_factory=list)

    def validate(self) -> None:
        """Mirrors the client's Chart.Validate (ChartModel.cs:33-71). A chart that fails there is
        swallowed into a one-line menu error and the song silently vanishes from the list, so the
        writer has to be at least as strict as the reader."""
        if not self.bpm_map or self.bpm_map[0].time_ms != 0:
            raise ValueError("first bpmMap entry must be at timeMs 0")
        # BPM 0 is legal in the INTERIOR (that is how BeatMap encodes a STOP) but at either end
        # it freezes time forever. The "not > 0" form rejects NaN too.
        if not self.bpm_map[0].bpm > 0:
            raise ValueError("first bpmMap entry must have a positive bpm")
        if not self.bpm_map[-1].bpm > 0:
            raise ValueError("last bpmMap entry must have a positive bpm")
        for i, p in enumerate(self.bpm_map):
            if p.bpm < 0 or not math.isfinite(p.bpm):
                raise ValueError(f"bpmMap {i}: bpm {p.bpm} is not a finite non-negative number")
            if not math.isfinite(p.time_ms):
                raise ValueError(f"bpmMap {i}: timeMs {p.time_ms} is not finite")
        for a, b in zip(self.bpm_map, self.bpm_map[1:]):
            if b.time_ms < a.time_ms:
                raise ValueError("bpmMap not sorted")
        self.notes.sort(key=lambda n: (n.t, n.col))
        for n in self.notes:
            if not 0 <= n.col <= 6:
                raise ValueError(f"column {n.col} out of range")
            if n.d < 0:
                raise ValueError("negative duration")
            if not math.isfinite(n.t) or not math.isfinite(n.d):
                raise ValueError(f"non-finite t/d in column {n.col}")
        # same-column overlap check (format rule: no overlapping notes in a column)
        last_end: dict[int, float] = {}
        for n in self.notes:
            if n.col in last_end and n.t < last_end[n.col]:
                raise ValueError(f"overlapping notes in column {n.col} at {n.t}ms")
            last_end[n.col] = n.t + n.d

    def to_dict(self) -> dict:
        return {
            "formatVersion": 1,
            "meta": {
                "title": self.meta.title,
                "artist": self.meta.artist,
                "creator": self.meta.creator,
                "generatorVersion": self.meta.generator_version,
                "seed": self.meta.seed,
                "audioFile": self.meta.audio_file,
                "audioHashSha256": self.meta.audio_hash_sha256,
                "difficulty": {
                    "name": self.meta.difficulty_name,
                    "rating": self.meta.difficulty_rating,
                },
            },
            "timing": {
                "bpmMap": [{"timeMs": p.time_ms, "bpm": p.bpm} for p in self.bpm_map],
            },
            "notes": [
                {"t": n.t, "col": n.col, "d": n.d, "layer": n.layer, "conf": n.conf}
                for n in self.notes
            ],
        }

    def write(self, path: Path) -> None:
        self.validate()
        # allow_nan=False: json's default emits bare NaN/Infinity, which is not valid JSON and
        # which System.Text.Json refuses to parse — belt and braces behind validate()
        path.write_text(json.dumps(self.to_dict(), indent=1, allow_nan=False), encoding="utf-8")


def sha256_of(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()
