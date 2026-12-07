# DiffusionNexus Studio, slice 1: app updater, release button, licence gate

Date: 2026-12-07. Status: approved by the owner 2026-12-07.

## Intent

The main DiffusionNexus app (Avalonia, `Little-God1983/DiffusionNexus`) is rebuilt from the ground up
as **DiffusionNexus Studio**. The reason is quality: the old app carries too many half-finished parts
to fix in place.

- **Stack:** the 3.x installer's (`Into-The-Latent/DiffusionNexus.Installer`), which is Electron.NET +
  Blazor over a .NET core.
- **Alongside, not instead:** Studio is a separate app that **runs alongside** the old one while
  features are rebuilt. The old app gets fixes only.

Slice 1 builds what every later slice depends on, in this order:

1. **Update availability.** A user installs Studio once by hand. From then on, the app finds and
   installs its own updates on the channel the user picked with two radios: **Stable** or **Preview**.
2. **A manual release button.** There is no `develop` branch, only `main` plus short-lived branches. A
   release is started by hand from the GitHub Actions "Run workflow" form, which has a version field
   and a dropdown: test build, Preview release or Stable release. This replaces both the installer's
   local `New-Release.ps1` / `Promote-Release.ps1` and the old app's "a merge into main releases"
   workflow.
3. **Licence tracking.** The owner's goal is to use only open-source software that is free for
   commercial use. Every package Studio uses is recorded, its licence is checked against an
   allow-list, and a build fails when a package is not allowed.

## Goals

- An installed app updates itself on the chosen channel. A failed check never stops the app.
- Switching channels is one click and takes effect at once: the app saves the choice and checks again.
- Releases are cut from GitHub only, by the button. No release is built on a developer PC.
- Preview releases come from `main` only. Stable releases come from `main`, or from a `hotfix/` branch
  for an urgent fix while a newer Preview is out.
- Every package is in a committed inventory with its licence. This covers the NuGet packages of every
  project (tests included) and the npm packages that ship. CI fails when a licence is not allowed.
- The shipped app carries its third-party notices and shows them on a Licences page.

## Non-goals (slice 1)

- Migrating the old `Diffusion_Nexus-core.db`. That is the next slice's subject. Slice 1 neither
  touches nor reads the old app's files.
- Any real feature (LoRA viewer, gallery, editor, Engine, ...).
- The model catalog. The radios switch app updates only. The setting is named so that it can later
  drive the catalog channel as well, as it does in the installer.
- The DiffusionNexus Installer SDK. Slice 1 needs none of it, so CI needs no packages token yet.
- Code signing, macOS and Linux (Windows-only, owner ruling 2026-09-21).
- Moving the installer to the release button, or fixing the installer's install-on-quit behaviour (see
  "The updater"). Either is separate work in the installer repo.
- A "promote" button. Promoting a Preview build to Stable stays as in the installer: untick
  "pre-release" on the GitHub release. Nothing is rebuilt.

## Anti-goals (a failure even if it technically works)

- **An update deadlock.** No state of the update check may stop the app from starting or block the
  page. A check that cannot run counts as "no update" and is logged; it never blocks.
- **An update installed without the user's click.** The update downloads in the background and is
  installed only by "Restart and install". It is never installed when the app is closed, and never
  after the user has switched away from the channel it came from.
- **A downgrade.** Switching from Preview back to Stable keeps the newer Preview build until Stable
  overtakes it.
- **A package with a licence that is not free for commercial use** that nobody decided to accept.
- **A tag without a release, or a release without its update files.** Either situation strands users:
  electron-updater needs `latest.yml`, the setup `.exe` and its `.blockmap` on the release.
- **A release from the wrong branch.** A Preview release from anything but `main`, or a Stable release
  from anything but `main` or a `hotfix/` branch that contains the latest Stable tag.

## Approaches considered

- **A. Copy the installer's update code and adapt it (picked by the owner).** The installer's checker
  (about 440 lines plus tests) carries fixes already paid for:
  - one check at a time;
  - Preview pinned to the highest version when a Stable hotfix was published after a pre-release (a
    case that now really happens, see hotfixes);
  - an answer limit for checks that never return;
  - no downgrade;
  - "not an installed build" detection.

  The cost is two copies that can drift apart.
- **B. A shared package used by both apps.** One copy, but a package and a Razor class library to
  build and publish, and the installer to move onto them, all before anything shows on screen.
  Deferred until both updaters have settled.
- **C. A fresh, simpler updater.** Gives up those fixes and is likely to repeat the same bugs. Ruled
  out.

