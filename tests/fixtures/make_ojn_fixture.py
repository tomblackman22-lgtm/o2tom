"""Write synthetic OJN/OJM fixtures with known ground truth for the C# parser tests.

Produces:
  test_song.ojn  - 3 identical difficulties: taps at 1500/2500ms (col 0), LN 3500-4000ms (col 1),
                   BPM 120->240 at 3500ms, one BGM event at 4500ms. 300-byte header per spec.
  test_song.ojm  - unencrypted "OJM\0" (OMC layout), 4 PCM WAV beeps (ids 0-3)
  m30_fixture.ojm - "M30\0" with nami-XOR encryption, 2 samples (codec 5 -> id 7, codec 0 -> id 1003)
  omc_fixture.ojm - "OMC\0" encrypted (rearrange + rolling XOR), 1 WAV sample, known plaintext

Layouts mirror open2jam's OJNParser.java / OJMParser.java (the reference implementation).
"""
from __future__ import annotations

import math
import struct
from pathlib import Path

OUT = Path(__file__).resolve().parent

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


def cstr(s: str, size: int) -> bytes:
    b = s.encode("ascii")[: size - 1]
    return b + b"\0" * (size - len(b))


def note_package(measure: int, channel: int, events: list[tuple[int, int, int]]) -> bytes:
    """events: (value, volume_pan, type) tuples; value 0 = empty slot."""
    out = struct.pack("<ihh", measure, channel, len(events))
    for value, volpan, typ in events:
        out += struct.pack("<hBB", value, volpan, typ)
    return out


def float_package(measure: int, channel: int, values: list[float]) -> bytes:
    out = struct.pack("<ihh", measure, channel, len(values))
    for v in values:
        out += struct.pack("<f", v)
    return out


def build_note_section() -> bytes:
    """Ground truth (with 1500 ms lead-in, header BPM 120, measure = 4 beats = 2000 ms):
      m0 ch2 pos 0    -> tap col 0 @ 1500 ms, sample id 0
      m0 ch2 pos 0.5  -> tap col 0 @ 2500 ms, sample id 1
      m1 ch1 pos 0    -> BPM 240 @ 3500 ms
      m1 ch3 pos 0    -> LN col 1 HOLD @ 3500 ms, sample id 2
      m1 ch3 pos 0.5  -> LN col 1 RELEASE @ 4000 ms (240 BPM: half measure = 500 ms)
      m2 ch9 pos 0    -> BGM sample id 3 @ 4500 ms
    """
    section = b""
    section += note_package(0, 2, [(1, 0, 0), (0, 0, 0), (2, 0, 0), (0, 0, 0)])
    section += float_package(1, 1, [240.0])
    section += note_package(1, 3, [(3, 0, 2), (3, 0, 3)])   # HOLD at pos 0, RELEASE at pos 0.5
    section += note_package(2, 9, [(4, 0, 0)])
    return section


def make_ojn() -> None:
    section = build_note_section()
    header_size = 300
    note_offsets = [header_size, header_size + len(section), header_size + 2 * len(section)]
    cover_offset = header_size + 3 * len(section)

    h = b""
    h += struct.pack("<i", 999)                     # songid
    h += b"ojn\0"                                    # signature
    h += struct.pack("<f", 2.9)                      # encode version
    h += struct.pack("<i", 2)                        # genre: Dance
    h += struct.pack("<f", 120.0)                    # bpm
    h += struct.pack("<hhhh", 3, 5, 7, 0)            # levels EX/NX/HX + pad
    h += struct.pack("<iii", 4, 4, 4)                # event counts
    h += struct.pack("<iii", 3, 3, 3)                # playable note counts
    h += struct.pack("<iii", 3, 3, 3)                # measure counts
    h += struct.pack("<iii", 4, 4, 4)                # package counts
    h += struct.pack("<hh", 29, 999)                 # old encode version / old songid
    h += b"\0" * 20                                  # old genre
    h += struct.pack("<i", 0)                        # bmp size
    h += struct.pack("<i", 1)                        # file version
    h += cstr("Fixture Song", 64)
    h += cstr("o2tom tests", 32)
    h += cstr("pytest", 32)
    h += cstr("test_song.ojm", 32)
    h += struct.pack("<i", 0)                        # cover size
    h += struct.pack("<iii", 5, 5, 5)                # durations (s)
    h += struct.pack("<iii", *note_offsets)
    h += struct.pack("<i", cover_offset)
    assert len(h) == header_size, len(h)

    (OUT / "test_song.ojn").write_bytes(h + section * 3)


