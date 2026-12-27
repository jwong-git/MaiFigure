<h1>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/img/maifigure-lockup-dark.png">
    <img src="docs/img/maifigure-lockup-light.png" alt="MaiFigure" width="420">
  </picture>
</h1>

A tiny desktop pet for Windows: a little ghost that lives on your taskbar.
It stays on your PC, needs no account, and uses about 14 MB of memory. The only time it goes online is a daily check for a new version (Settings > About, can be turned off); updating takes one click.

> **Fan project, non-commercial.** MaiFigure is a free, personal fan project made for fun. Please don't sell it or use any part of it, including the code and art, for business.
> Some costumes are inspired by games (Arknights: Endfield, Umamusume: Pretty Derby, Infinity Nikki). Those games and their characters belong to their respective owners. This project is not affiliated with or endorsed by them.
> Yukino and Shiumai are original characters by the author of this project.

## Install

1. Download `MaiFigure-vX.Y.Z.zip` from **Releases**.
2. Unzip it anywhere and run `MaiFigure.exe`.
3. If Windows says "Windows protected your PC", click **More info**, then **Run anyway**. This happens because the app isn't signed with a paid certificate. You only need to do it once.

Windows 10 or 11, 64-bit.

## Using it

- **Right-click the ghost** or the tray icon (near the clock) for Hide, Nap now, Do something (a random idle animation, sometimes with a line), Settings, Bring back to screen and Quit.
- **Settings** has everything else: start with Windows, walking, moods, chat, reminders, theme (light, dark or follow Windows) and language. Changes apply when you press **Save**.
- **Click, drag or throw** the ghost. It has opinions about being thrown.
- **Yukino (trial, v2.0)**: Settings → Characters → Yukino, then Save. She replaces the ghost on your desktop (one character at a time): she walks, idles, talks, reminds you, can be dragged and thrown, and goes to bed when you are away. Pick Ghosty to bring Ghosty back.
- **Characters and skins**: Settings → Characters. Pick the ghost, then a skin, such as Sir Earl Grey, the British ghost who speaks British English and has tea, the newspaper and an umbrella. Or turn on "Change skin automatically by app" to let game costumes follow the app in front. New `.maiskin` files go in the skins folder (the **Folder** button there).
- **Games**: it notices Umamusume, Arknights: Endfield, Infinity Nikki and League of Legends and cheers you on. It only reads the app's name.

## Language

English, 日本語, 繁體中文 and 简体中文. Change it in **Settings → General → Language**. This changes the settings window, the menu and everything the ghost says.

## Privacy

- Everything runs on your PC. Nothing is sent anywhere.
- "Bounce while I type" only counts that a key was pressed. It never records which key.
- App reactions look only at the name of the app in front, for example `code` or `spotify`.

## Remove it

Settings → General → turn off **Start with Windows**, then **Quit** from the tray. Delete the app folder and `%APPDATA%\MaiFigure`.

---

## Technical notes

### Files

Settings, lines and the log are in `%APPDATA%\MaiFigure` (open it from Settings → About):

- `settings.json`: every option, with comments. The app keeps the comments when it saves.
- `lines.json`, `lines.ja.json`, `lines.zh-Hant.json`, `lines.zh-Hans.json`: everything the ghost says, and which apps it reacts to. Save a file and the ghost reloads it within a few seconds. If a file has a typo, the ghost tells you the line and keeps using the last good version.
- Your own language: copy `lines.json` to `lines.<code>.json`, translate it, and set `"language"` to that code.
- `maifigure.log`: errors and a health line every 5 minutes. It never records keystrokes or screen contents.

All UI strings and lines side by side, for review: [docs/translations.md](docs/translations.md).

### Branches, builds and releases

- `beta`: unreleased work. Every push builds on GitHub Actions as `vX.Y.Z-beta.N`. N counts beta builds since the version went up. Settings → About also shows the build commit.
- `main`: approved work only. Releases are made from `main`: Actions → **Build Windows exe** → **Run workflow**, then enter a version such as `v1.2.0`. That creates a GitHub Release with the standalone exe and [docs/FRIENDS-README.txt](docs/FRIENDS-README.txt).
- The repo is private, so friends can't open the release link. Download the zip and send it on.
- Newest beta on your PC: install the GitHub CLI once (`winget install GitHub.cli`, then `gh auth login`), then run `tools/get-beta.ps1`. It installs to `%LOCALAPPDATA%\MaiFigure\app` and restarts the ghost.
- CI builds two exes. **standalone** runs anywhere (about 45 MB zipped). **small** is about 2 MB but needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). CI also renders the settings window in each theme and language, and measures RAM.

### Build it yourself

```
dotnet publish src/MaiFigure -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -o publish
```

### Layout

| Path | What |
|---|---|
| `src/MaiFigure/PetWindow.cs` | The pet window: movement, throwing, moods, mouse handling |
| `src/MaiFigure/Companion.cs` | What it says and when: reminders, app reactions, idle chat |
| `src/MaiFigure/SettingsForm.cs`, `Ui.cs` | The settings window and its owner-drawn controls |
| `src/MaiFigure/Theme.cs` | Light, dark and follow-Windows colours |
| `src/MaiFigure/Strings.cs` | UI translations and fonts per language |
| `src/MaiFigure/SpeechBubble.cs` | Code-drawn speech bubbles |
| `src/MaiFigure/Effects.cs` | Stars, dust, bonk lines, anger and steam |
| `src/MaiFigure/Config.cs`, `SettingsWriter.cs` | Loading, saving and live-reloading settings and lines |
| `src/MaiFigure/Skin.cs`, `SpriteSet.cs` | Skins and costumes, lazy strip loading with a 6 MB frame cache |
| `src/MaiFigure/Games.cs` | The games it spots by process name |
| `src/MaiFigure/Canvas.cs`, `Native.cs` | The transparent layered window |
| `assets/defaults/` | Default settings and lines, copied to `%APPDATA%` on first run |
| `assets/skins/` | Built-in skins: the ghost (8 strips) and the Endfield, Umamusume and Momo costumes. `tests/skins/red-scarf` is a test costume, not shipped. See [docs/skins.md](docs/skins.md) |
| `assets/frames/` | The ghost's single frames, the source for its strips (`tools/build-ghost-strips.py`) |
| `tools/` | `get-beta.ps1`, `slice-strip.py`, `pack-skin.py`, CI helpers, translation export |
