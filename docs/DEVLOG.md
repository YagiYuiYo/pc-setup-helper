# Development log

Newest first. One entry per working session: what was done, what was found, what was decided, what is open.

## 2026-12-07 — Personal edition v0.1.0
**Done**
- Merged camera, mouse, keyboard, input-language and Sogou-guard helpers into one modular tray app (C# 5 / .NET Framework 4.8, WinForms, built by Windows' own `csc.exe`).
- Interactive keyboard page and hotkey list.
- Wheel diagnostic: raw-input recording showed single reverse ticks 2–52 ms after normal ticks (31/194) → hardware wear; software filter added.
- Removed four bundled Sogou add-ons (~1.4 GB) and locked their install folders; install-attempt watch added.
**Decisions**
- One process, one tray icon; modules share one keyboard hook and one mouse hook (see ADR-0001).
- No kernel driver, no elevated service in v0.x (see ADR-0002).
**Open**
- `sogoupdf` folder: one shell-extension DLL still loaded by Explorer; deleted and locked automatically after restart.
- `ProgramData\kingsoft\kis\hg.dat` (53 bytes) needs administrator rights.

## 2026-12-06 — Discovery on one PC
- Inventoried peripherals (UGREEN Camera 2K, Delux M618 vertical mouse, Cherry keyboard, Logitech G29, HyperX headset, PS4 controller, ASUS Aura).
- Found and fixed hotkey conflicts: QQ (cleared by user), AMD Adrenalin Ctrl+Shift set (unbound, Alt+R kept); F12 kept for Chrome.
- Input methods reduced to English + Sogou; Ctrl+Shift switch.
- Lesson recorded: brief the user (function, hardware, usage, conflicts) and get approval **before** any setup.
