"""Python OJN/OJM readers — a port of the client's C# parsers (same open2jam lineage).

Used by offline analysis (audio similarity indexing). Returns raw sample bytes and the
time-resolved sound-event schedule; no game logic here.
"""
from __future__ import annotations

import struct
from dataclasses import dataclass, field
from pathlib import Path

GENRES = ["Ballad", "Rock", "Dance", "Techno", "Hip-hop", "Soul/R&B", "Jazz",
          "Funk", "Classical", "Traditional", "Etc"]

REARRANGE_TABLE = [
    0x10, 0x0E, 0x02, 0x09, 0x04, 0x00, 0x07, 0x01,
    0x06, 0x08, 0x0F, 0x0A, 0x05, 0x0C, 0x03, 0x0D,
    0x0B, 0x07, 0x02, 0x0A, 0x0B, 0x03, 0x05, 0x0D,
    0x08, 0x04, 0x00, 0x0C, 0x06, 0x0F, 0x0E, 0x10,
    0x01, 0x09, 0x0C, 0x0D, 0x03, 0x00, 0x06, 0x09,
    0x0A, 0x01, 0x07, 0x08, 0x10, 0x02, 0x0B, 0x0E,
    0x04, 0x0F, 0x05, 0x08, 0x03, 0x04, 0x0D, 0x06,
    0x05, 0x0B, 0x10, 0x02, 0x0C, 0x07, 0x09, 0x0A,
    0x0F, 0x0E, 0x00, 0x01, 0x0F, 0x02, 0x0C, 0x0D,
    0x00, 0x04, 0x01, 0x05, 0x07, 0x03, 0x09, 0x10,
    0x06, 0x0B, 0x0A, 0x08, 0x0E, 0x00, 0x04, 0x0B,
    0x10, 0x0F, 0x0D, 0x0C, 0x06, 0x05, 0x07, 0x01,
    0x02, 0x03, 0x08, 0x09, 0x0A, 0x0E, 0x03, 0x10,
    0x08, 0x07, 0x06, 0x09, 0x0E, 0x0D, 0x00, 0x0A,
    0x0B, 0x04, 0x05, 0x0C, 0x02, 0x01, 0x0F, 0x04,
    0x0E, 0x10, 0x0F, 0x05, 0x08, 0x07, 0x0B, 0x00,
    0x01, 0x06, 0x02, 0x0C, 0x09, 0x03, 0x0A, 0x0D,
    0x06, 0x0D, 0x0E, 0x07, 0x10, 0x0A, 0x0B, 0x00,
    0x01, 0x0C, 0x0F, 0x02, 0x03, 0x08, 0x09, 0x04,
    0x05, 0x0A, 0x0C, 0x00, 0x08, 0x09, 0x0D, 0x03,
    0x04, 0x05, 0x10, 0x0E, 0x0F, 0x01, 0x02, 0x0B,
    0x06, 0x07, 0x05, 0x06, 0x0C, 0x04, 0x0D, 0x0F,
    0x07, 0x0E, 0x08, 0x01, 0x09, 0x02, 0x10, 0x0A,
    0x0B, 0x00, 0x03, 0x0B, 0x0F, 0x04, 0x0E, 0x03,
    0x01, 0x00, 0x02, 0x0D, 0x0C, 0x06, 0x07, 0x05,
    0x10, 0x09, 0x08, 0x0A, 0x03, 0x02, 0x01, 0x00,
    0x04, 0x0C, 0x0D, 0x0B, 0x10, 0x05, 0x06, 0x0F,
    0x0E, 0x07, 0x09, 0x0A, 0x08, 0x09, 0x0A, 0x00,
    0x07, 0x08, 0x06, 0x10, 0x03, 0x04, 0x01, 0x02,
    0x05, 0x0B, 0x0E, 0x0F, 0x0D, 0x0C, 0x0A, 0x06,
    0x09, 0x0C, 0x0B, 0x10, 0x07, 0x08, 0x00, 0x0F,
    0x03, 0x01, 0x02, 0x05, 0x0D, 0x0E, 0x04, 0x0D,
    0x00, 0x01, 0x0E, 0x02, 0x03, 0x08, 0x0B, 0x07,
    0x0C, 0x09, 0x05, 0x0A, 0x0F, 0x04, 0x06, 0x10,
    0x01, 0x0E, 0x02, 0x03, 0x0D, 0x0B, 0x07, 0x00,
    0x08, 0x0C, 0x09, 0x06, 0x0F, 0x10, 0x05, 0x0A,
    0x04, 0x00,
]