def beep(freq: float, ms: int = 100, rate: int = 44100) -> bytes:
    n = rate * ms // 1000
    return b"".join(
        struct.pack("<h", int(0.5 * 32767 * math.sin(2 * math.pi * freq * i / rate)))
        for i in range(n))


def wav_entry(name: str, pcm: bytes, rate: int = 44100) -> bytes:
    head = cstr(name, 32) + struct.pack("<hhiihhii", 1, 1, rate, rate * 2, 2, 16, 0x61746164, len(pcm))
    return head + pcm


def make_ojm_plain() -> None:
    entries = b"".join(
        wav_entry(f"beep{i}.wav", beep(440 + 110 * i)) for i in range(4))
    ogg_start = 20 + len(entries)
    header = b"OJM\0" + struct.pack("<hhiii", 0, 0, 20, ogg_start, ogg_start)
    (OUT / "test_song.ojm").write_bytes(header + entries)


def m30_entry(name: str, data: bytes, codec: int, ref: int, encrypt: bool) -> bytes:
    if encrypt:
        # parser XORs full 4-byte groups only — data length must be % 4 == 0 so this matches
        assert len(data) % 4 == 0
        mask = b"nami"
        data = bytes(b ^ mask[i % 4] for i, b in enumerate(data))
    head = cstr(name, 32) + struct.pack("<ihhihhi", len(data), codec, 0, 0, ref, 0, 1234)
    return head + data


def make_m30() -> None:
    s1 = b"OGGDATA1" * 4          # 32 bytes, %4==0
    s2 = b"OGGDATA2" * 4
    payload = m30_entry("w7.ogg", s1, codec=5, ref=7, encrypt=True) \
        + m30_entry("m3.ogg", s2, codec=0, ref=3, encrypt=True)
    header = b"M30\0" + struct.pack("<iiiiii", 196608, 16, 2, 28, len(payload), 0)
    (OUT / "m30_fixture.ojm").write_bytes(header + payload)


def omc_encrypt(plain: bytes) -> bytes:
    """Inverse of the parser's rearrange + rolling XOR (encode so that decode returns plain)."""
    # inverse xor first? No: decrypt order is rearrange THEN xor, so encrypt = xor-encode THEN
    # rearrange-encode(inverse of rearrange-decode).
    # rolling-xor encode: state driven by ENCODED bytes (parser reads temp from its input).
    out = bytearray()
    acc_keybyte, acc_counter = 0xFF, 0
    for b in plain:
        enc = (~b) & 0xFF if ((acc_keybyte << acc_counter) & 0x80) else b
        out.append(enc)
        acc_counter += 1
        if acc_counter > 7:
            acc_counter = 0
            acc_keybyte = enc
    xored = bytes(out)
    # rearrange encode: parser does plain[T[key]*bs] = enc[block*bs]; so enc[block] = xored[T[key+block]]
    length = len(xored)
    key = ((length % 17) << 4) + (length % 17)
    bs = length // 17
    enc = bytearray(xored)  # remainder bytes (beyond 17*bs) stay in place
    for block in range(17):
        src = REARRANGE_TABLE[key + block] * bs
        enc[block * bs: block * bs + bs] = xored[src: src + bs]
    return bytes(enc)


def make_omc() -> None:
    pcm = beep(440, ms=2)[:340]                     # 340 = 17*20, clean blocks
    pcm = pcm + b"\0" * (340 - len(pcm))
    entry = wav_entry("enc.wav", omc_encrypt(pcm))
    ogg_start = 20 + len(entry)
    header = b"OMC\0" + struct.pack("<hhiii", 0, 0, 20, ogg_start, ogg_start)
    (OUT / "omc_fixture.ojm").write_bytes(header + entry)
    (OUT / "omc_expected_plain.bin").write_bytes(pcm)


if __name__ == "__main__":
    make_ojn()
    make_ojm_plain()
    make_m30()
    make_omc()
    print("fixtures written to", OUT)
