"""Analyse play history and generate targeted training packs.

Reads history.jsonl + replay files from the Godot user dir, reports:
  - per-chart progress over time (accuracy / score / miss trend)
  - per-column weakness (miss+bad rate, early/late bias)
  - LN head vs tail accuracy
  - chord vs single-note accuracy
  - early/late bias overall

Then writes drill charts into client/charts/training/ that target the measured weaknesses.
Drills reuse the test-song audio grid (120 BPM, first beat 1000 ms) so they are playable
immediately. Deterministic: same history in, same drills out.

Usage:
  python analyze_history.py                  # report + generate drills
  python analyze_history.py --report-only
"""
from __future__ import annotations

import argparse
import json
import statistics
from collections import defaultdict
from dataclasses import dataclass, field
from pathlib import Path

from o2t_format import BpmPoint, ChartFile, ChartMeta, Note, sha256_of

USER_DIR = Path.home() / "AppData/Roaming/Godot/app_userdata/o2Tom"
REPO = Path(__file__).resolve().parent.parent
TRAINING_DIR = REPO / "client" / "charts" / "training"
REPORT_DIR = REPO / "reports"
SONG_WAV = REPO / "client" / "charts" / "audio" / "song.wav"

BPM = 120.0
BEAT_MS = 60000.0 / BPM
FIRST_BEAT_MS = 1000.0
KEY_NAMES = ["S", "D", "F", "Space", "J", "K", "L"]


@dataclass
class ColumnStats:
    total: int = 0
    miss: int = 0
    bad: int = 0
    deltas: list[float] = field(default_factory=list)

    @property
    def problem_rate(self) -> float:
        return (self.miss + self.bad) / self.total if self.total else 0.0

    @property
    def mean(self) -> float:
        return statistics.mean(self.deltas) if self.deltas else 0.0


@dataclass
class Analysis:
    runs: list[dict]
    columns: dict[int, ColumnStats]
    ln_head_problem: float
    ln_tail_problem: float
    chord_problem: float
    single_problem: float
    overall_mean: float
    overall_std: float
    n_records: int


def load_history(user_dir: Path) -> list[dict]:
    path = user_dir / "history.jsonl"
    if not path.exists():
        return []
    runs = []
    for line in path.read_text(encoding="utf-8-sig").splitlines():
        line = line.strip()
        if not line:
            continue
        try:
            runs.append(json.loads(line))
        except json.JSONDecodeError:
            continue
    return runs


def load_records(user_dir: Path, runs: list[dict]) -> list[dict]:
    records: list[dict] = []
    for run in runs:
        replay = user_dir / "replays" / run.get("replayFile", "")
        if not replay.is_file():
            continue
        try:
            data = json.loads(replay.read_text(encoding="utf-8-sig"))
            records.extend(data.get("records", []))
        except (json.JSONDecodeError, OSError):
            continue
    return records


def analyse(runs: list[dict], records: list[dict]) -> Analysis:
    columns: dict[int, ColumnStats] = defaultdict(ColumnStats)
    ln = {"head": [0, 0], "tail": [0, 0]}          # [problems, total]
    deltas: list[float] = []

    # chord detection: notes sharing a rounded noteT
    by_time: dict[float, list[dict]] = defaultdict(list)
    for r in records:
        by_time[round(r.get("noteT", 0.0), 1)].append(r)

    chord = [0, 0]
    single = [0, 0]
    for r in records:
        col = r.get("col", 0)
        tier = r.get("tier", "")
        problem = tier in ("Bad", "Miss")
        stats = columns[col]
        stats.total += 1
        if tier == "Miss":
            stats.miss += 1
        elif tier == "Bad":
            stats.bad += 1
        if r.get("deltaMs") is not None:
            stats.deltas.append(r["deltaMs"])
            deltas.append(r["deltaMs"])

        bucket = "tail" if r.get("lnTail") else "head"
        ln[bucket][0] += 1 if problem else 0
        ln[bucket][1] += 1

        group = chord if len(by_time[round(r.get("noteT", 0.0), 1)]) > 1 else single
        group[0] += 1 if problem else 0
        group[1] += 1

    return Analysis(
        runs=runs,
        columns=dict(columns),
        ln_head_problem=ln["head"][0] / ln["head"][1] if ln["head"][1] else 0,
        ln_tail_problem=ln["tail"][0] / ln["tail"][1] if ln["tail"][1] else 0,
        chord_problem=chord[0] / chord[1] if chord[1] else 0,
        single_problem=single[0] / single[1] if single[1] else 0,
        overall_mean=statistics.mean(deltas) if deltas else 0,
        overall_std=statistics.stdev(deltas) if len(deltas) > 1 else 0,
        n_records=len(records),
    )


