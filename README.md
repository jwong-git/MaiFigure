# MaiFigure

A tiny desktop pet for Windows: a little ghost that lives on your taskbar.

## Run it

1. **Easiest:** open **Releases** on GitHub and download `MaiFigure-vX.Y.Z.zip` (standalone exe + a short readme for friends). Or:
   Open the **Actions** tab on GitHub, pick the latest green run, and download an artifact:
   - **MaiFigure-standalone**: about 45 MB to download (112 MB unzipped) and runs anywhere. Use this one to share with friends.
   - **MaiFigure-small**: about 1 MB, but needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Unzip it and run `MaiFigure.exe`. Windows SmartScreen may warn you because the exe isn't signed. Click **More info**, then **Run anyway**.

## What it does (v1.0)

- The ghost lives on your taskbar. It idles, blinks and wanders left and right, turning at the screen edges.
- After 2 minutes without keyboard or mouse input it gets drowsy, yawns and falls asleep (with a Zzz), then wakes up when you come back.
- Drag it and drop it gently, or **throw** it: it spins in the air, splats against the screen edge (stars and bonk lines) or the floor (dust), and then gets **angry** (vein mark and steam). Throw it 3 times in a minute and it **sulks** with its back turned for a few seconds.
- Click it and it hops and says something. Shake it and it gets dizzy.
- Now and then it jumps (random height) or makes a face on its own: wave, surprised or thinking. Turn it off in Settings > Behaviour.
- **Typing bounce**: it bounces a little as you type. It only counts key presses, never which keys. Turn it off in the menu or in settings.
- Expressions: it waves hello, looks surprised at your apps, thinks over reminders, and gets a little sad if you ignore it for 45 minutes.
- **Speech bubbles** with preset lines: greetings, click replies, idle thoughts.
- **Reminders**: drink water every 60 min and stretch every 45 min by default. They wait while you're away or in fullscreen. Click the bubble or the ghost to dismiss one.
- **App reactions**: a line when you switch to VS Code, Steam, a browser, Spotify, Discord, Office and more. Only the app's process name is checked, and nothing leaves your PC.
- **Fullscreen**: hides while a game or video is fullscreen, and comes back afterwards.
- **Settings window** (tray > Settings...): General, Behaviour, Chat, Reminders and About pages, with Save/Cancel. Add, edit and test reminders there.
- **Languages**: English, 日本語, 繁體中文 and 简体中文 for the settings window, tray menu and everything the ghost says (Settings > General > Language). All strings side by side for review: [docs/translations.md](docs/translations.md).
- **Light, dark or follow Windows** theme for the settings window, speech bubbles and tray menu. The ghost itself never changes.
- Right-click it, or use the tray icon, for Hide, Say something, Nap now, Settings, Bring back to screen and Quit. Everything else is in Settings and is saved to settings.json.

### Branches and testing

- `beta`: new, unreleased work. Every push builds on GitHub Actions (Settings > About shows e.g. `v1.1.0-beta.3`: the number counts beta builds since the version went up, plus the build's commit).
- `main`: approved work only. Releases are made from `main`.
- To try the newest beta without clicking through GitHub: install the GitHub CLI once (`winget install GitHub.cli`, then `gh auth login`), then right-click `tools/get-beta.ps1` > **Run with PowerShell**. It downloads the newest beta build to `%LOCALAPPDATA%\MaiFigure\app`, closes the old ghost and starts the new one. Settings and lines are kept.

### Share it with friends

Actions tab > **Build Windows exe** > **Run workflow**, type a version such as `v0.5.0` in the box, and run it. That makes a GitHub Release with `MaiFigure-v0.5.0.zip` (the standalone exe plus a readme with the SmartScreen steps). The repo is private, so download the zip yourself and send it on.

### Make it your own

Use **Settings...**, or **Edit lines...** and **Edit settings and reminders...** for the raw files,, or open `%APPDATA%\MaiFigure\`.

- `lines.json` holds everything it says, plus which apps it reacts to.
- `settings.json` holds the sleep time, chat frequency, reminders and bubble style (`"bubble_outline": false` gives a softer look).
- Other languages: copy `lines.json` to `lines.<code>.json` (for example `lines.zh-HK.json`), translate it, and set `"language"` in `settings.json` to that code.

If something goes wrong, **Open log** in the menu shows `%APPDATA%\MaiFigure\maifigure.log`. It records errors, why the ghost was hidden or shown, and a health line every 5 minutes. It never records keystrokes or screen contents.

Save the file and the ghost picks up the change within a few seconds. If a file has a typo, the ghost tells you which line and keeps using the last good version.

Animation frames are picked up by name from `assets/frames/` (for example `wave`, `thinking`, `surprised`, `sad`, `dizzy`). Right-facing walk frames (`walkR_01`..`04`) are mirrored for walking left.

## Build it yourself

```
dotnet publish src/MaiFigure -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -o publish
```

## Layout

| Path | What |
|---|---|
| `src/MaiFigure/PetWindow.cs` | The pet window, its movement and the mouse handling |
| `src/MaiFigure/SpriteSet.cs` | Loads and scales the frames |
| `src/MaiFigure/Native.cs` | Win32 calls for the transparent window |
| `src/MaiFigure/SpeechBubble.cs` | Code-drawn speech bubbles (say, reminder, thought) |
| `src/MaiFigure/Companion.cs` | What it says and when: reminders, app reactions, idle chat |
| `src/MaiFigure/Config.cs` | Loads and live-reloads lines.json and settings.json |
| `src/MaiFigure/ForegroundWatcher.cs` | Which app is in front, and whether it's fullscreen |
| `assets/defaults/` | Default lines.json and settings.json, copied to %APPDATA% on first run |
| `assets/frames/` | Animation frames (256×256 PNG, bottom of the ghost at row 214) |