## Decided

### Identity, repository and layout

- **Names:**
  - visible name **DiffusionNexus Studio** (window title, exe, shortcut, NSIS `productName` via
    `Title`);
  - `ElectronPackageId` (the NSIS appId) **`diffusion-nexus-studio`**. It can never change after the
    first release, because a change cuts every installed copy off from updates.
- **Repository:** new, public, **`Into-The-Latent/DiffusionNexus.Studio`**, beside the installer.
  - It can't be a folder in the old repo: electron-updater reads "the latest release" of one
    repository, so two apps publishing into one feed would offer each other's releases.
  - It must be public, because the github provider reads releases anonymously.
- **No licence file.** The repo carries none, like the installer (my call). Adding a licence later is
  possible; taking one back is not.
- **Branches:**
  - `main`, plus `feature/`, `bugfix/` and `hotfix/` branches;
  - merged through PRs, never deleted on GitHub;
  - no `develop`.
- **Layout**, following the owner's .NET naming rule:
  - `DiffusionNexus.Studio.slnx` at the root;
  - `src/DiffusionNexus.Studio.Core/`: settings and the channel, no Electron dependency;
  - `src/DiffusionNexus.Studio.Electron/`: the Electron.NET + Blazor host, the updater and the pages;
  - `tests/DiffusionNexus.Studio.Core.Tests/`;
  - `tests/DiffusionNexus.Studio.Electron.Tests/`.
- **Stack, matching the installer:**
  - .NET SDK pinned in `global.json` (10.0.404, `rollForward: disable`);
  - `net10.0`, Nullable and ImplicitUsings on;
  - ElectronNET.Core / ElectronNET.Core.AspNet 0.5.2, `ElectronVersion` 44.10.0;
  - self-contained `win-x64`;
  - NSIS target, per-user install.

  Tests use xUnit 2.9.3, Moq 4.20.72, FluentAssertions **7.2.2** (8.x has a commercial licence),
  bunit 2.8.6. The installer's `.csproj` comments explaining the `ElectronExecutable`, icon and
  builder-config traps come along with the settings they explain.

### The update channel setting

- An enum `UpdateChannel { Stable, Preview }` and a settings file at
  `%LocalAppData%\DiffusionNexus.Studio\settings.json`, written atomically (temp file + move). A missing
  or unreadable file means Stable, and the page says the setting was reset.
- The environment variable `DIFFUSIONNEXUS_CATALOG_CHANNEL` (`Stable` / `Preview`) overrides the file,
  the same variable the installer reads. The radios are then disabled with a note naming the variable.
  This is a tester override that already means "this machine follows Preview".
- The setting is per app. Switching in Studio does not touch the installer's channel, and the other way
  round.

### The updater (copied from the installer, then adapted)

| Installer file | In Studio (`DiffusionNexus.Studio.Electron/...`) | Change |
|---|---|---|
| `Services/AppUpdateChecker.cs` | `Updates/AppUpdateChecker.cs` | Reads the channel from the settings instead of `ICatalogUpdateCoordinator`. Temp pin file `DiffusionNexus.Studio-app-update.yml`. Everything else kept, including the comments that explain each guard. |
| `Services/AppReleaseFeed.cs` (`GitHubAppReleaseFeed`, `AppReleaseTags`, `AppUpdateConfig`) | `Updates/AppReleaseFeed.cs` | User-Agent `DiffusionNexus-Studio/<major>`. |
| `Services/IAppUpdaterShell.cs` (`ElectronAppUpdaterShell` with its reflection bridge) | `Updates/IAppUpdaterShell.cs` | Gains the install-on-quit switch (below). The test that resolves `BridgeEmit()` comes along. |
| `Services/UpdaterLog.cs` | `Updates/UpdaterLog.cs` | Drops catalog-only lines. A "ready" update is forgotten when the channel changes (below). |
| `Services/AppVersion.cs` | `Services/AppVersion.cs` | None. |
| `Program.cs` AutoUpdater event wiring and the startup check | `Program.cs` | Same events, same startup check. Install-on-quit turned off before the first check. |
| `Components/Pages/Home.razor` (update channel radios, App row, "Check for updates", "Restart and install", updater log) | `Components/Pages/Updates.razor` | Catalog rows, pending-switch confirmation, auto-apply switch and the "install running" guard removed. |
| Tests: `AppUpdateCheckerTests`, `AppReleaseFeedTests`, `UpdaterLogTests`, `AppVersionTests`, the matching bunit page tests | `tests/DiffusionNexus.Studio.Electron.Tests/...` | Adapted the same way, plus tests for the two changes below. |

