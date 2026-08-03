"""Generate skin packs — INSTRUMENT DIRECTION (docs/visual-direction.md).

Everything flat. No glow, no bevel, no gradient headers, no extrusion, no drop shadows,
no decorative ornament (§6 prohibitions). Combo/judgement/score are ENGINE TYPOGRAPHY now
(Archivo Expanded / IBM Plex Mono) — packs no longer ship text art, digits, logos, grades,
or panel textures.

A pack contributes exactly:
  notes (flat rect, 2px cap 20% lighter) · lnBody · keyBeam (linear→transparent) ·
  hitBurst (small soft disc) · rail (1px hairline strip) · flat background ·
  signal hue (judgeColor) · judgement tier palette

Themes are now palette variations within one design language:
  default/o2classic: signal amber   neon: magenta   aurora: blue    glass: ice
  minimal: amber                    ez2red: red     rgb: white (client hue-cycles)
"""
from __future__ import annotations

import json
import shutil
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

SKINS = Path(__file__).resolve().parent.parent / "skins"

SS = 2
NOTE_W, NOTE_H = 128, 40          # drawn 20px tall in-game (2× texture)
BODY_W, BODY_H = 128, 16
BEAM_W, BEAM_H = 128, 512
BURST = 128
RAIL_W, RAIL_H = 8, 64

VOID = (10, 12, 15)
RAISE = (18, 22, 28)
RULE = (30, 36, 45)
TEXT = (221, 227, 234)
MUTED = (90, 100, 114)

# §2.1 judgement palette — identical across packs (it encodes meaning)
JUDGE = {"cool": "#9FE8FF", "good": "#A8D98C", "bad": "#E0925A", "miss": "#E05A6B"}


def hex_rgb(h: str) -> tuple[int, int, int]:
    h = h.lstrip("#")
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))  # type: ignore[return-value]


def rgba(size: tuple[int, int]) -> tuple[Image.Image, ImageDraw.ImageDraw]:
    img = Image.new("RGBA", size, (0, 0, 0, 0))
    return img, ImageDraw.Draw(img)


def down(img: Image.Image, w: int, h: int) -> Image.Image:
    return img.resize((w, h), Image.LANCZOS)


def lighter(c: tuple[int, int, int], f: float) -> tuple[int, int, int]:
    return tuple(min(255, int(v + (255 - v) * f)) for v in c)  # type: ignore[return-value]


def note(color: tuple[int, int, int]) -> Image.Image:
    """Flat rectangle, 2px cap 20% lighter than the body (§4.1). Nothing else."""
    w, h = NOTE_W * SS, NOTE_H * SS
    img, d = rgba((w, h))
    d.rectangle([0, 0, w - 1, h - 1], fill=color + (255,))
    d.rectangle([0, 0, w - 1, 4 * SS - 1], fill=lighter(color, 0.20) + (255,))
    return down(img, NOTE_W, NOTE_H)


def ln_body(color: tuple[int, int, int]) -> Image.Image:
    """SOLID, identical to the note colour (Tom's rule): a hold note must look the same
    throughout — head, body and tail read as one continuous bar."""
    w, h = BODY_W * SS, BODY_H * SS
    img, d = rgba((w, h))
    d.rectangle([0, 0, w - 1, h - 1], fill=color + (255,))
    return down(img, BODY_W, BODY_H)


def beam(accent: tuple[int, int, int]) -> Image.Image:
    """Linear gradient to transparent in the THEME ACCENT, capped at 18% opacity in-game."""
    w, h = BEAM_W * SS, BEAM_H * SS
    img, d = rgba((w, h))
    for yy in range(h):
        a = int(255 * (yy / h) ** 1.6)
        d.line([0, yy, w, yy], fill=accent + (a,))
    return down(img, BEAM_W, BEAM_H)


def burst() -> Image.Image:
    """Small soft disc — feedback, not fireworks. White; runtime tints by tier colour."""
    s = BURST * SS
    img, d = rgba((s, s))
    c = s // 2
    d.ellipse([c - 40 * SS, c - 40 * SS, c + 40 * SS, c + 40 * SS], fill=(255, 255, 255, 255))
    img = img.filter(ImageFilter.GaussianBlur(14 * SS))
    return down(img, BURST, BURST)


def rail(accent: tuple[int, int, int]) -> Image.Image:
    """A 1px hairline at the playfield edge, in the theme accent."""
    img, d = rgba((RAIL_W, RAIL_H))
    d.rectangle([RAIL_W - 1, 0, RAIL_W - 1, RAIL_H], fill=accent + (200,))
    return img


