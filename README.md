# StayAwake

A lightweight Windows app that keeps your PC (and optionally your screen) awake with quick timers, "Until" clock-time scheduling, pause/resume, dark/light themes, and automatic activation on launch.

Single standalone exe. No installer, no admin rights, no network access, no external dependencies beyond what is already built into Windows.

## Features

- **Quick timer presets** — one-click tiles for `1h`, `2h`, `3h`, `4h`, `8h`, `12h`, `13h`, and `Indefinite`.
- **Live hero status & progress bar** — large tabular `HH:MM:SS` countdown, remaining-time progress bar, end-time display, and a `Repeat Last` shortcut when idle.
- **Pause / Resume & quick extend** — pause and resume any timed run, or extend on the fly with `+15m`, `+30m`, or `+1h`.
- **Custom Duration & Until modes** — enter hours (`1.5`, `13`), `h:mm` (`2:30`), minutes (`45m`), or `2h 30m` — or switch to **Until** to pick a clock time (e.g. `3:00 PM` or `15:30`) with `-30m` / `+30m` step buttons and a live preview.
- **Keep screen on toggle** — leave on to keep both PC and display awake; turn off to keep the PC awake while letting the screen sleep (handy for 12h/13h overnight runs).
- **Launch on Windows startup** — starts hidden in the system tray (automatically updates its registry path if you move the folder).
- **Auto-start Awake on launch** — automatically activates Awake when StayAwake starts (on Windows startup or manual launch), using `Indefinite`, any preset (`1h`–`13h`), or `Last used`.
- **Light / Dark theme** — follows your Windows theme by default, with a one-click header toggle (sun/moon) that saves your choice.
- **System tray & single instance** — green bolt = active, amber = paused, gray = idle. Left-click to open, right-click for quick presets, `Add time` submenu, Pause/Resume, and `Keep screen on`. Re-launching the exe focuses the existing window.

## Run

Double-click `StayAwake.exe`. Closing the window hides it to the system tray; use the tray menu's **Exit** to quit fully.

Windows SmartScreen may warn on first run because the exe is unsigned — click **More info → Run anyway**, or build it yourself below.

## Build from source

No SDK or installs needed — Windows ships with the C# 5 compiler (`csc.exe`).

1. Keep `StayAwake.cs`, `StayAwake.ico`, and `build.bat` in the same folder.
2. Double-click `build.bat`.
3. `StayAwake.exe` is built in the same folder.

## How it works

While active and unpaused, StayAwake calls the Windows API `SetThreadExecutionState`:
- **Keep screen on** = ON: `ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED`
- **Keep screen on** = OFF: `ES_CONTINUOUS | ES_SYSTEM_REQUIRED`

It never modifies your Windows power plan. When the timer expires, pauses, or exits, normal power behavior resumes immediately.

Settings are stored under:
- `HKCU\Software\StayAwake` (KeepScreenOn, AutoStartAwake, AutoStartMode, LastDurationMinutes, ThemeMode)
- `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\StayAwake` (only when **Launch on Windows startup** is enabled)

## License

MIT — see [LICENSE](LICENSE).
