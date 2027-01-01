# Development log

Newest first. One entry per working session: what was done, what was found, what was decided, what is open.

## 2027-01-01 — A shorter procedure
**Done**
- First real update with the 1.3.0 installer, from 1.2.2: settings, shortcuts and the start-up entry were kept, and the lights were taken 6 seconds after the start.
**Decided**
- Two questions per change: the plan before any code, and one combined question (merge, publish, update the installed copy) when it can be tried. Version number, changelog date and roadmap go into the change's own pull request instead of two more. `CLAUDE.md` and `RELEASING.md` have the details.

## 2026-12-29 — Lighting, part 2: colours for apps (for 1.3.0)
**Done**
- `AppLooks.cs`: the app list (program file name and look, in `lighting.apps`), the program in front (`FrontApp`, asked every 250 ms, only while an app in the list is on; for a Store app the program inside the frame) and `SteadyApp`, which counts an app only after half a second in front. `LightEngine.SetOverride` shows one look on all lights; "Lights on" off still wins.
- Changing an app's look shows it on the lights for 6 seconds, because this app is in front while you edit.
- `LookEditor`: the look controls, shared by the Control panel and Apps tabs.
**Found**
- Windows Forms moves a control that was hidden when its page was created to another place in the page when it is shown. `PageBuilder` now keeps the order in which controls were added, for every page.
**Decided**
- Which app is in front is never logged or saved.
**Open**
- Programs that run others (some games, Java apps) may be in front under another file name.

## 2026-12-29 — Lighting, part 1 (for 1.3.0)
**Found**
- Writing to the AURA controller over USB (the commands OpenRGB documents) does not work beside ASUS's LightingService: it redraws its own effect some 500 times a second and paints over everything. ASUS's own interface, the COM object `aura.sdk.1` installed with Armoury Crate, makes the service step aside, and `ReleaseControl` brings its effect back.
- Its `Enumerate` takes 5.3 s and cannot be interrupted; setting 120 LEDs takes 10-20 ms. Fans on one connector mirror each other, and the controller reports 120 LEDs whatever is connected, so the real number has to be counted by eye.
**Done**
- `src/Lighting/`: `LightScan` (USB numbers to maker and software, tested with made-up PCs), `LightLook` (mode, colours, speed, brightness; the colour of every LED at one moment), `LightEngine` (one thread; 20 frames a second while something moves, otherwise one every 3 s; takes the lights again after a failure and after sleep) and `AuraOutput`. About 1 % of one core. Switching off while ASUS is still listing returns at once and hands back when it answers; on exit the app waits up to 8 s for that.
- `Settings.KeepEarlierDefaults` leaves Lighting out: it is newer than the versions where everything started on.
- The installer's window is taller, because the list of parts no longer fitted.
**Decided**
- No low-level driver (ADR-0002), so lights on memory modules and graphics cards are not found; the page says so. Other makers: found and their software offered, not controlled.
- GIGABYTE and MSI are matched by USB vendor and motherboard maker, NZXT by vendor alone; their exact lists were not checked.
**Open**
- Only seen on one motherboard.

## 2026-12-23 — Scrolling over tables (for 1.2.2)
**Found**
- A Windows list view keeps the wheel for itself even when it has nothing to scroll. The plan tables had scroll bars switched off, so at the starting window size "Why" was cut.
**Done**
- `Tables.cs`: `PageTable` and `PageList` hand the wheel to the page around them (`PageScroll`); a table in a dialog, with no page, keeps it. Columns are measured; spare room is given up before a bar appears. `AllRows` makes short tables as tall as their rows.
- While rows are added, Windows shows and hides the side bar, which also counts as a resize: fitting waits for the last row. With groups, the bar's state is updated late, so the height comes from `GetScrollInfo`, asked once.
**Decided**
- Text boxes (logs, reports, feedback) keep the wheel.
**Open**
- With long paths, the Devices and Programs tables need their bottom bar at the starting window size.

## 2026-12-20 — A stronger wheel filter
**Found**
- A recording of 892 steps from the owner's worn wheel: 1 % wrong steps at normal speed, 6 % in fast flicks, up to three in a row, some as the first step of a flick after a short pause. Steps inside a flick are 0-110 ms apart, flicks 200-900 ms. The old filter (a lone reverse step within 80 ms) let 9 of 38 wrong steps through and dropped 7 correct ones; 80, 100 and 200 ms gave the same result.
**Done**
- `WheelFilter.cs` holds a reverse step instead of dropping it. In a flick (gap up to 150 ms) four in a row are needed to turn around; after a pause of up to 1.5 s two in a row, or 120 ms of silence. Accepted steps are sent as one marked wheel event, from a pool or timer thread. On the same recording: 2 wrong steps through, 3 correct ones held or dropped.
- `MouseHealth` counts runs of one to three reverse steps.
**Open**
- Tuned on one recording of one mouse.

