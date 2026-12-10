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
   Names: `feature/...` (new), `fix/...` (repair), `docs/...` (text only), `release/X.Y.Z`.
2. Change, build, test, look at the pages. Add a line under "Unreleased" in `CHANGELOG.md`.
3. Push the branch and open a pull request. GitHub builds it and runs the tests (`.github/workflows/ci.yml`).
4. Merge when the check is green, then delete the branch.

The development copy in the source folder has its own settings and says "(development copy)". The installed copy is not touched by any of this.

## Publishing a version
1. Branch `release/X.Y.Z`: set `Version` in `src/Core/AppInfo.cs`, rename "Unreleased" in `CHANGELOG.md` to `[X.Y.Z] - date` and start a new empty "Unreleased". Pull request, merge.
2. Tag the merged commit: `git switch main`, `git pull`, `git tag -a vX.Y.Z -m "PC Setup Helper X.Y.Z"`, `git push origin vX.Y.Z`.
3. GitHub checks that tag, version and changelog agree, tests, builds the installer and prepares a **draft release** (`.github/workflows/release.yml`). It needs the repository secret `FEEDBACK_FORM` ([FEEDBACK-SETUP.md](FEEDBACK-SETUP.md)).
4. Download the installer from the draft and try it: update an installed copy, open every page.
5. Press **Publish release**. From then on the app offers it to users.

## How users get it
Once a day the app asks GitHub for the latest published release (Settings & logs > About > Updates). For a newer version it shows one notice, once. "Download and install" fetches the installer, compares it with the SHA-256 checksum GitHub lists, and starts it. The installer asks before it closes the app, and keeps settings and logs. Drafts and pre-releases are never offered. This works only while the repository is public.

## If a release turns out bad
1. Edit the release on GitHub and tick "Set as a pre-release": the app stops offering it at once.
2. Branch `fix/...` from `main`, repair, and publish the next patch version. Installed copies are offered that one.
3. Anyone stuck can run an older installer from the releases page: it goes over the newer one and keeps the settings.
