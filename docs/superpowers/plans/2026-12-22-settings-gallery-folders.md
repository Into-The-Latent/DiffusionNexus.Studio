# Plan: Settings, the gallery folders (#73)

Design: `docs/superpowers/specs/2026-12-22-gallery-milestone-design.md` ("#73"). Branch `feature/73-settings-gallery-folders`
(exists, from `main`). One PR for the issue.

## Goal

A section "Gallery folders" on the Settings page: show the `galleryFolders` list of `settings.json`, add a folder, switch
one off and on, remove one, say which are not there, and remove all dead entries with one button. It is the LoRA folders
section (#42) without the downloads parts, plus the clean-up button.

## Decided (do not reopen)

- **Pattern to follow, line by line where it fits:** `src/DiffusionNexus.Studio.Electron/Components/Pages/Settings/LoraFoldersSection.razor`
  (the queue of steps `Queue`, `EditAsync`, `Post`, `StartLook` / `LookAsync`, the `_raising` guard, reading again on
  `WindowFocus.Returned`, on a new import phase and on the change signal). Its tests are the pattern for the new tests:
  `tests/DiffusionNexus.Studio.Electron.Tests/Components/Settings/LoraFoldersSectionTests.cs` on `SettingsSectionContext`.
- **The list changes only through the store's edit**, never by writing a list the page kept (CLAUDE.md, "Settings: folders
  and keys").
- **No downloads column:** gallery folders take no downloads. `FolderList` is reused, not copied.
- **"No longer exists" is not "not reachable":** an entry is *gone* when its folder is not there and the root of its path
  is there. A drive or share that is away makes its folders "not reachable", never gone. Reason: the clean-up button must
  never offer to drop a folder on a stick that is unplugged.
- **The clean-up removes only what its question named** and what is still gone when the answer comes.
- No new package. No change to how other sections look or behave.

## Out of scope

The Gallery page, `IGalleryList`, anything that reads pictures (#74). Reordering the list. Folders added by themselves for
an installation.

## Tasks

Each task: build with 0 warnings (`dotnet build DiffusionNexus.Studio.slnx`), then the named tests green.

### 1. The store's edit for gallery folders

- `src/DiffusionNexus.Studio.Core/Settings/StudioSettings.cs`, `IStudioSettingsStore`: add
  `Task<IReadOnlyList<FolderSetting>> EditGalleryFoldersAsync(Func<IReadOnlyList<FolderSetting>, IReadOnlyList<FolderSetting>?> edit, CancellationToken ct = default);`
  beside `EditBaseModelFoldersAsync`, with a summary "The gallery folders' `EditLoraFoldersAsync` (#73)."
- `src/DiffusionNexus.Studio.Core/Settings/JsonStudioSettingsStore.cs`: implement it with
  `EditListAsync(GalleryFoldersKey, edit, folder => folder.Path, ct)`, exactly as `EditLoraFoldersAsync`.
- Every other implementer of the interface (find them with a build: `tests/…/Support/FakeStudioSettingsStore.cs` and any
  fake in the Core tests): implement it the way that fake implements `EditLoraFoldersAsync`, on
  `Imported.GalleryFolders`.
- New file `src/DiffusionNexus.Studio.Core/Settings/GalleryFolderChanges.cs`: a copy of `LoraFolderChanges` with the summary
  "The signal "the gallery folder list changed" (#73). A singleton: whoever changes the gallery folder list raises it
  after the save; the Gallery's list (#74) will listen." Register it in
  `HostServiceCollectionExtensions.AddStudioHostServices` beside `LoraFolderChanges` (`services.AddSingleton<GalleryFolderChanges>();`).
- Tests, in `tests/DiffusionNexus.Studio.Core.Tests/Settings/JsonStudioSettingsStoreTests.cs`, beside the
  `EditLoraFolders_…` tests and written like them: `EditGalleryFolders_ThenLoad_GivesTheSameList_InOrder`,
  `EditGalleryFolders_ToEmpty_WritesAnEmptyList_AndImportDoesNotFillIt`, `EditGalleryFolders_LeavesTheOtherKeysAlone`
  (a file with `loraFolders`, a channel and an unknown key keeps all three byte-for-value), and add `"galleryFolders"` to
  whatever table-driven test lists the keys an edit can write (search for `"loraFolders" => store.EditLoraFoldersAsync`).
- Check: `dotnet test tests/DiffusionNexus.Studio.Core.Tests --no-build --filter "FullyQualifiedName~JsonStudioSettingsStore"` passes;
  `DependencyInjectionTests` passes.

### 2. "Gone" beside "not reachable"

- `src/DiffusionNexus.Studio.Electron/Services/FolderReachability.cs`, `IFolderReachability`: add
  `Task<IReadOnlySet<string>> FindGoneAsync(IReadOnlyList<string> paths);` Summary: "The folders that no longer exist:
  not there, while the root of their path is. A folder on a drive or share that is away is not among them, nor a path
  that is blank, not a full path, or cannot be read as one. Case ignored. Never on the caller's thread; never throws for a
  path."
- Implementation in `FolderReachability`, on the thread pool like the other method. For each path: skip blank; take
  `Path.GetFullPath(path)` and `Path.GetPathRoot(full)` inside a try that catches `ArgumentException`,
  `NotSupportedException`, `PathTooLongException`, `IOException`, `UnauthorizedAccessException` (skip on any); skip when
  the path is not fully qualified (`Path.IsPathFullyQualified`) or the root is null or empty; gone when
  `!Directory.Exists(path) && Directory.Exists(root)`. The set holds the paths as they were given, `OrdinalIgnoreCase`.
- `SettingsSectionContext.HeldReachability` (tests): implement it like its `FindUnreachableAsync` (the gate, then the disk;
  it does not count as a second look).
- New tests `tests/DiffusionNexus.Studio.Electron.Tests/Services/FolderReachabilityTests.cs` (temp folders): a folder that is
  there is not gone; a missing folder under an existing temp folder is gone; a path on a drive letter that does not exist
  is not gone (pick the letter with `DriveInfo.GetDrives()`: the first of `Z`…`D` that is not in use; skip the test with
  a clear message when all are in use); blank and a relative path are not gone; a path with an illegal character does not
  throw; the set is case-insensitive.
- Check: `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --no-build --filter "FullyQualifiedName~FolderReachability"`.

### 3. `FolderList` without the downloads column, and with "gone"

`src/DiffusionNexus.Studio.Electron/Components/Pages/Settings/FolderList.razor`:

- `OnUseForDownloads` loses `EditorRequired`. The "Use for downloads" button is rendered only when
  `OnUseForDownloads.HasDelegate`. (The mark still follows `TakesDownloads`; a list without the delegate passes false.)
- `Row` gets a fifth parameter `bool Gone = false`. The `.fl-gone` span says "This folder no longer exists" when `Gone`,
  else "Not reachable right now" when `!Reachable` (unchanged), for a non-empty path only.
- Update the component's header comment to name the gallery folders as its third user.
- The LoRA and model sections stay as they are; their tests must pass unchanged.
- Check: the Settings tests pass (`--filter "FullyQualifiedName~Components.Settings"`).

### 4. `GalleryFoldersSection`

New `src/DiffusionNexus.Studio.Electron/Components/Pages/Settings/GalleryFoldersSection.razor`, built like
`LoraFoldersSection` with these differences:

- Injects `GalleryFolderChanges` instead of `LoraFolderChanges`; edits through `Settings.EditGalleryFoldersAsync`; the list
  is `settings.Imported.GalleryFolders ?? []`.
- No `DownloadFolders`, no "Use for downloads", no sort ticks, no example, no `SaveAsync`.
- Markup: `<section class="li-section" aria-labelledby="gf-heading">`, `<h2 class="li-heading" id="gf-heading">Gallery folders</h2>`,
  one `li-part` with `<FolderList Rows=… Generation="_generation" OnEnabled="SetEnabledAsync" OnRemove="at => _removing = at" />`.
- Empty list: `<p class="gf-none li-quiet">No folder listed: the Gallery has nothing to show.</p>`.
- `<p class="li-error" role="alert">` for `_error`, as the pattern.
- `li-actions`: `<button type="button" class="gf-add">Add folder…</button>` (picker title "Add a gallery folder", refusals
  through `FolderListEdit.CanAdd` / `Text` inside the edit, as the pattern), and, **only while at least one row is gone**,
  `<button type="button" class="gf-clean">Remove the folders that no longer exist (N)…</button>` with N = the number of
  rows marked gone.
- The look (`LookAsync`): asks `Reach.FindUnreachableAsync` and `Reach.FindGoneAsync` for the same paths and keeps both
  sets; only the newest look is shown, as the pattern. `Rows` passes `Reachable: !unreachable.Contains(path)` and
  `Gone: gone.Contains(path)`.
- Remove one (✕): `Dialog` "Remove this folder from the list?", confirm "Remove", `Danger="true"`, body
  `<p>Its pictures no longer show in the Gallery. No file is deleted.</p>`.
- Clean up: the button stores the rows that are gone right now (`IReadOnlyList<FolderList.At>`), and a second `Dialog`
  opens: title "Remove 1 folder from the list?" / "Remove N folders from the list?", confirm "Remove", `Danger="true"`,
  body `<p>These folders no longer exist:</p>` (singular: "This folder no longer exists:"), `<ul class="gf-gone-list">`
  with one `<li class="li-path">` per stored row in list order, then `<p>No file is deleted.</p>`.
  On confirm, as one queued step: ask `Reach.FindGoneAsync` again for the stored rows' paths; then one
  `EditGalleryFoldersAsync` that removes every entry whose place and path match a stored row (`At.IsIn`) and whose path
  is in the fresh answer; an edit that would remove nothing returns null. Then the usual: raise the change when
  something changed, take the list the edit returned, start a new look. A folder that came back meanwhile stays, silently.
  Cancel closes the dialog and changes nothing.
- Only one of the two dialogs can be open; opening one clears the other's state.
- CSS in `src/DiffusionNexus.Studio.Electron/wwwroot/app.css`, in the block of the folder lists (near `.lf-ticks`): give
  `.gf-none` what `.lf-none` has if `.lf-none` has a rule of its own (else nothing), and
  `.gf-gone-list { margin: 6px 0; padding-left: 18px; }` with its items breaking long paths (`overflow-wrap: anywhere`).
  No other new look: buttons take `.li-actions button`.
- `src/DiffusionNexus.Studio.Electron/Components/Mockups/SettingsPage.razor`: add `<GalleryFoldersSection />` after
  `<ModelFoldersSection />`.
- `LegacyImportSection.razor`, `BroughtOverText`: the gallery folders leave the count (their own section shows them now, and
  they may have been set in Studio); extend the comment above by "Nor the gallery folders (#73)". Adjust the tests of
  that text in `LegacyImportSectionTests` to the new words.
- `SettingsSectionContext`: add `internal GalleryFolderChanges GalleryFolderChanges { get; } = new();` and register it.

Tests: new `tests/DiffusionNexus.Studio.Electron.Tests/Components/Settings/GalleryFoldersSectionTests.cs`, each written like
its LoRA twin where there is one:

- `ShowsTheFolders_InOrder_WithoutADownloadsColumn` (no `.fl-use`, no `.fl-mark` anywhere)
- `NoFolders_SaysSo`
- `Add_SavesTheFolder_Enabled_AndRaisesTheChange`, `Add_Cancelled_ChangesNothing`,
  `Add_TheSameFolderInAnotherSpelling_IsRefused`, `Add_InsideAListedFolder_IsRefused`
- `SwitchOff_SavesIt`, `Remove_Asks_ThenRemovesTheEntry`, `Remove_TheLastFolder_LeavesAnEmptyList`, `Remove_Cancelled_KeepsIt`
- `AFolderThatNoLongerExists_SaysSo_AndTheButtonCountsIt` (two gone, one there: both rows say "This folder no longer
  exists", the button says "(2)")
- `NoGoneFolder_NoCleanUpButton`
- `AFolderOnADriveThatIsAway_IsNotReachable_NotGone` (use a fake `IFolderReachability` for this one test class, or extend
  `HeldReachability` with settable answers: unreachable but not gone → the row says "Not reachable right now", no button)
- `CleanUp_Asks_NamesEveryFolder_ThenRemovesThem_AndRaisesTheChangeOnce`
- `CleanUp_Cancelled_KeepsThem`
- `CleanUp_AFolderThatCameBackMeanwhile_Stays` (create the folder while the dialog is open)
- `CleanUp_AnEntryAddedMeanwhile_Stays` (the file gets another gone folder while the dialog is open: it was not named, it stays)
- `AnEmptyEntry_IsNeverCountedAsGone_AndCanBeRemoved`
- `ASaveThatFails_SaysWhy_AndShowsTheOldState`
- `AnImportAfterTheSectionOpened_IsNotLostByAnAdd`, `TheWindowReturning_ReadsTheSettingsAgain`,
  `ItsOwnChange_DoesNotReadInALoop`
- In the tests of the Settings page (search for a test that renders `SettingsPage` or lists its sections, e.g.
  `MockPagesTests`): the page holds the "Gallery folders" section.

Check: `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --no-build --filter "FullyQualifiedName~Components.Settings"`
and the whole solution: `dotnet test DiffusionNexus.Studio.slnx --no-build`.

### 5. Documents

- `CLAUDE.md`, "Settings: folders and keys": the page also shows the gallery folders (#73); a bullet with the rules that
  are new: `EditGalleryFoldersAsync` is the only way to change the list; whoever changes it raises `GalleryFolderChanges`;
  gone versus not reachable (`IFolderReachability.FindGoneAsync`) and that the clean-up removes only what its question
  named and what is still gone. In the sentence about the import section's count, take the gallery folders out.
- The design document, under "#73": an "As built" paragraph when something differs from this plan.

## What "done" means

All tasks checked; `dotnet build DiffusionNexus.Studio.slnx` with 0 warnings; `dotnet test DiffusionNexus.Studio.slnx
--no-build` green; the script tests and `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check` green; commits pushed to the
branch, one per task.
