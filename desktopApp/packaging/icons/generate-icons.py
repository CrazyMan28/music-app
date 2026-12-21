#!/usr/bin/env python3
"""Renders the MusicApp desktop icons from the Android launcher icon.

The Android icon is an adaptive icon: a solid purple background (@color/purple_primary) behind a
white vector note (drawable/ic_launcher_foreground.xml). This script reads both straight from the
app module, so the desktop icon can never drift from the phone's, and draws them with Pillow alone
(no cairo/librsvg), which keeps the output identical on any machine.

Outputs (all committed; rerun after changing the Android icon):
  desktopApp/packaging/icons/MusicApp.ico      Windows exe/installer/shortcut icon, 16-256 px
  desktopApp/packaging/icons/MusicApp.png      512 px, the Linux app image/menu icon
  desktopApp/src/main/resources/icons/musicapp.png   256 px, the Compose window/taskbar icon
  docs/discord/musicapp_logo.png               1024 px, the Discord Rich Presence asset

Usage (from anywhere): python3 desktopApp/packaging/icons/generate-icons.py
Needs: pip install Pillow  (written against Pillow 10+; ICO entries are PNG-compressed, which
Windows has read since Vista)
"""

import math
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

from PIL import Image, ImageDraw

REPO = Path(__file__).resolve().parents[3]
RES = REPO / "app/src/main/res"
ANDROID_NS = "{http://schemas.android.com/apk/res/android}"

ICO_SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
# Every size is drawn from this master and downscaled, so even 16 px gets antialiased edges.
MASTER = 4096
# How much of the tile the note's bounding box spans (its larger side): about what it covers on the
# phone, which still leaves the note legible at 16 px.
GLYPH_FRACTION = 0.62
# Rounded-square tile with a little transparent margin, the usual Windows/Linux app icon shape.
TILE_MARGIN = 0.04
TILE_RADIUS = 0.22


def argb_color(value):
    """Android #AARRGGBB / #RRGGBB -> Pillow RGBA tuple."""
    hex_digits = value.lstrip("#")
    if len(hex_digits) == 6:
        hex_digits = "FF" + hex_digits
    if len(hex_digits) != 8:
        sys.exit(f"unsupported colour {value!r}")
    a, r, g, b = (int(hex_digits[i:i + 2], 16) for i in range(0, 8, 2))
    return (r, g, b, a)


def resolve_color(reference):
    """@color/name (from values/colors.xml) or a literal colour."""
    if not reference.startswith("@color/"):
        return argb_color(reference)
    name = reference.split("/", 1)[1]
    for color in ET.parse(RES / "values/colors.xml").getroot().iter("color"):
        if color.get("name") == name:
            return argb_color(color.text.strip())
    sys.exit(f"colour {name} not found in values/colors.xml")


def read_adaptive_icon():
    root = ET.parse(RES / "mipmap-anydpi-v26/ic_launcher.xml").getroot()
    background = root.find("background").get(ANDROID_NS + "drawable")
    foreground = root.find("foreground").get(ANDROID_NS + "drawable")
    if not foreground.startswith("@drawable/"):
        sys.exit(f"unsupported foreground {foreground!r}")
    vector = ET.parse(RES / "drawable" / (foreground.split("/", 1)[1] + ".xml")).getroot()
    return resolve_color(background), vector


def arc_points(x1, y1, rx, ry, phi_deg, large_arc, sweep, x2, y2, steps_per_radian=64):
    """SVG elliptical arc (endpoint form) -> polyline, per SVG 1.1 implementation notes F.6.5."""
    if rx == 0 or ry == 0:
        return [(x2, y2)]
    phi = math.radians(phi_deg)
    cos_phi, sin_phi = math.cos(phi), math.sin(phi)
    dx, dy = (x1 - x2) / 2, (y1 - y2) / 2
    x1p = cos_phi * dx + sin_phi * dy
    y1p = -sin_phi * dx + cos_phi * dy
    rx, ry = abs(rx), abs(ry)
    scale = (x1p ** 2) / (rx ** 2) + (y1p ** 2) / (ry ** 2)
    if scale > 1:
        rx, ry = rx * math.sqrt(scale), ry * math.sqrt(scale)
    numerator = rx ** 2 * ry ** 2 - rx ** 2 * y1p ** 2 - ry ** 2 * x1p ** 2
    denominator = rx ** 2 * y1p ** 2 + ry ** 2 * x1p ** 2
    factor = math.sqrt(max(0.0, numerator / denominator))
    if large_arc == sweep:
        factor = -factor
    cxp, cyp = factor * rx * y1p / ry, -factor * ry * x1p / rx
    cx = cos_phi * cxp - sin_phi * cyp + (x1 + x2) / 2
    cy = sin_phi * cxp + cos_phi * cyp + (y1 + y2) / 2

    def angle(ux, uy, vx, vy):
        return math.atan2(ux * vy - uy * vx, ux * vx + uy * vy)

    theta1 = angle(1, 0, (x1p - cxp) / rx, (y1p - cyp) / ry)
    delta = angle((x1p - cxp) / rx, (y1p - cyp) / ry, (-x1p - cxp) / rx, (-y1p - cyp) / ry)
    if not sweep and delta > 0:
        delta -= 2 * math.pi
    elif sweep and delta < 0:
        delta += 2 * math.pi
    steps = max(8, int(abs(delta) * steps_per_radian))
    points = []
    for i in range(1, steps + 1):
        t = theta1 + delta * i / steps
        x, y = rx * math.cos(t), ry * math.sin(t)
        points.append((cos_phi * x - sin_phi * y + cx, sin_phi * x + cos_phi * y + cy))
    return points


