#!/usr/bin/env python3
"""Renders every MusicApp icon from the one source logo (orange mark on dark paper).

Source (committed): desktopApp/packaging/icons/musicapp-logo-source.png, a square image with the
mark centred on a dark textured background.

Outputs (all committed; rerun after changing the source):
  desktopApp/packaging/icons/MusicApp.ico            Windows exe/installer/shortcut icon, 16-256 px
  desktopApp/packaging/icons/MusicApp.png            512 px, the Linux app image/menu icon
  desktopApp/src/main/resources/icons/musicapp.png   256 px, the Compose window/taskbar icon
  docs/discord/musicapp_logo.png                     1024 px, the Discord Rich Presence asset
  app/src/main/res/mipmap-*/ic_launcher_foreground.png   Android adaptive icon, mark only
  app/src/main/res/mipmap-*/ic_launcher_monochrome.png   Android 13+ themed icon
  (the adaptive icon background is @color/ic_launcher_background, the source's paper colour)

Usage (from anywhere): python3 desktopApp/packaging/icons/generate-icons.py
Needs: pip install Pillow numpy
"""

from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

REPO = Path(__file__).resolve().parents[3]
HERE = REPO / "desktopApp/packaging/icons"
SOURCE = HERE / "musicapp-logo-source.png"
RES = REPO / "app/src/main/res"

ICO_SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
# The source leaves a wide border round the mark; desktop tiles crop some of it so the mark stays
# legible at 16 px.
DESKTOP_CROP = 0.80
TILE_MARGIN = 0.03
TILE_RADIUS = 0.22
# Android: the foreground layer is 108 dp and launchers show the middle 66 dp (the "safe zone").
ANDROID_DENSITIES = {"mdpi": 1.0, "hdpi": 1.5, "xhdpi": 2.0, "xxhdpi": 3.0, "xxxhdpi": 4.0}
# The mark's larger side as a fraction of the 108 dp foreground: inside the 66 dp safe zone.
ANDROID_MARK_FRACTION = 0.56


def load_source() -> Image.Image:
    im = Image.open(SOURCE).convert("RGB")
    side = min(im.size)
    left, top = (im.width - side) // 2, (im.height - side) // 2
    return im.crop((left, top, left + side, top + side))


def background_colour(src: Image.Image) -> tuple:
    a = np.asarray(src).reshape(-1, 3)
    dark = a[a.sum(axis=1) < 200]
    return tuple(int(c) for c in np.median(dark, axis=0))


def mark_layer(src: Image.Image, bg: tuple) -> Image.Image:
    """The mark alone, on transparency, keeping its colour and paper texture."""
    rgb = np.asarray(src).astype(np.float32)
    bg_arr = np.array(bg, dtype=np.float32)
    # The red channel separates mark (~240) from paper (~30) cleanly, edge pixels included.
    alpha = np.clip((rgb[..., 0] - bg_arr[0] - 20) / 170.0, 0.0, 1.0)
    safe = np.maximum(alpha, 1e-3)[..., None]
    colour = np.clip((rgb - (1 - alpha[..., None]) * bg_arr) / safe, 0, 255)
    out = np.dstack([colour, alpha * 255]).astype(np.uint8)
    layer = Image.fromarray(out, "RGBA")
    return layer.crop(layer.getbbox())


def rounded_tile(src: Image.Image, size: int) -> Image.Image:
    master = 1024
    side = src.width
    c = int(side * (1 - DESKTOP_CROP) / 2)
    art = src.crop((c, c, side - c, side - c))
    inner = int(master * (1 - 2 * TILE_MARGIN))
    art = art.resize((inner, inner), Image.LANCZOS)
    mask = Image.new("L", (inner, inner), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, inner - 1, inner - 1), radius=int(inner * TILE_RADIUS), fill=255)
    tile = Image.new("RGBA", (master, master), (0, 0, 0, 0))
    off = (master - inner) // 2
    tile.paste(art, (off, off), mask)
    return tile.resize((size, size), Image.LANCZOS)


def android_layer(mark: Image.Image, px: int, monochrome: bool) -> Image.Image:
    canvas = Image.new("RGBA", (px, px), (0, 0, 0, 0))
    target = int(px * ANDROID_MARK_FRACTION)
    scale = target / max(mark.size)
    m = mark.resize((max(1, round(mark.width * scale)), max(1, round(mark.height * scale))), Image.LANCZOS)
    if monochrome:
        white = Image.new("RGBA", m.size, (255, 255, 255, 255))
        white.putalpha(m.getchannel("A"))
        m = white
    canvas.alpha_composite(m, ((px - m.width) // 2, (px - m.height) // 2))
    return canvas


def main() -> None:
    src = load_source()
    bg = background_colour(src)
    mark = mark_layer(src, bg)

    tiles = {s: rounded_tile(src, s) for s in ICO_SIZES}
    tiles[256].save(HERE / "MusicApp.ico", sizes=[(s, s) for s in ICO_SIZES], append_images=[tiles[s] for s in ICO_SIZES[:-1]])
    rounded_tile(src, 512).save(HERE / "MusicApp.png", optimize=True)
    (REPO / "desktopApp/src/main/resources/icons").mkdir(parents=True, exist_ok=True)
    tiles[256].save(REPO / "desktopApp/src/main/resources/icons/musicapp.png", optimize=True)
    # Discord shows its assets in a rounded square itself, so it gets the full square art.
    (REPO / "docs/discord").mkdir(parents=True, exist_ok=True)
    src.resize((1024, 1024), Image.LANCZOS).save(REPO / "docs/discord/musicapp_logo.png", optimize=True)

    for name, factor in ANDROID_DENSITIES.items():
        px = round(108 * factor)
        d = RES / f"mipmap-{name}"
        d.mkdir(parents=True, exist_ok=True)
        android_layer(mark, px, False).save(d / "ic_launcher_foreground.png", optimize=True)
        android_layer(mark, px, True).save(d / "ic_launcher_monochrome.png", optimize=True)

    print("background colour: #%02X%02X%02X" % bg)


if __name__ == "__main__":
    main()
