"""Compose a contact sheet of all generated skins for a quick visual sample."""
from __future__ import annotations

from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

SKINS = Path(__file__).resolve().parent.parent / "skins"
OUT = Path(__file__).resolve().parent.parent / "reports"
NAMES = ["neon", "aurora", "glass", "minimal", "ez2red", "rgb"]

ROW_H = 240
W = 1180


def font(size: int) -> ImageFont.FreeTypeFont:
    try:
        return ImageFont.truetype("arialbd.ttf", size)
    except OSError:
        return ImageFont.load_default()


def main() -> None:
    sheet = Image.new("RGBA", (W, ROW_H * len(NAMES) + 20), (10, 10, 16, 255))
    d = ImageDraw.Draw(sheet)

    for row, name in enumerate(NAMES):
        skin = SKINS / name
        y0 = 10 + row * ROW_H
        d.text((20, y0 + 8), name.upper(), font=font(26), fill=(255, 255, 255, 255))
        d.line([15, y0 + ROW_H - 8, W - 15, y0 + ROW_H - 8], fill=(60, 60, 80, 255))

        # notes stacked like three lanes
        x = 30
        for i, cls in enumerate(["white", "blue", "yellow"]):
            note = Image.open(skin / f"note_{cls}.png").resize((120, 30))
            sheet.alpha_composite(note, (x, y0 + 52 + i * 40))
        # LN body strip + note cap
        body = Image.open(skin / "body_blue.png").resize((120, 120))
        sheet.alpha_composite(body, (170, y0 + 52))
        cap = Image.open(skin / "note_blue.png").resize((120, 30))
        sheet.alpha_composite(cap, (170, y0 + 150))

        # beam behind a note
        beam = Image.open(skin / "beam.png").resize((110, 170))
        sheet.alpha_composite(beam, (320, y0 + 20))
        sheet.alpha_composite(cap, (315, y0 + 168))

        # burst
        burst = Image.open(skin / "burst.png").resize((150, 150))
        sheet.alpha_composite(burst, (455, y0 + 40))

        # rail
        rail_img = Image.open(skin / "rail.png").resize((44, 190))
        sheet.alpha_composite(rail_img, (600, y0 + 20))

        # judgement strip
        for i, tier in enumerate(["cool", "good", "bad", "miss"]):
            j = Image.open(skin / f"{tier}.png")
            j.thumbnail((260, 56))
            sheet.alpha_composite(j, (630, y0 + 18 + i * 52))

    OUT.mkdir(exist_ok=True)
    out = OUT / "skin_samples.png"
    sheet.convert("RGB").save(out)
    print(out)


if __name__ == "__main__":
    main()