def report(a: Analysis) -> str:
    lines = ["# o2Tom play analysis", ""]
    lines.append(f"runs recorded: {len(a.runs)}   judgements analysed: {a.n_records}")
    lines.append("")

    lines.append("## Progress per chart")
    by_chart: dict[str, list[dict]] = defaultdict(list)
    for run in a.runs:
        by_chart[run.get("chartKey", "?")].append(run)
    for key, chart_runs in sorted(by_chart.items()):
        lines.append(f"### {key}")
        for run in chart_runs:
            total = max(1, run.get("cool", 0) + run.get("good", 0) + run.get("bad", 0) + run.get("miss", 0))
            acc = (run.get("cool", 0) + run.get("good", 0) * 0.5) / total
            lines.append(
                f"- {run.get('playedAt', '?')[:16]}  score {run.get('score', 0):>7}  "
                f"acc {acc:6.1%}  miss {run.get('miss', 0):>3}  σ {run.get('stdDevMs', 0):5.1f} ms")
        lines.append("")

    lines.append("## Column breakdown (all runs)")
    lines.append("| key | judged | miss | bad | problem rate | bias |")
    lines.append("|---|---|---|---|---|---|")
    for col in range(7):
        s = a.columns.get(col, ColumnStats())
        lines.append(
            f"| {KEY_NAMES[col]} | {s.total} | {s.miss} | {s.bad} | {s.problem_rate:.1%} | {s.mean:+.0f} ms |")
    lines.append("")

    lines.append("## Patterns")
    lines.append(f"- LN heads problem rate: {a.ln_head_problem:.1%}   LN tails: {a.ln_tail_problem:.1%}")
    lines.append(f"- chord notes problem rate: {a.chord_problem:.1%}   single notes: {a.single_problem:.1%}")
    bias = "early" if a.overall_mean < 0 else "late"
    lines.append(f"- overall bias {a.overall_mean:+.1f} ms ({bias}), spread σ {a.overall_std:.1f} ms")
    if abs(a.overall_mean) > 10:
        lines.append(f"  ⚠ consistent {bias} bias > 10 ms — re-run the offset wizard "
                     f"(or add {-a.overall_mean:+.0f} ms to the saved offset)")
    lines.append("")
    return "\n".join(lines)


def beat(b: float) -> float:
    return FIRST_BEAT_MS + b * BEAT_MS


def worst_columns(a: Analysis, n: int = 2) -> list[int]:
    scored = [(a.columns.get(c, ColumnStats()).problem_rate, c) for c in range(7)]
    scored.sort(reverse=True)
    return [c for _, c in scored[:n]]


def drill_columns(a: Analysis) -> ChartFile:
    """8th-note lines weighted toward the two worst columns, no jacks."""
    w1, w2 = worst_columns(a)
    chart = ChartFile(bpm_map=[BpmPoint(0.0, BPM)])
    others = [c for c in range(7) if c not in (w1, w2)]
    pattern = [w1, others[0], w2, others[1], w1, others[2], w2, others[3]]
    for bar in range(28):                        # ~56 s
        for eighth in range(8):
            col = pattern[(bar + eighth) % len(pattern)]
            chart.notes.append(Note(t=beat(bar * 4) + eighth * BEAT_MS / 2, col=col))
    return chart


