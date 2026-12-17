# MaiFigure

A tiny desktop pet for Windows: a little ghost that lives on your taskbar.

## Run it

1. Open the **Actions** tab on GitHub, pick the latest green run, and download an artifact:
   - **MaiFigure-standalone**: about 45 MB to download (112 MB unzipped) and runs anywhere. Use this one to share with friends.
   - **MaiFigure-small**: about 1 MB, but needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Unzip it and run `MaiFigure.exe`. Windows SmartScreen may warn you because the exe isn't signed. Click **More info**, then **Run anyway**.

## What it does (v0.3)

- The ghost lives on your taskbar. It idles, blinks and wanders left and right, turning at the screen edges.
- After 2 minutes without keyboard or mouse input it gets drowsy, yawns and falls asleep (with a Zzz), then wakes up when you come back.
- Drag it and throw it, and it falls back onto the taskbar. Click it and it hops and says something.
- Expressions: it waves hello, looks surprised at your apps, thinks over reminders, gets dizzy if you throw it hard or shake it, and gets a little sad if you ignore it for 45 minutes.
- **Speech bubbles** with preset lines: greetings, click replies, idle thoughts.
- **Reminders**: drink water every 60 min and stretch every 45 min by default. They wait while you're away or in fullscreen. Click the bubble or the ghost to dismiss one.
- **App reactions**: a line when you switch to VS Code, Steam, a browser, Spotify, Discord, Office and more. Only the app's process name is checked, and nothing leaves your PC.
- **Fullscreen**: hides while a game or video is fullscreen, and comes back afterwards.
- Right-click it, or use the tray icon, for Hide, Say something, Nap now, Walk around, Reminders, Quiet mode, Edit lines, Edit settings, Bring back and Quit.

### Make it your own

Use **Edit lines...** and **Edit settings and reminders...** from the menu, or open `%APPDATA%\MaiFigure\`.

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
