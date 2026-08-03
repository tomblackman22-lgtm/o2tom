"""Mia's profile art: a flat pastel unicorn head + a four-point sparkle star.

Generated art in the flat style of the game (no gradients beyond soft mane blobs,
no outlines except gentle darker edges). Saved to client/assets/mia/.
"""
from __future__ import annotations

from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

OUT = Path(__file__).resolve().parent.parent / "client" / "assets" / "mia"
OUT.mkdir(parents=True, exist_ok=True)

SS = 4  # supersample

WHITE = (250, 248, 252, 255)
PINK = (255, 122, 205, 255)
PINK_SOFT = (255, 168, 220, 255)
PINK_DEEP = (232, 88, 184, 255)
GOLD = (255, 198, 56, 255)
EYE = (58, 46, 66, 255)
BLUSH = (255, 150, 190, 140)


def unicorn(size: int = 160) -> Image.Image:
    s = size * SS
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    u = s / 100.0  # unit grid 0-100

    def E(x0, y0, x1, y1, fill):
        d.ellipse([x0 * u, y0 * u, x1 * u, y1 * u], fill=fill)

    def P(pts, fill):
        d.polygon([(x * u, y * u) for x, y in pts], fill=fill)

    # mane behind the head — three soft pink blobs
    E(18, 30, 52, 64, PINK_DEEP)
    E(14, 44, 46, 78, PINK)
    E(20, 58, 50, 90, PINK_SOFT)

    # ear (behind horn base)
    P([(56, 18), (66, 2), (70, 22)], WHITE)
    P([(59, 17), (65, 7), (67, 20)], PINK_SOFT)

    # head: rounded skull + muzzle
    E(30, 22, 86, 74, WHITE)                      # skull
    E(58, 44, 98, 78, WHITE)                      # muzzle
    # nostril + smile
    E(88, 62, 93, 67, PINK_SOFT)
    d.arc([78 * u, 58 * u, 92 * u, 72 * u], start=20, end=100, fill=EYE, width=int(1.6 * u))

    # golden horn with stripes
    P([(48, 22), (58, 22), (44, -2)], GOLD)
    for i, (a, b) in enumerate([((49.5, 16), (56.5, 18)), ((47.5, 9), (52.5, 11))]):
        d.line([a[0] * u, a[1] * u, b[0] * u, b[1] * u], fill=(214, 158, 20, 255), width=int(1.4 * u))

    # forelock curl over the brow
    E(38, 16, 62, 34, PINK)
    E(50, 14, 68, 28, PINK_SOFT)

    # eye — big and friendly, with a highlight
    E(58, 40, 70, 54, EYE)
    E(60, 42, 65, 48, (255, 255, 255, 235))
    # blush
    E(70, 56, 80, 63, BLUSH)

    img = img.resize((size, size), Image.LANCZOS)
    return img


def star(size: int = 64) -> Image.Image:
    s = size * SS
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    c = s / 2
    long_r, short_r = s * 0.48, s * 0.10
    pts = []
    for i in range(8):
        r = long_r if i % 2 == 0 else short_r
        ang = i * 45
        from math import cos, radians, sin
        pts.append((c + r * cos(radians(ang - 90)), c + r * sin(radians(ang - 90))))
    d.polygon(pts, fill=(255, 255, 255, 255))
    img = img.filter(ImageFilter.GaussianBlur(SS * 0.6))
    return img.resize((size, size), Image.LANCZOS)


unicorn().save(OUT / "unicorn.png")
star().save(OUT / "star.png")
print(f"mia art -> {OUT}")
