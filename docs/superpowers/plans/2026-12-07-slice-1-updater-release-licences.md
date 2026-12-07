# Slice 1: App Updater, Release Button, Licence Gate — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** DiffusionNexus Studio installs once, then updates itself on the Stable/Preview channel picked with two radios. Releases are cut only by a GitHub "Run workflow" button. Every package Studio uses is recorded and checked against a commercial-use licence allow-list.

**Architecture:**
- **Host:** an Electron.NET + Blazor Server host (`DiffusionNexus.Studio.Electron`) over a framework-free core (`DiffusionNexus.Studio.Core`).
- **Updater:** copied from the 3.x installer (`E:\Repos\DiffusionNexus.Installer`) with the catalog coupling replaced by Studio's own channel service.
- **Packaging, version rules and the licence gate:** PowerShell scripts with their own plain-pwsh tests, run by two GitHub workflows.

**Tech Stack:**
- .NET SDK 10.0.404, `net10.0`;
- ElectronNET.Core / ElectronNET.Core.AspNet 0.5.2, Electron 44.10.0, electron-builder (NSIS);
- tests: xUnit 2.9.3, Moq 4.20.72, FluentAssertions 7.2.2, bunit 2.8.6;
- PowerShell 7, GitHub Actions on `windows-latest`.

**Spec:** `docs/superpowers/specs/2026-12-07-app-updater-and-release-button-design.md`. Read it first: this plan argues from it and does not repeat its reasons.

**Repo / branch:** `E:\Repos\DiffusionNexus.Studio` (`Into-The-Latent/DiffusionNexus.Studio`), branch `feature/1-updater-release-licences`, one PR into `main` that closes issue #1. Commit and push after every task. The `gh` account for this repo is `Into-The-Latent` (`gh auth switch --user Into-The-Latent`).

## Global Constraints

- **Names:**
  - visible name `DiffusionNexus Studio`;
  - `ElectronPackageId` / appId `diffusion-nexus-studio`, never changed after the first release;
  - root namespace = project name;
  - projects `src/DiffusionNexus.Studio.Core`, `src/DiffusionNexus.Studio.Electron`, `tests/DiffusionNexus.Studio.Core.Tests`, `tests/DiffusionNexus.Studio.Electron.Tests`;
  - solution `DiffusionNexus.Studio.slnx` at the root.
- **Project settings:**
  - `global.json`: SDK `10.0.404`, `rollForward: disable`;
  - all projects `net10.0`, Nullable + ImplicitUsings enable, no `LangVersion`, no `TreatWarningsAsErrors`;
  - Electron project self-contained `win-x64`, `ElectronVersion` `44.10.0`.
- **Test packages:** FluentAssertions stays **7.2.2**, never 8.x (commercial licence).
- **Versions:**
  - plain `X.Y.Z`, never a suffix, tags `vX.Y.Z`;
  - no version in the repo: `Directory.Build.props` sets `<Version>0.0.0-dev</Version>`, and releases pass `-p:Version=X.Y.Z`;
  - `IncludeSourceRevisionInInformationalVersion` is false;
  - do not set `AssemblyVersion` (the SDK derives it).
- **Settings:**
  - file `%LocalAppData%\DiffusionNexus.Studio\settings.json`;
  - env override `DIFFUSIONNEXUS_CATALOG_CHANNEL`, values `Stable` / `Preview`, trimmed and case-insensitive.
- **Wording:** the user-facing channel names are "Stable" and "Preview", never electron-updater's "latest" / "beta".
- **No update deadlock:** no updater call may throw out of `AppUpdateChecker.CheckAsync`, block startup or leave the radios disabled.
- **Installing:** an update installs only on "Restart and install". `autoInstallOnAppQuit` is false.
- **Licence allow-list** (exact SPDX ids): `MIT`, `Apache-2.0`, `BSD-2-Clause`, `BSD-3-Clause`, `ISC`, `Zlib`, `0BSD`, `Unlicense`, `CC0-1.0`, `BlueOak-1.0.0`, `Python-2.0`.
  - Anything else needs an `exceptions.json` entry, which is the owner's decision. The executor never adds one on its own.
  - The owner has already accepted two (2026-12-07):
    - the Chromium/Node.js components inside Electron;
    - 7-Zip's `nsis7z.dll` inside the setup (LGPL-2.1, unmodified separate plugin, licence text shipped).