def drill_ln(a: Analysis) -> ChartFile:
    """Long notes of varying lengths with taps between — targets tail releases."""
    chart = ChartFile(bpm_map=[BpmPoint(0.0, BPM)])
    w = worst_columns(a)
    cols = (w + [c for c in range(7) if c not in w])[:5]
    lengths = [1.0, 2.0, 0.5, 1.5]               # beats
    i = 0
    b = 0.0
    while b < 108.0:                             # ~55 s
        col = cols[i % len(cols)]
        ln_beats = lengths[i % len(lengths)]
        chart.notes.append(Note(t=beat(b), col=col, d=ln_beats * BEAT_MS))
        tap_col = cols[(i + 2) % len(cols)]
        if tap_col != col:
            chart.notes.append(Note(t=beat(b + ln_beats / 2), col=tap_col))
        b += ln_beats + 1.0
        i += 1
    return chart


def drill_chords(a: Analysis) -> ChartFile:
    """2-3 note chords on beats, singles on off-beats."""
    chart = ChartFile(bpm_map=[BpmPoint(0.0, BPM)])
    shapes = [(0, 4), (1, 5), (2, 6), (0, 3, 6), (1, 4), (2, 5), (0, 2), (4, 6)]
    for i in range(112):                         # ~56 s of quarters
        t = beat(float(i))
        if i % 2 == 0:
            for col in shapes[(i // 2) % len(shapes)]:
                chart.notes.append(Note(t=t, col=col))
        else:
            chart.notes.append(Note(t=t, col=(3 + i) % 7))
    return chart


def drill_precision(a: Analysis) -> ChartFile:
    """Steady quarters sweeping all columns — consistency/offset practice."""
    chart = ChartFile(bpm_map=[BpmPoint(0.0, BPM)])
    sweep = [0, 1, 2, 3, 4, 5, 6, 5, 4, 3, 2, 1]
    for i in range(112):
        chart.notes.append(Note(t=beat(float(i)), col=sweep[i % len(sweep)]))
    return chart


def write_drills(a: Analysis) -> list[str]:
    TRAINING_DIR.mkdir(parents=True, exist_ok=True)
    song_hash = sha256_of(SONG_WAV) if SONG_WAV.exists() else ""
    w1, w2 = worst_columns(a)

    drills = [
        ("drill_columns", f"Columns {KEY_NAMES[w1]}+{KEY_NAMES[w2]}", drill_columns(a)),
        ("drill_ln", "LN releases", drill_ln(a)),
        ("drill_chords", "Chords", drill_chords(a)),
        ("drill_precision", "Precision", drill_precision(a)),
    ]
    written = []
    for name, title, chart in drills:
        # audio_file is resolved relative to res://charts/ by the client, regardless of
        # where the chart itself lives — so this points at charts/audio/song.wav
        chart.meta = ChartMeta(
            title=f"Drill: {title}", artist="o2tom analyser",
            audio_file="audio/song.wav", audio_hash_sha256=song_hash,
            difficulty_name="TR", difficulty_rating=0)
        chart.write(TRAINING_DIR / f"{name}.o2t.json")
        written.append(f"{name}.o2t.json ({title}, {len(chart.notes)} notes)")
    return written


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--user-dir", type=Path, default=USER_DIR)
    parser.add_argument("--report-only", action="store_true")
    args = parser.parse_args()

    runs = [r for r in load_history(args.user_dir)]
    if not runs:
        print(f"no history at {args.user_dir / 'history.jsonl'} — play some songs first")
        return
    records = load_records(args.user_dir, runs)
    a = analyse(runs, records)

    text = report(a)
    print(text)
    REPORT_DIR.mkdir(exist_ok=True)
    out = REPORT_DIR / "analysis-latest.md"
    out.write_text(text, encoding="utf-8")
    print(f"report saved: {out}")

    if not args.report_only:
        for line in write_drills(a):
            print(f"wrote training pack: {line}")
        print("drills appear in the game menu after [F5] rescan (marked [TRAINING])")


if __name__ == "__main__":
    main()
