# PC Setup Helper

**Developed by Katherina X. Kexin** · Licence: GPL-3.0 · Private until beta

> One calm control panel for a Windows PC: set up its peripherals, keep it clean, and make sure nothing changes without the owner's permission.

**Status:** v0.1 personal edition (one PC, in daily use). Universal edition: in planning — see [docs/FEASIBILITY.md](docs/FEASIBILITY.md) and [docs/ROADMAP.md](docs/ROADMAP.md).

---

## What it does

| Area | Personal edition (v0.1, today) | Universal edition (planned) |
|---|---|---|
| **Peripherals** | Webcam focus helper (refocus / lock), mouse side buttons, wheel-bounce filter, key remaps, pointer settings | Detect every device at install and every plug / unplug afterwards; identify the vendor; download drivers and the vendor's official app from official sources and install them after one click of permission — the user never has to hunt for downloads |
| **Hotkeys** | Interactive keyboard map that lights up as you press, full hotkey list, conflict check | Machine-wide hotkey inventory with owner detection and one-click conflict fixes |
| **Input language** | English + Sogou, Ctrl+Shift switch, repair / undo | Language and IME manager |
| **Protection** | Sogou guard: blocked install folders, install-attempt log | Permission ledger: every new program, startup entry, service, scheduled task, browser-setting change is caught, explained and reversible |
| **Cleaning** | — | Safe, undoable cleanup (temp files, leftovers of uninstalled programs, startup clutter) |

## Principles

1. **The owner decides.** Nothing is installed, removed or changed without a clear yes. Every action is logged and can be undone.
2. **Local only.** No account, no cloud, no telemetry unless the user opts in.
3. **No bundles, no ads.** The opposite of the software it protects against.
4. **Plain language.** Every switch says what it does, which hardware it touches, when to use it and what it conflicts with.

## Quick start (personal edition)

1. Download or clone this repository.
2. Double-click `build.bat` (uses the C# compiler built into Windows; nothing to install).
3. Start `PC Setup Helper.exe`. It appears as a purple **PC** icon in the tray and starts with Windows.

## Repository layout

```
src/
  Program.cs            entry point and the list of modules
  Core/                 hooks, hotkeys, settings, log, module base class
  UI/                   window, page builder, interactive keyboard
  Modules/              one file per feature (Camera, Mouse, Keyboard, Language, SogouGuard, Template)
scripts/                PowerShell helpers used by modules
assets/                 icon
docs/                   feasibility study, roadmap, decisions, development log
build.bat               one-click build
```

## Adding a module

Copy `src/Modules/TemplateModule.cs`, rename the class, register it in `src/Program.cs`, run `build.bat`.
Each module gets its own page, on/off switch, settings and log entries automatically.

## Logs the app keeps (on the user's PC only)

| File | Contents | Retention |
|---|---|---|
| `logs/app.log` | What each module did and when (one line per event) | Rotated at 5 MB (planned) |
| `logs/sogou-install-attempts.txt` | Every blocked or detected reinstall attempt, with time and process command line | Kept until the user deletes it |
| `data/settings.ini` | The user's choices | — |
| *planned* `logs/ledger.jsonl` | Permission ledger: every system change detected, the user's decision, and how to undo it | Kept, exportable |

## Project documents

- [CHANGELOG.md](CHANGELOG.md) — what changed in each version
- [docs/DEVLOG.md](docs/DEVLOG.md) — dated development log
- [docs/FEASIBILITY.md](docs/FEASIBILITY.md) — what a universal edition can and cannot do
- [docs/ROADMAP.md](docs/ROADMAP.md) — phases and milestones
- [docs/decisions/](docs/decisions/) — architecture decision records

## Licence

Copyright (C) 2026 Katherina X. Kexin. Free software under the GNU General Public License v3.0 — see [LICENSE](LICENSE). Every copy and derivative must stay open source, so this code can never be shipped inside closed, bundled software.

## Working on it with Claude Code
See [CLAUDE.md](CLAUDE.md) for the build steps, layout and the project's rules.
