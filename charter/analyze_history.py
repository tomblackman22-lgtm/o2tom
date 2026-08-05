"""Analyse play history and generate targeted training packs.

Reads every profile's history_*.jsonl + replay files from the Godot user dir, reports:
  - per-chart progress over time (accuracy / score / miss trend)
  - per-column weakness (miss+bad rate, early/late bias)
  - LN head vs tail accuracy
  - chord vs single-note accuracy
  - early/late bias overall

Then writes drill charts into client/charts/training/ that target the measured weaknesses,
one set per profile. Drills reuse the test-song audio grid (120 BPM, first beat 1000 ms) so
they are playable immediately. Deterministic: same history in, same drills out.

Usage:
  python analyze_history.py                  # report + generate drills, every profile
  python analyze_history.py --report-only
"""
from __future__ import annotations

import argparse
import json
import statistics
import sys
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

# The keys a player is actually given at each width — a Python copy of KeyLayout.LabelsFor.
# These are NOT a prefix of the 7-key row: each width keeps the hands where that width wants them.
KEY_LABELS: dict[int, list[str]] = {
    7: ["S", "D", "F", "Space", "J", "K", "L"],
    6: ["S", "D", "F", "J", "K", "L"],
    5: ["S", "D", "Space", "J", "K"],
    4: ["D", "F", "J", "K"],
    3: ["J", "K", "L"],          # Mia's row sits on the numpad (4 5 6), same three lanes
}

# 7-column source → lane, one row per width — a Python copy of DuoChart.FoldLane. Charts are
# always AUTHORED at 7 columns and folded to the profile's width on load (Main.cs:389), so a
# drill that means "practise lane 1" has to be written in the source column that folds there.
FOLD: dict[int, list[int]] = {
    7: [0, 1, 2, 3, 4, 5, 6],
    6: [0, 1, 2, 2, 3, 4, 5],
    5: [0, 0, 1, 2, 3, 4, 4],
    4: [0, 0, 1, 1, 2, 3, 3],
    3: [0, 0, 1, 1, 1, 2, 2],
}


def labels_for(keys: int) -> list[str]:
    return KEY_LABELS.get(keys, KEY_LABELS[7])


def source_col(lane: int, keys: int) -> int:
    """A 7-column source column that folds onto `lane` at this width."""
    row = FOLD.get(keys, FOLD[7])
    for col, mapped in enumerate(row):
        if mapped == lane:
            return col
    return min(max(lane, 0), 6)


def run_keys(run: dict) -> int:
    """Schema 1 predates key widths and was all 7-key (PlayLog.NormaliseKeys)."""
    keys = run.get("keys") or 7
    return keys if 3 <= keys <= 7 else 7


def _has_width(chart_key: str) -> bool:
    """True when a chart key already carries its "|NK" segment (PlayLog.HasWidth)."""
    bar = chart_key.rfind("|")
    if bar < 0 or bar >= len(chart_key) - 2:
        return False
    tail = chart_key[bar + 1:]
    return tail[-1] == "K" and tail[:-1].isdigit()


def chart_key(run: dict) -> str:
    """Chart identity including width — mirrors RunSummary.KeyOf so schema-1 lines
    ("Gargoyle|HX") and schema-2 lines ("Gargoyle|HX|7K") land in ONE group."""
    key = run.get("chartKey") or "?"
    return key if _has_width(key) else f"{key}|{run_keys(run)}K"


def history_files(user_dir: Path) -> list[tuple[str, Path]]:
    """(profile, path) for every profile that has played. Tom keeps the original filename;
    everyone else is history_<profile>.jsonl (Main.cs:546-547)."""
    out: list[tuple[str, Path]] = []
    tom = user_dir / "history.jsonl"
    if tom.is_file():
        out.append(("tom", tom))
    for f in sorted(user_dir.glob("history_*.jsonl")):
        # races_duo.jsonl is the race log; history_duo.jsonl is its pre-migration name and holds
        # DuoRunSummary lines — a different schema, not solo runs (Main.Duo.cs:266-271)
        if f.name == "history_duo.jsonl":
            continue
        out.append((f.name[len("history_"):-len(".jsonl")], f))
    return out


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
    profile: str
    keys: int
    runs: list[dict]
    columns: dict[int, ColumnStats]
    ln_head_problem: float
    ln_tail_problem: float
    chord_problem: float
    single_problem: float
    overall_mean: float
    overall_std: float
    n_records: int


def load_history(path: Path) -> list[dict]:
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


