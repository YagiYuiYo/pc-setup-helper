# Changelog

All notable changes are recorded here. Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [1.3.0] - 2026-12-29
Colours for the lights in your PC tower.
### Added
- **Lighting:** a new page for the lights in the PC tower. It lists the light controllers it finds, their driver and the maker's official software, which it can install after you say yes. On ASUS motherboards with Armoury Crate it also sets the lights: on or off, one colour, a colour cycle, a pattern that moves between your own colours, or a moving rainbow, with speed and brightness, for all lights together or for each group. It starts switched off; when you switch it off again or close the app, ASUS gets the lights back.
- **Colours for apps** (Lighting page): choose a look for an app, and the lights show it while that app is in front. Afterwards your normal colours come back.
### Fixed
- Rows that appear on a page only when they are needed could end up in the wrong place.

## [1.2.2] - 2026-12-23
Scrolling over tables, and tables you can see in full.
### Changed
- **The mouse wheel always scrolls the page,** also with the pointer over a table or list. It used to stop at every table.
- A table that is too long or too wide shows a bar at its side or bottom, to drag with the mouse. Tables that fit have no bars.
- Columns are as wide as their longest text, so nothing is cut off with "...". In Storage, the folder or file path is now the last column, so sizes and dates stay in view.
### Fixed
- The tables on the Storage plan page cut off the "Why" column.
- Turning the wheel over an option you had just clicked in the Storage plan could change it.

## [1.2.1] - 2026-12-21
A stronger fix for a worn mouse wheel.
### Changed
- **Wheel filter:** hides much more of what a worn wheel does: up to three wrong steps in a row, and a flick that starts the wrong way after a short pause. Steps of a real change of direction are held back for a moment and then sent on, instead of being dropped. The "ms" box is gone, as it made no difference.
- The mouse check also counts two or three wrong wheel steps in a row, so its number is closer to what the wheel really does.

## [1.2.0] - 2026-12-12
A check for a worn mouse wheel or button, with fixes.
### Added
- **Mouse malfunction compensation:** the app checks the mouse quietly while you use it, after installing and whenever another mouse is plugged in. It recognises a wheel that jumps one step the wrong way, a click that counts as two, and a held button that lets go by itself, and names the likely cause. The section on the Mouse page appears only when a problem is found, with a fix to turn on: the wheel filter or the new click debounce. Nothing changes until you turn a fix on.
- **Check my mouse now** on the Mouse page: an 8-second check (scroll, then click a box 10 times) at any time.
### Changed
- The wheel filter is now one of the fixes. On a new PC it starts off until the check finds a jumping wheel; where the app was used before, it stays as it was.

## [1.1.1] - 2026-12-12
Mouse buttons you choose yourself, and a warning when the mouse's own app has taken them. Includes everything in 1.1.0, which was not published.
### Added
- The Mouse page notices when the mouse itself sends Page Down, Page Up, Back or Forward as a key, which happens when its own app (or one of its profiles) has set a side button to a key. Windows then never sees the button, so the button choices cannot work. You get one notice and a note on the Mouse page saying how to set it back.

## [1.1.0] - 2026-12-12
Mouse buttons you choose yourself.
### Added
- **Mouse buttons:** choose what buttons 4 and 5, the middle button and a tilting wheel do: Page Down / Up, copy and paste, media and volume, switching windows, tabs, a double click, keys you choose yourself, or off. Buttons 4 and 5 keep Page Down / Page Up until you change them.
- **Open my mouse's app** on the Mouse page starts the official app of the connected mouse, or offers to install it.
### Changed
- The button settings fold away when the mouse has no side buttons, and can be hidden or shown by choice.
- A side button now wakes up the window under the pointer with a click, for windows that ignored it before. It can be switched off.
- Button choices also work with mice whose own app passes the buttons on to Windows. If the mouse's app has turned a button into a key, the Mouse page says how to hand it back.
- The activity log records the first 40 side-button presses after each start, to help find problems. It stays on the PC.
### Fixed
- The wheel filter no longer touches touchpads or free-spinning wheels, where it could swallow a quick change of direction.

