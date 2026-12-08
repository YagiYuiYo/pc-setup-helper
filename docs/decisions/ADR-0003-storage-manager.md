# ADR-0003: Storage Manager - scan unelevated, change through a generated script

**Status:** accepted (2026-12-07); all six phases done (2026-12-08), acceptance in [docs/ACCEPTANCE.md](../ACCEPTANCE.md) · **Context:** the owner wants a disk cleaner and storage planner for any Windows 10/11 PC: scan every drive, explain where space goes, recommend a role per drive, and carry out a chosen plan safely (moves, junctions, page file, hibernation, component store).

## Decision
1. **Same stack as the app.** C# 5 / .NET Framework 4.8 / WinForms, built by `build.bat` with Windows' own `csc.exe`; no packages. Code in `src/Storage/`, page in `src/Modules/StorageModule.cs`. JSON through `System.Web.Extensions` (part of .NET Framework).
2. **Scanning needs no administrator rights.** A native walker (`FindFirstFileExW`, basic info level, large fetch, `\\?\` prefix) totals folders to a set depth (system drive deeper), records denied paths, large files and extension totals per drive. Mount points and symbolic links are recorded as links and not followed; cloud placeholder folders are entered, and files that are not on the disk (recall-on-access, recall-on-open, offline) are counted as cloud bytes without opening them.
3. **"Administrator details" is a separate, read-only, elevated step.** Prefetch dates, shadow-copy storage, `DISM /AnalyzeComponentStore`, reserved-storage state and disk reliability counters need administrator rights. A script in `scripts/` collects them into `data\storage-admin.json` after one UAC prompt. Without it those fields show "needs administrator".
4. **Changes run as a generated PowerShell 5.1 script** (later phases). The plan is rendered as an ASCII-only `.ps1` with `#Requires -RunAsAdministrator`, transcript, safety checks and an undo journal. *Run* starts it with one UAC prompt (the same model as driver updates) and follows its progress file; *Dry run* is the same script with `-WhatIf`; *Export* saves it. Undo is a second script generated from the journal. The app process itself stays unelevated.
5. **Rules are data.** `rules/storage-rules.json` (path pattern, detection, reclaim estimate, risk, explanation, actions). Other apps' runtime data (e.g. Claude's `vm_bundles`) is on a protected list and never acted on.
6. **Safety.** Never uninstall (manual step only), never delete without confirmation, no network calls. Moves are copy -> verify byte totals -> delete. Junction moves rename the source to `.__old`, create the junction, delete the old copy only after the junction works, and roll back on failure. Ownership of orphaned `WindowsApps` folders uses SIDs (`icacls /setowner *S-1-5-32-544`), not localised group names and no `takeown /D` prompt; skipped entirely if the registered-package list is empty. Irreversible actions (`/ResetBase`) are marked as such.
7. **Tests** are a small console runner (`tests\run-tests.bat`) compiled with the same `csc.exe`: unit tests against anonymised, made-up fixtures and integration tests in temporary folders. Real scan output stays in `data\` (gitignored) because it contains user paths and app lists.

## Amendment (2026-12-08, phase 4)
Following the owner's rule for file moves (copy, verify, rename, never delete), a junction move keeps the original as `<name>.__old` and the script never deletes it; the run summary lists each kept original for the owner to delete once the app works. The space it frees is counted in the plan but only comes free after that. The dry run and export are phase 4; running the script from the app (one UAC prompt, progress file) and the undo script are phase 5.

## Amendment (2026-12-08, phase 5)
The owner changed the rule to "never delete a file that exists in only one copy". A junction move now deletes the `.__old` original once the copy has been verified (file count and bytes) and the link works, so the space comes free in the same run; it is never deleted while it is the only copy. Undo copies the data back from the moved place, checks it, and only then removes the moved copy.

## Phases
1. Scanner + inventory (read only) and the test runner. 2. Classifier, rule catalogue, recommender. 3. Planner UI (gauge, drive map, action tables, presets, manual steps). 4. Script export + dry run. 5. Executor (precheck, elevated run, progress, undo). 6. README and acceptance against the fixture.

## Consequences
- One code path for running and exporting, so the snapshot test covers what actually runs.
- Some facts appear only after the administrator step; the UI says so instead of guessing.
- On a system drive, folder totals can exceed used space because WinSxS and System32 share hard-linked files; the page says so.
