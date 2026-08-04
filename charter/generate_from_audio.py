"""Generate playable charts from your own music library (M3, first cut).

Pipeline (lightweight stand-in for the eventual Demucs/madmom chain, brief §6):
  load audio → tempo + beat grid (librosa) → onset detection in three frequency bands
  (low = drums layer, mid = melody, high = lead) → layered difficulty (EX = drums,
  NX = +melody, HX = +lead) → pitch→column mapping → hard-constraint repair →
  sustained-energy long notes → canonical .o2t.json ×3 into library/<song>/.

Usage:
  python generate_from_audio.py "C:/path/to/track.mp3" [more files or folders...]
  python generate_from_audio.py --out-name mysong "C:/music/track.flac"

The client lists everything in o2tom/library/ automatically (F5 rescan in the menu).
Deterministic for a given audio file. Audio is copied next to the charts.
"""
from __future__ import annotations

import argparse
import shutil
import sys
from dataclasses import dataclass
from pathlib import Path

import numpy as np

from o2t_format import BpmPoint, ChartFile, ChartMeta, Note, sha256_of

LIBRARY = Path(__file__).resolve().parent.parent / "library"
SR = 22050
HOP = 512
MIN_GAP_MS = 60.0          # same-column spacing (brief §6)
LEAD_IN_MS = 1500.0        # docs/o2jam-behaviour.md §6: nothing is playable before beat 0.
                           # The audio is NOT shifted — onsets inside the lead-in are dropped, so
                           # chart time still equals audio position and sync is untouched.
LO_BPM = 95.0              # octave-error guard band, EXACTLY one octave: [LO, 2·LO)
# beat-relative judgement half-windows (BeatJudge: 0.2/0.8 × the 0.664 normaliser)
COOL_BEATS = 0.2 * 0.664
BAD_BEATS = 0.8 * 0.664
# drum anchors: a hand-alternating PAIR per 8-measure section, rotating across sections, so the
# kick moves between hands instead of hammering one key (make_test_chart.py:111 — no jacks).
DRUM_PAIRS = [(0, 6), (1, 5), (2, 4)]
AUDIO_EXTS = {".mp3", ".ogg", ".wav", ".flac", ".m4a"}


@dataclass
class Onset:
    time_ms: float
    strength: float
    band: str            # drums | melody | lead
    pitch: float         # spectral centroid Hz at onset (column mapping)
    sustain_ms: float    # >0 → candidate long note


def band_onsets(y: np.ndarray, sr: int) -> list[Onset]:
    import librosa

    S = np.abs(librosa.stft(y, hop_length=HOP))
    freqs = librosa.fft_frequencies(sr=sr)
    bands = {
        "drums": (0.0, 160.0),
        "melody": (160.0, 2000.0),
        "lead": (2000.0, 8000.0),
    }
    rms = librosa.feature.rms(S=S, hop_length=HOP)[0]
    centroid = librosa.feature.spectral_centroid(S=S, sr=sr, hop_length=HOP)[0]
    out: list[Onset] = []

    for band, (lo, hi) in bands.items():
        mask = (freqs >= lo) & (freqs < hi)
        env = librosa.onset.onset_strength(S=librosa.amplitude_to_db(S[mask]), sr=sr, hop_length=HOP)
        frames = librosa.onset.onset_detect(
            onset_envelope=env, sr=sr, hop_length=HOP, backtrack=False, delta=0.35)
        for f in frames:
            t_ms = float(librosa.frames_to_time(f, sr=sr, hop_length=HOP)) * 1000.0
            strength = float(env[f]) if f < len(env) else 0.0

            sustain = 0.0
            if band == "melody" and f < len(rms):
                # sustained envelope → LN candidate: energy stays ≥60% of the onset level
                level = rms[f]
                k = f
                while k + 1 < len(rms) and rms[k + 1] >= 0.6 * level:
                    k += 1
                sustain = float(librosa.frames_to_time(k - f, sr=sr, hop_length=HOP)) * 1000.0

            out.append(Onset(
                time_ms=t_ms, strength=strength, band=band,
                pitch=float(centroid[min(f, len(centroid) - 1)]),
                sustain_ms=sustain))
    out.sort(key=lambda o: o.time_ms)
    return out


def pitch_to_column(pitch: float, lo: float, hi: float) -> int:
    """Monotonic pitch→column, low left high right (brief §6)."""
    if hi <= lo:
        return 3
    x = (pitch - lo) / (hi - lo)
    return int(np.clip(round(x * 6), 0, 6))


