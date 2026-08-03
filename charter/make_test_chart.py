"""Generate deterministic test audio + charts for the o2Tom client (MVP content).

Produces, into client/charts/:
  audio/metronome.wav  - 120 BPM click track for the offset wizard (first tick at exactly 1000 ms)
  audio/song.wav       - kick on every beat + pentatonic melody matching the mixed chart
  basic.o2t.json       - quarter notes cycling columns (matches the kicks)
  mixed.o2t.json       - 8ths, chords, and long notes (matches kicks + melody)

Stdlib only. Fully deterministic from SEED. Audio is synthesised so the chart notes ARE the
music - every note you hit corresponds to an audible tone.
"""
from __future__ import annotations

import math
import random
import struct
import wave
from pathlib import Path

from o2t_format import BpmPoint, ChartFile, ChartMeta, Note, sha256_of

SAMPLE_RATE = 44100
BPM = 120.0
BEAT_MS = 60000.0 / BPM              # 500 ms
FIRST_BEAT_MS = 1000.0               # song/metronome grid starts here, exactly
SEED = 20260801

# columns 0-6 -> A minor pentatonic, low left high right (brief section 6)
COLUMN_FREQS = [220.0, 261.63, 293.66, 329.63, 392.0, 440.0, 523.25]
KICK_FREQ = 55.0

OUT_DIR = Path(__file__).resolve().parent.parent / "client" / "charts"


class Mixer:
    def __init__(self, length_ms: float) -> None:
        self.samples = [0.0] * int(SAMPLE_RATE * length_ms / 1000.0)

    def add_tone(self, start_ms: float, freq: float, dur_ms: float, amp: float,
                 attack_ms: float = 5.0, release_ms: float = 80.0) -> None:
        start = int(SAMPLE_RATE * start_ms / 1000.0)
        n = int(SAMPLE_RATE * dur_ms / 1000.0)
        attack = max(1, int(SAMPLE_RATE * attack_ms / 1000.0))
        release = max(1, int(SAMPLE_RATE * release_ms / 1000.0))
        for i in range(n):
            idx = start + i
            if idx >= len(self.samples):
                break
            env = min(1.0, i / attack, (n - i) / release)
            self.samples[idx] += amp * env * math.sin(2 * math.pi * freq * i / SAMPLE_RATE)

    def add_kick(self, start_ms: float, amp: float = 0.5) -> None:
        # pitch-swept thump: 150 Hz -> 45 Hz over 90 ms
        start = int(SAMPLE_RATE * start_ms / 1000.0)
        n = int(SAMPLE_RATE * 0.09)
        phase = 0.0
        for i in range(n):
            idx = start + i
            if idx >= len(self.samples):
                break
            t = i / n
            freq = 150.0 * (1 - t) + 45.0 * t
            phase += 2 * math.pi * freq / SAMPLE_RATE
            self.samples[idx] += amp * (1 - t) * math.sin(phase)

    def add_click(self, start_ms: float, freq: float, amp: float = 0.6) -> None:
        self.add_tone(start_ms, freq, 40.0, amp, attack_ms=1.0, release_ms=30.0)

    def write(self, path: Path) -> None:
        path.parent.mkdir(parents=True, exist_ok=True)
        peak = max(1.0, max(abs(s) for s in self.samples))
        scale = 0.9 / peak
        with wave.open(str(path), "wb") as w:
            w.setnchannels(1)
            w.setsampwidth(2)
            w.setframerate(SAMPLE_RATE)
            frames = b"".join(
                struct.pack("<h", int(max(-1.0, min(1.0, s * scale)) * 32767))
                for s in self.samples)
            w.writeframes(frames)


def beat_time(beat: int) -> float:
    return FIRST_BEAT_MS + beat * BEAT_MS


def make_metronome() -> Path:
    """60 s click track. First tick exactly at FIRST_BEAT_MS; accent every 4th tick.
    The offset wizard hard-codes these constants - keep them in sync with Wizard.cs."""
    mix = Mixer(60000.0)
    for b in range(0, int((60000.0 - FIRST_BEAT_MS) / BEAT_MS)):
        accent = b % 4 == 0
        mix.add_click(beat_time(b), 1568.0 if accent else 1046.5, 0.7 if accent else 0.5)
    path = OUT_DIR / "audio" / "metronome.wav"
    mix.write(path)
    return path


def make_basic_chart() -> ChartFile:
    """Quarter notes on every beat, columns sweeping 0..6..0. 160 beats (80 s of play)."""
    chart = ChartFile(bpm_map=[BpmPoint(0.0, BPM)])
    sweep = [0, 1, 2, 3, 4, 5, 6, 5, 4, 3, 2, 1]
    for b in range(160):
        chart.notes.append(Note(t=beat_time(b), col=sweep[b % len(sweep)], layer="drums"))
    return chart