**Install only on the button (owner decision).** electron-updater's `autoInstallOnAppQuit` defaults to
true, and the installer never changes it, so there a downloaded update also installs silently when the
app closes. Studio sets it to **false** at startup, before the first check: through ElectronNET's
setter if it has one, otherwise through the bridge's `autoInstallOnAppQuit-set` message, as
`IAppUpdaterShell` already does for `updateConfigPath`. If the switch cannot be sent, the failure is
logged and the check still runs (no deadlock). The cost of a failure is only that this one session may
install on close.

**A channel switch drops a ready update.** When the channel changes, `UpdaterLog` forgets a
downloaded-and-ready update, so "Restart and install" disappears until a check on the new channel finds
one. Together with install-on-quit off, a Preview build that downloaded before a switch to Stable is
never installed.

**Channel switch behaviour:** clicking a radio saves the setting, then runs a check on the new channel.
The radios are disabled while a check runs. A save that fails leaves the old channel selected and says
why.

What the user sees (the installer's look, catalog parts removed):

```
DiffusionNexus Studio                         [Updates] [Licences]
┌ App updates ─────────────────────────────────────────────┐
│ Update channel   (•) Stable   ( ) Preview                │
│ App              v0.3.0        Up to date                │
│ [ Check for updates ]                                    │
│                                                          │
│ (when an update has downloaded)                          │
│ v0.4.0 is ready.               [ Restart and install ]   │
├ Updater log ─────────────────────────────────────────────┤
│ Following Stable app releases.                           │
│ Checking for updates... Up to date.                      │
└──────────────────────────────────────────────────────────┘
```

Outside a packaged install (`dotnet run`), and in a test build (below), the App row says updates work
only in an installed release, as the installer does.

### Versions

- **There is no version in the repository.** The release workflow passes `-p:Version=X.Y.Z`. A local
  build is `0.0.0-dev`, and the page shows that. This means no bot commits and no version file to keep
  in step with the tags.
- **Versions are plain `X.Y.Z`, never a suffix.** A suffix makes electron-updater match releases by
  suffix and turns on pre-releases by default; the installer's `New-Release.ps1` refuses suffixes for
  the same reason. Preview is the GitHub pre-release flag, not a version suffix.
- Tags are `vX.Y.Z`. The first release is `0.1.0` unless the owner types another version.

### The release button: `.github/workflows/release.yml`

Trigger: `workflow_dispatch` only. The form:

| Input | Type | Default | Meaning |
|---|---|---|---|
| (built in) Use workflow from | branch | `main` | See the branch rule below. |
| `version` | string | empty | Empty = the next patch (see below). |
| `kind` | choice | `test` | `test` = Test build (no tag, download only) · `preview` = Preview release (tag + GitHub pre-release) · `stable` = Stable release (tag + full release) |

**Empty version:**
- on `main`: the highest `vX.Y.Z` tag plus one patch (`0.1.0` when there is none);
- on a `hotfix/` branch: the highest Stable tag plus one patch.

Every check runs, and fails the run with a plain message, **before** anything is tagged or published:

1. **Branch rule.**
   - `test`: any branch.
   - `preview`: `main` only.
   - `stable`: `main`, or a `hotfix/` branch that contains the latest Stable release's tag (the branch
     was started from it).
2. `version` is not plain `X.Y.Z` → refuse.
3. **Version rule** (preview and stable). The tag `vX.Y.Z` must not exist, and:
   - from `main`, the version must be higher than every existing `vX.Y.Z` tag;
   - from a `hotfix/` branch, it must be higher than every Stable release, and may be lower than a
     Preview. Example: Stable 0.4.0, Preview 0.5.0, hotfix 0.4.1.

   A test build only needs a plain version.
4. Build, all tests and the licence gate (below) must pass.

Jobs:
- **build** (`contents: read`, `windows-latest`): checks, restore, test, licence gate, then
  `dotnet publish -c Release -p:Version=...`.
  - **preview/stable:** uses the publishing builder config, so the app carries its `app-update.yml` and
    the output has `latest.yml`, the setup `.exe` and its `.blockmap`, uploaded as a workflow artifact
    for the release job.
  - **test:** uses the local builder config, so a test build has **no update config and never updates
    itself** (my call). That way it can never block the real release of the same number, and installing
    the next real release over it brings it back onto updates. The setup `.exe` is uploaded as a
    workflow artifact, kept 14 days.