## 2026-12-12 — Mouse malfunction compensation
**Done**
- `MouseHealth.cs` (pure, tested with made-up mice): counts wheel jumps (a lone reverse notch with both gaps under 80 ms), double clicks (a press under 35 ms after letting go) and drag drops (the same after holding over 300 ms). Background check: a symptom at least 3 times and in 1 % of use; the 8-second check: once, since a healthy mouse never does it. Counts are saved per set of mice (VID and PID); another mouse starts a new check.
- `ClickDebounce`: a release is held back 35 ms; a press inside that moment is the bounce and is swallowed. The held release is sent marked with `Hooks.Mark`, so nothing here acts on it again.
- `MouseCompensation.cs`: the section on the Mouse page appears only when something was found or a fix is on. A finding from the background check brings one notice.
**Decided**
- The owner asked for nothing at all on the page for a healthy mouse except a permanent "Check my mouse now" button.
- `Settings.UsedBefore` tells a PC where the app ran before (keeps the wheel filter on as in 1.x) from a new one (off until found). The choice is written once so it does not change at the next start.
**Open**
- Not yet seen on a mouse with a really worn switch; thresholds may need tuning.

## 2026-12-12 — Mouse sends keys instead of buttons (for 1.1.1)
**Found**
- After installing 1.1.0, buttons 4 and 5 did nothing for a while, then worked without any change in this app. The press log had no presses from 16:36 to 16:45: the mouse was on a profile of its own app that sends keys, and a key always goes to the active window. A read-only watcher then showed real XBUTTON presses, and this app's Page Down marked as its own.
**Done**
- `MouseKeyWatch.cs`: raw keyboard input (a hidden message-only window, `RIDEV_INPUTSINK`). A Page Down / Page Up / Browser Back / Forward key from a keyboard device with the same `VID_&PID_` as a connected mouse means the mouse sent it itself. One notice per start and a note on the Mouse page, only when the helper is on and buttons 4 or 5 have a choice. Devices that typed letters are real keyboards (receivers shared by a keyboard and a mouse) and are never counted. Keys software sends (no device) are ignored, this app's own included.
**Open**
- A mouse app that sends its keys through a virtual keyboard driver instead of the mouse's own keyboard part is not noticed; the note under "Last button" still explains it.

