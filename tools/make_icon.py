#!/usr/bin/env python3
"""Draws app.ico, one 256x256 image. Needs Pillow:  pip install pillow"""
from pathlib import Path

from PIL import Image, ImageDraw

SIZE = 256
SCALE = 4  # drawn at 1024, then scaled down for smooth edges
TOP, BOTTOM = (44, 48, 66), (16, 17, 24)
BODY, DARK, ACCENT = (238, 240, 246, 255), (22, 24, 33, 255), (0, 200, 255, 255)


def draw():
    big = SIZE * SCALE
    background = Image.new("RGBA", (big, big))
    d = ImageDraw.Draw(background)
    for y in range(big):
        t = y / big
        d.line([(0, y), (big, y)], fill=tuple(round(a + (b - a) * t) for a, b in zip(TOP, BOTTOM)) + (255,))
    mask = Image.new("L", (big, big), 0)
    ImageDraw.Draw(mask).rounded_rectangle([32, 32, big - 32, big - 32], radius=220, fill=255)
    image = Image.new("RGBA", (big, big))
    image.paste(background, (0, 0), mask)

    d = ImageDraw.Draw(image)
    d.rounded_rectangle([272, 144, 752, 880], radius=240, fill=BODY)  # mouse body
    d.rectangle([272, 452, 752, 483], fill=DARK)  # button split
    d.rectangle([496, 144, 527, 468], fill=DARK)
    d.rounded_rectangle([452, 228, 571, 403], radius=60, fill=DARK)  # scroll wheel
    d.rounded_rectangle([480, 256, 543, 375], radius=32, fill=ACCENT)
    d.ellipse([444, 660, 579, 795], fill=ACCENT)  # lighting dot
    return image.resize((SIZE, SIZE), Image.LANCZOS)


if __name__ == "__main__":
    out = Path(__file__).resolve().parent.parent / "app.ico"
    draw().save(out, sizes=[(SIZE, SIZE)])
    print(f"Wrote {out}")