## [1.0.0] - 2026-12-11
The first published version.
### Added
- **Updates:** the app looks for a newer version on GitHub once a day and tells you once per version. "Download and install" on the About page fetches the installer, checks it and starts it; nothing is installed without you. The daily check can be switched off.
- **About** page (Settings & logs > About): developer, licence, privacy, other companies' names, feedback and crash reports. The developer's name moved there from the sidebar.
- **Send feedback** from the About page. Contact details are optional.
- **Crash reports:** if something goes wrong, a window shows the exact report and asks before sending it; "Always send" is a tick box and a switch on the About page. File paths, the Windows user name and the PC's name are taken out. Reports are also kept in `logs\crashes.log`.
- The installer asks which parts should be switched on. On a new PC only Devices, which just looks, is ticked; if you already use the app, nothing changes.
- The activity log starts afresh when it passes 5 MB (the earlier one is kept as `app.old.log`).
### Changed
- **Sogou guard never deletes files by itself any more.** Folders that already hold an add-on are left alone until you press "Clear and lock...", which asks first and uses the Recycle Bin. New "Remove all locks" button; uninstalling the app removes the locks too.
- **Input language** asks before it changes anything, says exactly what will change, and no longer removes Spanish.
- Texts no longer describe one particular PC, mouse or webcam.
- The app no longer looks for and closes the stand-alone helper scripts it replaced.
### Fixed
- With Windows display scaling above 100 % (most laptops), text would not have fitted its place; Windows now scales the whole window. The window also fits small screens.
- The buttons in the hotkey dialogs sat on the window's edge, and Escape did not close them.
- The Overview said storage was "Not scanned yet" after a restart, although a scan was saved.
- The device scan gave up if the PC went to sleep during it; it now tries again, and the Overview says when it is still looking or has failed.
- The "Official app" column on the Devices page and the last columns on App hotkeys were cut off.
- An error while starting winget could close the app.
- Pages could be scrolled past their end into an empty area.
- The camera page said "Camera not found" when the camera helper was only switched off.

