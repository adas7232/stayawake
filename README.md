# StayAwake

A tiny Windows app that keeps your PC and screen awake. Like Microsoft PowerToys Awake, but with more flexible timers.

Single ~15 KB exe. No installer, no admin rights, no network access, no dependencies beyond what's already in Windows.

## Features

- **Indefinite mode** — one click keeps your PC awake until you turn it off.
- **Hour-based timers** — quick buttons for +1h through +8h. Click again to stack more time.
- **Custom duration** — type any number of hours (e.g. `1.5` for 90 minutes).
- **Lives in the system tray** — blue bolt = on, gray bolt = off. Right-click for quick timers.
- **Launch on Windows startup** — optional; starts hidden in the tray.
- **Auto-off** — when the timer runs out, normal power settings resume. A tray notification lets you know.

## Download and run

Download `StayAwake.exe` and double-click it. That's it.

Windows SmartScreen may warn on first run because the exe is unsigned — click **More info → Run anyway**. If you'd rather not run a downloaded exe, build it yourself in 30 seconds (below); that avoids the warning entirely.

## Build from source

No SDK or installs needed — Windows ships with a C# compiler.

1. Download `StayAwake.cs`, `StayAwake.ico`, and `build.bat` into one folder.
2. Double-click `build.bat`.
3. `StayAwake.exe` appears in the same folder.

## How it works

While active, StayAwake calls the Windows API `SetThreadExecutionState` with `ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED`, which tells Windows the system and display are in use. It never changes your power plan, so closing the app (or the timer expiring) always restores normal behavior.

The startup option writes a single value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` — unticking the box removes it.

## Notes

- Closing the window minimizes to the tray; use the tray menu's **Exit** to quit fully.
- StayAwake keeps the machine awake. It does not simulate input, so it won't keep chat apps showing "active".

## License

MIT — see [LICENSE](LICENSE).
