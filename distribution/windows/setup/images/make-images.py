#!/usr/bin/env python3
"""Generates the installer wizard images from Logo/1024.png.

Run from the repository root after the logo changes:
    python3 distribution/windows/setup/images/make-images.py
Writes 24-bit BMP files (every Inno Setup version reads them) for 100/150/200/250 % DPI.
"""
import os
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "..", ".."))
OUT = os.path.dirname(os.path.abspath(__file__))
LOGO = Image.open(os.path.join(ROOT, "Logo", "1024.png")).convert("RGBA")

# "Afterglow" brand colours, see docs/brand/README.md
TOP = (21, 21, 31)        # Surface 2 #15151F, same as WizardBackColor in whisparr.iss
BOTTOM = (30, 16, 44)     # violet tint
ACCENT = (255, 79, 154)   # Rose #FF4F9A
GLOW = (193, 60, 240)     # Orchid #C13CF0
INTER = os.path.join(ROOT, "frontend", "src", "Content", "Fonts", "InterVariable.woff2")
FONT_BOLD = INTER if os.path.exists(INTER) else "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"
FONT = FONT_BOLD


def gradient(w, h):
    img = Image.new("RGB", (w, h))
    px = img.load()
    for y in range(h):
        t = y / max(1, h - 1)
        c = tuple(int(TOP[i] + (BOTTOM[i] - TOP[i]) * t) for i in range(3))
        for x in range(w):
            px[x, y] = c
    return img


def glow(img, cx, cy, r):
    layer = Image.new("RGBA", img.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    d.ellipse((cx - r, cy - r, cx + r, cy + r), fill=GLOW + (80,))
    layer = layer.filter(ImageFilter.GaussianBlur(r * 0.6))
    base = img.convert("RGBA")
    base.alpha_composite(layer)
    return base


def sidebar(scale):
    w, h = round(164 * scale), round(314 * scale)
    img = gradient(w, h)
    size = round(92 * scale)
    cx, cy = w // 2, round(108 * scale)
    img = glow(img, cx, cy, round(70 * scale))
    logo = LOGO.resize((size, size), Image.LANCZOS)
    img.alpha_composite(logo, (cx - size // 2, cy - size // 2))
    d = ImageDraw.Draw(img)
    f1 = ImageFont.truetype(FONT_BOLD, round(21 * scale))
    f2 = ImageFont.truetype(FONT, round(9 * scale))
    try:
        f1.set_variation_by_axes([32, 700])
        f2.set_variation_by_axes([14, 450])
    except Exception:
        pass
    for text, font, y, fill in (("Whisparr", f1, 178, (245, 245, 247)),
                                ("Setup", f2, 206, (161, 161, 181))):
        tw = d.textlength(text, font=font)
        d.text(((w - tw) / 2, round(y * scale)), text, font=font, fill=fill)
    # thin accent line
    lw = round(36 * scale)
    d.rectangle(((w - lw) // 2, round(226 * scale), (w + lw) // 2, round(226 * scale) + max(1, round(2 * scale))), fill=ACCENT)
    return img.convert("RGB")


def small(scale):
    s = round(55 * scale)
    img = Image.new("RGBA", (s, s), TOP + (255,))
    logo = LOGO.resize((round(s * 0.86), round(s * 0.86)), Image.LANCZOS)
    o = (s - logo.width) // 2
    img.alpha_composite(logo, (o, o))
    return img.convert("RGB")


for pct in (100, 150, 200, 250):
    sc = pct / 100
    sidebar(sc).save(os.path.join(OUT, f"wizard-{pct}.bmp"))
    small(sc).save(os.path.join(OUT, f"wizard-small-{pct}.bmp"))
print("ok")
