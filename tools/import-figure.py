"""Imports a figure sliced by the Designer (figure.json + frames/) as a built-in character skin.

Usage: python3 -I tools/import-figure.py <sliced folder> <skin id> "<Name>"
Writes assets/skins/<id>/skin.json and frames/*.png (256-colour palette with alpha, a quarter of the size).
"""
import json, os, shutil, sys
from PIL import Image

src, sid, name = sys.argv[1], sys.argv[2], sys.argv[3]
dst = os.path.join(os.path.dirname(__file__), "..", "assets", "skins", sid)
shutil.rmtree(dst, ignore_errors=True)
os.makedirs(os.path.join(dst, "frames"))
d = json.load(open(os.path.join(src, "figure.json")))
cw, ch = d["cell"]
anims = {}
for an, a in d["anims"].items():
    files, frames = [], []
    for f in a["files"]:
        base = os.path.basename(f)
        out = os.path.join(dst, "frames", base)
        if not os.path.exists(out):
            im = Image.open(os.path.join(src, "frames", base)).convert("RGBA")
            assert im.size == (cw, ch), (f, im.size)
            im.quantize(256, method=Image.Quantize.FASTOCTREE).save(out, optimize=True)
        files.append("frames/" + base)
        frames.append(os.path.splitext(base)[0])
    anims[an] = {"files": files, "frames": frames, "play": a["play"], "ms": a["ms"], "loop": a["loop"]}
lines = ["{", f'  "name": "{name}",', f'  "character": "{sid}",', '  "author": "Jerry",',
         f"  // Imported by tools/import-figure.py from {os.path.basename(os.path.normpath(src))} (cell {cw}x{ch}, scale {d.get('scale')}).",
         "  // A second figure beside the ghost (FigureWindow), not a ghost skin.",
         f'  "cell": [{cw}, {ch}],', f'  "baseline": {ch - 42},', '  "headTop": -70,', '  "anims": {']
items = list(anims.items())
lines += [f'    "{k}": {json.dumps(v)}' + ("," if i < len(items) - 1 else "") for i, (k, v) in enumerate(items)]
lines += ["  },", '  "apps": []', "}"]
open(os.path.join(dst, "skin.json"), "w").write("\n".join(lines) + "\n")
print(f"{sid}: {len(anims)} anims, {len(os.listdir(os.path.join(dst, 'frames')))} frames")
