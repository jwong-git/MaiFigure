#!/usr/bin/env python3
"""Packs a skin folder (skin.json + its strip PNGs) into a .maiskin file to share.

    python3 tools/pack-skin.py path/to/my-skin            -> my-skin.maiskin
    python3 tools/pack-skin.py path/to/my-skin out.maiskin

Friends put the .maiskin file in %APPDATA%\\MaiFigure\\skins and pick it in Settings > Behaviour > Skin.
The file name (without .maiskin) is the skin's id, used by "base" and by "skin" in settings.json.
"""
import json
import os
import re
import sys
import zipfile

from PIL import Image

src = sys.argv[1].rstrip("/\\")
out = sys.argv[2] if len(sys.argv) > 2 else os.path.basename(src) + ".maiskin"
with open(os.path.join(src, "skin.json"), encoding="utf-8") as fh:
    text = fh.read()
skin = json.loads(re.sub(r"^\s*//.*$", "", text, flags=re.M))
files = ["skin.json"]
for name, anim in skin.get("anims", {}).items():
    strip = anim["strip"]
    im = Image.open(os.path.join(src, strip))
    n = len(anim.get("frames", []))
    if im.height != 256 or im.width != 256 * n:
        sys.exit(f"{strip}: is {im.width}x{im.height}, expected {256 * n}x256 for {n} frames")
    files.append(strip)
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    for f in dict.fromkeys(files):
        z.write(os.path.join(src, f), f)
print(f"{out}: {len(files) - 1} strips")
