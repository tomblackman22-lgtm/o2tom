"""Compose a contact sheet of all generated skins for a quick visual sample.

Everything is read from each pack's skin.json rather than guessed from filenames — the manifest
maps note class "yellow" to note_gold.png, and guessing note_yellow.png crashed the sheet on the
first pack. A pack contributes note art, LN body art, a hit burst, a signal hue and a judgement
tier palette, so that is exactly what a row shows.
"""
from __future__ import annotations

import json
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

SKINS = Path(__file__).resolve().parent.parent / "skins"
OUT = Path(__file__).resolve().parent.parent / "reports"

ROW_H = 240
W = 1180
CLASSES = ["white", "blue", "yellow"]
TIERS = ["cool", "good", "bad", "miss"]


def font(size: int) -> ImageFont.FreeTypeFont:
    try:
        return ImageFont.truetype("arialbd.ttf", size)
    except OSError:
        return ImageFont.load_default()


def pack_names() -> list[str]:
    """Every pack on disk — a hardcoded list silently dropped 'default' and 'o2classic'."""
    return sorted(p.name for p in SKINS.iterdir() if p.is_dir() and (p / "skin.json").is_file())


def hex_rgba(value: str, alpha: int = 255) -> tuple[int, int, int, int]:
    h = value.lstrip("#")
    return (int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16), alpha)


def load(skin: Path, name: str | None) -> Image.Image | None:
    if not name:
        return None
    path = skin / name
    return Image.open(path).convert("RGBA") if path.is_file() else None


def main() -> None:
    names = pack_names()
    sheet = Image.new("RGBA", (W, ROW_H * len(names) + 20), (10, 10, 16, 255))
    d = ImageDraw.Draw(sheet)

    for row, name in enumerate(names):
        skin = SKINS / name
        manifest = json.loads((skin / "skin.json").read_text(encoding="utf-8"))
        y0 = 10 + row * ROW_H
        d.text((20, y0 + 8), name.upper(), font=font(26), fill=(255, 255, 255, 255))
        style = manifest.get("comboStyleName") or f"style #{manifest.get('comboStyle', -1)}"
        d.text((20, y0 + 44), f"combo: {style}", font=font(14), fill=(150, 158, 170, 255))
        d.line([15, y0 + ROW_H - 8, W - 15, y0 + ROW_H - 8], fill=(60, 60, 80, 255))

        # notes stacked like three lanes
        notes = manifest.get("notes", {})
        for i, cls in enumerate(CLASSES):
            if (img := load(skin, notes.get(cls))) is not None:
                sheet.alpha_composite(img.resize((120, 30)), (260, y0 + 52 + i * 40))

        # LN body strip with its head cap below, as a hold actually reads
        bodies = manifest.get("lnBody", {})
        if (body := load(skin, bodies.get("blue"))) is not None:
            sheet.alpha_composite(body.resize((120, 120)), (420, y0 + 40))
        if (cap := load(skin, notes.get("blue"))) is not None:
            sheet.alpha_composite(cap.resize((120, 30)), (420, y0 + 158))

        # hit burst
        if (bur := load(skin, manifest.get("hitBurst"))) is not None:
            sheet.alpha_composite(bur.resize((150, 150)), (590, y0 + 40))

        # judgement tier palette — a pack contributes the COLOURS now, not judgement art
        tiers = manifest.get("tiers", {})
        for i, tier in enumerate(TIERS):
            y = y0 + 34 + i * 44
            if tier in tiers:
                d.rectangle([790, y, 900, y + 32], fill=hex_rgba(tiers[tier]))
            d.text((912, y + 8), tier.upper(), font=font(15), fill=(200, 206, 216, 255))

        # signal hue
        if "judgeColor" in manifest:
            d.rectangle([1010, y0 + 34, 1160, y0 + 78], fill=hex_rgba(manifest["judgeColor"]))
            d.text((1010, y0 + 84), f"signal {manifest['judgeColor']}", font=font(14),
                   fill=(150, 158, 170, 255))

    OUT.mkdir(exist_ok=True)
    out = OUT / "skin_samples.png"
    sheet.convert("RGB").save(out)
    print(f"{out} ({len(names)} packs: {', '.join(names)})")


if __name__ == "__main__":
    main()