def modal_keys(runs: list[dict]) -> int:
    """The width this profile actually plays at. A 3-key run's lane 0 is a different KEY from a
    7-key run's lane 0, so pooling widths would name the wrong finger."""
    counts: dict[int, int] = defaultdict(int)
    for run in runs:
        counts[run_keys(run)] += 1
    return max(counts.items(), key=lambda kv: (kv[1], kv[0]))[0] if counts else 7


def analyse(profile: str, keys: int, runs: list[dict], records: list[dict]) -> Analysis:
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
        profile=profile,
        keys=keys,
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


def group_by_chart(runs: list[dict]) -> dict[str, list[dict]]:
    """Runs grouped by chart identity, width included — so a song played before and after the
    key-width change is ONE progress line, not two."""
    by_chart: dict[str, list[dict]] = defaultdict(list)
    for run in runs:
        by_chart[chart_key(run)].append(run)
    return by_chart


def report(a: Analysis) -> str:
    names = labels_for(a.keys)
    lines = [f"# o2Tom play analysis — {a.profile} ({a.keys}-key)", ""]
    lines.append(f"runs recorded: {len(a.runs)}   judgements analysed: {a.n_records}")
    lines.append("")

    lines.append("## Progress per chart")
    for key, chart_runs in sorted(group_by_chart(a.runs).items()):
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
    for col in range(a.keys):
        s = a.columns.get(col, ColumnStats())
        lines.append(
            f"| {names[col]} | {s.total} | {s.miss} | {s.bad} | {s.problem_rate:.1%} | {s.mean:+.0f} ms |")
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
    """Weakest lanes, MEASURED ones only — with no data every rate ties at 0.0 and the sort
    would silently hand back the two highest-numbered lanes as if they were a finding."""
    scored = [(a.columns[c].problem_rate, c) for c in range(a.keys)
              if a.columns.get(c) is not None and a.columns[c].total > 0]
    scored.sort(reverse=True)
    cols = [c for _, c in scored[:n]]
    for c in range(a.keys):                      # top up from the left when nothing is measured
        if len(cols) >= n:
            break
        if c not in cols:
            cols.append(c)
    return cols


def drill_columns(a: Analysis) -> ChartFile:
    """8th-note lines weighted toward the two worst lanes, no jacks.

    The cycle is w1 w2 w1 f w2 w1 w2 f: the weak PAIR carries six of every eight notes and the
    two filler slots rotate through the remaining lanes. Filling by "everything else" instead
    would hand HALF the drill to the strongest lane at 3 keys, where only one lane is left over.
    """
    w1, w2 = worst_columns(a)
    chart = ChartFile(bpm_map=[BpmPoint(0.0, BPM)])
    others = [c for c in range(a.keys) if c not in (w1, w2)] or [w1]
    cycle = ["w", "w", "w", "f", "w", "w", "w", "f"]
    weak_i = fill_i = i = 0
    for bar in range(28):                        # ~56 s
        for eighth in range(8):
            if cycle[i % len(cycle)] == "w":
                lane = (w1, w2)[weak_i % 2]      # alternating, so adjacent entries always differ
                weak_i += 1
            else:
                lane = others[fill_i % len(others)]
                fill_i += 1
            i += 1
            chart.notes.append(Note(t=beat(bar * 4) + eighth * BEAT_MS / 2,
                                    col=source_col(lane, a.keys)))
    return chart


def drill_ln(a: Analysis) -> ChartFile:
    """Long notes of varying lengths with taps between — targets tail releases."""
    chart = ChartFile(bpm_map=[BpmPoint(0.0, BPM)])
    w = worst_columns(a)
    lanes = (w + [c for c in range(a.keys) if c not in w])[:min(5, a.keys)]
    lengths = [1.0, 2.0, 0.5, 1.5]               # beats
    i = 0
    b = 0.0
    while b < 108.0:                             # ~55 s
        lane = lanes[i % len(lanes)]
        ln_beats = lengths[i % len(lengths)]
        chart.notes.append(Note(t=beat(b), col=source_col(lane, a.keys), d=ln_beats * BEAT_MS))
        tap_lane = lanes[(i + 2) % len(lanes)]
        if tap_lane != lane:
            chart.notes.append(Note(t=beat(b + ln_beats / 2), col=source_col(tap_lane, a.keys)))
        b += ln_beats + 1.0
        i += 1
    return chart


