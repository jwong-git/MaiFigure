# Skins and costumes

A **skin** is a character. Built in: the ghost, and the **Endfield** costume (worn while Arknights: Endfield is in front) the **Umamusume** costume (cap and ears, worn while Umamusume is in front) and the **Momo** costume (worn while Infinity Nikki is in front). `tests/skins/red-scarf` is a small test costume to copy. A **costume** is a skin with `"base"`: it redraws only some strips,
and everything else comes from the base skin.

## Files

```
my-skin/
  skin.json
  idle.png     one strip per animation
  walk.png
  ...
```

- **Strip**: one PNG, height 256, every frame a 256×256 cell side by side. Frame `i` starts at x = i × 256.
- **Tall cells** (for hats or ears): add `"cell": [256, 288]` (up to 512) to skin.json. Cells stay 256 wide; the baseline stays 42 px above the bottom (row 246 for 288), so the body keeps its normal size and the extra rows sit on top. Set `"headTop"` to the top of the art in normal 256 rows (negative = above; Uma uses -26) so speech bubbles clear it. Slice with `tools/slice-strip.py ... --cell-height 288`.
- **Wide cells** (props held out to the side): `"cell": [320, 336]` (width up to 512). The body stays centred, so the art centre is +32 px vs a 256 cell. The British ghost uses this (headTop -66).
- **Idle routines** (`"idles"`): e.g. `{ "play": ["draw_tea", "tea_sip", "stow_tea"], "loop": "tea_sip", "times": [1, 2] }`. One is picked at random now and then while idle (with "Jump and make faces" on). An idle clip can use `"files"` (one PNG per frame, so only the frame on screen is decoded; make them with `tools/split-clips.py`), `"play"` (frame index per step, repeats allowed) and `"ms"` (time per step). `"stepMs"` on a clip fixes the time of its movement steps (its shortest `ms`), longer pauses keep their own time: Sir Earl Grey uses 150 for actions and 80 to bring out or put away an item.
- **Own lines** (`"lines": "lines.json"`): the skin speaks these, whatever the Language setting (the British ghost). Same format as lines.json, plus `"reminders": { "water": [...], "stretch": [...], "eyes": [...] }` for the built-in reminders.
- **Character** (`"character"`, default `"ghost"`): which character's skin list it shows in (Settings > Characters). `"hidden": true` keeps a skin out until its art is ready (the Coding skin).
- **Baseline**: the character stands on row 214 of its cell, centred.
- Share a skin as a `.maiskin` file (a zip of the folder): `python3 tools/pack-skin.py my-skin`.
- Install: put the `.maiskin` file (or the folder) in `%APPDATA%\MaiFigure\skins`, then pick it in
  Settings → Behaviour → Skin (or set `"skin"` in settings.json). The file or folder name is its id.

## skin.json

```jsonc
{
  "name": "Red scarf",
  "base": "ghost",                 // costume: missing strips come from this skin
  "fallback": "idle_01_up",        // shown for any frame the skin doesn't have
  "anims": {
    "walk": { "strip": "walk.png", "frames": ["walkR_01", "walkR_02", "walkR_03", "walkR_04"], "fps": 6, "loop": true }
  },
  "apps": ["game:league", "spotify"] // wear it while one of these is the app in front (process name, or game:<id>)
}
```

The pet asks for frames **by name**, so a new skin uses the ghost's frame names. Names it leaves
out fall back to `fallback`. `fps` sets the speed of `idle`, `walk`, `talk` and `sleep`.

> **Adding animations needs code.** `PetWindow.cs` picks frames by these names with fixed counts
> (for example 4 walk frames, 2 idle frames). Redrawing a frame or changing `fps` needs no code,
> but a **new animation or extra frames** does: add the frames, add a line to `ANIMS` in
> `tools/build-ghost-strips.py`, rebuild the strips, then change `PetWindow.cs`. Costumes without the
> new strip show the plain ghost. Full how-to: the MaiFigure animation guide (from the project PM).

| Animation | Frames (ghost) |
|---|---|
| idle | idle_01_up, idle_02_down, blink |
| walk | walkR_01 … walkR_04 (faces right; mirrored for left) |
| talk | talking_01, talking_02 |
| sleep | drowsy, yawn, sleeping_01, sleeping_02, wake_up |
| moods | happy_clicked, surprised, sad, thinking, wave, dizzy |
| angry | angry_01, angry_02, sulk_back_01, sulk_back_02 |
| drag | held_dragged, falling, landing_squash, wall_splat, ground_splat |
| walk_front | walk_01 … walk_04 |

Game ids for `apps`: `umamusume`, `endfield`, `infinitynikki`, `league` (see `src/MaiFigure/Games.cs`).

**Game not spotted?** Open the log (Settings > About > Open log), switch to the game, and look for `App in front: <name>`. Add that name to settings.json, e.g. `"game_names": { "infinitynikki": ["<name>"] }`. Infinity Nikki's name is a guess (`x6game-win64-shipping`, `x6game` or `infinitynikki`): nobody has checked it on a PC yet. A user skin can also list a plain process name in `apps`.

## From ChatGPT to a strip

```
python3 tools/slice-strip.py chatgpt.png walk.png --count 4 --preview walk_preview.png
```

It removes a plain background, finds each pose by the space around it (a row or a grid, read
left to right, top to bottom), scales all poses by the same amount and puts them on the baseline.
The scale makes the typical (median) pose 226 px wide like the ghost (`--width`), but no pose wider
than 250 px (`--max-width`) or taller than 210 px (`--height`), so a wide ground splat no longer
shrinks the whole strip.

## Memory

Only the strips in use are decoded, and the scaled frames share one cache capped at 6 MB, so extra
skins cost almost nothing until they're worn.
