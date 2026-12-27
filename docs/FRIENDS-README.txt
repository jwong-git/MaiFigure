MaiFigure - a little ghost that lives on your taskbar
=====================================================

HOW TO START
1. Unzip this folder anywhere (for example Documents\MaiFigure).
2. Double-click MaiFigure.exe.
3. Windows may show a blue "Windows protected your PC" box. That is because
   the app isn't signed with a paid certificate, not because it's harmful.
   Click "More info", then "Run anyway". You only need to do this once.
Needs Windows 10 or 11, 64-bit.

USING IT
- Click the ghost, drag it, or throw it.
- Right-click the ghost icon near the clock (maybe under the ^ arrow) for:
  Hide/Show, Nap now, Do something, Settings, Bring back to screen, Quit.
- Everything else (reminders, walking, size, theme, skins...) is in Settings.
- Got a .maiskin file? Settings > Behaviour > Skin > Folder, drop it in, pick it.

LANGUAGE / 言語 / 語言 / 语言
Settings > General > Language: English, 日本語, 繁體中文, 简体中文.

PRIVACY
Everything stays on your PC. No account, nothing is sent. Once a day it asks GitHub
if there is a new version (turn this off in Settings > About). To update, press
Update in Settings > About: it downloads, checks and restarts by itself.
"Typing bounce" only counts that a key was pressed, never which key.

TO REMOVE IT
Settings > General > turn off "Start with Windows", then tray icon > Quit.
Then delete this folder and %APPDATA%\MaiFigure.

-----------------------------------------------------
FOR TINKERERS
Settings and lines live in %APPDATA%\MaiFigure (paste that into the Explorer
address bar). Edit settings.json or lines.json in Notepad and save; the ghost
picks up the change within a few seconds.

Game not spotted (no costume)? Settings > About > Open log, switch to the
game, find the line "App in front: <name>", and add that name to
settings.json, e.g.  "game_names": { "infinitynikki": ["<name>"] }
