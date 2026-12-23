"""Checks every built-in skin without Windows: skin.json parses, every strip/file exists,
strip widths match their frame counts, every idle and play index points at a real frame.
    python3 tools/check-skins.py
"""
import json, os, re, sys
from PIL import Image

root = os.path.join(os.path.dirname(__file__), "..", "assets", "skins")
bad = 0
def fail(msg):
    global bad; bad += 1; print("FAIL", msg)
for sid in sorted(os.listdir(root)):
    folder = os.path.join(root, sid)
    path = os.path.join(folder, "skin.json")
    if not os.path.isfile(path): continue
    try:
        d = json.loads(re.sub(r"^\s*//.*$", "", open(path, encoding="utf-8").read(), flags=re.M))
    except Exception as e:
        fail(f"{sid}: skin.json does not parse: {e}"); continue
    cw, ch = d.get("cell", [256, 256])
    anims = d.get("anims", {})
    frames = 0
    for name, a in anims.items():
        n = len(a.get("frames", []))
        frames += n
        if a.get("files"):
            if len(a["files"]) != n: fail(f"{sid}/{name}: {len(a['files'])} files for {n} frames")
            for f in a["files"]:
                p = os.path.join(folder, f)
                if not os.path.isfile(p): fail(f"{sid}/{name}: missing {f}"); continue
                if Image.open(p).size != (cw, ch): fail(f"{sid}/{f}: {Image.open(p).size}, cell is {cw}x{ch}")
        elif a.get("strip"):
            p = os.path.join(folder, a["strip"])
            if not os.path.isfile(p): fail(f"{sid}/{name}: missing {a['strip']}"); continue
            w, h = Image.open(p).size
            if h != ch or w < n * cw: fail(f"{sid}/{name}: strip {w}x{h} too small for {n} cells of {cw}x{ch}")
        play = a.get("play")
        if play and any(i < 0 or i >= n for i in play): fail(f"{sid}/{name}: play index out of range")
        if a.get("ms") and play and len(a["ms"]) != len(play): fail(f"{sid}/{name}: {len(a['ms'])} ms for {len(play)} steps")
    for idle in d.get("idles", []):
        for name in idle.get("play", []):
            if name not in anims: fail(f"{sid}: idle uses unknown clip {name}")
    if d.get("lines") and not os.path.isfile(os.path.join(folder, d["lines"])): fail(f"{sid}: missing {d['lines']}")
    print(f"ok   {sid}: {len(anims)} anims, {frames} frames, {len(d.get('idles', []))} idles, cell {cw}x{ch}"
          + (" (hidden)" if d.get("hidden") else ""))
sys.exit(1 if bad else 0)