def parse_path(data):
    """The absolute M/L/H/V/A/Z subset of path data the launcher icon uses -> list of polygons."""
    tokens = re.findall(r"[MLHVAZmlhvaz]|-?\d*\.?\d+(?:[eE][-+]?\d+)?", data)
    polygons, current, x, y = [], [], 0.0, 0.0
    i, command = 0, None

    def number():
        nonlocal i
        value = float(tokens[i])
        i += 1
        return value

    while i < len(tokens):
        if tokens[i].isalpha():
            command = tokens[i]
            i += 1
        if command in "mlhva":
            sys.exit(f"relative path command {command!r} not supported; extend parse_path")
        if command == "M":
            if current:
                polygons.append(current)
            x, y = number(), number()
            current = [(x, y)]
            command = "L"  # extra coordinate pairs after M are implicit L
        elif command == "L":
            x, y = number(), number()
            current.append((x, y))
        elif command == "H":
            x = number()
            current.append((x, y))
        elif command == "V":
            y = number()
            current.append((x, y))
        elif command == "A":
            rx, ry, phi = number(), number(), number()
            large_arc, sweep = int(number()), int(number())
            nx, ny = number(), number()
            current.extend(arc_points(x, y, rx, ry, phi, large_arc, sweep, nx, ny))
            x, y = nx, ny
        elif command in "Zz":
            if current:
                polygons.append(current)
                x, y = current[0]
            current = []
            command = None
        else:
            sys.exit(f"path command {command!r} not supported; extend parse_path")
    if current:
        polygons.append(current)
    return polygons


def render_master(background, vector):
    image = Image.new("RGBA", (MASTER, MASTER), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)
    margin = MASTER * TILE_MARGIN
    draw.rounded_rectangle(
        (margin, margin, MASTER - margin, MASTER - margin),
        radius=MASTER * TILE_RADIUS,
        fill=background,
    )
    paths = [
        (
            argb_color(path.get(ANDROID_NS + "fillColor", "#FF000000")),
            parse_path(path.get(ANDROID_NS + "pathData")),
            path.get(ANDROID_NS + "fillType", "nonZero") == "evenOdd",
        )
        for path in vector.iter("path")
    ]
    # The note is drawn off-centre in the 108 dp viewport and its left head reaches past the 72 dp
    # the phone's launcher mask shows, so the phone crops it. A desktop tile has no such mask:
    # centre the artwork's own bounds on the tile instead, at the same size relative to the tile.
    points = [p for _, polygons, _ in paths for polygon in polygons for p in polygon]
    min_x, max_x = min(p[0] for p in points), max(p[0] for p in points)
    min_y, max_y = min(p[1] for p in points), max(p[1] for p in points)
    tile = MASTER - 2 * margin
    scale = tile * GLYPH_FRACTION / max(max_x - min_x, max_y - min_y)
    offset_x = MASTER / 2 - (min_x + max_x) / 2 * scale
    offset_y = MASTER / 2 - (min_y + max_y) / 2 * scale

    for fill, polygons, even_odd in paths:
        scaled = [[(x * scale + offset_x, y * scale + offset_y) for x, y in polygon] for polygon in polygons]
        fill_path(draw, scaled, fill, even_odd)
    return image


def edges_of(polygons):
    for polygon in polygons:
        for (x0, y0), (x1, y1) in zip(polygon, polygon[1:] + polygon[:1]):
            if y0 != y1:
                yield x0, y0, x1, y1


def fill_path(draw, polygons, fill, even_odd):
    """Scanline fill honouring android:fillType (nonZero by default). The launcher note's outline
    crosses itself where the beam meets the stems, and Pillow's polygon() has no fill rule."""
    edges = list(edges_of(polygons))
    for row in range(MASTER):
        y = row + 0.5
        crossings = []
        for x0, y0, x1, y1 in edges:
            if (y0 <= y < y1) or (y1 <= y < y0):
                crossings.append((x0 + (y - y0) * (x1 - x0) / (y1 - y0), 1 if y1 > y0 else -1))
        crossings.sort()
        winding = 0
        for (x, direction), following in zip(crossings, crossings[1:] + [None]):
            winding += direction
            inside = winding % 2 != 0 if even_odd else winding != 0
            if inside and following is not None:
                draw.line((round(x), row, round(following[0]) - 1, row), fill=fill)


def main():
    background, vector = read_adaptive_icon()
    master = render_master(background, vector)

    def sized(size):
        return master.resize((size, size), Image.Resampling.LANCZOS)

    icons = REPO / "desktopApp/packaging/icons"
    resources = REPO / "desktopApp/src/main/resources/icons"
    discord = REPO / "docs/discord"
    for directory in (icons, resources, discord):
        directory.mkdir(parents=True, exist_ok=True)

    outputs = {
        icons / "MusicApp.png": sized(512),
        resources / "musicapp.png": sized(256),
        discord / "musicapp_logo.png": sized(1024),
    }
    for path, image in outputs.items():
        image.save(path, optimize=True)
    # Each ICO entry is downscaled from the master on its own rather than from the 256 px entry.
    largest = sized(max(ICO_SIZES))
    largest.save(
        icons / "MusicApp.ico",
        sizes=[(s, s) for s in ICO_SIZES],
        append_images=[sized(s) for s in ICO_SIZES if s != max(ICO_SIZES)],
    )
    for path in [icons / "MusicApp.ico", *outputs]:
        print(path.relative_to(REPO))


if __name__ == "__main__":
    main()
