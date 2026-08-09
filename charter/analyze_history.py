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
    ("Gargoyle|HX") and schema-2 lines ("Gargoyle|HX|7K") land in ONE group.

    RECOMPOSED from title|difficulty|keys, never trusted from the file: PlayLog.LoadAll discards
    the stored chartKey and rebuilds it the same way, so trusting it here splits one chart into
    two groups on any line where the two disagree (a difficulty that itself looks like "7K", a
    hand-edited key, a schema-1 line whose width came from normalisation)."""
    title, diff = run.get("title"), run.get("difficulty")
    if title:
        return f"{title}|{diff or ''}|{run_keys(run)}K"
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
    # errors="replace" matches .NET's decoder, which substitutes U+FFFD and lets the line be
    # skipped as bad JSON. Without it one corrupt byte raised UnicodeDecodeError — a ValueError,
    # so neither this handler nor load_records' (JSONDecodeError, OSError) caught it — and the
    # whole analysis died on a file the game reads happily.
    text = path.read_text(encoding="utf-8-sig", errors="replace")
    for line in text.splitlines():
        line = line.strip()
        if not line:
            continue
        try:
            runs.append(_normalise(json.loads(line)))
        except json.JSONDecodeError:
            continue
    return runs


# The fields PlayLog.LoadAll normalises, and what it normalises them to. An explicit JSON null is
# NOT substituted by dict.get(key, default) — it comes back as None and then slices, formats and
# arithmetic downstream raise TypeError, killing the whole report over one bad line. The C# reader
# was taught to tolerate exactly this shape (see PlayLog.LoadAll); this is the same rule.
_STR_FIELDS = ("title", "difficulty", "playedAt", "replayFile", "judgeMode", "gaugeMode", "chartKey")
_NUM_FIELDS = {"cool": 0, "good": 0, "bad": 0, "miss": 0, "score": 0, "maxCombo": 0, "jams": 0,
               "keys": 0, "meanMs": 0.0, "stdDevMs": 0.0, "rate": 1.0}


def _normalise(run: dict) -> dict:
    if not isinstance(run, dict):
        return {}
    for f in _STR_FIELDS:
        if run.get(f) is None:
            run[f] = ""
    for f, default in _NUM_FIELDS.items():
        if run.get(f) is None:
            run[f] = default
    return run


def load_records(user_dir: Path, runs: list[dict]) -> list[list[dict]]:
    """One record list PER RUN, not one flat pile.

    Chord detection is simultaneity within ONE run (StatsAggregator builds its chord buckets
    inside the per-replay loop). Pooled, a note time that recurs across runs reads as a chord —
    so playing the same chart twice made 100% of its notes "chords", and the generated drills,
    which all share the same 1000 + n*250 ms grid, formed phantom chords across different files.
    Everything else (columns, deltas, long notes) is still pooled by the caller."""
    per_run: list[list[dict]] = []
    for run in runs:
        replay = user_dir / "replays" / run.get("replayFile", "")
        if not replay.is_file():
            continue
        try:
            data = json.loads(replay.read_text(encoding="utf-8-sig", errors="replace"))
            recs = data.get("records") or []
            if recs:
                per_run.append(recs)
        except (json.JSONDecodeError, OSError, ValueError):
            continue
    return per_run


def modal_keys(runs: list[dict]) -> int:
    """The width this profile actually plays at. A 3-key run's lane 0 is a different KEY from a
    7-key run's lane 0, so pooling widths would name the wrong finger."""
    counts: dict[int, int] = defaultdict(int)
    for run in runs:
        counts[run_keys(run)] += 1
    return max(counts.items(), key=lambda kv: (kv[1], kv[0]))[0] if counts else 7


def analyse(profile: str, keys: int, runs: list[dict], per_run: list[list[dict]]) -> Analysis:
    columns: dict[int, ColumnStats] = defaultdict(ColumnStats)
    ln = {"head": [0, 0], "tail": [0, 0]}          # [problems, total]
    deltas: list[float] = []

    # chord detection: notes sharing a rounded noteT WITHIN ONE RUN. The bucket has to be rebuilt
    # per run — pooled across runs, replaying a chart makes every one of its notes look like a
    # chord with itself, and drills (which all sit on the same 1000 + n*250 ms grid) form chords
    # across separate files. StatsAggregator builds these buckets inside its per-replay loop.
    chord_of: list[bool] = []
    records: list[dict] = []
    for run_records in per_run:
        by_time: dict[float, int] = defaultdict(int)
        for r in run_records:
            by_time[round(r.get("noteT", 0.0), 1)] += 1
        for r in run_records:
            records.append(r)
            chord_of.append(by_time[round(r.get("noteT", 0.0), 1)] > 1)

    chord = [0, 0]
    single = [0, 0]
    for i, r in enumerate(records):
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

        group = chord if chord_of[i] else single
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
            # a slowed run is shown but LABELLED: it belongs in "what you did" and must never be
            # read as a comparable score
            rate = float(run.get("rate", 1.0) or 1.0)
            tag = "" if abs(rate - 1.0) < 0.001 else f"  @{rate:.2f}x practice"
            when = (run.get("playedAt") or "?")[:16]
            lines.append(
                f"- {when}  score {run.get('score', 0):>7}  "
                f"acc {acc:6.1%}  miss {run.get('miss', 0):>3}  "
                f"σ {run.get('stdDevMs', 0):5.1f} ms{tag}")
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
        # Practice-rate runs are kept out of the TIMING and column stats for the reason the game
        # keeps them out of personal bests: at 0.75x the real-time windows are 33% wider, so
        # pooling them pulls the early/late mean toward zero. They are NOT kept out of the
        # progress list — the game's own history views count every attempt (only "your best" is
        # gated), and a chart worked on exclusively at 0.75x used to vanish from the one report
        # meant to direct practice. Absent "rate" = a line written before the rate mod, i.e. 1.0.
        full_rate = [r for r in all_runs if abs(float(r.get("rate", 1.0) or 1.0) - 1.0) < 0.001]
        # the width vote and the analysed population must be the SAME set, or the vote can pick a
        # width for which no analysable run exists and throw away every usable record
        keys = modal_keys(full_rate or all_runs)
        practice_runs = len(all_runs) - len(full_rate)
        if practice_runs:
            print(f"  [{profile}] {practice_runs} practice-rate run(s): shown in progress, "
                  f"excluded from timing")
        runs = [r for r in full_rate if run_keys(r) == keys]
        played = [r for r in all_runs if run_keys(r) == keys]      # every attempt, for progress
        per_run = load_records(args.user_dir, runs)
        a = analyse(profile, keys, played, per_run)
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
            # Mia's song list strips every [TRAINING] row (the kid view drops dev charts, and a
            # harness assertion pins it), so drills written for her profile are files she can
            # never open — while her picker card counted them and advertised practice that does
            # not exist. Her report is still generated; only the unreachable charts are skipped.
            if a.profile == "mia":
                print("  [mia] drills skipped: the kid song list does not show [TRAINING] rows")
                continue
            for line in write_drills(a):
                print(f"wrote training pack: {line}")
        print("drills appear in the game menu after [F5] rescan (marked [TRAINING])")


if __name__ == "__main__":
    main()
