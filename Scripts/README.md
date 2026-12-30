# Scripts

| Script | What it is for |
|---|---|
| `build.cmd` / `build.ps1` | The next stable build **on this PC**, in `E:\StableVersion`. This page. |
| `Build-Package.ps1` | A setup program. The release button runs it, see `CLAUDE.md`. |
| `Resolve-ReleasePlan.ps1` | The version rules of the release button. |
| `Update-CatalogSeed.ps1` | Replaces the catalog Studio brings along with the latest stable release. Run it after a release of the catalog, then commit the two files. `-Preview` takes the Preview catalog instead; no Studio can be released with that one. |
| `Test-CatalogSeed.ps1` | Judges that catalog: a stable release, and the engine's entry is in it. The release button runs it. |
| `Generate-ThirdPartyNotices.ps1`, `LicensePolicy.ps1` | The licence gate. |
| `Tests/*.Tests.ps1` | Their tests. CI runs all of them. |

## build.cmd / build.ps1

Double-click `build.cmd`, run `.\Scripts\build.cmd`, or press **Build** on the repo's tile in CodeSwitchX. It runs
`build.ps1` and hands it every parameter. Use the `.cmd`: a fresh Windows refuses to run a `.ps1` that is typed into
PowerShell.
It takes about two minutes and needs git, the .NET SDK from `global.json`, Node.js and PowerShell 7.

1. Checks that you are on `main`, with no uncommitted or untracked files, level with origin.
2. Builds the solution in Release and runs all tests. A red test stops everything.
3. Packages the Electron app. There is no setup program (`Properties/electron-builder.stable.json`).
4. Copies it into `E:\StableVersion\DiffusionNexusStudio-<version>`.
5. Points the link `E:\StableVersion\DiffusionNexusStudio` at that folder and writes the Start Menu
   entry **DiffusionNexus Studio (stable build)**, which opens the app through that link. A taskbar pin
   made from it always opens the newest build.

Older versions stay beside the new one. Delete them by hand when you like.

### Another folder than `E:\StableVersion`

A PC without a drive `E:` names another folder in the user environment variable `STABLE_VERSION_ROOT`.
CodeSwitchX sets it under Settings > Yard, for all its apps at once. By hand:

```powershell
[Environment]::SetEnvironmentVariable('STABLE_VERSION_ROOT', 'D:\StableVersion', 'User')
```

Wherever this page says `E:\StableVersion`, it then means that folder. The script reads the saved value, so a
terminal that was open before the change uses the new folder too. Before anything is built, it stops when the
value is no full path, when the drive is not there, when the folder is inside the repo, when it is an
installed version or lies in one, when it holds a real folder named `DiffusionNexusStudio` (a clone of this repo, or what a copy of the stable folder makes of the link), and when no folder link can be made in it (a
network share, an exFAT drive).

Builds made before stay in the old folder; delete them by hand. Your settings and library are in neither. A
taskbar pin made before still opens the old build: unpin it and pin the Start Menu entry again.

### The version

It is the patch after the highest release tag, as the release button counts it, plus the number of commits
on `main`: `0.1.4.170`. It is stamped for this build only. Nothing is committed, tagged or pushed, so the
repository still holds no version and the tags stay the only record. A version that is already installed is
refused: the number only moves with a new commit or a new release. If the current link is missing or leads to a
folder that is gone, or the Start Menu entry is missing or opens anything but that link, the script puts that
right and stops. So changing the stable folder and changing it back works without a new commit. A link to
another version that is there stays: you went back to that one. If you deleted the version's folder, it is built
again.

### What it refuses

- **Another branch**, **uncommitted or untracked files**, and a **`main` that is ahead of or behind
  origin**. The stable folder only ever holds merged code. To try a branch, use `-InstallDir` (below).
- **A shallow clone.** Its commit count is not the real one: `git fetch --unshallow`.
- **A folder that is not ours.** Every folder the script fills gets a `diffusionnexusstudio-install.json`
  marker, and nothing is ever deleted from a folder without one. The marker lists what the build put there:
  if anything else lies beside it, the script stops.

If a build fails before the copy, `E:\StableVersion` is as it was. If the copy or the link fails, the
current version still opens. The next run of the same commit cleans up the half-made folder; once `main` has
moved on, delete that folder by hand.

### Beside the installed Studio

- **Same data.** The installed release and the stable build use the same settings and library
  (`%LocalAppData%\DiffusionNexus.Studio`).
- **One at a time.** Studio runs only once per user. While one is open, starting the other only brings
  the open one to the front. The script never closes a running Studio; it says at the end which one is
  still open.
- **No updates.** A stable build has no update feed. Run the script again instead.

### Parameters

| Parameter | What it does |
|---|---|
| `-InstallDir <path>` | A one-off build into a folder of your own, from any branch, also with uncommitted changes. The version is `<next release>-oneoff.g<commit>`. It must be outside the repo and the stable root. No Start Menu entry, and the current link does not move. An earlier one-off build in that folder is replaced, unless something else lies beside it. |
| `-SkipTests` | Skip the tests, for when you just ran them. |
| `-NoShortcut` | Leave the Start Menu entry as it is. |

```powershell
.\Scripts\build.cmd                                                           # the next stable version
.\Scripts\build.cmd -InstallDir C:\Builds\DiffusionNexusStudio-test -SkipTests   # try this branch
```

### The wait at the end of build.cmd

A double-clicked `build.cmd` waits for a key when it ends, so the window stays readable. Started from a
shell or a task it waits only after a failure. Set `DIFFUSIONNEXUSSTUDIO_BUILD_PAUSE=never` for a caller
that must never wait, or `=always` to force the wait.

### What it does not do

It does not refresh the npm licence inventory, so the notices inside can lag behind an npm patch. That is
fine for a build that stays on this PC. Do not hand it out; use the release button for that.
