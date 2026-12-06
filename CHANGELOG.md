# Changelog

All notable changes are recorded here. Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased] - 0.2.0
### Added
- **Devices** module: full peripheral inventory at start-up (USB, Bluetooth, monitors) with vendor, driver and status; live plug / unplug tracking with notices and `logs\devices.log`.
- Driver updates from Windows Update (check in-app; install after the user approves, with Windows' administrator prompt). Script: `scripts\install-driver-updates.ps1`.
- Official vendor apps (Logitech, Razer, Corsair, SteelSeries, ASUS, Elgato, Jabra) installed through winget from the publisher's official package after one click of consent. Log: `logs\installs.log`.
### Changed
- Renamed to **PC Setup Helper**, developed by Katherina X. Kexin. The old startup entry and process name are migrated automatically.
- Licence: GPL-3.0.
### Fixed
- "&" in page names (e.g. "Keyboard & hotkeys") showed as an underline.
- Start-with-Windows was dropped when migrating from the old app name; it is now carried over.

### Planned
- Permission ledger, safe cleaner (see docs/ROADMAP.md); log rotation for `logs/app.log`.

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
