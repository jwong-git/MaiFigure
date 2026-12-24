"""Splits idle-clip strips into one PNG per cell, so the app decodes only the frame on screen.

Usage: python tools/split-clips.py <art folder with clips.json and strips> <skin folder>
Writes <skin folder>/clips/<clip>_<NN>.png and prints the "anims" entries for skin.json.
"""
import json, os, sys
from PIL import Image

src, dst = sys.argv[1], sys.argv[2]
meta = json.load(open(os.path.join(src, "clips.json")))
cw, ch = meta["cell"]
os.makedirs(os.path.join(dst, "clips"), exist_ok=True)
anims = {}
for name, c in meta["clips"].items():
    strip = Image.open(os.path.join(src, c["strip"]))
    assert strip.height == ch and strip.width >= c["cells"] * cw, (name, strip.size)
    files, frames = [], []
    for i in range(c["cells"]):
        f = f"clips/{name}_{i:02d}.png"
        cell = strip.crop((i * cw, 0, (i + 1) * cw, ch)).convert("RGBA")
        # 256-colour palette with alpha: a quarter of the size, no visible change at pet size.
        cell.quantize(256, method=Image.Quantize.FASTOCTREE).save(os.path.join(dst, f), optimize=True)
        files.append(f)
        frames.append(f"{name}_{i:02d}")
    anims[name] = {"files": files, "frames": frames, "play": c["play"], "ms": c.get("ms") or c["ms_v11"], "loop": False}
print(json.dumps(anims))