- **Owner's standing rules:**
  - Long scripts go into a file, then Bash runs the file (Bash breaks commands over about 7,000 characters and turns `\\` into `\`).
  - Use the Read tool before Edit or Write.
  - Green `dotnet build` before any task is reported done.
  - On-screen UI checks run on the BenQ monitor (`BNQ7F05`, the 16:9 screen left of x=0), never the LG.
  - Never delete a branch on GitHub.

## Review Focus

1. **A corrupt, empty, half-written or locked `settings.json`.** Expected: the app starts on Stable, the page says the setting was reset, and the next radio click rewrites the file. (Task 2: `Load_of_corrupt_file_returns_stable_and_reports_reset`, `Load_of_empty_file_returns_stable_and_reports_reset`)
2. **`DIFFUSIONNEXUS_CATALOG_CHANNEL` set to an odd value** (`" preview "`, `PREVIEW`, `beta`, empty). Expected: the first two pin Preview. `beta` is ignored, the saved setting is in effect, and the page names the bad value. Empty means unset. (Task 2: `Environment_value_is_trimmed_and_case_insensitive`, `Unknown_environment_value_is_ignored_and_reported`, `Empty_environment_value_counts_as_unset`)
3. **A Preview download that finishes after the user switched back to Stable.** Expected: no "Restart and install" for it, and nothing installs on close. (Task 3: `Forget_download_hides_the_ready_update`, `A_late_ready_for_the_forgotten_version_is_not_offered`, `A_channel_switch_between_checks_forgets_the_download`)
4. **The release form gets `v0.4.0`, ` 0.4.0 `, `0.4`, `0.4.0-beta`, an existing tag, or a hotfix version at or below the last Stable.** Expected: the first two are accepted as `0.4.0`, the rest are refused with a message naming the rule. (Task 5 test cases)
5. **The first ever release (no tags at all), and tags that are not plain (`v1.0.0-rc1`, `nightly`).** Expected: the empty version becomes `0.1.0`, and non-plain tags are ignored when finding the highest tag. (Task 5 test cases)

---

## File map

| Path | Responsibility |
|---|---|
| `DiffusionNexus.Studio.slnx`, `global.json`, `Directory.Build.props`, `.gitignore`, `.gitattributes`, `.editorconfig` (if the installer has one) | Solution and shared build settings |
| `src/DiffusionNexus.Studio.Core/Settings/*.cs` | Channel enum, settings file store, channel service (env override, switch) |
| `src/DiffusionNexus.Studio.Core/CoreServiceCollectionExtensions.cs` | `AddStudioCore()` |
| `src/DiffusionNexus.Studio.Electron/Program.cs` | Host, window, AutoUpdater event wiring, startup check |
| `src/DiffusionNexus.Studio.Electron/Updates/*.cs` | Copied updater: checker, feed, shell, log |
| `src/DiffusionNexus.Studio.Electron/Services/*.cs` | `AppVersion`, `ElectronHost`, `AppBranding`, `ThirdPartyNotices`, `HostServiceCollectionExtensions` |
| `src/DiffusionNexus.Studio.Electron/Components/**` | `App.razor`, `Routes.razor`, `_Imports.razor`, `Layout/MainLayout.razor` (+ReconnectModal), `Pages/Updates.razor` (`/`), `Pages/Licenses.razor`, `Pages/Error.razor`, `Pages/NotFound.razor` |
| `src/DiffusionNexus.Studio.Electron/Properties/electron-builder.json`, `electron-builder.local.json` | Builder configs: publishing (with `publish`) and local (without) |
| `src/DiffusionNexus.Studio.Electron/Assets/Branding/*` | `app.ico`, `header.bmp`, `sidebar.bmp`, copied from the installer |
| `src/DiffusionNexus.Studio.Electron/wwwroot/app.css` | Styles: the installer's, reduced to what these pages use |
| `Scripts/LicensePolicy.ps1` | Pure functions: licence expression evaluation, URL mapping, exception lookup |
| `Scripts/Generate-ThirdPartyNotices.ps1` | Notices + package inventory + licence gate |
| `Scripts/license-data/*` | `supplements.json`, `npm-inventory.json`, `allowed-licenses.json`, `license-urls.json`, `exceptions.json`, `texts/` |
| `THIRD-PARTY-NOTICES.txt`, `PACKAGE-INVENTORY.md` | Generated, committed |
| `Scripts/Resolve-ReleasePlan.ps1` | Branch and version rules of the release button |
| `Scripts/Build-Package.ps1` | Publish, refresh npm notices, repackage, collect release files |
| `Scripts/Tests/TestKit.ps1`, `Scripts/Tests/*.Tests.ps1` | Plain-pwsh script tests (exit code = failed cases) |
| `.github/workflows/build.yml`, `.github/workflows/release.yml`, `.github/dependabot.yml` | CI and the release button |
| `CLAUDE.md`, `README.md`, `docs/third-party-licenses.md` | Docs |
| `tests/DiffusionNexus.Studio.Core.Tests/**`, `tests/DiffusionNexus.Studio.Electron.Tests/**` | xUnit / bunit tests |

---

### Task 1: Solution skeleton that opens a window

**Files:**
- Create: the solution files from the file map; all four `.csproj`; `Program.cs`; `Components/App.razor`, `Routes.razor`, `_Imports.razor`, `Layout/MainLayout.razor` (+`.razor.css`), `Layout/ReconnectModal.*`, `Pages/Error.razor`, `Pages/NotFound.razor`, a placeholder `Pages/Updates.razor` (`@page "/"`, heading only); `Services/AppBranding.cs`, `Services/ElectronHost.cs`, `Services/AppVersion.cs`, `Services/HostServiceCollectionExtensions.cs`; `Properties/electron-builder*.json`; `Assets/Branding/*`; `wwwroot/app.css`; `.gitignore`; `CLAUDE.md` (first version: build/test commands and the layout).
- Test: `tests/DiffusionNexus.Studio.Electron.Tests/DependencyInjectionTests.cs`, `tests/DiffusionNexus.Studio.Electron.Tests/Services/AppVersionTests.cs` (copied from the installer)

**Interfaces:**
- Produces:
  - `static class AppVersion { string Display; string Strip(string?) }`;
  - `static class ElectronHost { bool IsActive }`;
  - `static class AppBranding { string WindowIconPath }`;
  - `static IServiceCollection AddStudioHostServices(this IServiceCollection)`. It registers nothing yet; later tasks add to it.

**What to copy:**
- From `E:\Repos\DiffusionNexus.Installer\DiffusionNexus.Installer.Electron`: the `.csproj` (with its `ElectronVersion`, `RuntimeIdentifier`/`SelfContained`, `ElectronExecutable`, icon, builder-config and THIRD-PARTY-NOTICES comment blocks, unchanged in substance), `Program.cs`, `Components/App.razor`, `Routes.razor`, `Layout/*`, `Pages/Error.razor`, `NotFound.razor`, and the three `Services` files named above.
- **Drop** everything about the SDK, catalog, wizard, feedback, announcements, prompts, folder picker, BuildInfo, the jukebox and `/debug`.
- **Also from the installer:** `global.json`, `.gitignore`, `Directory.Build.props` (version block as in Global Constraints; Authors/Company `Into The Latent`; repo URLs to `Into-The-Latent/DiffusionNexus.Studio`; drop `UseLocalSDK`).
- **No `Directory.Build.targets` and no `nuget.config`:** Studio pulls only nuget.org packages.

**Values:**
- `.csproj`: `<ElectronPackageId>diffusion-nexus-studio</ElectronPackageId>`, `<Title>DiffusionNexus Studio</Title>`, `<ElectronExecutable>$(Title)</ElectronExecutable>`, `<ElectronBuilderJson>electron-builder.local.json</ElectronBuilderJson>`.
- Window: `Title = "DiffusionNexus Studio"`, 1100×800, min 900×650.
- Builder configs:
  - `artifactName` `DiffusionNexus-Studio-Setup-${version}.${ext}`;
  - `shortcutName` `DiffusionNexus Studio`;
  - otherwise the installer's NSIS block;
  - the publishing config adds `"publish": [{ "provider": "github", "owner": "Into-The-Latent", "repo": "DiffusionNexus.Studio", "releaseType": "release" }]`.
- `MainLayout` has a top bar: "DiffusionNexus Studio", `v@AppVersion.Display`, and `NavLink`s "Updates" (`/`) and "Licences" (`/licenses`).
- `app.css`: take the installer's `wwwroot/app.css` and keep only the rules the pages in this plan use (base/variables, `.page`, `.shell`, header, buttons, `.update-channel`, `.catalog-channel-option`, `.update-row*`, `.actions`, `.panel-hint`, `.log`, `.notices`, `#blazor-error-ui`, the reconnect modal). A pruned rule is one no `class=` in `Components/**` refers to.

- [ ] **Step 1:** Create the skeleton as above. `dotnet new` is not needed; hand-write the four `.csproj` following the installer's (test csproj = the installer's test csproj with project references to Studio's projects; `Core.Tests` references Core only, `Electron.Tests` references both).
- [ ] **Step 2:** Write `DependencyInjectionTests.Host_services_the_pages_depend_on_resolve`. It builds a `ServiceCollection`, calls `AddStudioCore()` (create `src/DiffusionNexus.Studio.Core/CoreServiceCollectionExtensions.cs` with an empty `AddStudioCore` now) and `AddStudioHostServices()`, and resolves every service type the pages inject. For now that list is empty and the test asserts `BuildServiceProvider(validateScopes: true)` succeeds. Later tasks add their types to it.
- [ ] **Step 3:** Run `dotnet build DiffusionNexus.Studio.slnx`. Expected: 0 errors, 0 warnings. Then run `dotnet test DiffusionNexus.Studio.slnx`. Expected: all pass (AppVersionTests + the DI test).
- [ ] **Step 4:** Run `dotnet run --project src/DiffusionNexus.Studio.Electron` and open the printed URL in a browser. Expected: the placeholder page renders styled, with the top bar and both links.
- [ ] **Step 5:** Commit `feat: solution skeleton with Electron.NET host (#1)` and push the branch.

### Task 2: Update channel setting (Core)

**Files:**
- Create: `src/DiffusionNexus.Studio.Core/Settings/UpdateChannel.cs`, `StudioSettings.cs`, `IStudioSettingsStore.cs`, `JsonStudioSettingsStore.cs`, `StudioPaths.cs`, `IUpdateChannelService.cs`, `UpdateChannelService.cs`
- Modify: `src/DiffusionNexus.Studio.Core/CoreServiceCollectionExtensions.cs` (created empty in Task 1), `DependencyInjectionTests.cs` (add `IUpdateChannelService`)
- Test: `tests/DiffusionNexus.Studio.Core.Tests/Settings/JsonStudioSettingsStoreTests.cs`, `UpdateChannelServiceTests.cs`

**Interfaces:**
- Produces:
  - `public enum UpdateChannel { Stable, Preview }`
  - `public enum ChannelSource { Settings, Environment }`
  - `public sealed record StudioSettings(UpdateChannel Channel)`, serialized as `{ "channel": "Stable" }` (System.Text.Json, camelCase, `JsonStringEnumConverter`). Unknown properties are kept on save: read and write through `JsonObject` so later slices' keys survive an older build.
  - `public sealed record SettingsLoad(StudioSettings Settings, bool WasReset)`
  - `public interface IStudioSettingsStore { Task<SettingsLoad> LoadAsync(CancellationToken ct = default); Task SaveAsync(StudioSettings settings, CancellationToken ct = default); }`
  - `public sealed class JsonStudioSettingsStore(string path) : IStudioSettingsStore`. Missing file → `(Stable, WasReset: false)`. Unreadable, empty or invalid JSON or value → `(Stable, WasReset: true)`. Save writes `path + ".tmp"` then `File.Move(tmp, path, overwrite: true)`, creating the folder.
  - `public static class StudioPaths { public static string SettingsFile { get; } }` = `%LocalAppData%\DiffusionNexus.Studio\settings.json`
  - `public interface IUpdateChannelService`:
    - `UpdateChannel Channel { get; }`
    - `ChannelSource Source { get; }`
    - `bool SettingsWereReset { get; }`
    - `string? IgnoredEnvironmentValue { get; }`
    - `event Action? Changed;`
    - `Task<UpdateChannel> ResolveAsync(CancellationToken ct = default);`
    - `Task SwitchAsync(UpdateChannel channel, CancellationToken ct = default);`
  - `public sealed class UpdateChannelService(IStudioSettingsStore store, Func<string?> readEnvironment) : IUpdateChannelService` with `public const string EnvironmentVariable = "DIFFUSIONNEXUS_CATALOG_CHANNEL";`
    - `ResolveAsync`: loads the store once (cached, thread-safe), then applies the environment value. Before the first `ResolveAsync`, `Channel` is Stable.
    - `SwitchAsync`: throws `InvalidOperationException` when `Source == Environment`. Saves first and changes `Channel` only after the save succeeded. Raises `Changed`. Clears `SettingsWereReset`.
  - `AddStudioCore()` registers `IStudioSettingsStore` → `new JsonStudioSettingsStore(StudioPaths.SettingsFile)` and `IUpdateChannelService` → `new UpdateChannelService(store, () => Environment.GetEnvironmentVariable(UpdateChannelService.EnvironmentVariable))`, both singletons.

- [ ] **Step 1:** Write the store tests, in a temp folder per test:
  - `Load_of_missing_file_returns_stable_without_reset`
  - `Save_then_load_round_trips_preview`
  - `Load_of_corrupt_file_returns_stable_and_reports_reset` (content `{"channel":`)
  - `Load_of_empty_file_returns_stable_and_reports_reset`
  - `Load_of_unknown_channel_value_returns_stable_and_reports_reset` (`{"channel":"Beta"}`)
  - `Save_keeps_unknown_properties` (file `{"channel":"Stable","futureKey":42}` → save Preview → `futureKey` still 42)
  - `Save_creates_the_folder`
  - `Save_leaves_no_tmp_file`
- [ ] **Step 2:** Write the service tests with a fake store:
  - `Resolve_returns_the_saved_channel`
  - `Environment_value_overrides_the_saved_channel` (`"Preview"` over a saved Stable → Channel Preview, Source Environment)
  - `Environment_value_is_trimmed_and_case_insensitive` (`" preview "`, `"PREVIEW"`)
  - `Unknown_environment_value_is_ignored_and_reported` (`"beta"` → saved channel, Source Settings, `IgnoredEnvironmentValue == "beta"`)
  - `Empty_environment_value_counts_as_unset`
  - `Switch_saves_then_changes_the_channel_and_raises_changed`
  - `Switch_that_fails_to_save_keeps_the_old_channel` (store throws `IOException` → exception propagates, Channel unchanged, no Changed)
  - `Switch_under_environment_override_throws`
  - `Resolve_loads_the_store_once` (two calls → one load)
- [ ] **Step 3:** Run `dotnet test tests/DiffusionNexus.Studio.Core.Tests`. Expected: FAIL (types missing).
- [ ] **Step 4:** Implement the types listed under Interfaces.
- [ ] **Step 5:** Run `dotnet build DiffusionNexus.Studio.slnx` (0 warnings) and `dotnet test tests/DiffusionNexus.Studio.Core.Tests`. Expected: PASS.
- [ ] **Step 6:** Commit `feat: update channel setting with environment override (#1)` and push.

### Task 3: Copy the updater and adapt it

**Files:**
- Create (copied from `E:\Repos\DiffusionNexus.Installer\DiffusionNexus.Installer.Electron\Services\`): `src/DiffusionNexus.Studio.Electron/Updates/AppUpdateChecker.cs`, `AppReleaseFeed.cs`, `IAppUpdaterShell.cs`, `UpdaterLog.cs`
- Modify: `Services/HostServiceCollectionExtensions.cs`, `Program.cs`, `DependencyInjectionTests.cs`
- Test (copied from `E:\Repos\DiffusionNexus.Installer\DiffusionNexus.Installer.Tests\Services\`): `tests/DiffusionNexus.Studio.Electron.Tests/Updates/AppUpdateCheckerTests.cs`, `AppReleaseFeedTests.cs`, `UpdaterLogTests.cs`, plus the fakes they use from the installer's `Tests/Support` (`FakeAppUpdaterShell` and others; copy only those referenced)

**Interfaces:**
- Consumes: `IUpdateChannelService.ResolveAsync()` (Task 2).
- Produces:
  - `public sealed class AppUpdateChecker(IUpdateChannelService channels, IAppUpdaterShell shell, UpdaterLog log, IAppReleaseFeed feed, string? pinnedConfigPath = null, TimeSpan? answerLimit = null)` with `Task CheckAsync()`. It never throws.
  - `IAppUpdaterShell` = the installer's interface plus `void SetAutoInstallOnAppQuit(bool install);`.
  - `UpdaterLog` = the installer's class plus `void ForgetDownload();`.
  - `AppUpdateStatus` and `IAppReleaseFeed` / `GitHubAppReleaseFeed` / `AppReleaseTags` / `AppUpdateConfig` as in the installer.

**Changes to the copies (everything else stays, comments included):**
- **Namespace** `DiffusionNexus.Studio.Electron.Updates`.
- **`AppUpdateChecker`:**
  - `catalog.ResolveChannelAsync()` → `channels.ResolveAsync()`; `CatalogChannel` → `UpdateChannel`.
  - Default pin path `Path.Combine(Path.GetTempPath(), "DiffusionNexus.Studio-app-update.yml")`.
  - Inside the turn, before `SetAllowPrerelease`, call `shell.SetAutoInstallOnAppQuit(false)` in its own try/catch. On failure: `log.Append($"Install-on-close could not be turned off ({ex.Message}).")` and go on. It is sent on every check for the same reason as `allowPrerelease`: the main process keeps what it was last told.
  - When the resolved channel differs from `_loggedChannel` and `_loggedChannel` is not null (a switch, not the first check), call `log.ForgetDownload()` before the check.
- **`ElectronAppUpdaterShell.SetAutoInstallOnAppQuit`:** `ElectronNET.API.Electron.AutoUpdater.AutoInstallOnAppQuit = install;`. ElectronNET 0.5.2 has a public setter (checked 2026-12-07 by reflection).
- **`UpdaterLog.ForgetDownload()`:** when `Status` is `Downloading` or `Ready`:
  - remember `Version` as the dropped version;
  - set `Status = NotChecked`, `Version = null`, `DownloadPercent = null`;
  - append `"Channel switched: the {version} update is no longer offered."`;
  - raise `Changed`.

  Otherwise it does nothing.
- **`UpdaterLog.MarkUpdateReady(version)`:** when `version` equals the dropped version and `Status` is not `Downloading`, append `"A download from the previous channel finished ({version}); it is not offered."` and return without changing state.
- **`UpdaterLog.MarkAvailable`:** clears the dropped version.
- **`GitHubAppReleaseFeed`:** User-Agent `DiffusionNexus-Studio/0`.
- **Not copied:** the installer's catalog types, `CatalogUpdateStartupCheck`, `ReturnTarget`, the "install running" checks.

**Wiring:**
- `AddStudioHostServices` registers `UpdaterLog`, `IAppUpdaterShell` → `ElectronAppUpdaterShell`, `IAppReleaseFeed` → `GitHubAppReleaseFeed` and `AppUpdateChecker` as singletons. `AppUpdateChecker` is registered with a factory, because its two optional parameters must not be resolved from the container.
- `Program.cs` wires the six AutoUpdater events and the fire-and-forget startup check exactly as the installer's does.
- Add `AppUpdateChecker` and `UpdaterLog` to the DI test's list.

- [ ] **Step 1:** Copy the three installer test files and their fakes. Replace the `StubCatalogUpdateCoordinator` with a `FakeUpdateChannelService : IUpdateChannelService` (settable `Channel`, counts `ResolveAsync` calls). In every expected `Calls` list, `"autoInstallOnAppQuit=False"` comes first: e.g. `["autoInstallOnAppQuit=False", "allowPrerelease=True", "check"]`. Drop tests that only concern the catalog.
- [ ] **Step 2:** Add the new tests:
  - `AppUpdateCheckerTests.Install_on_quit_is_turned_off_before_every_check`
  - `AppUpdateCheckerTests.A_failure_to_turn_off_install_on_quit_is_logged_and_the_check_still_runs` (fake throws → `Calls` still ends with `"check"`, log has the line)
  - `AppUpdateCheckerTests.A_channel_switch_between_checks_forgets_the_download` (Preview check, `log.MarkAvailable("0.5.0")`, `log.MarkUpdateReady("0.5.0")`, switch to Stable, check → `log.UpdateReady` false)
  - `AppUpdateCheckerTests.The_first_check_does_not_forget_a_download`
  - `UpdaterLogTests.Forget_download_hides_the_ready_update`
  - `UpdaterLogTests.Forget_download_while_downloading_stops_offering_it`
  - `UpdaterLogTests.A_late_ready_for_the_forgotten_version_is_not_offered`
  - `UpdaterLogTests.The_same_version_found_again_on_the_new_channel_is_offered` (forget 0.5.0, `MarkAvailable("0.5.0")`, `MarkUpdateReady("0.5.0")` → Ready)
  - `UpdaterLogTests.Forget_download_with_nothing_downloaded_changes_nothing`
- [ ] **Step 3:** Run `dotnet test tests/DiffusionNexus.Studio.Electron.Tests`. Expected: FAIL (types missing).
- [ ] **Step 4:** Copy the four source files and make the changes above, then do the wiring.
- [ ] **Step 5:** Run `dotnet build DiffusionNexus.Studio.slnx` (0 warnings) and `dotnet test DiffusionNexus.Studio.slnx`. Expected: PASS, including the copied `BridgeEmit()` test.
- [ ] **Step 6:** Commit `feat: app updater copied from the installer, installs only on request (#1)` and push.

### Task 4: Updates page with the two radios

**Files:**
- Modify: `src/DiffusionNexus.Studio.Electron/Components/Pages/Updates.razor` (replaces the placeholder), `wwwroot/app.css` if a rule is missing
- Test: `tests/DiffusionNexus.Studio.Electron.Tests/Components/UpdatesPageTests.cs` (bunit; follow the installer's `Tests/Components` page tests for how fixtures register services)

**Interfaces:**
- Consumes: `IUpdateChannelService` (Task 2), `UpdaterLog`, `AppUpdateChecker`, `AppVersion`, `ElectronHost` (Tasks 1 and 3).

**Content (copy from the installer's `Components/Pages/Home.razor`, then remove the catalog):**
- `@page "/"`.
- Section "Update channel": the radio `foreach` over `Stable`/`Preview`, keyed on `(channel, _radioGeneration)` as in the installer.
  - `disabled` when `Source == Environment || _busy || _switchBusy`.
  - Hint text: "Preview gets new builds before everyone else. Switching back to Stable keeps a newer Preview build until Stable catches up."
  - Environment note: "Set by DIFFUSIONNEXUS_CATALOG_CHANNEL for this run; the saved setting is not in effect."
  - When `IgnoredEnvironmentValue` is set: "DIFFUSIONNEXUS_CATALOG_CHANNEL is set to '{value}', which is neither Stable nor Preview, so it is ignored."
  - When `SettingsWereReset`: "The saved settings could not be read, so the channel was reset to Stable."
- Section with one `update-row` "App" (`v@AppVersion.Display`, the installer's `AppStatusText` logic), "Check for updates", and "Restart and install" when `Log.UpdateReady`. That button calls `Electron.AutoUpdater.QuitAndInstall(false, true)`, as the installer does.
- Section "Updater log", as in the installer.
- `SetChannelAsync(channel)`: `_switchBusy = true`; `await Channels.SwitchAsync(channel)`; on exception `_channelError = $"The channel could not be saved: {ex.Message}"` and `_radioGeneration++`; on success `await AppUpdates.CheckAsync()`; finally `_switchBusy = false`.
- Subscribe to `Log.Changed` and `Channels.Changed` with `InvokeAsync(StateHasChanged)`, and unsubscribe in `Dispose`.
- Outside Electron, the header line says: "Running as a plain web app - the app updater works only in an installed build."

- [ ] **Step 1:** Write bunit tests:
  - `Shows_both_channels_with_the_current_one_checked`
  - `Clicking_preview_switches_then_checks` (fake channel service records Switch; fake shell `Calls` ends with `"check"`)
  - `A_failed_save_shows_the_reason_and_keeps_stable_checked`
  - `Radios_are_disabled_under_the_environment_override_and_the_note_names_the_variable`
  - `An_ignored_environment_value_is_named`
  - `A_reset_settings_file_is_mentioned`
  - `Restart_and_install_shows_only_when_an_update_is_ready`
  - `Restart_and_install_disappears_after_a_channel_switch_forgets_the_download`
- [ ] **Step 2:** Run the tests. Expected: FAIL.
- [ ] **Step 3:** Write the page.
- [ ] **Step 4:** Run `dotnet build DiffusionNexus.Studio.slnx` (0 warnings) and `dotnet test DiffusionNexus.Studio.slnx`. Expected: PASS.
- [ ] **Step 5:** Look at it on screen.
  1. `dotnet run --project src/DiffusionNexus.Studio.Electron` and open the printed URL in a browser window placed on the BenQ.
  2. Take a screenshot.
  3. Expected: the layout of the sketch in the spec, with radios, App row, button and log; the radios switch and survive a reload.
- [ ] **Step 6:** Commit `feat: updates page with Stable/Preview radios (#1)` and push.

### Task 5: Release plan script (branch and version rules)

**Files:**
- Create: `Scripts/Resolve-ReleasePlan.ps1`, `Scripts/Tests/TestKit.ps1`, `Scripts/Tests/Resolve-ReleasePlan.Tests.ps1`

**Interfaces:**
- Produces: `pwsh Scripts/Resolve-ReleasePlan.ps1 -Kind <test|preview|stable> -Branch <name> [-Version <text>] [-StableTags <comma-separated vX.Y.Z>] [-RepoRoot <path>]`.
  - It reads tags with `git -C $RepoRoot tag --list 'v*'`.
  - `-StableTags` comes from the workflow (`gh release list --json tagName,isPrerelease,isDraft`, Stable = not prerelease and not draft). Passed in so the script needs no network and the tests need no `gh`.
  - On success it prints `version=X.Y.Z` and `tag=vX.Y.Z` lines, appends the same lines to `$env:GITHUB_OUTPUT` when that variable is set, and exits 0.
  - On refusal it writes `::error::<message>` and exits 1.

**Rules (in this order, each with its own message):**
1. **Normalise `-Version`:** trim, strip one leading `v`. Empty stays empty.
2. **Branch:**
   - `test` → any branch;
   - `preview` → `main` only;
   - `stable` → `main`, or `hotfix/*` when `git merge-base --is-ancestor <highest Stable tag> HEAD` succeeds. With no Stable release yet, `hotfix/*` is refused ("there is no Stable release to fix yet").
3. **Empty version:**
   - on `main` and any non-hotfix test branch → highest plain tag + 1 patch, or `0.1.0` when there are none;
   - on `hotfix/*` → highest Stable tag + 1 patch.

   A plain tag matches `^v\d+\.\d+\.\d+$`; other tags are ignored. Compare as `[version]`.
4. **Version format:** must match `^\d+\.\d+\.\d+$`. Otherwise refused, naming the plain-version rule and why a suffix is not allowed.
5. **Preview/stable only:**
   - the tag must not exist;
   - on `main` it must be higher than every plain tag;
   - on `hotfix/*` it must be higher than every Stable tag.

   A test build skips this step.

- [ ] **Step 1:** Write `TestKit.ps1`, modelled on the installer's `Scripts/Tests/TestKit.ps1`:
  - a fixture git repo in a temp folder whose name contains a space, an apostrophe and square brackets;
  - helpers `New-RepoFixture`, `Add-Commit`, `Add-Tag`, `New-Branch`, `Invoke-Plan` (runs the script in a child `pwsh`, paths passed through environment variables, never pasted into command text), and `Assert-Equal`/`Assert-Match` that count passes and failures;
  - exit code = failures.
- [ ] **Step 2:** Write the cases in `Resolve-ReleasePlan.Tests.ps1`:
  - first release on main, empty version → `0.1.0`
  - main with `v0.1.0`,`v0.2.0`, empty → `0.2.1`
  - non-plain tags `v1.0.0-rc1`, `nightly` are ignored → still `0.2.1`
  - `v0.4.0` and ` 0.4.0 ` → `0.4.0`
  - `0.4`, `0.4.0-beta` refused (format)
  - preview from `feature/x` refused (branch); test build from `feature/x` with empty version → next patch
  - existing tag refused; a version not above the highest tag on main refused
  - hotfix: Stable `v0.4.0`, Preview `v0.5.0`, branch `hotfix/crash` from `v0.4.0`, stable, empty → `0.4.1`; `0.4.1` explicit accepted; `0.4.0` refused; preview from hotfix refused
  - hotfix branch not containing the latest Stable tag → refused
  - hotfix with no Stable release → refused
  - with `GITHUB_OUTPUT` set to a temp file → the file holds both lines
- [ ] **Step 3:** Run `pwsh -NoProfile -File Scripts/Tests/Resolve-ReleasePlan.Tests.ps1`. Expected: non-zero exit (script missing).
- [ ] **Step 4:** Write `Resolve-ReleasePlan.ps1`.
- [ ] **Step 5:** Run the tests again. Expected: exit code 0, all cases pass.
- [ ] **Step 6:** Commit `feat: release plan script with branch and version rules (#1)` and push.

### Task 6: Licence gate, notices and package inventory

**Files:**
- Create: `Scripts/LicensePolicy.ps1`, `Scripts/Generate-ThirdPartyNotices.ps1` (from the installer, adapted), `Scripts/license-data/{supplements.json,allowed-licenses.json,license-urls.json,exceptions.json,npm-inventory.json,texts/*}`, `THIRD-PARTY-NOTICES.txt`, `PACKAGE-INVENTORY.md`, `Services/ThirdPartyNotices.cs` (from the installer), `Components/Pages/Licenses.razor` (from the installer), `docs/third-party-licenses.md`, `Scripts/Tests/LicensePolicy.Tests.ps1`
- Modify: the Electron `.csproj` (embed and copy `THIRD-PARTY-NOTICES.txt`, as the installer's does)

**Interfaces:**
- Produces, in `Scripts/LicensePolicy.ps1` (dot-sourced):
  - `Test-LicenseExpression([string]$Expression, [string[]]$Allowed) -> bool`. SPDX expression: `OR` → any side allowed; `AND` → both; `WITH <exception>` → the licence before `WITH` decides; parentheses supported. Ids compared case-insensitively.
  - `Resolve-LicenseFromUrl([string]$Url, [hashtable]$Map) -> string|null`. URL compared after trimming and dropping a trailing `/`.
  - `Find-LicenseException([string]$Name, [string]$Version, [object[]]$Exceptions) -> object|null`. An entry matches on `package` (exact, case-insensitive) and `version` (exact or `*`).
- Produces, from the generator:
  - **Shipped notices:** `THIRD-PARTY-NOTICES.txt`, for the Electron project's restore graph plus runtime packs, Electron and npm.
  - **Full inventory:** `PACKAGE-INVENTORY.md`, one table row per package: `| Package | Version | Licence | Source (nuget/npm/tool) | Used by (project names or "setup.exe"/"build") | Ships (yes/no) | Status (allowed / exception: <reason>) |`. It covers every project under `src/` and `tests/` (each one's `obj/project.assets.json`, transitive included, `DiffusionNexus.` prefix excluded), the npm inventory, and the `supplements.json` entries.
  - **Exit codes:** `-Check` exits 1 with `::error::` on any of these:
    - a licence not allowed and without an exception;
    - a NuGet package with neither a licence expression nor a mapped URL;
    - `THIRD-PARTY-NOTICES.txt` or `PACKAGE-INVENTORY.md` not matching what it would generate.
  - **npm drift:** with `-RefreshNpm -Check`, a fresh npm scan that differs from the committed inventory writes `::warning::` and is not a failure; a disallowed npm licence still fails. Without `-Check`, `-RefreshNpm` rewrites the npm inventory and both outputs.

**Data (decided):**
- **`allowed-licenses.json`:** the eleven ids from Global Constraints.
- **`license-urls.json`:** start empty `{}`. The executor may add an entry only when the URL's text is a licence on the allow-list; check it by opening the URL. Expect `xunit.abstractions` (`https://raw.githubusercontent.com/xunit/xunit/master/license.txt` → `Apache-2.0`).
- **`exceptions.json`** holds exactly these two entries, with `"decidedBy": "owner"` and `"date": "2026-12-07"`:
  - `{ "package": "Chromium and Node.js components in Electron", "version": "*", "license": "various (see LICENSES.chromium.html)", "reason": "Shipped inside the Electron runtime; electron-builder installs their complete notices beside the exe." }`
  - `{ "package": "7-Zip nsis7z plugin", "version": "*", "license": "LGPL-2.1-only", "reason": "Unpacks the app inside the setup.exe; an unmodified separate plugin of electron-builder's NSIS resources, licence text shipped." }`
- **`supplements.json` (`supplements` array):** each entry gets a `license` and `"source": "tool"`/`"bundled"`. Entries:
  - the installer's two (Electron MIT; .NET runtime MIT);
  - "Chromium and Node.js components in Electron" and "7-Zip nsis7z plugin", whose licences match the two exceptions;
  - `.NET SDK` (MIT, build);
  - `electron-builder` (MIT, build);
  - `NSIS` (Zlib, ships in setup.exe).

  Licence texts go in `texts/` (add `LGPL-2.1.txt` and `Zlib.txt`).
- `excludePrefixes`: `["DiffusionNexus."]`; `npmExcludePrefixes`: as in the installer.
- **Unknown licence:** a licence not allowed and without an exception is never fixed by the executor. Stop and report it to the owner with the package, its licence and who pulls it in.

- [ ] **Step 1:** Write `LicensePolicy.Tests.ps1` (plain pwsh, TestKit asserts):
  - `MIT` allowed
  - `GPL-3.0-only` not allowed
  - `MIT OR GPL-3.0-only` allowed
  - `MIT AND LGPL-2.1-only` not allowed
  - `(Apache-2.0 OR MIT) AND BSD-3-Clause` allowed
  - `Apache-2.0 WITH LLVM-exception` allowed
  - `mit` allowed (case)
  - URL map hits with and without a trailing slash
  - exception matched by `*` and by exact version, and not matched by another version
- [ ] **Step 2:** Run it. Expected: non-zero exit.
- [ ] **Step 3:** Write `LicensePolicy.ps1`. Run the test again. Expected: exit 0.
- [ ] **Step 4:** Copy and adapt the generator:
  - default `-ProjectDir` → `src/DiffusionNexus.Studio.Electron`;
  - texts naming "DiffusionNexus Studio";
  - no `-AllowLocalSdk`;
  - add the inventory output, the all-projects scan, the gate and the npm-drift warning described above.
- [ ] **Step 5:** Run `dotnet restore DiffusionNexus.Studio.slnx`, `dotnet publish src/DiffusionNexus.Studio.Electron -c Release`, then `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -RefreshNpm`. Expected: both outputs written. Then run `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check`. Expected: "current", exit 0. If the gate names a package, add a URL mapping only under the rule above; otherwise stop and report.
- [ ] **Step 6:** Prove that the gate actually fails.
  1. Temporarily add `<PackageReference Include="FluentAssertions" Version="8.0.0" />` to `Core.Tests` and restore.
  2. Run `-Check`. Expected: exit 1, `::error::` naming FluentAssertions 8.0.0 and its licence.
  3. Revert and restore.
- [ ] **Step 7:** Add the Licences page (`/licenses`, copy of the installer's, wording for Studio) and `ThirdPartyNotices`. Add the csproj embed/copy items.
- [ ] **Step 8:** Write `docs/third-party-licenses.md`, adapted from the installer's: what ships, the allow-list, URL mappings versus exceptions, that new exceptions are the owner's decision, and how to regenerate.
- [ ] **Step 9:** Run `dotnet build` (0 warnings) and `dotnet test DiffusionNexus.Studio.slnx`. Expected: PASS. Then run `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check`. Expected: exit 0.
- [ ] **Step 10:** Commit `feat: licence gate, notices and package inventory (#1)` and push.

### Task 7: Packaging script and the two workflows

**Files:**
- Create: `Scripts/Build-Package.ps1`, `.github/workflows/build.yml`, `.github/workflows/release.yml`, `.github/dependabot.yml`

**Interfaces:**
- Consumes: `Resolve-ReleasePlan.ps1` (Task 5), `Generate-ThirdPartyNotices.ps1` (Task 6).
- Produces: `pwsh Scripts/Build-Package.ps1 -Version X.Y.Z -Kind <test|release> -OutDir <path>`. It leaves in `-OutDir` either the setup exe alone (test), or the exe, its `.blockmap` and `latest.yml` (release). It also leaves the refreshed `THIRD-PARTY-NOTICES.txt` / `PACKAGE-INVENTORY.md` / `npm-inventory.json` under `-OutDir/licence-inventory/` whenever they differ from the committed ones.

**`Build-Package.ps1` steps:**
1. Clear `src/DiffusionNexus.Studio.Electron/bin/Release/net10.0/win-x64/publish`. The reason is in the installer's `New-Release.ps1`: stale files survive a publish.
2. `dotnet publish ... -c Release -p:Version=$Version` (local builder config).
3. `Generate-ThirdPartyNotices.ps1 -RefreshNpm`. If either output changed, publish again (step 2), so the shipped notices match the shipped npm tree, and copy the three files to `licence-inventory/`.
4. **Kind `test`:** copy `DiffusionNexus-Studio-Setup-$Version.exe` to `-OutDir`. Done. A test build has no `app-update.yml` and so never updates itself.
5. **Kind `release`:** do the installer's `New-Release.ps1` Step 2/3 (lines 264-309):
   - generate `electron-builder.publish.json` from `Properties/electron-builder.json`, setting `electronVersion` from the csproj, `appId = 'diffusion-nexus-studio'`, `buildVersion`, `copyright`, `extraResources = 'bin/**/*'` and `directories`;
   - run `npx electron-builder --config=./electron-builder.publish.json --publish never` in the publish folder;
   - throw if `win-unpacked/resources/app-update.yml` is missing;
   - copy exe, `.blockmap` and `latest.yml` to `-OutDir`, throwing on any missing file.

**`build.yml`:**
- on `push` to `main`, `feature/**`, `bugfix/**`, `hotfix/**`, and `pull_request` to `main`;
- `windows-latest`, `actions/checkout@v4` with `fetch-depth: 0` (script tests need git), `actions/setup-dotnet@v4` with `global-json-file: global.json`;
- steps:
  1. script tests (loop over `Scripts/Tests/*.Tests.ps1` as the installer's `build.yml` does);
  2. `dotnet restore`;
  3. `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check`;
  4. `dotnet build -c Release --no-restore`;
  5. `dotnet test -c Release --no-build`.
- `permissions: contents: read`. No secrets.

**`release.yml`:**
- `name: Release`, `on: workflow_dispatch` with inputs:
  - `version` (string, required false, description "Version X.Y.Z. Empty = next patch after the last tag (last Stable tag on a hotfix branch).");
  - `kind` (choice, default `test`, options `test`, `preview`, `stable`, description "test = setup.exe to download, no tag · preview = GitHub pre-release, the Preview channel gets it · stable = full release, everyone gets it").
- **Job `build`** (`contents: read`, `windows-latest`):
  1. checkout with `fetch-depth: 0`;
  2. setup-dotnet;
  3. read Stable tags with `gh release list --limit 200 --json tagName,isPrerelease,isDraft` (`GH_TOKEN: ${{ github.token }}`);
  4. `Resolve-ReleasePlan.ps1 -Kind ${{ inputs.kind }} -Branch ${{ github.ref_name }} -Version "${{ inputs.version }}" -StableTags <list>`. Pass the inputs through `env:`, not pasted into the script text;
  5. script tests, restore, `Generate-ThirdPartyNotices.ps1 -Check`, build, test;
  6. `Build-Package.ps1 -Kind (test → test, else release)`;
  7. `actions/upload-artifact@v4`: the package files (`retention-days: 14` for test) and, when present, `licence-inventory/` with a `::warning::` saying to commit it.

  Outputs: `version`, `tag`, `sha` (`github.sha`).
- **Job `release`** (`needs: build`, `if: inputs.kind != 'test'`, `permissions: contents: write`, `windows-latest`):
  1. download the artifact;
  2. `gh release create $tag <exe> <exe>.blockmap latest.yml --repo ${{ github.repository }} --target $sha --title $version --generate-notes` plus `--prerelease` for preview, or `--latest` for stable;
  3. on failure, `::error::` telling to check whether the tag exists before re-running.
- **`concurrency: release`**, so two runs can't race for the same version.

**`dependabot.yml`:** `nuget` (directory `/`) and `github-actions`, weekly.

- [ ] **Step 1:** Write `Build-Package.ps1`. Run it locally with `-Kind test -Version 0.0.1 -OutDir <scratch>`. Expected: `DiffusionNexus-Studio-Setup-0.0.1.exe` in the out dir, no `app-update.yml` in `win-unpacked/resources`.
- [ ] **Step 2:** Run with `-Kind release -Version 0.0.1 -OutDir <scratch2>`. Expected:
  - exe, `.blockmap` and `latest.yml` present;
  - `latest.yml` says `version: 0.0.1`;
  - `win-unpacked/resources/app-update.yml` names `owner: Into-The-Latent` and `repo: DiffusionNexus.Studio`.
- [ ] **Step 3:** Install the test exe from Step 2 (release kind) on this PC.
  1. Start it and put its window on the BenQ.
  2. Expected:
     - the title reads "DiffusionNexus Studio";
     - the App row says v0.0.1;
     - "Check for updates" answers without hanging (with no releases yet, an error or "no update" in the log is the expected answer);
     - the log says "Following Stable app releases.".
  3. Uninstall it afterwards via Windows Settings.
- [ ] **Step 4:** Write the three workflow files.
  - If `actionlint` is available (`actionlint --version`), run it on `.github/workflows`. Expected: no errors.
  - Otherwise check the YAML parses: `pwsh -c "Get-Content .github/workflows/release.yml -Raw | ConvertFrom-Yaml"`, or Python `yaml.safe_load`.
- [ ] **Step 5:** Commit `feat: release button and CI workflows (#1)` and push. Then watch the PR's `build` run with `gh run watch`. Expected: green. A red run is fixed on this branch before going on.

### Task 8: Docs, review, PR

**Files:**
- Modify: `CLAUDE.md` (complete version), `README.md`

**`CLAUDE.md`** covers:
- build and test commands;
- the layout;
- the release button: how to use it, the branch and version rules, hotfix flow, promoting by unticking pre-release;
- that `release.yml` only appears in the Actions tab once it is on `main`;
- the licence gate and who decides exceptions;
- "plain version only" and "appId never changes";
- where the updater came from (installer files and date), so a future fix to one can be carried to the other.

**`README.md`:** what Studio is, how to install the first time (download the setup from Releases), the two channels.

- [ ] **Step 1:** Write both files.
- [ ] **Step 2:** Run `dotnet build` (0 warnings), `dotnet test DiffusionNexus.Studio.slnx`, every `Scripts/Tests/*.Tests.ps1`, and `Generate-ThirdPartyNotices.ps1 -Check`. Expected: all green. Paste the summary lines into the PR body.
- [ ] **Step 3:** Commit `docs: CLAUDE.md and README for slice 1 (#1)`, push, and open the PR: `gh pr create --base main --title "Slice 1: app updater, release button, licence gate" --body ...`. The body says `Closes #1`, lists the tasks, the test evidence and the manual checks done, and ends with the Claude Code attribution line.
- [ ] **Step 4:** Code review. Run a fresh Opus subagent at high effort with the diff (`git diff main...HEAD`) and this plan, not the implementer's opinion. Verify each finding, fix the confirmed ones on the branch, and repeat for up to 3 rounds (owner's rule). Each round's fixes are pushed.
- [ ] **Step 5:** Ask the owner to merge. Do not merge without an explicit go.

## After the merge (owner's call, not part of executing this plan)

- Run Actions → Release → Run workflow with `kind = test` once, and check the artifact.
- Cut the first Preview release (`0.1.0`), then a second (`0.1.1`), to see an installed 0.1.0 offer, download and install 0.1.1 on the button. This is the end-to-end proof of the updater. It needs the owner's go, because releases are public.

## Out of scope

- Database migration, features, the model catalog, the SDK, code signing.
- Changing the installer; issue Into-The-Latent/DiffusionNexus.Installer#84 tracks its install-on-quit fix.
- A promote button.
- Scanning electron-builder's transitive npm tree or GitHub Actions for licences.