def _cstr(raw: bytes, encoding_fallback: str = "cp949") -> str:
    raw = raw.split(b"\0", 1)[0]
    try:
        return raw.decode("ascii")
    except UnicodeDecodeError:
        try:
            return raw.decode(encoding_fallback)
        except UnicodeDecodeError:
            return raw.decode("latin-1")


@dataclass
class OjnHeader:
    song_id: int
    genre: str
    bpm: float
    levels: tuple[int, int, int]
    title: str
    artist: str
    ojm_file: str
    note_offsets: tuple[int, int, int]
    cover_offset: int
    durations: tuple[int, int, int]
    path: Path


def parse_ojn_header(path: Path) -> OjnHeader:
    with path.open("rb") as f:
        h = f.read(300)
    song_id, sig = struct.unpack_from("<ii", h, 0)
    if sig != 0x006E6A6F:
        raise ValueError(f"not an OJN: {path}")
    genre = struct.unpack_from("<i", h, 12)[0]
    bpm = struct.unpack_from("<f", h, 16)[0]
    levels = struct.unpack_from("<hhh", h, 20)
    title = _cstr(h[108:172])
    artist = _cstr(h[172:204])
    ojm = _cstr(h[236:268])
    durations = struct.unpack_from("<iii", h, 272)
    note_offsets = struct.unpack_from("<iii", h, 284)
    cover_offset = struct.unpack_from("<i", h, 296)[0]
    return OjnHeader(song_id, GENRES[genre if 0 <= genre <= 10 else 10], bpm, levels,
                     title, artist, ojm, note_offsets, cover_offset, durations, path)


@dataclass
class SoundEvent:
    time_ms: float
    sample_id: int
    volume: float


def parse_sound_schedule(header: OjnHeader, difficulty: int = 2) -> list[SoundEvent]:
    """All sound events (playable notes + BGM) of one difficulty, in absolute ms.
    Port of construct_velocity_tree with the 1500 ms lead-in."""
    start = header.note_offsets[difficulty]
    end = header.note_offsets[difficulty + 1] if difficulty < 2 else header.cover_offset
    with header.path.open("rb") as f:
        f.seek(start)
        block = f.read(end - start)

    events: list[tuple[int, float, int, float, int, float]] = []
    # (measure, position, channel, floatval, sample_id, volume)
    off = 0
    while off + 8 <= len(block):
        measure, channel, count = struct.unpack_from("<ihh", block, off)
        off += 8
        if off + count * 4 > len(block):
            break
        for i in range(count):
            pos = i / count
            if channel in (0, 1):
                v = struct.unpack_from("<f", block, off)[0]
                if v != 0:
                    events.append((measure, pos, channel, v, 0, 0.0))
            else:
                value, volpan, typ = struct.unpack_from("<hBB", block, off)
                if value != 0:
                    vol = ((volpan >> 4) & 0x0F) / 16.0 or 1.0
                    sid = value - 1
                    if typ % 8 > 3:
                        sid += 1000
                    typ %= 4
                    # RELEASE means "let go of the long note", so it carries no sound on a
                    # PLAYABLE lane (2-8). On autoplay/BGM channels (>=9) OjnConverter's default
                    # branch schedules the event whatever its flag, so filtering it here made the
                    # index hear a quieter song than the game plays.
                    if typ != 3 or channel >= 9:
                        events.append((measure, pos, channel, 0.0, sid, vol))
            off += 4
    events.sort(key=lambda e: (e[0], e[1]))

    beats_per_msec = 4 * 60 * 1000
    timer, bpm, measure_i, frac, pointer = 1500.0, header.bpm, 0, 1.0, 0.0
    out: list[SoundEvent] = []
    for measure, pos, channel, fval, sid, vol in events:
        while measure > measure_i:
            timer += beats_per_msec * (frac - pointer) / bpm
            measure_i += 1
            frac, pointer = 1.0, 0.0
        timer += beats_per_msec * (pos - pointer) / bpm
        pointer = pos
        if channel == 0:
            frac = fval
        elif channel == 1:
            if fval > 0:
                bpm = fval
        else:
            out.append(SoundEvent(timer, sid, vol))
    return out