### Added earlier
- **Devices** module: full peripheral inventory at start-up (USB, Bluetooth, monitors) with vendor, driver and status; live plug / unplug tracking with notices and `logs\devices.log`.
- Driver updates from Windows Update (check in-app; install after the user approves, with Windows' administrator prompt). Script: `scripts\install-driver-updates.ps1`.
- Official vendor apps (Logitech, Razer, Corsair, SteelSeries, ASUS, Elgato, Jabra) installed through winget from the publisher's official package after one click of consent. Log: `logs\installs.log`.
### Changed
- Renamed to **PC Setup Helper**, developed by Katherina X. Kexin. The old startup entry and process name are migrated automatically.
- Licence: GPL-3.0.
### Fixed
- "&" in page names (e.g. "Keyboard & hotkeys") showed as an underline.
- Start-with-Windows was dropped when migrating from the old app name; it is now carried over.

- **Keyboard** now has second-level tabs: Keyboard map, Windows hotkeys, App hotkeys, Live check.
  - Windows hotkeys: searchable, read-only list of Windows' own hotkeys by category (for learning).
  - App hotkeys: hotkeys of apps found on this PC (WeChat, AMD Software, Chrome...), this app's own, and your entries; add, change, delete; clashes flagged; "Fix a clash" lets you pick which app(s) to change and, after you confirm, opens their hotkey settings with the steps.
  - Live check: tests 300 common combinations to show which are held right now, and suggests free Ctrl + Alt combinations.
  - The camera hotkeys can now be changed in the app.
- Keyboard map: every key label fits on one line (font shrinks to fit), the full numpad is visible, and F12 no longer carries a "Chrome" label.
- The start-with-Windows entry follows the app if its folder moves.
- **Camera** (was "Camera focus") now has second-level tabs:
  - Focus: as before, plus a lens-position slider (moving it sets focus by hand and locks it).
  - Image & exposure: every control the camera allows, at its full range: exposure (shutter time, 1/8192 s to 1/2 s on the UGREEN 2K), gain (ISO), brightness, backlight compensation, anti-flicker, white balance, saturation, hue, contrast, gamma, sharpness. Auto/manual where the camera supports it, Default per control, Reset all. "Keep these settings" re-applies them after sleep, re-plugging or another app's change - the fix for exposure the camera gets wrong.
  - Features: the camera is scanned each time it connects (and on "Scan again"); lists what is supported (range, default, mode, current value) and what is not, with the reason (e.g. aperture: fixed lens; metering mode: not in the UVC standard).
  - Sliders ignore the mouse wheel, so scrolling the page never changes a camera setting.
- **Devices** now has tabs: Devices (as before) and **Headset** for the HyperX Cloud Stinger Core Wireless (PS version). It shows whether the headset is on or off (the USB dongle reports each change; the app only listens and never sends anything), explains the battery light and that the 25 % beep is in the headset's firmware, and logs every headset message to `logs\headset.log`. Buttons add notes (light colour, charging cable) to the same log, to find out whether the headset also reports battery bands.
- Sogou guard records install attempts silently (no pop-up per attempt). A new **Report** button groups the log by source (program and update task) and by day; "Open attempt log" moved next to it.
- **Storage** module, phase 1 (look only, changes nothing): scans every fixed drive and shows a drive map by physical disk, space by file type, the largest folders and files (OneDrive cloud-only content counted apart, links not followed so nothing is counted twice, long and non-English paths handled), installed programs with their real folder size, Store apps, Steam and Epic games, and the space Windows keeps for itself (page file, hibernation, sleep states, user folders). "Administrator details" runs a read-only script after one administrator prompt to add program last-run dates, disk wear, shadow copies and component-store size. The scan is kept in `data\storage-scan.json` and never sent anywhere.
- Tables keep every column header in view in a narrow window; long paths end in "..." and show in full on hover.
- **Storage** phase 2 (still look only): a new **Suggestions** tab.
  - Cleanup rules live in `rules\storage-rules.json` (path, how to detect, risk, plain-language reason, options, and which option Minimal / Balanced / Aggressive picks). Seeded with temp files, crash dumps, Windows Update downloads, Recycle Bin, Windows.old, iTunes iPhone temporary files, Armoury Crate logs (with an option to block RF_RSSITool.log), Chrome's on-device AI model (plus the chrome://flags step), Chrome / Edge / new Teams caches, old installers, Windows Search index, old Store app versions in WindowsApps, component store, hibernation, page file, reserved storage, and app data that can move off the system drive (conda, Gradle / Android, WeChat / QQ / WeCom files, game saves and mods, iPhone backups).
  - Other apps' runtime data (Claude's folders, including `vm_bundles`) is protected and never suggested; folders that are already links are skipped; WindowsApps is only touched for older versions of apps that are still registered, and not at all if the registered list cannot be read.
  - Space by category per drive (Windows, page & hibernation, programs, games, app data, junk, personal, installers, other), matched to the used space Windows reports.
  - A suggested role per drive from its type, size and age, or the preset "C: Windows, D: apps, E: games, F: everything else, G: research". Old or failing disks get a warning and a "keep a second copy" step.
  - Also flags recently played games on a hard disk, games installed twice, and (with administrator details) programs Windows has no record of running.
  - Shows how much each preset would free per drive, why each item is suggested, what each option does and whether it can be undone, and the steps to do by hand.
- "Administrator details" also measures folders a normal user cannot read (search index, crash dumps) and lists WindowsApps folders and registered app packages. Still read only.
- **Storage** phase 3 (still look only): the Suggestions tab is now **Plan**.
  - "Scan and plan" scans (or re-checks a recent scan), then works out what Minimal, Balanced and Aggressive would free on this PC and compares them with a **recommendation for this PC**: free space on the system drive after each, whether your target is reached, how much moves to other drives, how many changes, how many cannot be undone, and the steps by hand.
  - The recommendation follows how you use the PC: caches of apps you used in the last week are kept, the Recycle Bin is kept if you deleted something in the last two weeks, Windows.old stays for ten days after an upgrade, laptops keep full hibernation, data in use moves to a fast drive and rarely opened data to the archive drive, and programs are never uninstalled for you. Only if the system drive would still be below your target does it go further, one step at a time (changes that can be undone first, then lower risk), and it says which options were raised for the target.
  - Free-space target for the system drive (default 35-40 GB), set with a two-dot slider from 0 to the size of the drive, a capacity bar now and after the plan by category with the target band dashed, a drive map with a category bar per drive, and usage by type.
  - Every option can be changed in the tables; your changes and target are kept in `data\storage-plan.json` between scans, with "Undo my changes".
  - App data that can move now offers two places: a fast drive for data in use and the archive drive for data rarely opened.
