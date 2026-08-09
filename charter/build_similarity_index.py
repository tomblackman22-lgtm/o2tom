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
import hashlib
import io
import json
import os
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
FP_VERSION = 2      # BUMP whenever fingerprint() changes — old vectors then simply miss the cache


def decode_sample(raw: bytes, kind: str) -> np.ndarray | None:
    """Sample bytes → mono float32 at SR."""
    import librosa
    import soundfile as sf
    try:
        if kind == "ogg":
            y, rate = sf.read(io.BytesIO(raw), dtype="float32", always_2d=True)
            y = y.mean(axis=1)
        else:
            parts = kind.split(":")
            fmt, r, ch, bits = int(parts[1]), int(parts[2]), int(parts[3]), int(parts[4])
            rate, ch, bits = r, ch, bits
            # KeysoundBank refuses anything that is not PCM and plays nothing — fingerprinting a
            # non-PCM chunk as PCM invents noise the game never makes
            if fmt != 1:
                return None
            if bits == 16:
                y = np.frombuffer(raw, dtype="<i2").astype(np.float32) / 32768.0
            elif bits == 8:
                # Unsigned per the WAV spec. NOTE: the CLIENT hands these bytes to Godot as
                # Format8Bits, which Godot reads as SIGNED — so in-game 8-bit keysounds are
                # distorted while this decodes them cleanly. That is a client-side defect
                # (recorded in reports/audit/d6-findings.md); the index stays correct rather
                # than being bent to match a bug.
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


def cache_path(ojn_path: Path) -> Path:
    """Cache name carries IDENTITY and SCHEMA, not just a stem: two song packs can each hold an
    o2ma100.ojn, and a fingerprint() change must not be read back as if it were the new format."""
    key = hashlib.sha1(str(ojn_path.resolve()).encode("utf-8")).hexdigest()[:12]
    return FP_DIR / f"{ojn_path.stem}.{key}.v{FP_VERSION}.npy"


def process_song(ojn_path: Path) -> np.ndarray | None:
    cache = cache_path(ojn_path)
    if cache.exists():
        # zero length = negative cache: nothing decodable last time, don't render it again
        if cache.stat().st_size == 0:
            return None
        try:
            return np.load(cache)
        except Exception:
            # a run killed mid-np.save leaves a partial file that is non-empty (so it passes the
            # negative-cache test) and unreadable — which used to raise on EVERY future run.
            # Drop it and re-render; the write below is atomic so it cannot recur.
            cache.unlink(missing_ok=True)
    mix = render_mix(ojn_path)
    if mix is None:
        cache.write_bytes(b"")
        return None
    fp = fingerprint(mix)
    _atomic_npy(cache, fp)
    return fp


def _atomic_npy(path: Path, arr) -> None:
    tmp = path.with_suffix(path.suffix + f".{os.getpid()}.tmp")
    np.save(tmp, arr, allow_pickle=False)
    # np.save appends .npy when the name lacks it; ours already ends .npy, so tmp is exact
    os.replace(tmp, path)


def main() -> None:
    # song titles come out of the OJN header as EUC-KR — a piped or redirected run falls back to
    # the cp1252 locale encoding and the whole batch dies on the first Korean title.
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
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
                # the client resolves index keys with Path.GetFullPath (Main.Menu.cs:429), so a
                # relative root here would otherwise write an index that matches nothing
                fps[str(ojn.resolve())] = fp
        except Exception as e:
            print(f"FAIL {ojn.name}: {e}", file=sys.stderr, flush=True)
        if (i + 1) % 25 == 0:
            rate = (i + 1) / max(1e-9, time.time() - t0)
            print(f"  {i + 1}/{len(songs)} ({rate:.1f}/s, {len(fps)} ok)", flush=True)

    # a stale cache from an older fingerprint() would make np.stack raise AFTER the whole run —
    # drop the odd widths instead and say so, keeping the majority shape
    if fps:
        width = max({len(v) for v in fps.values()}, key=lambda w: sum(len(v) == w for v in fps.values()))
        for p in [p for p, v in fps.items() if len(v) != width]:
            print(f"SKIP {Path(p).name}: fingerprint width {len(fps[p])} != {width} "
                  f"(stale cache — delete it or bump FP_VERSION)", file=sys.stderr, flush=True)
            del fps[p]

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
    # the running game reads this exact file (S-mode); write_text truncates in place, so a kill
    # mid-write destroyed the previous good index and left truncated JSON that silently degrades
    # song matching back to metadata. Same-directory temp + replace is atomic on NTFS.
    tmp = out.with_suffix(f".{os.getpid()}.tmp")
    tmp.write_text(json.dumps(index), encoding="utf-8")
    os.replace(tmp, out)
    print(f"wrote {out} ({len(index)} songs, top {TOP_N} each)", flush=True)


if __name__ == "__main__":
    main()