def drill_chords(a: Analysis) -> ChartFile:
    """2-3 note chords on beats, singles on off-beats — shapes spread across the player's hands."""
    chart = ChartFile(bpm_map=[BpmPoint(0.0, BPM)])
    n = a.keys
    shapes: list[tuple[int, ...]] = [tuple(sorted({i % n, (i + n // 2) % n})) for i in range(n)]
    if n >= 5:
        shapes.append((0, n // 2, n - 1))
    for i in range(112):                         # ~56 s of quarters
        t = beat(float(i))
        if i % 2 == 0:
            for lane in shapes[(i // 2) % len(shapes)]:
                chart.notes.append(Note(t=t, col=source_col(lane, n)))
        else:
            chart.notes.append(Note(t=t, col=source_col((3 + i) % n, n)))
    return chart


def drill_precision(a: Analysis) -> ChartFile:
    """Steady quarters sweeping all lanes — consistency/offset practice."""
    chart = ChartFile(bpm_map=[BpmPoint(0.0, BPM)])
    n = a.keys
    sweep = list(range(n)) + list(range(n - 2, 0, -1))
    for i in range(112):
        chart.notes.append(Note(t=beat(float(i)), col=source_col(sweep[i % len(sweep)], n)))
    return chart


def write_drills(a: Analysis) -> list[str]:
    TRAINING_DIR.mkdir(parents=True, exist_ok=True)
    song_hash = sha256_of(SONG_WAV) if SONG_WAV.exists() else ""
    names = labels_for(a.keys)
    w1, w2 = worst_columns(a)

    drills = [
        ("drill_columns", f"Keys {names[w1]}+{names[w2]}", drill_columns(a)),
        ("drill_ln", "LN releases", drill_ln(a)),
        ("drill_chords", "Chords", drill_chords(a)),
        ("drill_precision", "Precision", drill_precision(a)),
    ]
    written = []
    for name, title, chart in drills:
        # audio_file is resolved relative to res://charts/ by the client, regardless of
        # where the chart itself lives — so this points at charts/audio/song.wav
        chart.meta = ChartMeta(
            title=f"Drill: {title} ({a.profile})", artist="o2tom analyser",
            audio_file="audio/song.wav", audio_hash_sha256=song_hash,
            difficulty_name="TR", difficulty_rating=0)
        # FLAT in the training dir: the menu scans it with DirAccess.GetFilesAt, which does
        # not recurse (Main.Menu.cs:157), so a per-profile SUBFOLDER would never be listed
        out = TRAINING_DIR / f"{name}_{a.profile}.o2t.json"
        chart.write(out)
        written.append(f"{out.name} ({title}, {len(chart.notes)} notes)")
    return written


def main() -> None:
    # σ and ⚠ in the report are non-cp1252: a redirect or a pipe makes stdout fall back to the
    # locale encoding, and printing before saving would lose the finished report to a traceback.
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

    parser = argparse.ArgumentParser()
    parser.add_argument("--user-dir", type=Path, default=USER_DIR)
    parser.add_argument("--report-only", action="store_true")
    args = parser.parse_args()

    profiles = history_files(args.user_dir)
    if not profiles:
        print(f"no history in {args.user_dir} — play some songs first")
        return

    sections: list[str] = []
    analyses: list[Analysis] = []
    for profile, path in profiles:
        all_runs = load_history(path)
        if not all_runs:
            continue
        keys = modal_keys(all_runs)
        # Practice-rate runs are excluded the same way and for the same reason the game keeps
        # them out of personal bests: at 0.75x the effective real-time windows are 33% wider, so
        # pooling them pulls the early/late mean toward zero and flatters every accuracy trend.
        # Absent "rate" means a line written before the rate mod existed, i.e. full speed.
        full_rate = [r for r in all_runs if abs(float(r.get("rate", 1.0)) - 1.0) < 0.001]
        practice_runs = len(all_runs) - len(full_rate)
        if practice_runs:
            print(f"  [{profile}] ignoring {practice_runs} practice-rate run(s)")
        runs = [r for r in full_rate if run_keys(r) == keys]
        records = load_records(args.user_dir, runs)
        a = analyse(profile, keys, runs, records)
        analyses.append(a)
        sections.append(report(a))

    if not analyses:
        print(f"no runs in {args.user_dir} — play some songs first")
        return

    text = "\n".join(sections)
    REPORT_DIR.mkdir(exist_ok=True)
    out = REPORT_DIR / "analysis-latest.md"
    out.write_text(text, encoding="utf-8")      # disk first, console second
    print(text)
    print(f"report saved: {out}")

    if not args.report_only:
        for a in analyses:
            for line in write_drills(a):
                print(f"wrote training pack: {line}")
        print("drills appear in the game menu after [F5] rescan (marked [TRAINING])")


if __name__ == "__main__":
    main()
