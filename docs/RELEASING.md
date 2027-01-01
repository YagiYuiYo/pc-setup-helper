# Versions, branches and releases

`main` is always in a state that could be released. Nobody works on it directly. What users run is only ever a **published release**, never a branch, so work in progress cannot break an installed copy.

## Version numbers
[Semantic Versioning](https://semver.org/), in `src/Core/AppInfo.cs` and as the tag `vX.Y.Z`:

| Number | Goes up when | Example |
|---|---|---|
| Z (patch) | something is fixed | 1.0.0 → 1.0.1 |
| Y (minor) | something is added | 1.0.1 → 1.1.0 |
| X (major) | something users rely on is removed or works differently | 1.1.0 → 2.0.0 |

A published version is never changed or reused. A mistake is fixed by the next patch.

## Every change
1. Branch from an up-to-date `main`: `git switch main`, `git pull`, then `git switch -c fix/short-name`.
   Names: `feature/...` (new), `fix/...` (repair), `docs/...` (text only), `release/X.Y.Z` (only to release changes that are already merged).
2. Change, build, test, look at the pages. Add a line under "Unreleased" in `CHANGELOG.md`.
3. Push the branch and open a pull request. GitHub builds it and runs the tests (`.github/workflows/ci.yml`).
4. Merge when the owner has tried it and the check is green, then delete the branch. If it is released straight away, the version number goes into the same pull request (below).

The development copy in the source folder has its own settings and says "(development copy)". The installed copy is not touched by any of this.

## Publishing a version
One yes from the owner covers all of these steps. Stop only if a check fails.
1. As the last commit of the change's own pull request: set `Version` in `src/Core/AppInfo.cs`, rename "Unreleased" in `CHANGELOG.md` to `[X.Y.Z] - date`, start a new empty "Unreleased", and mark the version as published in `docs/ROADMAP.md`. Merge when the check is green. Changes that were merged earlier are released the same way from a branch `release/X.Y.Z`.
2. Tag the merged commit: `git switch main`, `git pull`, `git tag -a vX.Y.Z -m "PC Setup Helper X.Y.Z"`, `git push origin vX.Y.Z`.
3. GitHub checks that tag, version and changelog agree, tests, builds the installer and prepares a **draft release** (`.github/workflows/release.yml`). It needs the repository secret `FEEDBACK_FORM` ([FEEDBACK-SETUP.md](FEEDBACK-SETUP.md)).
4. Check the draft: the installer's SHA-256 equals the listed checksum, the app inside has the right version, its files equal the source. The check on `main` must be green too.
5. Press **Publish release**. From then on the app offers it to users. Download it once from the public page and compare the checksum.
6. Update the owner's installed copy with that installer: exit the running copy, back up `data\settings.ini`, install, carry over settings that were set up in the development copy for the new part, start it, check version, settings and log, and open the pages that changed.

## How users get it
Once a day the app asks GitHub for the latest published release (Settings & logs > About > Updates). For a newer version it shows one notice, once. "Download and install" fetches the installer, compares it with the SHA-256 checksum GitHub lists, and starts it. The installer asks before it closes the app, and keeps settings and logs. Drafts and pre-releases are never offered. This works only while the repository is public.

## If a release turns out bad
1. Edit the release on GitHub and tick "Set as a pre-release": the app stops offering it at once.
2. Branch `fix/...` from `main`, repair, and publish the next patch version. Installed copies are offered that one.
3. Anyone stuck can run an older installer from the releases page: it goes over the newer one and keeps the settings.
