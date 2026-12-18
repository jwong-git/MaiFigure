#!/usr/bin/env python3
"""Packs the ghost's single frames (assets/frames/*.png) into the 8 strips of the built-in skin
(assets/skins/ghost/*.png) and writes its skin.json. Run it again after changing a frame.

    python3 -I tools/build-ghost-strips.py
"""
import json
import os

from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "assets", "frames")
DST = os.path.join(ROOT, "assets", "skins", "ghost")

# animation: (frames in order, fps, loop). fps 0 = single poses picked by name.
ANIMS = {
    "idle": (["idle_01_up", "idle_02_down", "blink"], 1.67, True),
    "walk": (["walkR_01", "walkR_02", "walkR_03", "walkR_04"], 6, True),
    "talk": (["talking_01", "talking_02"], 6, True),
    "sleep": (["drowsy", "yawn", "sleeping_01", "sleeping_02", "wake_up"], 1.1, True),
    "moods": (["happy_clicked", "surprised", "sad", "thinking", "wave", "dizzy"], 0, False),
    "angry": (["angry_01", "angry_02", "sulk_back_01", "sulk_back_02"], 4, True),
    "drag": (["held_dragged", "falling", "landing_squash", "wall_splat", "ground_splat"], 0, False),
    "walk_front": (["walk_01", "walk_02", "walk_03", "walk_04"], 6, True),
}

os.makedirs(DST, exist_ok=True)
skin = {"name": "Ghost", "fallback": "idle_01_up", "anims": {}}
for anim, (frames, fps, loop) in ANIMS.items():
    strip = Image.new("RGBA", (256 * len(frames), 256), (0, 0, 0, 0))
    for i, f in enumerate(frames):
        im = Image.open(os.path.join(SRC, f + ".png")).convert("RGBA")
        assert im.size == (256, 256), f
        strip.alpha_composite(im, (i * 256, 0))
    strip.save(os.path.join(DST, anim + ".png"), optimize=True)
    skin["anims"][anim] = {"strip": anim + ".png", "frames": frames, "fps": fps, "loop": loop}
with open(os.path.join(DST, "skin.json"), "w", encoding="utf-8") as fh:
    json.dump(skin, fh, indent=2)
    fh.write("\n")
print("wrote", len(ANIMS), "strips to", DST)