- **release** (`contents: write`, only for preview and stable, needs build): creates tag and release
  **in one call** with `gh release create vX.Y.Z --target <built commit> --generate-notes` plus:
  - `--prerelease` for Preview;
  - `--latest` for Stable, set explicitly so a hotfix lower than a Preview still becomes GitHub's
    "latest", which is what Stable users' updater reads.

  It uploads the three files and uses the workflow's own `GITHUB_TOKEN`, so the installer's account
  juggling (`ReleaseAccount.ps1`) is not needed.

After a hotfix, the fix is merged into `main` through a PR as usual. The workflow does not do this
itself.

Also `.github/workflows/build.yml`: build, tests and the licence gate on every push to `main`,
`feature/**`, `bugfix/**` and `hotfix/**`, and on PRs into `main`.

The same form can be started from a terminal:
`gh workflow run release.yml --ref main -f version=0.4.0 -f kind=preview`.

### Licence tracking

- **Copied from the installer and adapted:** the generator (`Scripts/Generate-ThirdPartyNotices.ps1`,
  `Scripts/license-data/`, `THIRD-PARTY-NOTICES.txt`, the embedded resource and the Licences page). It
  already lists the NuGet restore graph, the .NET runtime packs' notices, Electron, and the npm packages
  bundled into `app.asar`.
- **Scope (my call).**
  - **Scanned, every build:** the NuGet graph of every project (tests, analyzers and build-only packages
    included), and the npm packages bundled into `app.asar`.
  - **Recorded by hand** in `supplements.json`, top level only: the build tools that produce the
    installer, with their licences (.NET SDK, Electron, electron-builder, NSIS, 7-Zip).
  - **Not scanned:** electron-builder's transitive npm tree and GitHub Actions. They run on the build
    machine to make the app and are not part of what users get or what the app uses. Scanning them would
    need a second scanner and would fail on day one on harmless licences (two WTFPL helpers) without
    making the product any safer.
- **Allow-list**, `Scripts/license-data/allowed-licenses.json`. It holds the SPDX ids that are free for
  commercial use without copyleft: MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause, ISC, Zlib, 0BSD,
  Unlicense, CC0-1.0, BlueOak-1.0.0, Python-2.0.
  - **Packages that name their licence only by URL** (xunit.abstractions does) are recognised through
    `Scripts/license-data/license-urls.json`, which maps a URL to an SPDX id.
  - Anything else **fails the gate** until it is listed in `Scripts/license-data/exceptions.json` with
    the package, the licence and a one-line reason. The Electron runtime bundle (Chromium and Node.js
    notices shipped by electron-builder) is the first entry.
- **Who decides (my call).** A builder may add a URL mapping when the linked text is a licence already
  on the allow-list. A new exception, or any change to the allow-list, is the owner's decision. The
  builder stops and asks, and the PR description lists every new entry.
- **Exact-match checks (my call).**
  - **NuGet:** fixed versions, so CI fails when the committed `THIRD-PARTY-NOTICES.txt` differs from what
    the generator produces (`-Check`).
  - **npm:** ElectronNET installs its npm packages fresh on every build, by version range. So for npm,
    CI checks the licences of what it actually installed against the allow-list (a failure is red), but
    a mere version drift against the committed inventory is only a warning in the run summary.
    Otherwise every upstream patch release would turn CI red with no repo change. The release build
    ships notices generated from its own fresh scan, and uploads the refreshed inventory as an artifact,
    so committing it is a normal follow-up.
- `docs/third-party-licenses.md` explains the files, the allow-list and how an exception is added.

### Docs and repo hygiene

- `CLAUDE.md` at the root: build, test and layout, the release button and its branch and version
  rules, the licence gate, the "plain version" and "appId never changes" rules.
- `.github/dependabot.yml` for NuGet and GitHub Actions, as in the installer.
- This design doc becomes `docs/superpowers/specs/2026-12-07-app-updater-and-release-button-design.md`,
  the repo's first commit.

## Left to the builder

- Whether electron-builder uploads the release files itself or the workflow uploads them with `gh`. The
  requirements above (one-call tag + release, pre-release / latest flag, the three files, nothing
  published before the checks pass) stand either way.
- Whether install-on-quit is turned off through an ElectronNET property or the bridge message.
- The shell layout, styles and branding assets, following the installer's `MainLayout`.
- Where the version and branch rules live (a PowerShell script with its own tests in `Scripts/Tests`,
  as the installer does, is the expected shape).
