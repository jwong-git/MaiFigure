# MaiFigure

A tiny desktop pet for Windows: a little ghost that lives on your taskbar.

## Run it

1. Open the **Actions** tab on GitHub, pick the latest green run, and download an artifact:
   - **MaiFigure-standalone**: about 50 MB and runs anywhere. Use this one to share with friends.
   - **MaiFigure-small**: about 1 MB, but needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Unzip it and run `MaiFigure.exe`. Windows SmartScreen may warn you because the exe isn't signed. Click **More info**, then **Run anyway**.

## What it does (v0.2)

- The ghost lives on your taskbar. It idles, blinks, hums to itself, and wanders left and right, turning at the screen edges.
- After 2 minutes without keyboard or mouse input it gets drowsy, yawns and falls asleep (with a Zzz), then wakes up when you come back.
- Drag it and throw it, and it falls back onto the taskbar. Click it and it does a happy hop.
- Right-click it, or use the tray icon, for Hide, Walk around (on/off), Nap now, Bring back and Quit.

Right-facing walk frames named `walkR_01`..`walkR_04` in `assets/frames/` are picked up automatically and mirrored for walking left.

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
| `assets/frames/` | Animation frames (256×256 PNG, bottom of the ghost at row 214) |