## 2026-12-12 — Mouse buttons (for 1.1.0)
**Done**
- `ButtonMap.cs`: a choice for buttons 4 and 5, the middle button and a tilting wheel, keys you record yourself (F12 refused, keys other programs use are shown), and "Open my mouse's app" (Start menu shortcut of the connected mouse's maker, or one with "mouse" in its name).
- The button settings fold away unless a mouse reports 5 buttons (raw input, `RIDI_DEVICEINFO`) or a side button was pressed.
- The first press over a window that is not active clicks it once, then does the job: some windows ignore being brought forward.
**Found**
- Mouse apps can pass button presses on themselves; Windows marks those as made by software. Skipping every such press broke buttons 4 and 5, so only this app's own clicks (marked with `Hooks.Mark`) are skipped now.
- A mouse app can also turn a side button into a key inside the mouse (here: Page Down / Page Up from the mouse's own keyboard part). Windows then never sees the button, and a key always goes to the active window. That was why paging never reached the window under the pointer. Fix: set the button back to Forward / Backward in the mouse's app; the Mouse page now says so.
- The activity log records the first 40 presses after each start (button, window under the pointer, what happened), for cases like this. It stays on the PC: crash reports do not include the log.

## 2026-12-11 — Update check, release process, version 1.0.0
**Done**
- `src/Core/Updates.cs`: daily look at GitHub's latest published release, one notice per version (`updates.told`), download with SHA-256 check, then the normal installer. Feedback tested against the real form.
- GitHub Actions: build and test on every pull request; a tag `vX.Y.Z` makes a draft release. `docs/RELEASING.md` has the rules.
**Decided**
- The installer keeps asking before it closes the app: no silent updates. An update needs a checksum from GitHub, otherwise only the web page is offered.
- Versions are plain X.Y.Z (no "-dev"); the development copy is told apart by its folder.
**Open**
- The check finds nothing while the repository is private. Branch protection for `main` needs a public repository (or a paid plan). The installer is not signed.

## 2026-12-10 — About page, feedback, crash reports, check before going public
**Done**
- About tab under Settings & logs: developer, licence, privacy, trademarks, feedback, crash reports. The name left the sidebar.
- Feedback and crash reports go to a Google Form whose address is built in from `feedback-form.txt` (gitignored). GitHub issues were considered: posting them from the app needs either the user's own account or a key inside the app that anyone could take out.
- Installer asks which parts start switched on. Earlier users keep everything on (`app.defaults` marks who was asked).
**Found**
- On a new PC the Sogou guard would have deleted the contents of eight folders at first start. It now deletes nothing unless asked, and then uses the Recycle Bin.
- The device scan failed with "Call cancelled" around sleep and was not tried again; it now tries three times.
- A crash report blanked out the word "Windows" when the Windows account has that name: names are now taken out of error messages only.
- A FlowLayoutPanel got the scroll height wrong after texts re-wrapped (too long, then too short). `PageBuilder.FitScrolling` now sets it from the last control.
- The app asked for no display scaling, so at 125 % and more the text would have outgrown its place. It now uses Windows' GDI scaling.
**Open**
- Not tried: a screen scaled above 100 %, a trial install with the new tick-box page (the page was only drawn and looked at).

## 2026-12-10 — Installer, separate installed and development copies
**Done**
- `installer\`: per-user setup (folder, tick boxes for desktop and Start menu shortcuts and start with Windows, finish), update in place, uninstaller, entry in Windows' installed apps. Built by `build.bat` with the same `csc.exe`; the app's files are resources inside it. The app exits cleanly on a named event the installer sets.
- The exe in the source folder knows it is the development copy (`Paths.IsDevCopy`) and leaves the startup entry alone.
- Tested by `tests\SetupTests.cs` (temporary folder and test registry key) and by a full install, run and uninstall in a temporary folder.
**Decided**
- No administrator rights and no Program Files: the app keeps its settings beside itself, so the folder must be writable.
- The uninstaller deletes only files listed in `installed.txt`, and refuses a list entry outside the app's folder.
**Found**
- `csc /resource` needs the file and the resource name quoted separately when they contain spaces.

## 2026-12-08 — Storage module, phases 3 to 6
**Done**
- Phase 3: a plan for this PC. Recommendation from habits (Prefetch, running apps, battery), escalation to the owner's free-space target, comparison with the presets, two-dot target slider, capacity gauge and drive map.
- Phase 4: the plan as one ASCII PowerShell 5.1 script (Y/N per step, journal, transcript); dry run with `-WhatIf`; export.
- Phase 5: the owner changed the rule to "never delete a file while it is the only copy"; moves now delete the original after the copy is checked and the link works. Run from the app (brief, one UAC prompt, progress file, rescan) and undo from the run journal.
- Phase 6: `tests\AcceptanceTests.cs` runs the whole chain on a made-up PC (scan, rules, recommendation, script, dry run, real run, hand-written attack on a protected folder, undo) and checks each rule; `docs\ACCEPTANCE.md` maps every rule to its proof; README updated. 46 tests pass.
**Found**
- On the owner's PC the recommendation takes C: from 89.3 to about 101.7 GB free (about 14 GB across all drives); the 751 MB Recycle Bin is on D:.
- A DataGridView that fits its height after layout left a stale scroll extent; the parent now re-lays out after the fit.
**Open**
- The owner's own check on the real PC (docs\ACCEPTANCE.md, "What the tests cannot cover"): a run with administrator rights, a move, and its undo.

## 2026-12-07 — Camera controls, silent Sogou log, headset research
**Done**
- Sogou guard: attempts recorded silently; Report button groups them by source and day.
- Camera page: Focus / Image & exposure / Features tabs; UVC scan on every connect.
  UGREEN Camera 2K (0c45:636f) supports exposure -13..-1 (auto/manual), white balance 2800-6500 K (auto/manual), gain 0-100, brightness, contrast, saturation, hue, sharpness, gamma, backlight comp., anti-flicker (caps 0 but accepts writes), focus 0-1023. Not supported: iris, zoom, pan, tilt, roll, privacy, colour enable, exposure priority (range 0..0), metering mode (not in UVC).
- Found: a TrackBar takes mouse-wheel input, so scrolling the page changed settings. Sliders now pass the wheel to the page.
**Headset (HyperX Cloud Stinger Core Wireless, PS version, 0951:1713)**
- NGENUITY: only "HyperX NGENUITY (Legacy)" in the Microsoft Store (9P1TBXR6QDCX, HP Inc.). Reviews say the PS version is not supported; not installed.
- HeadsetControl has no entry for this model; its HyperX protocols use report IDs 0x06 / 0x21, which this device does not have.
- Vendor HID (MI_03): col02 page 0xFFC0 (input report 0x64, 4-bit value; 0x65 buttons); col03 page 0xFF00 with reports 0x90 / 0xC4 laid out like a chip register bridge (8, 8, 16, 8 bits), feature 0xFF returns `FF 01 00...`. No unsolicited reports seen in 8 s. Writing to the register bridge without documentation could change chip settings, so it was not tried.
- The 25 % low-battery beep comes from the headset firmware; no known command changes or silences it on any HyperX model (only the Cloud Alpha Wireless has a voice-prompt on/off).
- Listen test (120 s, headset switched off then on): col02 sent `64 03` at switch-off and `64 01` at switch-on (col01 sent `01 00 00 00 00` with the first). So report 0x64 = headset state, 3 = off, 1 = on. GET_REPORT / GET_FEATURE for 0x64 fail, so the current state cannot be asked for.
- Built: `src/Modules/Headset.cs` listens to that collection (read only) and logs to `logs\headset.log`; Devices > Headset tab shows on/off and has note buttons for light colour and charging.
- Charging cable plugged in and removed with the headset on: no message from the dongle. Charging is not reported.
**Open**
- Match headset.log against the owner's notes over a few days: do other 0x64 values mark battery bands or charging? If yes, add a battery display and a 10 % warning sound.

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
