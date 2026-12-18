#!/usr/bin/env python3
"""Cut a ChatGPT image (one row or a grid of poses) into a MaiFigure strip.

A strip is one PNG with all the frames of one animation side by side: every cell is 256x256,
frame i starts at x = i * 256, and the character stands on row 214 (the baseline), centred.

    python3 tools/slice-strip.py chatgpt.png walk.png --count 4
    python3 tools/slice-strip.py grid.png idle.png --count 3 --preview idle_preview.png

Works with a transparent background, or with a plain one (white, grey, a colour): the colour in
the corners is taken as the background and removed from the edges inwards, so white inside the
character stays. Poses are found by the empty space between them, read left to right, top to
bottom. Every pose gets the same scale, so sizes stay consistent from frame to frame. The scale
comes from the typical (median) pose width, so one wide pose such as a ground splat doesn't
shrink the others; a pose that would then be too wide or tall for the cell makes the scale smaller.
Needs Pillow and numpy.
"""
import argparse
import sys
from collections import deque

import numpy as np
from PIL import Image

CELL, BASELINE = 256, 214


def remove_background(img, tol):
    """Makes the border-connected background transparent when the image has no alpha of its own."""
    a = np.array(img.convert("RGBA"))
    h, w = a.shape[:2]
    corners = np.array([a[0, 0], a[0, w - 1], a[h - 1, 0], a[h - 1, w - 1]])
    if (corners[:, 3] < 250).all():
        return a  # already transparent around the edges
    bg = np.median(corners[:, :3], axis=0)
    near = (np.abs(a[:, :, :3].astype(int) - bg).max(axis=2) <= tol)
    seen = np.zeros((h, w), bool)
    q = deque()
    for x in range(w):
        for y in (0, h - 1):
            if near[y, x] and not seen[y, x]:
                seen[y, x] = True; q.append((y, x))
    for y in range(h):
        for x in (0, w - 1):
            if near[y, x] and not seen[y, x]:
                seen[y, x] = True; q.append((y, x))
    while q:
        y, x = q.popleft()
        for ny, nx in ((y - 1, x), (y + 1, x), (y, x - 1), (y, x + 1)):
            if 0 <= ny < h and 0 <= nx < w and near[ny, nx] and not seen[ny, nx]:
                seen[ny, nx] = True; q.append((ny, nx))
    a[seen, 3] = 0
    return a


def runs(profile, min_gap, min_len):
    """Spans where profile is non-zero, merging gaps shorter than min_gap."""
    spans, start, gap = [], None, 0
    for i, v in enumerate(profile):
        if v:
            if start is None: start = i
            gap = 0
        elif start is not None:
            gap += 1
            if gap >= min_gap:
                spans.append((start, i - gap + 1)); start, gap = None, 0
    if start is not None:
        spans.append((start, len(profile) - gap))
    return [s for s in spans if s[1] - s[0] >= min_len]


def find_cells(mask):
    h, w = mask.shape
    cells = []
    for y0, y1 in runs(mask.any(axis=1), max(4, h // 60), h // 20):
        band = mask[y0:y1]
        for x0, x1 in runs(band.any(axis=0), max(4, w // 60), w // 30):
            sub = band[:, x0:x1]
            ys = np.where(sub.any(axis=1))[0]
            cells.append((x0, y0 + ys[0], x1, y0 + ys[-1] + 1))
    return cells


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("input")
    ap.add_argument("output")
    ap.add_argument("--count", type=int, help="poses expected; stops with an error if a different number is found")
    ap.add_argument("--width", type=int, default=226, help="width of a typical (median) pose in the cell (default 226, like the ghost)")
    ap.add_argument("--max-width", type=int, default=250, help="no pose wider than this (default 250 of the 256 px cell)")
    ap.add_argument("--height", type=int, default=210, help="height limit above the baseline (default 210)")
    ap.add_argument("--tolerance", type=int, default=40, help="how close to the corner colour counts as background")
    ap.add_argument("--cell-height", type=int, default=256,
                    help="taller cells for costumes with hats or ears (e.g. 288): the extra rows go on top, the "
                         "baseline stays 42 px above the bottom. Set \"cell\": [256, 288] in skin.json to match")
    ap.add_argument("--preview", help="also write a preview with the cell borders and the baseline")
    args = ap.parse_args()

    cell_h = args.cell_height
    baseline = cell_h - (CELL - BASELINE)
    height_limit = args.height + (cell_h - CELL)
    a = remove_background(Image.open(args.input), args.tolerance)
    mask = a[:, :, 3] > 24
    cells = find_cells(mask)
    if not cells:
        sys.exit("No poses found. Is the background one plain colour?")
    if args.count and len(cells) != args.count:
        sys.exit(f"Found {len(cells)} poses, expected {args.count}: {cells}. "
                 "Leave more space between poses, or change --tolerance.")

    src = Image.fromarray(a, "RGBA")
    widths = sorted(c[2] - c[0] for c in cells)
    median_w = widths[len(widths) // 2]
    max_h = max(c[3] - c[1] for c in cells)
    scale = min(args.width / median_w, args.max_width / widths[-1], height_limit / max_h)

    strip = Image.new("RGBA", (CELL * len(cells), cell_h), (0, 0, 0, 0))
    for i, (x0, y0, x1, y1) in enumerate(cells):
        part = src.crop((x0, y0, x1, y1))
        pw, ph = max(1, round(part.width * scale)), max(1, round(part.height * scale))
        part = part.resize((pw, ph), Image.LANCZOS)
        strip.alpha_composite(part, (i * CELL + (CELL - pw) // 2, baseline - ph))
    strip.save(args.output, optimize=True)
    print(f"{len(cells)} poses, scale {scale:.3f} -> {args.output} ({strip.width}x{strip.height})")

    if args.preview:
        from PIL import ImageDraw
        pv = Image.new("RGBA", strip.size, (235, 240, 245, 255))
        pv.alpha_composite(strip)
        d = ImageDraw.Draw(pv)
        for i in range(len(cells)):
            d.rectangle((i * CELL, 0, i * CELL + CELL - 1, cell_h - 1), outline=(160, 160, 160, 255))
        d.line((0, baseline, strip.width, baseline), fill=(220, 60, 60, 255))
        pv.save(args.preview)


if __name__ == "__main__":
    main()