def parse_ojm(path: Path) -> dict[int, tuple[bytes, str]]:
    """sample_id → (raw file bytes, kind) where kind is 'ogg' or 'wav:<fmt>:<rate>:<ch>:<bits>'."""
    data = path.read_bytes()
    sig = struct.unpack_from("<i", data, 0)[0]
    samples: dict[int, tuple[bytes, str]] = {}

    if sig == 0x0030334D:  # M30
        encryption, count = struct.unpack_from("<ii", data, 8)[0:2]
        off = 28
        for _ in range(count):
            if off + 52 > len(data):
                break
            size, codec = struct.unpack_from("<ih", data, off + 32)[0:2]
            ref = struct.unpack_from("<h", data, off + 44)[0]
            if size < 0 or off + 52 + size > len(data):
                raise ValueError(f"M30 payload size {size} at {off} overruns the file")
            payload = bytearray(data[off + 52: off + 52 + size])
            if encryption in (16, 32):
                mask = b"nami" if encryption == 16 else b"0412"
                for i in range(0, len(payload) - 3, 4):
                    payload[i] ^= mask[0]; payload[i + 1] ^= mask[1]
                    payload[i + 2] ^= mask[2]; payload[i + 3] ^= mask[3]
            elif encryption != 0:
                # OjmParser.cs:125 — an unknown flag means the payload is NOT plain OGG, so
                # passing it through silently would fingerprint noise as if it were the song.
                raise ValueError(f"unknown M30 encryption flag {encryption} in {path}")
            sid = 1000 + ref if codec == 0 else ref
            samples[sid] = (bytes(payload), "ogg")
            off += 52 + size
        return samples

    if sig in (0x00434D4F, 0x004D4A4F):  # OMC / OJM
        decrypt = sig == 0x00434D4F
        # header layout: sig, short, short, int wav_start, int ogg_start, int filesize
        _, _, wav_start, ogg_start, filesize = struct.unpack_from("<hhiii", data, 4)
        off, sid = 20, 0
        acc_key, acc_ct = 0xFF, 0
        # Every file-claimed length is checked before it is consumed, exactly as
        # OjmParser.CheckSize does: a negative chunk size made "off += 56; off += chunk" net
        # zero and this loop never terminated, and an over-long one was silently sliced short —
        # so a song the game refuses to load could still enter the index as if it were fine.
        def _check(size: int, at: int) -> int:
            if size < 0 or at + size > len(data):
                raise ValueError(f"OJM chunk size {size} at {at} overruns the file")
            return size

        if not (0 <= ogg_start <= len(data)) or not (0 <= filesize <= len(data)):
            raise ValueError("OJM header points outside the file")
        while off < ogg_start:
            # chunk layout (OjmParser.cs:159-167): name[32], fmt, ch, rate, bitrate,
            # blockAlign, bits, "data", chunkSize — bits at +46 and size at +52, NOT +42/+48.
            fmt, ch, rate = struct.unpack_from("<hhi", data, off + 32)
            bits = struct.unpack_from("<h", data, off + 46)[0]
            chunk = _check(struct.unpack_from("<i", data, off + 52)[0], off + 56)
            off += 56
            if chunk == 0:
                sid += 1
                continue
            buf = bytearray(data[off:off + chunk])
            off += chunk
            if decrypt:
                # rearrange
                length = len(buf)
                key = ((length % 17) << 4) + (length % 17)
                bs = length // 17
                plain = bytearray(buf)
                for block in range(17):
                    src = bs * block
                    dst = bs * REARRANGE_TABLE[key + block]
                    plain[dst:dst + bs] = buf[src:src + bs]
                # rolling xor
                for i in range(len(plain)):
                    temp = plain[i]
                    if ((acc_key << acc_ct) & 0x80) != 0:
                        plain[i] = (~plain[i]) & 0xFF
                    acc_ct += 1
                    if acc_ct > 7:
                        acc_ct = 0
                        acc_key = temp
                buf = plain
            # fmt travels with the sample: the client refuses anything that is not PCM (1) and
            # plays silence, so decoding a non-PCM chunk as PCM fingerprints noise the game
            # never makes
            samples[sid] = (bytes(buf), f"wav:{fmt}:{rate}:{ch}:{bits}")
            sid += 1
        sid = 1000
        while off < filesize:
            size = struct.unpack_from("<i", data, off + 32)[0]
            off += 36
            if size == 0:
                sid += 1
                continue
            _check(size, off)
            samples[sid] = (data[off:off + size], "ogg")
            off += size
            sid += 1
        return samples

    raise ValueError(f"unknown OJM signature in {path}")
