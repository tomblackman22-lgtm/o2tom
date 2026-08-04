"""Tests for the history analyser — the charter tooling had none.

Run: python -m pytest charter/tests      (or: python charter/tests/test_analyze_history.py)
"""
from __future__ import annotations

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))

from analyze_history import (  # noqa: E402
    Analysis, ColumnStats, FOLD, chart_key, group_by_chart, history_files,
    labels_for, modal_keys, run_keys, source_col, worst_columns,
)


def test_schema_1_and_2_group_as_one_chart():
    """A song played before and after the key-width change is ONE progress line."""
    runs = [
        {"schema": 1, "chartKey": "Gargoyle|HX", "score": 100},          # no width — 7-key era
        {"schema": 2, "chartKey": "Gargoyle|HX|7K", "keys": 7, "score": 200},
    ]
    by_chart = group_by_chart(runs)
    assert len(by_chart) == 1
    assert list(by_chart) == ["Gargoyle|HX|7K"]
    assert len(by_chart["Gargoyle|HX|7K"]) == 2


def test_same_song_at_two_widths_stays_apart():
    runs = [
        {"chartKey": "Gargoyle|HX|7K", "keys": 7},
        {"chartKey": "Gargoyle|HX|3K", "keys": 3},
    ]
    assert len(group_by_chart(runs)) == 2


def test_run_keys_defaults_schema_1_to_seven():
    assert run_keys({"chartKey": "x|HX"}) == 7
    assert run_keys({"keys": 3}) == 3
    assert run_keys({"keys": 0}) == 7          # PlayLog.NormaliseKeys
    assert chart_key({"chartKey": "x|HX", "keys": 3}) == "x|HX|3K"


def test_modal_keys_picks_the_width_actually_played():
    runs = [{"keys": 3}, {"keys": 3}, {"keys": 7}]
    assert modal_keys(runs) == 3
    assert modal_keys([]) == 7


def test_history_files_finds_every_profile_but_not_the_race_log(tmp_path: Path):
    (tmp_path / "history.jsonl").write_text("{}", encoding="utf-8")
    (tmp_path / "history_mia.jsonl").write_text("{}", encoding="utf-8")
    (tmp_path / "history_duo.jsonl").write_text("{}", encoding="utf-8")   # races, other schema
    (tmp_path / "races_duo.jsonl").write_text("{}", encoding="utf-8")
    found = dict(history_files(tmp_path))
    assert set(found) == {"tom", "mia"}


def test_labels_are_per_width_not_a_prefix():
    assert labels_for(7)[0] == "S"
    assert labels_for(3) == ["J", "K", "L"]     # Mia's row — lane 0 is NOT "S"
    assert labels_for(4) == ["D", "F", "J", "K"]


def test_source_col_round_trips_through_the_fold():
    for keys, row in FOLD.items():
        for lane in range(keys):
            assert row[source_col(lane, keys)] == lane


def _analysis(keys: int, columns: dict[int, ColumnStats]) -> Analysis:
    return Analysis(profile="t", keys=keys, runs=[], columns=columns, ln_head_problem=0,
                    ln_tail_problem=0, chord_problem=0, single_problem=0,
                    overall_mean=0, overall_std=0, n_records=0)


def test_worst_columns_ignores_lanes_with_no_data():
    cols = {0: ColumnStats(total=100, miss=30), 1: ColumnStats(total=100, miss=1)}
    assert worst_columns(_analysis(7, cols)) == [0, 1]
    # nothing measured: fall back to the leftmost lanes rather than "6 and 5 tied at 0.0"
    assert worst_columns(_analysis(7, {})) == [0, 1]


def test_drills_stay_inside_the_players_lanes():
    from analyze_history import drill_chords, drill_columns, drill_ln, drill_precision
    for keys in (3, 4, 5, 6, 7):
        a = _analysis(keys, {})
        for make in (drill_columns, drill_ln, drill_chords, drill_precision):
            chart = make(a)
            chart.validate()                     # raises on overlap / bad column
            lanes = {FOLD[keys][n.col] for n in chart.notes}
            assert lanes <= set(range(keys)), f"{make.__name__} at {keys}K"
            assert chart.notes, f"{make.__name__} at {keys}K produced nothing"


if __name__ == "__main__":
    import pytest
    raise SystemExit(pytest.main([__file__, "-q"]))
