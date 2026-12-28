# Roadmap and development process

## Process
Each phase ends with a review and the owner's go-ahead before the next starts.

| Phase | Output | Exit criteria |
|---|---|---|
| 0. Discovery | Feasibility study (done), this roadmap | Owner approves scope and decisions D-1…D-4 |
| 1. Requirements | `docs/PRD.md`: users, use cases, must/should/could list, non-goals, privacy rules | Approved PRD |
| 2. Architecture | ADRs for app + service split, IPC, data store, module SDK, update channel | ADRs accepted |
| 3. MVP (v0.2–v0.5) | Device inventory page; v0.1 modules ported to .NET 8; permission ledger (detect + undo); Defender PUA switch | Runs on Win10 22H2 and Win11 test VMs; unit tests for filters, remaps, ledger |
| 4. Alpha (v0.6–v0.9) | Driver status (Windows Update), official-app catalogue (top vendors via winget), safe cleaner with preview/undo, installer | Owner + 5 testers use it for 2 weeks, no data loss, no unwanted change |
| 5. Beta → 1.0 | Code signing, auto-update, privacy policy, docs site, Microsoft Store listing | Zero open critical bugs; antivirus scans clean |

## Next versions (2026-12-12)
| Version | Contents | State |
|---|---|---|
| 1.2.0 | Mouse malfunction compensation: background check for a worn wheel or button, fixes (wheel filter, click debounce), "Check my mouse now" | Published 2026-12-12 |
| 1.2.1 | A stronger wheel filter for a worn wheel | Published 2026-12-21 |
| 1.2.2 | The wheel scrolls the page over tables; bars for tables that do not fit | Published 2026-12-23 |
| not set | Lighting: finds the light controllers and their software, sets the lights of ASUS motherboards, colours for apps | Part 1 merged; part 2 (colours for apps) built, being tried by the owner |
| not set | Simplified Chinese for the whole app | Planned; own branch when started |
| not set | Laptop support: built-in parts, battery, touchpads, laptop keyboard | Waiting for a test on a real laptop (pull request #2) |

A version number is given only when the work is ready to release.

## Engineering practice
- **GitHub flow:** `main` always builds; work on short branches; pull request + review + green CI before merge.
- **CI (GitHub Actions):** build, unit tests, static analysis on every push; signed release build on tags.
- **Versioning:** Semantic Versioning; every release has a CHANGELOG entry.
- **Issues:** templates for bug / device request / feature; labels per module.
- **Security:** `SECURITY.md` with a private reporting address; dependency updates via Dependabot.
- **Testing:** unit tests (logic such as the wheel filter and remaps), integration tests on clean VMs, a small hardware shelf of common devices, manual test plan per release.
- **Logs:** CHANGELOG (user-facing), DEVLOG (dated engineering notes), ADRs (decisions with reasons).

## Decisions (2026-12-07)
- **D-1 Licence:** GPL-3.0 (open source; derivatives must stay open).
- **D-2 Name:** PC Setup Helper — developed by Katherina X. Kexin.
- **D-3 Repository:** private until beta; preparing to go public (2026-12-10).
- **D-4 Platform:** Windows first.

## Storage module (personal edition, 2026-12-08)
Done in six phases (ADR-0003): scan, rules and suggestions, plan for a free-space target, script with dry run, run and undo from the app, acceptance. Rules and their proof: [ACCEPTANCE.md](ACCEPTANCE.md). Open: the owner's one-time check on the real PC.

## Requirement added 2026-12-07 (owner)
Detect all peripherals right after installation and keep tracking plug / unplug. For each device, get its driver and official software **from the official source** and install it inside the app after the user gives permission — never send the user off to download things themselves.
→ v0.2 "Devices" module: live inventory, plug/unplug tracking, driver updates through Windows Update, official vendor apps through winget (official, signed packages), one-click install with consent.
