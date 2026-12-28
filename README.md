# PC Setup Helper

**Developed by Katherina X. Kexin** · Licence: GPL-3.0 · Windows 10 and 11

> One calm control panel for a Windows PC: set up its peripherals, keep it clean, and make sure nothing changes without the owner's permission.

**Status:** version 1.0.0, the personal edition. Universal edition: in planning — see [docs/FEASIBILITY.md](docs/FEASIBILITY.md) and [docs/ROADMAP.md](docs/ROADMAP.md).

---

## What it does

| Area | Personal edition (today) | Universal edition (planned) |
|---|---|---|
| **Peripherals** | Webcam focus and image controls (exposure, white balance and more, kept after re-plugging), mouse buttons you assign yourself (Page Up / Down, media, keys you choose), a check for a worn wheel or button with fixes (wheel filter, click debounce), key remaps, pointer settings | Detect every device at install and every plug / unplug afterwards; identify the vendor; download drivers and the vendor's official app from official sources and install them after one click of permission — the user never has to hunt for downloads |
| **Hotkeys** | Interactive keyboard map that lights up as you press, full hotkey list, conflict check | Machine-wide hotkey inventory with owner detection and one-click conflict fixes |
| **Input language** | English + Sogou, Ctrl+Shift switch, repair / undo | Language and IME manager |
| **Protection** | Sogou guard: blocked install folders, install-attempt log | Permission ledger: every new program, startup entry, service, scheduled task, browser-setting change is caught, explained and reversible |
| **Devices** | Live inventory of USB, Bluetooth and monitors with plug / unplug tracking; driver updates through Windows Update and official vendor apps through winget, each after a click of consent; headset on/off | Same, for any PC |
| **Lighting** | Finds the light controllers in the tower, their driver and official software; on ASUS motherboards with Armoury Crate, sets the colours: one colour, colour cycle, moving colours, rainbow; a look of its own for each app you choose | More makers |
| **Storage** | Scans every drive, explains where the space goes, plans for a free-space target and carries the plan out through a script you can read, dry-run, run step by step and undo (see below) | Same, plus leftovers of uninstalled programs and startup clutter |

## Principles

1. **The owner decides.** Nothing is installed, removed or changed without a clear yes. Every action is logged and can be undone.
2. **Local only.** No account, no cloud, no telemetry. Feedback and crash reports are sent only when you press Send, or if you switch on "always send crash reports". Once a day the app asks GitHub whether there is a newer version; you can switch that off.
3. **No bundles, no ads.** The opposite of the software it protects against.
4. **Plain language.** Every switch says what it does, which hardware it touches, when to use it and what it conflicts with.

## Storage: how to use it

Open **Storage** in the sidebar.

1. **Overview, Folders & files, Programs & games, Windows space** show what the scan found. Scanning only reads; it needs no administrator rights.
2. **Plan:** press **Scan and plan**. The page compares Minimal, Balanced and Aggressive with a **recommendation for this PC**, based on how you use it (apps used recently keep their caches, data in use moves to a fast drive, rarely opened data to the archive drive). Drag the two dots to set how much free space you want on the system drive. Every option can be changed in the tables; your choices are kept.
3. **Dry run** shows what each step would do and changes nothing.
4. **Run the plan...** (offered once a dry run matches the plan) shows a short brief, asks once for administrator permission, and a PowerShell window asks Y/N before each step.
5. **Undo a run** puts back what can be put back: moved folders, hibernation, page file, Windows Search, reserved storage.