- **Storage** phase 4: the plan becomes a script (the app itself still changes nothing).
  - "Carry out the plan" on the Plan tab: **Dry run** runs the script with -WhatIf, without administrator rights; it measures and lists what each step would do and changes nothing. **Export script** saves it as `data\storage-plan.ps1` and shows the command to run it yourself as administrator.
  - The script asks Y/N before every step and asks you to close apps that use the files; it logs everything to `logs\` and keeps undo information (`storage-journal-*.jsonl`).
  - Safety checks run again inside the script: protected folders are refused, old Store app versions are removed only if a newer version is installed (and nothing is touched if the installed list cannot be read), and ownership is taken with SIDs so it works on any Windows language.
  - Moving app data: copy, check file count and size, link the old place to the copy, and roll back if the link fails (phase 5 changes what happens to the original, see below).
  - The same item on several drives is now named with its drive (e.g. "Recycle Bin on D:").
- **Storage** phase 5: run the plan from the app, and undo a run.
  - New rule: a file is never deleted while it is the only copy. When app data moves, the original is deleted only after the copy has been checked (file count and size) and the link back works; anything that cannot be deleted is listed at the end.
  - **Run the plan** becomes available once a dry run matches the current plan. It first shows a brief (steps, space freed, how many cannot be undone, apps to save your work in), then Windows asks once for administrator permission, then a PowerShell window asks Y/N before each step. The page shows which step is running, shows the run's log when it ends, and scans the drives again.
  - **Undo a run**: pick a run from its journal; a dry run of the undo comes first. Moved folders are copied back, checked, and only then is the moved copy deleted; hibernation, page file, Windows Search, reserved storage and blocked files go back to their earlier settings. Deleted files cannot be brought back, and the undo says so.
  - Disabled buttons now look plainly unavailable.
- **Storage** phase 6: an end-to-end acceptance test on a made-up PC checks each storage rule (dry run changes nothing, protected folders are never touched, nothing is deleted while it is the only copy, the plan frees what it says, undo brings moved data back exactly, no network calls). `docs\ACCEPTANCE.md` lists each rule with its proof and a short check to do once on the real PC. README now covers Devices and Storage, the tests, and the files the app keeps.
- **Installer**: `build.bat` now also makes `PC Setup Helper Setup.exe`. Choose a folder (D: is suggested when there is one) and tick what you want: desktop shortcut, Start menu shortcut, start with Windows. No administrator permission needed. Running it again updates the app and keeps settings and logs; the app is listed in Windows' installed apps, and uninstalling asks before deleting settings and logs.
- The copy built in the source folder is now marked "(development copy)" and keeps apart from the installed one: it never changes the start-with-Windows entry, has its own settings, and says so if another copy is already running. The "+ Your next module" page shows only there.
- The app no longer turns on "Start with Windows" by itself at first run; it is a tick box in the installer and a switch in Settings & logs.

## [0.1.0] - 2026-12-07
First build of the personal edition, replacing three separate helper scripts.
### Added
- **Camera focus** module: Ctrl+Alt+F refocus (lens nudge, autofocus restart, optional lock), Ctrl+Alt+L lock/unlock, lock re-applied after sleep or re-plug. Connects to the camera only for the instant it reads or writes, so video apps are never blocked.
- **Mouse** module: side buttons 4/5 page through the window under the cursor (bring-to-front optional, hold to repeat, normal Back/Forward in full-screen games); wheel filter that drops single reverse ticks within 80 ms (fixes a worn wheel sensor: 31 of 194 ticks measured); Windows pointer settings with one-click recommended values.
- **Keyboard & hotkeys** module: Scroll Lock = mute, Pause = play/pause, Menu tap = next track, Menu + PgUp/PgDn = volume (+/-2, repeat every 100 ms), Insert disabled (Shift+Ins / Ctrl+Ins kept); interactive keyboard that lights up pressed keys and outlines hotkey completions; full hotkey list.
- **Input language** module: English + Sogou with Ctrl+Shift, re-apply and undo.
- **Sogou guard** module: eight locked install folders, folder/process/installed-program watch, attempt log.
- **Template** module and module SDK for future features.
- Single tray icon, Overview page, Settings & logs page, start with Windows, one-click `build.bat`.
### Removed
- Stand-alone helpers (UGREEN Focus Helper, Input Helper, Side Button Helper) and their startup entries: closed automatically on first start.