def build_chart(onsets: list[Onset], layers: set[str], bpm: float) -> ChartFile:
    chart = ChartFile(bpm_map=[BpmPoint(0.0, float(bpm))])
    picked = [o for o in onsets if o.band in layers]
    if not picked:
        return chart

    pitches = sorted(o.pitch for o in picked if o.band != "drums") or [200.0, 2000.0]
    p_lo, p_hi = pitches[int(0.05 * len(pitches))], pitches[int(0.95 * len(pitches)) - 1]

    last_note_end: dict[int, float] = {}
    last_cols: list[int] = []
    drum_pair = DRUM_PAIRS[0]
    drum_flip = 0
    section = -1

    for o in picked:
        # nothing before beat 0 is playable: the field's lead distance is longer than the onset's
        # own timestamp, so these notes would spawn already below the top of the field
        if o.time_ms < LEAD_IN_MS:
            continue

        # rotate drum anchor per 8-measure section (approx via time)
        sec = int(o.time_ms // (8 * 4 * 60000.0 / bpm))
        if sec != section:
            section = sec
            drum_pair = DRUM_PAIRS[sec % len(DRUM_PAIRS)]
            drum_flip = 0

        if o.band == "drums":
            col = drum_pair[drum_flip]
            drum_flip ^= 1
        else:
            col = pitch_to_column(o.pitch, p_lo, p_hi)

        # ---- hard-constraint repair (brief §6) ----
        for _ in range(7):
            ok = True
            # min same-column spacing
            if o.time_ms - last_note_end.get(col, -1e9) < MIN_GAP_MS:
                ok = False
            # no jacks AT ALL — the same column twice in a row is a mash, not a pattern
            # (make_test_chart.py:111 states the same constraint for the hand-written charts)
            elif last_cols and last_cols[-1] == col:
                ok = False
            # no column >3 times in a 16-note window
            elif last_cols[-16:].count(col) >= 3:
                ok = False
            if ok:
                break
            col = (col + 1) % 7
        else:
            continue    # nowhere to place — drop the onset

        d = 0.0
        if o.sustain_ms >= 400.0:
            # no clipping pass needed: the same-column spacing rule above admits a note only when
            # o.time_ms - last_note_end[col] >= MIN_GAP_MS, i.e. b.t >= a.t + a.d + MIN_GAP_MS
            d = float(min(o.sustain_ms, 2000.0))
        chart.notes.append(Note(
            t=round(o.time_ms, 3), col=col, d=round(d, 3),
            layer={"drums": "drums", "melody": "melody", "lead": "vocal"}[o.band],
            conf=round(min(1.0, o.strength / 10.0), 3)))
        last_note_end[col] = o.time_ms + d
        last_cols.append(col)

    return chart


def generate(audio_path: Path, out_name: str | None) -> None:
    import librosa

    print(f"analysing {audio_path.name} …")
    y, sr = librosa.load(str(audio_path), sr=SR, mono=True)
    tempo, _ = librosa.beat.beat_track(y=y, sr=sr, hop_length=HOP)
    bpm = float(np.atleast_1d(tempo)[0])
    if not np.isfinite(bpm) or bpm <= 0:
        bpm = 120.0
    # Octave-error guard: judgement is beat-relative, so this one number decides how forgiving the
    # chart is. The band must be EXACTLY one octave — a wider one (the old 90-220) contains both a
    # true tempo and its double, so the guard never fires precisely where librosa doubles most.
    while bpm < LO_BPM:
        bpm *= 2
    while bpm >= LO_BPM * 2:
        bpm /= 2
    onsets = band_onsets(y, sr)
    print(f"  bpm {bpm:.1f}, {len(onsets)} onsets "
          f"({sum(o.band == 'drums' for o in onsets)} drums / "
          f"{sum(o.band == 'melody' for o in onsets)} melody / "
          f"{sum(o.band == 'lead' for o in onsets)} lead)")

    name = out_name or audio_path.stem
    out_dir = LIBRARY / name
    out_dir.mkdir(parents=True, exist_ok=True)
    audio_copy = out_dir / audio_path.name
    if not audio_copy.exists():
        shutil.copy2(audio_path, audio_copy)
    audio_hash = sha256_of(audio_copy)

    difficulties = [
        ("EX", {"drums"}, 15.0),
        ("NX", {"drums", "melody"}, 25.0),
        ("HX", {"drums", "melody", "lead"}, 35.0),
    ]
    beat_ms = 60000.0 / bpm
    for diff_name, layers, rating in difficulties:
        chart = build_chart(onsets, layers, bpm)
        if len(chart.notes) < 20:
            print(f"  {diff_name}: only {len(chart.notes)} notes — skipped")
            continue
        chart.meta = ChartMeta(
            title=name, artist="library", creator="o2tom-charter/audio",
            audio_file=audio_path.name, audio_hash_sha256=audio_hash,
            difficulty_name=diff_name, difficulty_rating=rating)
        out = out_dir / f"{name}_{diff_name}.o2t.json"
        chart.write(out)
        nps = len(chart.notes) / max(1.0, (max(n.t for n in chart.notes) - min(n.t for n in chart.notes)) / 1000.0)
        # surface the judgement windows the BPM guess buys: a doubled tempo halves them silently
        print(f"  {diff_name}: {len(chart.notes)} notes ({nps:.1f} nps) → {out.name}  "
              f"[bpm {bpm:.1f} → COOL ±{COOL_BEATS * beat_ms:.0f} ms, BAD ±{BAD_BEATS * beat_ms:.0f} ms]")


def collect_audio(args: list[str]) -> list[Path]:
    files: list[Path] = []
    for a in args:
        p = Path(a)
        if p.is_dir():
            files.extend(f for f in sorted(p.rglob("*")) if f.suffix.lower() in AUDIO_EXTS)
        elif p.is_file() and p.suffix.lower() in AUDIO_EXTS:
            files.append(p)
        else:
            print(f"skipping {a} (not an audio file)", file=sys.stderr)
    return files


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("inputs", nargs="+", help="audio files or folders")
    parser.add_argument("--out-name", default=None, help="override song folder name (single input)")
    args = parser.parse_args()

    files = collect_audio(args.inputs)
    if not files:
        print("no audio files found")
        sys.exit(1)
    for f in files:
        try:
            generate(f, args.out_name if len(files) == 1 else None)
        except Exception as e:  # fail loudly per-track, keep the batch going (brief §9)
            print(f"FAILED {f.name}: {e}", file=sys.stderr)


if __name__ == "__main__":
    main()
