# CLAUDE.md — PC Setup Helper

Instructions for Claude Code sessions working on this repository. Read before changing anything.

## What this is
PC Setup Helper is a Windows tray app (WinForms, C#) that sets up and controls the owner's peripherals and keeps unwanted software out.
Developed by **Katherina X. Kexin**. Licence: GPL-3.0. The GitHub repo is going public: treat every commit as published.

Modules (one file each in `src/Modules/`): Camera (tabs: Focus, Image & exposure, Features; controls in `CameraImage.cs`), Mouse (button choices in `ButtonMap.cs`; malfunction check and fixes in `MouseHealth.cs` (tested) and `MouseCompensation.cs`), Keyboard & hotkeys (tabs: Keyboard map, Windows hotkeys, App hotkeys, Live check), Input language, Devices (tabs: Devices, Headset), Lighting (tabs: Control panel, Apps, Lights & software; engine in `src/Lighting/`), Storage (tabs: Overview, Plan, Folders & files, Programs & games, Windows space; engine in `src/Storage/`, cleanup rules in `rules/storage-rules.json`), Sogou guard, Template ("+ Your next module").

## Layout
```
src/Program.cs          entry point, single instance, tray, module list (register new modules here)
src/Core/               AppCore (Paths, Settings, Log, Hooks, HotkeyWindow, Startup), Module (ModuleBase, App), Native (P/Invoke)
src/UI/                 Theme + PageBuilder (Ui.cs), Tables (PageTable, PageList: the wheel scrolls the page; tested), Charts (segmented bars, legend), MainForm, KeyboardView, SubTabs
src/Modules/            one class per sidebar page
src/Hotkeys/            hotkey text/probe, Windows + app hotkey catalogue, the hotkey tabs and dialogs
src/Lighting/           LightScan (USB numbers to maker and software), LightLook (colours per moment), LightEngine (one thread; ASUS through COM aura.sdk.1), AppLooks (app list, app in front), LookEditor
src/Storage/            storage engine: Walker (file walk), Inventory (disks, programs, games, Windows space), Scan (report),
                        Rules (catalogue + path tokens), Classifier (findings, categories), Recommender (roles, suggestions, presets),
                        Advisor (habits, recommended plan, target, comparison, saved plan in data\storage-plan.json),
                        ScriptWriter (the plan as one PowerShell script: dry run with -WhatIf, Y/N per step, journal)
rules/                  data files the app reads at run time (storage-rules.json); keep them valid - a test checks the shipped catalogue
tests/                  console test runner and made-up fixtures; run tests\run-tests.bat (never put real scan data in fixtures)
scripts/                PowerShell helpers the app runs
installer/              SetupEngine.cs (files, shortcuts, registry; tested), SetupProgram.cs (wizard, uninstaller); files it packs are listed in build.bat
docs/                   RELEASING (branches, versions, publishing), DEVLOG, FEASIBILITY, ROADMAP, decisions/ (ADRs)
data/, logs/            per-PC settings and logs - gitignored, never commit
```

## Build and run
- Target: Windows 10 22H2, .NET Framework 4.8. Language level **C# 5**: no string interpolation, `?.`, `nameof`, expression-bodied members or tuples.
- Two copies on the owner's PC: `D:\PC Setup Helper` is the installed one the owner uses; this folder is for development and testing only. They share one mutex, so only one runs at a time. After testing, start the installed copy again. Update the installed copy only with the installer of a published release, after the owner's yes to the combined question (below) or when the owner asks.
- On the PC: exit this folder's copy if it is running, run `build.bat` (app and installer), check `build-log.txt` is empty, start `PC Setup Helper.exe`.
- In a Linux/cloud session you can only compile-check:
  `mcs -target:winexe -langversion:5 -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Management.dll -r:System.Web.Extensions.dll -r:Microsoft.VisualBasic.dll -recurse:'src/*.cs' -out:/tmp/check.exe`
  (needs `mono-mcs`, `libmono-system-management4.0-cil` and `libmono-system-web-extensions4.0-cil`). Say clearly that the app was not run or tested.
- Keep `.bat` / `.ps1` files CRLF. Avoid non-ASCII text in `.ps1` files (Windows PowerShell 5.1 misreads UTF-8 without a BOM).

## Two questions per change, no more
The owner asked for fewer rounds of questions (2027-01-01). A change has two stops; everything between them is routine and runs without asking.
1. **Before any code: one plan, one yes.** Put every decision into that one message: what changes, which pages, conflicts, hotkeys, anything on the PC or online it touches, and a default for each open choice. The yes covers the branch, code, build, tests, commits, push, pull request and starting the development copy.
2. **When it is built, tested and running: one combined question.** Say what to look at, which version number it gets, and ask once whether to merge, publish and update the installed copy. The yes covers all of `docs/RELEASING.md` from the version number to the installed copy running again. "Merge only" is a valid answer: the change then waits for the next release.

Changes the owner cannot see (documents, tests) skip the second question: merge when the check is green. An extra question is only for something the plan did not cover: deleting, installing or moving something on the PC, system settings, a new online connection, sending something, a hotkey clash, or a failed check that changes the plan. Collect such points and ask them together. Report once at the end, not after each step.

## Rules from the owner
1. **Plan ahead and brief first.** Before changing the owner's setup (hotkeys, remaps, startup, installed software, files on the PC), explain what will change, where, and any conflicts, then wait for a yes.
2. **No hotkey clashes, ever.** Before adding or changing any hotkey, check Windows' own hotkeys and the apps' (`src/Hotkeys/HotkeyCatalog.cs`, plus a live `HotkeyProbe.IsTaken` check). F12 belongs to Chrome developer tools: never reuse it.
3. **No personal data** in code, docs, commits or any outgoing message: no real names, email addresses, account names or paths that reveal them. Credit work to Katherina X. Kexin.
4. Commit as `Katherina X. Kexin <YagiYuiYo@users.noreply.github.com>`, small focused commits, message explains why. Update `CHANGELOG.md` for user-visible changes.
   **Since 1.0.0, never commit to `main`:** every change starts on a new branch from an up-to-date `main` (`feature/...`, `fix/...`, `docs/...`, `release/X.Y.Z`), goes through a pull request with a green check, and reaches users only as a published release. Follow `docs/RELEASING.md`. Never publish a release without the owner's yes (the combined question counts). Never move or reuse a tag.
5. Drive layout on the owner's PC: C: system only, D: applications, F: everything else (repos live in `F:\GitHub`). Nothing new on C: unless it must be there.
6. Never install, uninstall or move things on the PC without asking. The owner prefers to run scripts for file moves in person: hand over a script that asks Y/N, copies, verifies and logs. Never delete a file that exists in only one copy; deleting the original is fine once the copy or transfer is done and verified.
7. Ask before anything that sends messages, accepts terms or grants access; never do it on the owner's behalf unasked.
8. UI text must be readable: whole words, no word split across lines, no clipped labels. Check every page you touch.

## How things fit
- A module is a `ModuleBase` subclass: `Id`, `Title`, `Summary`, `Glyph`, `OnEnable`/`OnDisable`, `Status`, `CreatePage()` built with `PageBuilder`. Settings go through `Settings.Get/Set("<module>.<key>")`; log with `Log.Info/Error`.
- All keyboard/mouse hooks go through `Hooks` (one shared hook); injected keys are tagged with `Hooks.Mark`.
- A new PC starts with every module off unless `DefaultEnabled` says otherwise (only for modules that just look) or it was ticked in the installer. A module with a switch must be listed in `AppInfo.Features` (a test checks it). Nothing is deleted or changed at first start.
- Feedback and crash reports: `src/Core/Feedback.cs`, `src/UI/AboutPage.cs`. The form address comes from `feedback-form.txt` (gitignored, never commit it). The update check is `src/Core/Updates.cs` (GitHub's latest release, once a day, one notice per version, checksum before the installer starts). No other code may go online without the owner's yes.
- Global hotkeys go through `HotkeyWindow.Register`, which returns 0 if the combination is taken - always handle that.
