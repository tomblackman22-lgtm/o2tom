"""Audio similarity index: LISTEN to every O2Jam song and find what actually sounds alike.

For each .ojn/.ojm pair: decode the keysound samples, render the full sound schedule into a
low-rate mono mix (the song as the player hears it), then fingerprint it (tempo, MFCC stats,
chroma profile, spectral shape). Cosine similarity over standardized fingerprints → top-25
neighbours per song → reports/similarity.json, which the game's [S] similar mode prefers over
metadata matching.

Usage:
  python build_similarity_index.py "C:/Users/you/Downloads/Music" [--limit N]

Resumable: fingerprints are cached per song in reports/fingerprints/, so re-runs only process
new songs. Fail loudly per-track, keep the batch going (brief §9).
"""
from __future__ import annotations

import argparse
import io
import json
import sys
import time
from pathlib import Path

import numpy as np

from o2jam_formats import parse_ojm, parse_ojn_header, parse_sound_schedule

SR = 11025
REPO = Path(__file__).resolve().parent.parent
REPORTS = REPO / "reports"
FP_DIR = REPORTS / "fingerprints"
TOP_N = 25


def decode_sample(raw: bytes, kind: str) -> np.ndarray | None:
    """Sample bytes → mono float32 at SR."""
    import librosa
    import soundfile as sf
    try:
        if kind == "ogg":
            y, rate = sf.read(io.BytesIO(raw), dtype="float32", always_2d=True)
            y = y.mean(axis=1)
        else:
            _, r, ch, bits = kind.split(":")[0], *kind.split(":")[1:]
            rate, ch, bits = int(r), int(ch), int(bits)
            if bits == 16:
                y = np.frombuffer(raw, dtype="<i2").astype(np.float32) / 32768.0
            elif bits == 8:
                y = (np.frombuffer(raw, dtype=np.uint8).astype(np.float32) - 128.0) / 128.0
            else:
                return None
            if ch == 2:
                y = y.reshape(-1, 2).mean(axis=1)
        if rate != SR:
            y = librosa.resample(y, orig_sr=rate, target_sr=SR)
        return y
    except Exception:
        return None


def render_mix(ojn_path: Path) -> np.ndarray | None:
    header = parse_ojn_header(ojn_path)
    schedule = parse_sound_schedule(header, difficulty=2)
    if not schedule:
        return None
    ojm_path = ojn_path.parent / header.ojm_file
    if not ojm_path.exists():
        return None
    raw_samples = parse_ojm(ojm_path)

    decoded: dict[int, np.ndarray | None] = {}
    end_ms = max(e.time_ms for e in schedule) + 3000
    mix = np.zeros(int(SR * end_ms / 1000) + SR, dtype=np.float32)

    for ev in schedule:
        if ev.sample_id not in decoded:
            entry = raw_samples.get(ev.sample_id)
            decoded[ev.sample_id] = decode_sample(*entry) if entry else None
        y = decoded[ev.sample_id]
        if y is None or len(y) == 0:
            continue
        start = int(SR * ev.time_ms / 1000)
        seg = y[: len(mix) - start]
        mix[start:start + len(seg)] += seg * ev.volume
    peak = np.abs(mix).max()
    if peak < 1e-4:
        return None
    return mix / peak


def fingerprint(mix: np.ndarray) -> np.ndarray:
    import librosa
    tempo, _ = librosa.beat.beat_track(y=mix, sr=SR)
    mfcc = librosa.feature.mfcc(y=mix, sr=SR, n_mfcc=16)
    chroma = librosa.feature.chroma_stft(y=mix, sr=SR)
    centroid = librosa.feature.spectral_centroid(y=mix, sr=SR)[0]
    rolloff = librosa.feature.spectral_rolloff(y=mix, sr=SR)[0]
    rms = librosa.feature.rms(y=mix)[0]
    zcr = librosa.feature.zero_crossing_rate(mix)[0]
    return np.concatenate([
        np.atleast_1d(float(np.atleast_1d(tempo)[0])),
        mfcc.mean(axis=1), mfcc.std(axis=1),
        chroma.mean(axis=1),
        [centroid.mean(), centroid.std(), rolloff.mean(), rms.mean(), rms.std(), zcr.mean()],
    ]).astype(np.float32)


def process_song(ojn_path: Path) -> np.ndarray | None:
    cache = FP_DIR / (ojn_path.stem + ".npy")
    if cache.exists():
        return np.load(cache)
    mix = render_mix(ojn_path)
    if mix is None:
        return None
    fp = fingerprint(mix)
    np.save(cache, fp)
    return fp


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("root", type=Path)
    parser.add_argument("--limit", type=int, default=0)
    args = parser.parse_args()

    FP_DIR.mkdir(parents=True, exist_ok=True)
    songs = sorted(args.root.rglob("*.ojn"))
    if args.limit:
        songs = songs[: args.limit]
    print(f"{len(songs)} songs", flush=True)

    fps: dict[str, np.ndarray] = {}
    t0 = time.time()
    for i, ojn in enumerate(songs):
        try:
            fp = process_song(ojn)
            if fp is not None:
                fps[str(ojn)] = fp
        except Exception as e:
            print(f"FAIL {ojn.name}: {e}", file=sys.stderr, flush=True)
        if (i + 1) % 25 == 0:
            rate = (i + 1) / max(1e-9, time.time() - t0)
            print(f"  {i + 1}/{len(songs)} ({rate:.1f}/s, {len(fps)} ok)", flush=True)

    if len(fps) < 2:
        print("not enough fingerprints", file=sys.stderr)
        sys.exit(1)

    paths = list(fps.keys())
    matrix = np.stack([fps[p] for p in paths])
    # standardize columns, then cosine similarity
    mean = matrix.mean(axis=0)
    std = matrix.std(axis=0)
    std[std < 1e-9] = 1
    z = (matrix - mean) / std
    norms = np.linalg.norm(z, axis=1, keepdims=True)
    norms[norms < 1e-9] = 1
    zn = z / norms
    sim = zn @ zn.T

    index: dict[str, list[str]] = {}
    for i, p in enumerate(paths):
        order = np.argsort(-sim[i])
        neighbours = [paths[j] for j in order if j != i][:TOP_N]
        index[p] = neighbours

    out = REPORTS / "similarity.json"
    out.write_text(json.dumps(index), encoding="utf-8")
    print(f"wrote {out} ({len(index)} songs, top {TOP_N} each)", flush=True)


if __name__ == "__main__":
    main()
