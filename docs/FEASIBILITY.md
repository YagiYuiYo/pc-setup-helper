# Feasibility: a universal edition for all Windows PC users

**Goal:** after installation, read all peripherals, find the right drivers and setup programs and apply them; manage, set up and clean the PC; stop software being installed or settings being changed without the user's permission.

**Verdict:** feasible as a phased product, with one reframing. "Find and apply the setup program for every device automatically" is not achievable universally (vendor tools and device protocols are closed, and silent installs without consent would make this product the thing it fights). The achievable version is **detect → explain → recommend the official source → install only on the user's yes**.

## Capability by capability

| # | Capability | Feasible? | How | Limits / risks |
|---|---|---|---|---|
| 1 | Read all peripherals | **Yes** | Windows Plug and Play / SetupAPI, USB VID:PID, Bluetooth, monitors (EDID), audio endpoints; public ID databases (usb.ids, pci.ids) for vendor names | Generic chips (e.g. PixArt mice sold under many brands) name the chip maker, not the brand; the brand app must be matched by other clues (installed software, device strings) |
| 2 | Driver status and updates | **Yes, partly** | Windows Update Agent API lists and installs driver updates Microsoft publishes for the device; report missing/problem devices | Only drivers on Windows Update; vendor-only drivers are recommended with a link, not scraped or repackaged; installs need administrator approval |
| 3 | Official setup programs (G HUB, Synapse, iCUE…) | **Partly** | Curated catalogue: vendor ID → official app → install through **winget** (Microsoft's package manager; official, signed manifests) after the user approves | The catalogue needs maintenance; obscure brands fall back to "search the official site"; configuring proprietary features (DPI, RGB, macros) stays inside the vendor's app |
| 4 | Universal device controls | **Yes, for standard classes** | Webcams (UVC controls: focus, exposure), mouse/keyboard remapping (input hooks), pointer and wheel settings, audio devices, monitor brightness (DDC/CI), power plans — all proven in v0.1 | Non-standard features need vendor protocols; input hooks must be fast and transparent |
| 5 | Cleaning | **Yes** | Temp and cache folders, Windows component cleanup, leftovers of uninstalled programs, startup clutter, browser-hijack repair | Must be conservative, previewed and undoable; never delete user documents |
| 6 | Stop unwanted installs and changes | **Detect + undo: yes. Hard block: limited** | Watch Run keys, services, scheduled tasks, shell extensions, installed-program list, browser settings, known bundler processes; snapshot and one-click undo; lock install folders (proven in v0.1); switch on Microsoft Defender's built-in PUA protection | True prevention of every install needs an elevated service plus Windows policies (AppLocker/WDAC exist only on Pro/Enterprise) or a kernel driver (EV certificate, Microsoft attestation, high risk — rejected, see ADR-0002) |
| 7 | Distribute to the public | **Yes, with costs** | Signed installer (MSIX or WiX), auto-update, Microsoft Store and GitHub Releases | Code-signing certificate needed (unsigned apps get SmartScreen warnings, and keyboard hooks look like keyloggers to antivirus); privacy policy; support load |

## What changes from the personal edition

| Personal edition (v0.1) | Universal edition |
|---|---|
| .NET Framework 4.8, WinForms, built by `csc.exe` | .NET 8, WPF (or WinUI 3), proper solution with tests |
| One user process | User app + small elevated Windows service (driver installs, cleaning, guard) talking over a local named pipe |
| Hard-coded for this PC's devices | Device catalogue + rules engine; modules switch on only when matching hardware is present |
| settings.ini, text logs | JSON settings, structured JSON-lines logs with rotation, SQLite for the permission ledger |
| Personal build | Signed releases, auto-update, crash reports (opt-in) |

## Main risks
1. **Trust:** a tool with system-wide hooks and an elevated service must be open about everything it does → open source, signed, no network calls by default.
2. **Antivirus false positives** from input hooks → code signing, submit builds to Microsoft for reputation, keep hooks minimal.
3. **Catalogue upkeep** for vendor apps → start with the top vendors (Logitech, Razer, Corsair, SteelSeries, ASUS, HP, Dell, Lenovo) and accept community pull requests.
4. **Scope creep** → strict phases (ROADMAP).