Safety rules the storage code keeps (proved by the tests, see [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md)):
- It never uninstalls software and makes no network calls.
- Nothing is deleted without your Y, and a file is never deleted while it is the only copy: a moved folder's original goes only after the copy has been checked and the link works.
- Other apps' runtime data (for example Claude's folders) is never touched; old Store app versions are removed only when a newer version is installed.
- Everything is logged in `logs\`, with undo information.

## Install

1. Download `PC-Setup-Helper-Setup-....exe` from the [latest release](https://github.com/YagiYuiYo/pc-setup-helper/releases/latest). It is not signed yet, so Windows may say "unknown publisher"; `SHA256SUMS.txt` beside it has the file's checksum.
2. Run it and choose a folder. Tick the parts you want switched on (Devices, Camera, Mouse, Keyboard remaps, Lighting, Sogou guard; only Devices, which just looks, is ticked for you), then the **desktop shortcut**, **Start menu shortcut** and **Start with Windows**.

It installs for you only, without administrator permission. **Updates:** the app tells you once when there is a new version; **Settings & logs > About > Download and install** gets it. Your settings and logs stay. To remove the app, use Windows Settings > Apps; the uninstaller asks whether to delete your settings and logs too.

**Build it yourself:** clone the repository and double-click `build.bat` (it uses the C# compiler built into Windows; nothing to install). It makes the app and its installer.

**Development copy:** `PC Setup Helper.exe` in the source folder also runs on its own, with its own `data\` and `logs\`. Its window says "(development copy)", and it never changes the installed copy's start with Windows. Only one copy runs at a time: exit the installed one from its tray icon before testing.

## Feedback, crash reports and privacy

**Settings & logs > About** has the licence, the privacy notes and a feedback form. If the app runs into an error, it shows you the report and asks before sending it. A report holds the app and Windows versions, the error and where in the code it happened; file paths, the Windows user name and the PC's name are taken out. Both go to the developer through Google Forms; contact details are optional.

The app goes online only for the update check (GitHub), feedback and crash reports, driver checks (Windows Update) and vendor apps (winget). It watches the keyboard and mouse to make the remaps, mouse buttons and keyboard map work, and never saves or sends what you type.

A build made from this repository has no feedback address, so it offers to copy the text instead ([docs/FEEDBACK-SETUP.md](docs/FEEDBACK-SETUP.md)). You can also use [GitHub issues](https://github.com/YagiYuiYo/pc-setup-helper/issues), which everyone can read.

The list of light controllers uses USB numbers from [OpenRGB](https://openrgb.org) (GPL-2.0-or-later).

This project is independent of Microsoft, Google, Sogou, Tencent and the hardware makers it mentions; their names belong to them.

## Repository layout

```
src/
  Program.cs            entry point and the list of modules
  Core/                 hooks, hotkeys, settings, log, module base class
  UI/                   window, page builder, charts, interactive keyboard, sub-tabs
  Modules/              one file per sidebar page (Camera, Mouse, Keyboard, Language, Devices, Lighting, Storage, SogouGuard, Template)
  Hotkeys/              hotkey catalogue, probe, and the hotkey tabs
  Lighting/             light scan, looks and the engine that sends them
  Storage/              storage engine: scan, inventory, rules, recommendation, plan, script
rules/                  storage cleanup rules (storage-rules.json), read at run time
tests/                  console test runner and made-up fixtures (run tests\run-tests.bat)
scripts/                PowerShell helpers used by modules
assets/                 icon
docs/                   feasibility study, roadmap, decisions, development log
installer/              the setup program and uninstaller
build.bat               one-click build of the app and its installer
```

## Tests

Run `tests\run-tests.bat` (optionally with part of a test name, e.g. `tests\run-tests.bat Acceptance`). It compiles the app's code with the tests and runs every `Test*` method. All test data is made up and lives in a temporary folder.

## Adding a module

Copy `src/Modules/TemplateModule.cs`, rename the class, register it in `src/Program.cs`, run `build.bat`.
Each module gets its own page, on/off switch, settings and log entries automatically.

## Logs the app keeps (on the user's PC only)

| File | Contents | Retention |
|---|---|---|
| `logs/app.log` | What each module did and when (one line per event) | Over 5 MB it becomes `app.old.log` at the next start |
| `logs/crashes.log` | Error reports, as shown to the user | Kept until the user deletes it |
| `logs/sogou-install-attempts.txt` | Every blocked or detected reinstall attempt, with time and process command line | Kept until the user deletes it |
| `data/settings.ini` | The user's choices | — |
| `logs/devices.log`, `logs/headset.log`, `logs/installs.log` | Device changes, headset messages, approved installs | Kept until the user deletes them |
| `data/storage-scan.json`, `data/storage-plan.json` | The last storage scan; the free-space target and your own choices | Replaced by the next scan / change |
| `data/storage-plan.ps1`, `data/storage-undo.ps1` | The plan and undo scripts as last written | Replaced each time |
| `logs/storage-run-*.log`, `logs/storage-journal-*.jsonl`, `logs/storage-undone-*.jsonl` | What each storage run and undo did, step by step, and the undo information | Kept until the user deletes them |
| *planned* `logs/ledger.jsonl` | Permission ledger: every system change detected, the user's decision, and how to undo it | Kept, exportable |

## Project documents

- [CHANGELOG.md](CHANGELOG.md) — what changed in each version
- [docs/RELEASING.md](docs/RELEASING.md) — branches, version numbers, publishing and updates
- [docs/DEVLOG.md](docs/DEVLOG.md) — dated development log
- [docs/FEASIBILITY.md](docs/FEASIBILITY.md) — what a universal edition can and cannot do
- [docs/ROADMAP.md](docs/ROADMAP.md) — phases and milestones
- [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md) — the storage rules and the tests that prove them
- [docs/decisions/](docs/decisions/) — architecture decision records

## Licence

Copyright (C) 2026 Katherina X. Kexin. Free software under the GNU General Public License v3.0 — see [LICENSE](LICENSE). Every copy and derivative must stay open source, so this code can never be shipped inside closed, bundled software.

## Working on it with Claude Code
See [CLAUDE.md](CLAUDE.md) for the build steps, layout and the project's rules.