def make_mixed_chart(rng: random.Random) -> ChartFile:
    """8th-note melody + kick anchors + chords on bar starts + LNs every 8th bar.

    Respects the generator hard constraints that matter at this density: no jacks
    (same column twice in a row), >=60 ms same-column spacing, no overlaps.
    """
    chart = ChartFile(bpm_map=[BpmPoint(0.0, BPM)])
    bars = 40                                     # 160 beats, 80 s
    melody_col = 3
    last_col_time: dict[int, float] = {}

    def place(t: float, col: int, d: float = 0.0, layer: str = "melody") -> None:
        if col in last_col_time and t - last_col_time[col] < 60.0:
            return
        last_col_time[col] = t + d
        chart.notes.append(Note(t=t, col=col, d=d, layer=layer))

    for bar in range(bars):
        bar_beat = bar * 4
        anchor = 0 if bar % 2 == 0 else 6         # rotating drum anchor
        # kick anchors on beats 0 and 2 of the bar
        place(beat_time(bar_beat), anchor, layer="drums")
        place(beat_time(bar_beat + 2), anchor, layer="drums")

        if bar % 8 == 7:
            # LN bar: one 2-beat long note, melody layer, plus kicks already placed
            ln_col = rng.choice([c for c in range(1, 6) if c != anchor])
            place(beat_time(bar_beat + 1), ln_col, d=2 * BEAT_MS)
            continue

        # chord on beat 0 (2 notes: anchor already there, add one melody note)
        chord_col = rng.choice([c for c in range(7) if abs(c - anchor) >= 2])
        place(beat_time(bar_beat), chord_col)

        # 8th-note melody walk on the rest of the bar
        for eighth in range(1, 8):
            t = beat_time(bar_beat) + eighth * (BEAT_MS / 2)
            if rng.random() < 0.25:
                continue                          # rests keep it under max density
            step = rng.choice([-2, -1, -1, 1, 1, 2])
            new_col = min(6, max(0, melody_col + step))
            if new_col == melody_col:             # no jacks
                new_col = min(6, max(0, melody_col - step))
            melody_col = new_col
            place(t, melody_col)
    return chart


def make_song(mixed: ChartFile) -> Path:
    """Audio for BOTH charts: every chart note in `mixed` is audible; kicks land on the
    beat grid the basic chart uses. Chart notes ARE the music."""
    length_ms = max(n.t + n.d for n in mixed.notes) + 3000.0
    mix = Mixer(length_ms)
    for n in mixed.notes:
        if n.layer == "drums":
            mix.add_kick(n.t)
        elif n.d > 0:
            mix.add_tone(n.t, COLUMN_FREQS[n.col], n.d + 80.0, 0.3, release_ms=150.0)
        else:
            mix.add_tone(n.t, COLUMN_FREQS[n.col], 160.0, 0.32)
    # quiet hat on off-beats for feel
    last_beat = int((length_ms - 3000.0 - FIRST_BEAT_MS) / BEAT_MS)
    for b in range(last_beat):
        mix.add_click(beat_time(b) + BEAT_MS / 2, 6000.0, 0.06)
    path = OUT_DIR / "audio" / "song.wav"
    mix.write(path)
    return path


def main() -> None:
    rng = random.Random(SEED)
    OUT_DIR.mkdir(parents=True, exist_ok=True)

    metronome = make_metronome()
    print(f"wrote {metronome}")

    mixed = make_mixed_chart(rng)
    song = make_song(mixed)
    print(f"wrote {song}")
    song_hash = sha256_of(song)

    basic = make_basic_chart()
    basic.meta = ChartMeta(
        title="Test Basic", artist="o2tom", seed=SEED,
        audio_file="audio/song.wav", audio_hash_sha256=song_hash,
        difficulty_name="EX", difficulty_rating=15)
    basic.write(OUT_DIR / "basic.o2t.json")
    print(f"wrote basic.o2t.json ({len(basic.notes)} notes)")

    mixed.meta = ChartMeta(
        title="Test Mixed", artist="o2tom", seed=SEED,
        audio_file="audio/song.wav", audio_hash_sha256=song_hash,
        difficulty_name="NX", difficulty_rating=25)
    mixed.write(OUT_DIR / "mixed.o2t.json")
    ln_count = sum(1 for n in mixed.notes if n.d > 0)
    print(f"wrote mixed.o2t.json ({len(mixed.notes)} notes, {ln_count} LNs)")


if __name__ == "__main__":
    main()