def background(bg: tuple[int, int, int]) -> Image.Image:
    """Flat, but TONED per theme — a very dark tinted void (still no ornament)."""
    return Image.new("RGBA", (64, 64), bg + (255,))


# NOTE COLOURS ARE FIXED ACROSS ALL THEMES (Tom's rule): classic O2Jam —
# white outer lanes, light blue 2nd/6th, gold centre. Themes vary accents only.
NOTE_WHITE = (236, 240, 246)
NOTE_BLUE = (122, 182, 255)
NOTE_GOLD = (255, 198, 56)

# Theme identity: accent hue + toned background + tier flavour + a DEFAULT COMBO STYLE
# (index into ComboStyles.All — applying a complete theme also switches the combo/judgement
# typography, which is the loudest visual element). Notes stay classic O2Jam in every pack.
SKIN_DEFS: dict[str, dict] = {
    "default":   {"signal": "#FFB020", "bg": "#0A0C0F", "combo_style": 1},
    "o2classic": {"signal": "#FFC638", "bg": "#14100A", "combo_style": 82,   # Georgia gold italic
                  "tiers": {"cool": "#7FD0FF", "good": "#FFD24A", "bad": "#E0925A", "miss": "#E05A6B"}},
    "neon":      {"signal": "#E858B8", "bg": "#140A18", "combo_style": 16,   # Impact magenta
                  "tiers": {"cool": "#8BE8FF", "good": "#B8FF8C", "bad": "#FFA05A", "miss": "#FF5A7B"}},
    "aurora":    {"signal": "#6AA5E8", "bg": "#0A0F1A", "combo_style": 86,   # Bahnschrift cyan outline
                  "tiers": {"cool": "#9FD8FF", "good": "#A8E8B8", "bad": "#E8B08C", "miss": "#E87A8B"}},
    "glass":     {"signal": "#9FD4E8", "bg": "#0C1216", "combo_style": 59,   # Consolas cyan
                  "tiers": {"cool": "#C8ECFF", "good": "#B0E8C8", "bad": "#E8C09C", "miss": "#E88A9B"}},
    "minimal":   {"signal": "#DDE3EA", "bg": "#0A0C0F", "combo_style": 0},   # Archivo white
    "ez2red":    {"signal": "#E05348", "bg": "#160B0B", "combo_style": 84,   # Black red italic slam
                  "tiers": {"cool": "#60E888", "good": "#FFD24A", "bad": "#FF9046", "miss": "#FF4655"}},
    "rgb":       {"signal": "#EDEDF2", "bg": "#0A0C0F", "combo_style": 99,   # Impact rainbow max
                  "animated_hue": True},
}


def build_skin(name: str, spec: dict) -> None:
    out = SKINS / name
    out.mkdir(parents=True, exist_ok=True)

    accent = hex_rgb(spec["signal"])
    bg = hex_rgb(spec.get("bg", "#0A0C0F"))

    manifest: dict = {
        "name": name,
        "notes": {"white": "note_white.png", "blue": "note_blue.png", "yellow": "note_gold.png"},
        "lnBody": {"white": "body_white.png", "blue": "body_blue.png", "yellow": "body_gold.png"},
        "keyBeam": "beam.png",
        "hitBurst": "burst.png",
        "rail": "rail.png",
        "background": "bg.png",
        "bgColor": spec.get("bg", "#0A0C0F"),
        "judgeColor": spec["signal"],
        "tiers": spec.get("tiers", JUDGE),
        "comboStyle": spec.get("combo_style", -1),
    }
    if spec.get("animated_hue"):
        manifest["animatedHue"] = True

    note(NOTE_WHITE).save(out / "note_white.png")
    note(NOTE_BLUE).save(out / "note_blue.png")
    note(NOTE_GOLD).save(out / "note_gold.png")
    ln_body(NOTE_WHITE).save(out / "body_white.png")
    ln_body(NOTE_BLUE).save(out / "body_blue.png")
    ln_body(NOTE_GOLD).save(out / "body_gold.png")
    beam(accent).save(out / "beam.png")
    burst().save(out / "burst.png")
    rail(accent).save(out / "rail.png")
    background(bg).save(out / "bg.png")

    (out / "skin.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    print(f"skin '{name}': {len(list(out.glob('*.png')))} textures (instrument-flat)")


def main() -> None:
    for name, spec in SKIN_DEFS.items():
        target = SKINS / name
        if target.exists():
            shutil.rmtree(target)
        build_skin(name, spec)
    print(f"done — {SKINS}")


if __name__ == "__main__":
    main()
