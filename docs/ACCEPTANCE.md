# Storage module - acceptance

Phase 6 of [ADR-0003](decisions/ADR-0003-storage-manager.md). Each rule from the owner's storage brief, and what proves it.
Automated checks run with `tests\run-tests.bat` on made-up data in a temporary folder; they never touch real files or real drives.

## Rules and their proof

| Rule | Proved by |
|---|---|
| Scanning changes nothing and needs no administrator rights | The scan is read only by design (ADR-0003 §2); `WalkerTests` (links are never followed, denied folders are recorded, cloud-only files are not opened) |
| A dry run changes nothing | `AcceptanceTests.TestAcceptanceWholeChain`: a fingerprint (size and MD5) of every file on the made-up PC is the same before and after `-WhatIf`; also `ScriptTests.TestDryRunChangesNothing` |
| Nothing is deleted while it is the only copy; the original goes only after the copy is checked | `TestAcceptanceWholeChain`: after a move every file is at the destination with the same bytes, the old place is a link, and only then is the original gone; `ScriptTests.TestRealRunCleansMovesAndUndoes` |
| Never delete without explicit confirmation | Every step goes through `Confirm-Step` (Y/N); the app shows a brief and needs a Yes, and "Run" is only offered after a dry run that matches the plan (checked on screen, see below) |
| Never uninstall software | No rule action uninstalls; unused programs are only listed as a step by hand (`ClassifierTests.TestSuggestionsGamesProgramsAndBackups`, `TestAcceptanceWholeChain`) |
| Other apps' runtime data (Claude's folders, `vm_bundles`) is protected | `TestAcceptanceWholeChain`: nothing is suggested inside Claude's folders, they are byte for byte the same after the run and the undo, and a hand-written script step aimed at `vm_bundles` is refused by the script itself; `ClassifierTests.TestProtectedAndLinkedFoldersAreSkipped` |
| WindowsApps: never the current version; nothing at all if the registered list is empty | `ClassifierTests.TestWindowsAppsOrphans`, `TestWindowsAppsRuleSkipsWhenRegisteredListEmpty`; the script checks again at run time |
| Works on a Chinese Windows (no localised group names) | Ownership uses SIDs (`*S-1-5-32-544`), never `takeown` (`ScriptTests.TestScriptContentAndSafety`); non-ASCII paths are stored as Base64 in an ASCII script and moved correctly (`TestAcceptanceWholeChain` uses Chinese file names) |
| No network calls | `AcceptanceTests.TestStorageEngineMakesNoNetworkCalls` (no network API in the storage code) and `TestAcceptanceWholeChain` (no web command in the generated script) |
| The plan frees what it says | `TestAcceptanceWholeChain`: bytes freed in the profile equal the plan's estimate |
| Changes can be undone where possible, and the undo says what cannot | `TestAcceptanceWholeChain`: undo dry run changes nothing, the real undo brings every moved file back byte for byte and deletes the moved copy only after that, and deleted files are listed as not recoverable |
| Real scan data is never committed | `data\` and `logs\` are gitignored; fixtures are made up (`tests\fixtures\README.md`) |

## What the tests cannot cover

They run without administrator rights and on made-up folders, so these need one check by the owner on the real PC:

1. **Plan tab:** Scan and plan, then **Dry run**. Read the output: every step says WOULD, and nothing outside the plan is named.
2. **Run with a "No":** Run the plan..., read the brief, say Yes, accept the administrator prompt. In the PowerShell window answer **N** to the first step and Y to a small, safe step (for example a cache). Check the page shows the step in progress and, at the end, the run's log.
3. **Move:** if the plan moves a folder, open the app that uses it afterwards and check its files are there. The old place is now a link (Explorer shows a shortcut arrow).
4. **Undo:** in **Undo a run**, pick that run, **Dry run undo**, then **Undo this run...**. The moved folder is back in its old place and the copy on the other drive is gone.
5. **Logs:** `logs\storage-run-*.log`, `storage-journal-*.jsonl` and `storage-undone-*.jsonl` are there and readable.

Result of the owner's check: *(to be filled in)*
