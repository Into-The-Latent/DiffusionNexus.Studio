# The download system (#43) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Civitai model link pasted into the search box on any page ends as a LoRA in the right folder and in the LoRA Viewer, through one download system every later page will use.

**Architecture:** Two new projects. `DiffusionNexus.Studio.Civitai` is a port of the old app's Civitai client and gateway. `DiffusionNexus.Studio.Downloads` holds the queue: it knows jobs (one file each), not Civitai and not LoRAs; a transport seam wraps the Installer SDK's `FileDownloader.DownloadResumableAsync`, and a handler per kind says what happens when a file has arrived. The library's write side goes into `DiffusionNexus.Studio.Data`. The shell gets one dialog, one panel and a live footer.

**Tech Stack:** .NET 10, Blazor Server in Electron.NET, EF Core SQLite, `DiffusionNexus.Installer.SDK.Services` 2.8.0, xUnit 2.9.3, bunit 2.15.2, FluentAssertions 7.2.2, Moq.

**Spec:** `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md`, issue #43 (`gh issue view 43 -R Into-The-Latent/DiffusionNexus.Studio`), and the mockup's screens "2 Downloads" (`.superpowers/brainstorm/downloads-mockup/index.html`, open it in a browser to see the layout; `mock.css` holds the sizes).

## Global Constraints

- `CLAUDE.md` is binding. Build with 0 warnings, then the tests, after every task.
- **One way in.** Nothing outside `DiffusionNexus.Studio.Downloads` opens a connection for a file, writes a downloaded file or keeps a list of downloads. Nothing outside `DiffusionNexus.Studio.Civitai` calls Civitai's API (the key check of #42 is the one exception and stays as it is).
- A key in plain text never reaches HTML, a log, an exception message, a URL, `ToString()` or a file. The queue's file holds no key: the key is read from `IApiKeys` when a transfer starts.
- A file has its final name only when it is complete and, where a hash is known, the hash is right. A file that is already there is never replaced.
- New packages: only `DiffusionNexus.Installer.SDK.Services` 2.8.0 (and what it brings). Regenerate the inventory (`pwsh Scripts/Generate-ThirdPartyNotices.ps1`, no `-RefreshNpm`); the licence gate must pass. A package the gate refuses: stop and report.
- Content mode: every list that can show something NSFW goes through `ContentRules` and says "N hidden by SFW mode". In SFW mode no NSFW picture is shown anywhere, also not as a thumbnail in the panel or the dialog.
- No library or network call in the static prerender. Pages and shell parts read in the circuit.
- Blocking questions use `Components/Shared/Dialog.razor`; what was just done uses `Toast`. The one JavaScript file is `wwwroot/shell.js`.
- Texts given in this plan are copy: verbatim.
- Tests never call the real Civitai or download a real file. Task 9's check is the one place that does, anonymously, with a public file.
- Never use the owner's settings, library or LoRA folders: a run of the app sets `DIFFUSIONNEXUS_STUDIO_DATA` to a scratch folder, and its LoRA folder is a scratch folder too.

## Review Focus

1. Studio is closed (or killed) while two downloads run: after the next start both go on from where they were, none starts twice, and the queue's file is never half-written.
2. The same version asked for twice, quickly, from two windows: one job.
3. A download finishes while its target folder was removed or its drive pulled: the job fails with a sentence, the part is kept, "Try again" works when the folder is back.
4. A file name from Civitai that is not a valid Windows name, is `CON`, ends in a dot, or tries to leave the folder (`..\x.safetensors`): it is made safe, and nothing is ever written outside the target folder.
5. Civitai answers with "too many requests" during a link lookup: the box says "Civitai asks to wait a moment" and tries again by itself; it never hammers.

## File Structure

| Path | Responsibility |
|---|---|
| `src/DiffusionNexus.Studio.Civitai/` (new project) | The port: `CivitaiClient`, `CivitaiApiGateway`, pacer, cooldown, cache, `Models/`, `CivitaiLinkQuery`, `CivitaiNsfw`, `AddStudioCivitai()` |
| `tests/DiffusionNexus.Studio.Civitai.Tests/` (new) | The ported tests |
| `src/DiffusionNexus.Studio.Downloads/` (new project) | `DownloadJob`, `IDownloads` / `Downloads` (queue), `DownloadsFile` (persistence), `IFileTransport` / `SdkFileTransport`, `CollisionPolicy`, `DownloadNames`, `DownloadFailure`, `IDownloadKindHandler`, `Civitai/` (`ICivitaiOffers`, `LoraDownloadHandler`), `AddStudioDownloads()` |
| `tests/DiffusionNexus.Studio.Downloads.Tests/` (new) | Their tests |
| `src/DiffusionNexus.Studio.Core/Library/LoraToAdd.cs` (new) | The plain data of a downloaded LoRA, for the library |
| `src/DiffusionNexus.Studio.Data/Library/LoraLibraryWriter.cs` (new), `LoraLibrary.cs` (modify) | `ILoraLibrary.AddDownloadedAsync`, `GetInstalledAsync` |
| `src/DiffusionNexus.Studio.Electron/Components/Downloads/` (new) | `DownloadDialog.razor`, `DownloadsPanel.razor`, `DownloadRow.razor`, `DownloadsFooterCell.razor` |
| `src/DiffusionNexus.Studio.Electron/Services/Downloads/` (new) | `DownloadPrompt` (scoped: which dialog is open), `DownloadsPanelState` (scoped), `CivitaiLinkSearchSource`, `NewLoraMarks` |
| `Components/Layout/MainLayout.razor`, `ShellFooter.razor`, `AppSearchBox.razor`, `SearchResultList.razor`, `Services/SearchIndex.cs` (modify) | The shell parts |
| `Components/Pages/Settings/DownloadsSection.razor` (new) | "At the same time" |
| `nuget.config` (new), `.github/workflows/*.yml` (modify) | The package feed |

---

### Task 1: The Civitai project

**Files:** create `src/DiffusionNexus.Studio.Civitai/` and `tests/DiffusionNexus.Studio.Civitai.Tests/`; add both to `DiffusionNexus.Studio.slnx`.

Port, from the old app (read only, never edit there): every file of `E:\Repos\DiffusionNexus\DiffusionNexus.Civitai\` except `CivitaiBaseModelCatalog.cs` / `ICivitaiBaseModelCatalog.cs` (they come with #44); `DiffusionNexus.UI\Services\CivitaiGatewayServiceCollectionExtensions.cs` as `AddStudioCivitai()`; `DiffusionNexus.UI\Services\CivitaiBrowser\CivitaiLinkQuery.cs` with `DiffusionNexus.UI\Services\CivitaiUrlParser.cs`; `DiffusionNexus.UI\Services\CivitaiBrowser\CivitaiNsfwPolicy.cs` as `CivitaiNsfw`. And their tests from `E:\Repos\DiffusionNexus\DiffusionNexus.Tests\`: everything in `Civitai\` that tests a ported type, plus `Services\CivitaiUrlParserTests.cs`, `Viewer\CivitaiLinkQueryTests.cs`.

Decisions:
- Namespace `DiffusionNexus.Studio.Civitai` (and `.Models`). The code is a copy: change namespaces and usings, nothing else, unless the build demands it. The comments stay (they hold the reasons). `InternalsVisibleTo` the new test project, as the old `AssemblyInfo.cs` does for its tests.
- A test that needs a type that was not ported (a view model, the base-model catalog) is left out; list those in the report.
- `CivitaiNsfw` judges with Studio's `NsfwLevel` / `LoraNsfwRules` where the old policy used the old app's `NsfwPolicy`; the old tests' expectations stay the measure. If they cannot be met with Studio's rules, stop and report.
- `AddStudioCivitai()` registers the gateway as `ICivitaiClient` and the keyed "background" lane, as the old extension does. `Program.cs` calls it.
- The project references `Microsoft.Extensions.DependencyInjection.Abstractions` at the version Core uses, nothing else.

- [ ] **Step 1:** Create the projects, copy and adapt the files and tests.
- [ ] **Step 2:** `dotnet build DiffusionNexus.Studio.slnx` (0 warnings); `dotnet test tests/DiffusionNexus.Studio.Civitai.Tests`: all pass. Report how many tests came over and which were left out.
- [ ] **Step 3:** `DependencyInjectionTests`: `ICivitaiClient` resolves. Licence gate `-Check` passes (regenerate the inventory if the new projects changed it).
- [ ] **Step 4:** Commit: `feat: the Civitai client and gateway, ported from the old app (#43)`

### Task 2: The package feed and the Downloads project

**Files:** create `nuget.config`, `src/DiffusionNexus.Studio.Downloads/DiffusionNexus.Studio.Downloads.csproj`, `tests/DiffusionNexus.Studio.Downloads.Tests/`; modify every workflow under `.github/workflows/` that restores, `Scripts/Build-Package.ps1` if it restores without the environment, `PACKAGE-INVENTORY.md`, `THIRD-PARTY-NOTICES.txt`, `Scripts/license-data/*` only as the gate requires.

Decisions:
- `nuget.config` is the installer repo's (`E:\Repos\DiffusionNexus.Installer\nuget.config`): nuget.org plus `github-littlegod` with `%GITHUB_PACKAGES_TOKEN%`. On this PC that variable is set. In the workflows the restore, build, test and licence steps get `env: GITHUB_PACKAGES_TOKEN: ${{ secrets.PACKAGES_READ_TOKEN }}`, as `E:\Repos\DiffusionNexus.Installer\.github\workflows\build.yml` does.
- The Downloads project references Core, the Civitai project and `DiffusionNexus.Installer.SDK.Services` **2.8.0** exactly. The Electron project references Downloads.
- **If 2.8.0 cannot be restored** (not published yet): stop this task and report; do not point at another version or at source.

- [ ] **Step 1:** Make the changes; `dotnet restore` succeeds.
- [ ] **Step 2:** Regenerate the inventory; `-Check` passes. Name every new package and its licence in the report.
- [ ] **Step 3:** Build 0 warnings; all tests pass; the script tests pass.
- [ ] **Step 4:** Commit: `chore: the Downloads project and the Installer SDK package (#43)`

### Task 3: The queue

**Files:** in `src/DiffusionNexus.Studio.Downloads/`: `DownloadJob.cs`, `Downloads.cs`, `DownloadsFile.cs`, `IFileTransport.cs`, `CollisionPolicy.cs`, `DownloadNames.cs`, `DownloadFailure.cs`, `IDownloadKindHandler.cs`; `src/DiffusionNexus.Studio.Core/Settings/` (the `downloadsAtOnce` field and its save, as Task 1 of #42 did it); tests beside them.

**Interfaces — Produces:**

```csharp
public enum DownloadKind { Lora }                       // #46 adds the model kinds
public enum DownloadAuth { None, Civitai, HuggingFace } // which key the transfer may send
public enum DownloadState { Queued, Running, Paused, Failed, Done }
public enum DownloadFailureKind { None, NeedsKey, Refused, Gone, NoSpace, FolderUnusable, Connection, Damaged, Other }

/// What a page hands over: one file.
public sealed record DownloadRequest
{
    public required string Key { get; init; }            // what makes two requests the same download ("civitai:file:123")
    public required string Title { get; init; }          // "Plastic Toy World"
    public required string Detail { get; init; }         // "v2.0 · Krea 2"
    public required DownloadKind Kind { get; init; }
    public required string Url { get; init; }
    public DownloadAuth Auth { get; init; }
    public required string FileName { get; init; }       // as the source names it; the queue makes it safe
    public required string TargetDirectory { get; init; }
    public long? SizeBytes { get; init; }
    public string? Sha256 { get; init; }
    public string? CollisionSuffix { get; init; }        // the Civitai version id: "{stem}_{suffix}{ext}" when the name is taken
    public required string AskedBy { get; init; }        // "a link", later "Browse", "Recipe", …
    public string? PictureUrl { get; init; }
    public bool IsNsfw { get; init; }
    public string? Payload { get; init; }                // the kind handler's own JSON (for a LoRA: a LoraToAdd); never a key
}

public sealed record DownloadJob(
    Guid Id, DownloadRequest Request, DownloadState State, long BytesDone, long? BytesTotal, double BytesPerSecond,
    DownloadFailureKind Failure, string? Message, string? FinalPath, DateTimeOffset AddedAt, DateTimeOffset? FinishedAt);

public sealed record DownloadsSnapshot(IReadOnlyList<DownloadJob> Jobs, bool AllPaused);

public interface IDownloads
{
    DownloadsSnapshot Current { get; }                   // safe from any thread; jobs in the order they were added
    event Action? Changed;                               // a job was added, removed or changed its state
    event Action? Progressed;                            // bytes moved; at most twice a second
    Task StartAsync(CancellationToken ct = default);     // once, at app start: reads the file, goes on with what was running
    Task<IReadOnlyList<DownloadJob>> AddAsync(IReadOnlyList<DownloadRequest> requests, CancellationToken ct = default);
    void Pause(Guid id);
    void Resume(Guid id);       // a paused or failed job: queued again ("Continue", "Try again")
    void PauseAll();
    void ResumeAll();
    Task RemoveAsync(Guid id, CancellationToken ct = default);  // cancels if running, deletes the part, forgets the job
    Task ClearFinishedAsync(CancellationToken ct = default);
}

internal interface IFileTransport   // the seam; SdkFileTransport is the real one
{
    Task<TransportResult> FetchAsync(TransportRequest request, IProgress<TransportProgress> progress, CancellationToken ct);
    void DeletePartial(string destinationPath);
    long PartialBytes(string destinationPath);
}

public interface IDownloadKindHandler
{
    DownloadKind Kind { get; }
    /// The file is at its final place. Returns a sentence when something is left to say ("Saved, but its details could not be stored: …"); null otherwise. Never throws.
    Task<string?> ArrivedAsync(DownloadJob job, string finalPath, string? sha256, CancellationToken ct);
}
```

Rules, decided:
- **Begins at once.** `AddAsync` queues and the scheduler starts jobs up to `downloadsAtOnce` (settings key, 1 to 4, default 2, missing or unusable = 2). No Start. Jobs start in the order they were added.
- **Same key = same download.** A request whose `Key` belongs to a job that is queued, running or paused returns that job. One that is failed is queued again; one that is done and whose file still exists returns the done job; otherwise it is a new job. Under one lock, so two windows cannot make two.
- **Pause** stops the transfer and keeps the part. **PauseAll** pauses every running and queued job and keeps `AllPaused` until `ResumeAll`; jobs added meanwhile wait. `AllPaused` is saved.
- **After a restart:** running → queued (it continues from its part), queued stays, paused stays paused, failed stays failed, done stays in Finished. `BytesDone` of a job that is not running comes from `IFileTransport.PartialBytes`.
- **The file** (`DownloadsFile`): `downloads.json` beside `settings.json` (`StudioPaths.DownloadsFile`), a format number and the jobs, written through `AtomicFile`, after every `Changed` and at most every 5 s for progress. Unreadable or of a newer format: the queue starts empty, the file is kept as `downloads.json.unreadable` (never overwritten silently), and the panel says "The list of downloads could not be read and was set aside."
- **Before a job runs:** (1) the target directory is created; failing that, `FolderUnusable`. (2) `DownloadNames.Safe(FileName)`: no path parts, invalid characters to `_`, no trailing dots or blanks, reserved device names (`CON`, `NUL`, `COM1`…) get a `_` in front, empty becomes `download`; the result must lie directly in the target directory or the job fails with `Other`. (3) `CollisionPolicy` (port of the old app's `DownloadCollisionPolicy` and its tests, `E:\Repos\DiffusionNexus\DiffusionNexus.Service\Services\Lora\DownloadCollisionPolicy.cs`): name free → use it; taken by the same content (SHA-256 equal) → the job is done without a transfer, the handler still runs; taken by other content → `{stem}_{CollisionSuffix}{ext}`, and without a suffix `{stem}_2`, `_3`, …; never a name that holds other content. (4) Space: the drive must have the bytes still to come for this job plus 200 MB; else `NoSpace`. Free space that cannot be read does not block.
- **Results → state:** completed → the handler's `ArrivedAsync`, then `Done` (its sentence, if any, becomes `Message`). Cancelled by Pause → `Paused`. HTTP 401 with no key stored → `NeedsKey`; 401 or 403 with a key → `Refused`; 404 or 410 → `Gone`; a wrong hash → `Damaged`; a write error → `FolderUnusable` or `NoSpace` when the drive is full; everything else → `Connection`. A failed job keeps its part unless the transport removed it.
- **Messages** (`DownloadFailure.Text(kind, job, detail)`), verbatim:
  - `NeedsKey`: "Civitai wants a key for this download. Add one in Settings."
  - `Refused`: "Civitai refused this download. It may be in early access, paid, or need a membership."
  - `Gone`: "This file is no longer there."
  - `NoSpace`: "Not enough room on {drive}: {needed} needed, {free} free."
  - `FolderUnusable`: "The folder {folder} cannot be written to."
  - `Connection`: "The connection broke off at {done}. What is there is kept; \"Try again\" goes on from it."
  - `Damaged`: "The file arrived damaged and was removed. \"Try again\" downloads it again."
  - `Other`: "The download failed: {detail}"
  (For `Auth = HuggingFace` the first two say "Hugging Face".)
- A handler that throws or is missing never fails the job: the file is there; the message says what could not be done.
- Nothing in this project knows Civitai, LoRAs or Blazor. Events are raised on any thread.

- [ ] **Step 1: Failing tests** (a fake transport you can hold, complete, fail and cancel; temp folders; a fake clock where time matters):
  `Add_StartsAtOnce_UpToTheLimit`; `Add_TheSameKeyTwice_IsOneJob`; `Add_TheSameKeyFromTwoThreads_IsOneJob`; `Add_AFailedKey_QueuesItAgain`; `Add_ADoneKeyWhoseFileIsGone_IsANewJob`; `Finishing_StartsTheNext_InOrder`; `Pause_KeepsThePart_AndFreesTheSlot`; `Resume_GoesOn`; `PauseAll_StopsEverything_AndNewJobsWait`; `ResumeAll_StartsAgain`; `Remove_CancelsAndDeletesThePart`; `ClearFinished_KeepsTheRest`; `Limit_ChangedInSettings_AppliesToTheNextStart`;
  `Restart_RunningBecomesQueued_AndGoesOn`; `Restart_PausedStaysPaused`; `Restart_AllPausedIsRemembered`; `Restart_BytesDoneComeFromThePart`; `TheFile_IsWrittenAtomically` (a failing write leaves the old one); `TheFile_Unreadable_IsSetAside_AndTheQueueIsEmpty`; `TheFile_HoldsNoKey` (run a job with `Auth = Civitai` and a fake key: the key is in no file under the data folder);
  `Name_IsMadeSafe` (a `[Theory]`: `..\x.safetensors`, `a/b.safetensors`, `CON.safetensors`, `x. `, `a<b>.safetensors`, `""`); `Name_TakenBySameContent_IsDone_WithoutATransfer_AndTheHandlerRuns`; `Name_TakenByOtherContent_GetsTheSuffix`; `Name_NoSuffix_WalksNumbers`; the ported collision tests;
  `NoSpace_Fails_WithTheSentence`; `SpaceUnknown_Runs`; `FolderCannotBeMade_Fails`; `Status401_NoKey_IsNeedsKey`; `Status403_WithKey_IsRefused`; `Status404_IsGone`; `WrongHash_IsDamaged`; `ConnectionLost_KeepsThePart_AndTryAgainGoesOn`; `TheKey_IsReadWhenTheTransferStarts` (a key saved after the job was added is used);
  `Handler_RunsAfterTheFileIsThere_WithTheHash`; `Handler_Throws_TheJobIsStillDone_WithAMessage`; `Progress_IsRaisedAtMostTwiceASecond`; `Changed_IsRaisedForEveryStateChange`.
- [ ] **Step 2:** Run: fails.
- [ ] **Step 3:** Implement. `SdkFileTransport` maps to `FileDownloader.DownloadResumableAsync` (read the SDK's `docs/version-history.md`, section 2.8.0, in `E:\Repos\DiffusionNexus.Installer.SDK`, for its contract). One `HttpClient` for transfers, without a timeout (the SDK brings its own stall handling; read the comment on the singleton `HttpClient` in the SDK's `AddInstallationServices`).
- [ ] **Step 4:** Build 0 warnings; `dotnet test tests/DiffusionNexus.Studio.Downloads.Tests`: pass.
- [ ] **Step 5:** Commit: `feat: the download queue: one job per file, kept across restarts (#43)`

### Task 4: The library takes a downloaded LoRA

**Files:** create `src/DiffusionNexus.Studio.Core/Library/LoraToAdd.cs`, `src/DiffusionNexus.Studio.Data/Library/LoraLibraryWriter.cs`; modify `LoraLibrary.cs`, the fakes; tests in `tests/DiffusionNexus.Studio.Data.Tests/Library/`.

**Interfaces — Produces:**

```csharp
// Core: everything the library stores about one downloaded file, as plain data (no Civitai types).
public sealed record LoraToAdd(LoraModelInfo Model, LoraVersionInfo Version, LoraFileInfo File);
// LoraModelInfo: CivitaiModelId, Name, Type (Civitai's word: "LORA", "LoCon", "DoRA"), IsNsfw, NsfwLevel?, DescriptionHtml?, Creator?, Tags
// LoraVersionInfo: CivitaiVersionId, Name, BaseModel?, PublishedAt?, DescriptionHtml?, TriggerWords, Pictures (Url, Width, Height, NsfwLevel, IsVideo, CivitaiImageId?)
// LoraFileInfo: CivitaiFileId?, Name, SizeBytes, Sha256?, LocalPath
// (exact members: what the entities Model, ModelVersion, ModelFile, ModelImage, TriggerWord, Tag, Creator store and LegacyMapper fills.)

public sealed record InstalledLoras(IReadOnlySet<int> CivitaiVersionIds, IReadOnlySet<string> Sha256);  // hashes lower case

// ILoraLibrary
Task AddDownloadedAsync(LoraToAdd lora, CancellationToken ct = default);
Task<InstalledLoras> GetInstalledAsync(CancellationToken ct = default);
```

Rules:
- One transaction. Find the model by Civitai model id (either id column), else by a file with the same SHA-256; else create it. Find the version by Civitai version id within it; else create. The file row: one with the same local path (compared in memory, case ignored) is updated; else added. Never a second model for one Civitai page, never a second version for one Civitai version id (the old app's "not recognised as installed" bug came from such duplicates).
- Field conventions are `LegacyMapper`'s: hashes lower case, dates through `UtcTicksConverter`, sizes in bytes, `DataSource` Civitai. The file row is valid and verified now.
- A model's `UserNsfwRating` and anything the user set is never overwritten by a download.
- Pictures are added only when the version had none.
- Raises `CardsChanged` after the commit. Throws when the library is not `Ready` ("Studio's library is still opening." / the unavailable message), so the handler can say so.
- `GetInstalledAsync` counts a file only when its row is valid and its path lies in an enabled LoRA folder, the same rule the cards use.

- [ ] **Step 1: Failing tests** (temp-file SQLite as the other Data tests): `Add_ANewModel_GivesACard_WithPictureTriggerWordsAndTags`; `Add_ASecondVersion_OfTheSamePage_IsOneCardWithTwoVersions`; `Add_TheSameFileAgain_ChangesNothing`; `Add_AModelTheImportBroughtWithoutACivitaiId_IsAdoptedByHash`; `Add_KeepsTheUsersNsfwRating`; `Add_RaisesCardsChanged`; `Add_WhileTheLibraryOpens_Throws_AndWritesNothing`; `Installed_ListsVersionIdsAndHashes_OnlyOfEnabledFolders`; `Installed_LeavesOutFilesVerifiedMissing`.
- [ ] **Step 2:** Run: fails. **Step 3:** Implement. **Step 4:** Build; Data tests pass; `SchemaTests.Model_HasNoPendingChanges` passes (no migration is expected; if one is needed, add it the way `CLAUDE.md` says and report it).
- [ ] **Step 5:** Commit: `feat: the library takes a downloaded LoRA (#43)`

### Task 5: What Civitai offers, and the LoRA handler

**Files:** `src/DiffusionNexus.Studio.Downloads/Civitai/CivitaiOffers.cs`, `LoraDownloadHandler.cs`, `CivitaiLoraMapper.cs`; tests beside them.

**Interfaces — Produces:**

```csharp
public enum OfferState { Free, Installed, InQueue, EarlyAccess, Paid, NoFile }
public sealed record VersionOffer(int VersionId, string Name, string? BaseModel, long? SizeBytes, OfferState State, DateTimeOffset? FreeAt, string FileName);
public sealed record ModelOffer(int ModelId, string Name, string Creator, string Type, string? Category, bool IsNsfw, string? PictureUrl, string? SafePictureUrl,
    IReadOnlyList<VersionOffer> Versions, int? LinkedVersionId, bool IsLora);

public enum OfferProblem { None, NotFound, NotAModel, TryLater, Failed }
public sealed record OfferAnswer(ModelOffer? Offer, OfferProblem Problem, string? Text);

public interface ICivitaiOffers
{
    /// True for a text that is a link to a Civitai model (with or without a version). Images and bare numbers are not, in this issue.
    bool IsModelLink(string text);
    Task<OfferAnswer> FindAsync(string link, CancellationToken ct = default);
    /// The requests for the chosen versions, to the folder the settings name (or another the user picked).
    Task<IReadOnlyList<DownloadRequest>> RequestsAsync(ModelOffer offer, IReadOnlyCollection<int> versionIds, string? folder, bool sort, string askedBy, CancellationToken ct = default);
    /// Where a version would go by the settings; null when no LoRA folder is set.
    Task<string?> TargetDirectoryAsync(ModelOffer offer, VersionOffer version, string? folder, bool sort, CancellationToken ct = default);
}
```

Rules:
- A link names a model, and may name a version (`?modelVersionId=`). A link with only a version id is resolved through the version to its model. `LinkedVersionId` is the one the dialog ticks first; without one it is the newest version.
- The file of a version is `CivitaiVersionFiles.PickPrimary`. A version without a downloadable file is `NoFile` and cannot be ticked.
- States: `Installed` when `ILoraLibrary.GetInstalledAsync` has its version id or its file's SHA-256; `InQueue` when `IDownloads` has a job with its key that is not done; `Paid` when `IsPermanentlyPaid()`; `EarlyAccess` when `IsEarlyAccessActive()` (with `FreeAt` = the deadline when known); else `Free`. In that order.
- The request: `Key` = `civitai:file:{fileId}` (or `civitai:version:{id}` without a file id); `Url` = the file's download URL; `Auth = Civitai`; `Sha256`, `SizeBytes` from the file; `CollisionSuffix` = the version id; `Detail` = "{version} · {base model}"; `PictureUrl` = the offer's picture; `Payload` = the `LoraToAdd` as JSON without `LocalPath`.
- The target directory: `DownloadFolders.ForLoras(settings)` (or the given folder), then `LoraFolderRule.TargetDirectory` with the version's base model, the model's category (Civitai's tag category as the old app derives it; read `E:\Repos\DiffusionNexus\DiffusionNexus.Service\Services\TypedCivitaiMetadataProvider.cs` and the browser's category code for the rule) and the two settings ticks, or no subfolders when `sort` is false.
- `IsLora` is false for other model types: the dialog then says "This is a checkpoint. Studio downloads LoRAs for now." (the type's own word), with no versions to tick. #46 lifts this.
- `TryLater` for "too many requests" (the gateway's exception): text "Civitai asks to wait a moment."; `NotFound`: "Civitai has no model under this link."; `Failed`: "Civitai could not be reached."
- `LoraDownloadHandler.ArrivedAsync`: reads the payload, sets the path, calls `AddDownloadedAsync`, tells `NewLoraMarks` nothing (that is the shell's, Task 7). When the library refuses: returns "The file is saved, but Studio could not add it to the library: {reason}." It then keeps the job's payload so a later start can try again: on `StartAsync`, done LoRA jobs whose file exists but whose version is not in `GetInstalledAsync` are handed to the handler once more.
- Best effort, after the row is written and never part of the job's result: the thumbnails of the version's first four pictures are fetched into the thumbnail folder, the way the import names and records them (`ThumbnailFile` and its fields on `ModelImage`; Core's `CivitaiImageUrls` builds the small address). Without them the pictures still show through the picture endpoint's redirect. If this turns out to need more than a small class, leave it out and report: it becomes its own issue.

- [ ] **Step 1: Failing tests** (a fake `ICivitaiClient` fed with model JSON; take two or three real answers from the old app's test data as fixtures): `IsModelLink` (`[Theory]`: model link, with version, `civitai.red`, without scheme, an image link → false, a bare number → false, a name → false); `Find_AModel_GivesItsVersions_NewestFirst`; `Find_AVersionLink_TicksThatVersion`; `Find_VersionOnlyLink_FindsItsModel`; `States_Installed_ByVersionId`, `…_ByHash`, `…_InQueue`, `…_Paid`, `…_EarlyAccess_WithItsDate`, `…_NoFile`; `Find_NotALora_SaysSo`; `Find_TooManyRequests_IsTryLater`; `Find_404_IsNotFound`; `Requests_CarryKeyUrlHashSuffixAndPayload`; `Requests_NeverHoldAKey`; `Target_FollowsTheSettings` (both ticks, one, none, another folder, no LoRA folder → null); `Handler_AddsToTheLibrary_WithThePath`; `Handler_LibraryRefuses_SaysSo_AndTriesAgainAtTheNextStart`; `Mapper_AnNsfwModel_IsMarked` (with `CivitaiNsfw`).
- [ ] **Step 2 to 4:** fail, implement, build and pass.
- [ ] **Step 5:** Commit: `feat: Civitai offers for a link, and LoRAs go into the library when they arrive (#43)`

### Task 6: The download dialog and the link in the search box

**Files:** `Components/Downloads/DownloadDialog.razor`; `Services/Downloads/DownloadPrompt.cs`, `CivitaiLinkSearchSource.cs`; modify `Services/SearchIndex.cs`, `Components/Layout/AppSearchBox.razor`, `SearchResultList.razor`, `MainLayout.razor`, `HostServiceCollectionExtensions.cs`, `Program.cs`, `wwwroot/app.css`; tests beside them.

Decisions:
- `SearchKind` gets `CivitaiLink` as its **first** value (heading "Civitai link", noun "links"). `SearchEntry` gets `CivitaiModelRef? Model = null` (`record CivitaiModelRef(string Link)`). A row with it does not navigate: the box calls `DownloadPrompt.Ask(link)` and closes its list.
- `CivitaiLinkSearchSource` (singleton): `Find` answers at once. Not a model link → no entries. A link it has an answer for → one entry "{name} · {type} by {creator}" with the offer's picture (the safe one in SFW mode, `IsNsfw` from the offer); a problem → `Message` with the problem's text. Otherwise `Message` "Looking it up on Civitai" and it starts the lookup, 400 ms after the last different link, then raises `Changed`. One lookup at a time; the last answer is kept for five minutes. `TryLater` tries again by itself after the wait the gateway names, once.
- For a model link the box does not narrow the page (the text is a link, not a search): `PageSearch` keeps the page's list as it is while the text is a model link.
- `DownloadPrompt` (scoped, one per window): `Ask(string link)`, `Ask(ModelOffer offer, string askedBy)`, `Current`, `Close()`, `Changed`. `MainLayout` renders `<DownloadDialog>` while it has one. A later page opens the same dialog through it.
- **The dialog** (mockup: "3 Browse" → the arrow on a card): title "Download"; the model's picture (safe in SFW mode, else none), name, "{type} · by {creator}"; heading "Versions"; one row per version with a tick, the name, the base model, the size and its state: `Installed` → chip "Installed", no tick; `InQueue` → chip "Downloading"; `Paid` → chip "Paid"; `EarlyAccess` → "Early access until {date}" (or "Early access"), no tick; `NoFile` → "No file". Under them "Goes to": the path with the subfolder part in the accent colour, the line "Your LoRA folder for downloads, sorted as set in Settings." with the two text buttons "Do not sort" / "Sort into subfolders" and "Change folder…" (a menu of the enabled LoRA folders and "Another folder…" → `PickFolderAsync`). Foot: "{n} file(s) · {size} · {free} free on {drive}" or "Nothing ticked"; "Cancel"; "Download" / "Download {n}".
  - No LoRA folder in the settings: instead of the path, "No LoRA folder is set. " with the button "Open Settings" and "Choose a folder…"; Download is off until there is one.
  - A paid or early-access version shows the text button "Open on Civitai" (`civitai.red` for an NSFW model, `civitai.com` otherwise, as the old app decides).
  - Not enough room for what is ticked: the foot's line turns to "Not enough room on {drive}: {needed} needed, {free} free." and Download is off.
  - While the offer loads the dialog shows `LibraryWaiting` with "Asking Civitai"; a problem shows its text and only "Close".
  - Download: `RequestsAsync` → `IDownloads.AddAsync` → the dialog closes, a toast "{n} download(s) added" with the text button "Show" that opens the panel (Task 7), and the search box is cleared.
- SFW mode and an NSFW model: the search list counts it as hidden ("1 match hidden by SFW mode"), as every other source's.

- [ ] **Step 1: Failing tests** (bunit, interactive `RendererInfo`; fakes for `ICivitaiOffers`, `IDownloads`): source — `NotALink_NoEntries`, `ALink_FirstSaysLookingUp_ThenTheModel`, `ALink_AnswersFromMemoryTheSecondTime`, `AProblem_IsTheMessage`, `TryLater_TriesAgainOnce`, `NsfwModel_IsHiddenInSfw_AndCounted`; box — `AModelLink_DoesNotNarrowThePage`, `Enter_OnTheLinkRow_OpensTheDialog_AndClosesTheList`; dialog — `ShowsVersions_WithTheirStates`, `TheLinkedVersion_IsTicked`, `Installed_Paid_EarlyAccess_CannotBeTicked`, `GoesTo_FollowsTheTicksAndTheButtons`, `ChangeFolder_ToAnotherLoraFolder`, `NoLoraFolder_OffersSettings_AndDownloadIsOff`, `NotEnoughRoom_SaysSo_AndDownloadIsOff`, `Download_AddsTheRequests_Closes_AndToasts`, `NothingTicked_DownloadIsOff`, `Esc_Closes`, `SfwMode_ShowsNoNsfwPicture`, `NotALora_SaysSo`.
- [ ] **Step 2 to 4:** fail, implement, build 0 warnings, all tests pass.
- [ ] **Step 5:** Commit: `feat: a pasted Civitai link opens the download dialog on any page (#43)`

### Task 7: The footer, the panel, the setting and the "New" mark

**Files:** `Components/Downloads/DownloadsPanel.razor`, `DownloadRow.razor`, `DownloadsFooterCell.razor`; `Services/Downloads/DownloadsPanelState.cs`, `NewLoraMarks.cs`; `Components/Pages/Settings/DownloadsSection.razor`; modify `MainLayout.razor`, `ShellFooter.razor`, `Components/Pages/LoraViewer/LoraTile.razor` and `LoraViewerPage.razor`, `Components/Mockups/SettingsPage.razor`, `Program.cs` (call `IDownloads.StartAsync` after the settings are loaded, without waiting for it), `wwwroot/app.css`; tests.

What the user sees (mockup: "2 Downloads"):
- **Footer** (`ShellFooter`): in place of "No downloads running", a button. Nothing running or waiting: "No downloads running". Otherwise a small bar and "{title}" for one or "{n} downloads" for more, " · {size} left", and " · {speed}" while something runs; "Paused" instead of the speed when all are paused. After it, when there are any: "{n} failed" in the warning colour. A click opens or closes the panel. It follows `Progressed` and renders only itself.
- **Panel** (`DownloadsPanel`, a column right of `<main>` in `.body`, 390 px, 340 px under 1,100 px window width; the page beside it narrows): header "Downloads" and ✕; tabs "Queue {n}" and "Finished {n}".
  - Queue: a line "{n} running · {m} waiting · {size} left · {speed}" (or "Nothing is downloading", or "Paused · …") with "Pause all" / "Continue all"; then the jobs in order: picture (none in SFW mode for an NSFW job; a grey box icon when there is none), title, "{detail} · from {asked by}", a bar, and a line: running "{done} of {total} · {speed} · {time} left"; queued "Waiting · {size}"; paused "Paused at {done} of {total}"; failed: its message in the error colour. Buttons per job: running or queued → Pause, Cancel; paused → Continue, Cancel; failed → Try again, Remove. `NeedsKey` adds the text button "Open Settings".
  - Finished: newest first: title, detail, "In your library · checked · {when}" (or the handler's message), the folder path, and "Open folder" (`ShowItemInFolderAsync` on the file). "Clear list" above them.
  - Foot: one line per drive that has jobs: "Drive {X}:" and "{free} free · {size} still to come", with a thin bar.
  - Empty states: "Nothing is downloading. Whatever any page downloads shows up here." / "Nothing finished yet."
  - SFW mode: NSFW jobs are not listed; "{n} hidden by SFW mode" under the list. The footer counts what the mode shows.
  - Cancel asks nothing for a queued job; for a job with bytes it asks in a `Dialog`: "Cancel this download?" / "What has arrived so far is deleted." / "Cancel download" (the other button reads "Keep").
- **Settings**, section "Downloads" after "Accounts": "At the same time" with a select 1 to 4, saved on change.
- **LoRA Viewer:** a card whose file arrived in this session carries the chip "New" until it is opened or the viewer is left and opened again. `NewLoraMarks` (singleton, in memory): the LoRA handler's caller adds the card key; `LoraTile` gets `IsNew`. Keep the tile's render rule: it renders again only when its card instance, its picture or `IsNew` changes.
- The docked image viewer covers the panel as it covers the page.

- [ ] **Step 1: Failing tests:** footer — `Idle_SaysNoDownloadsRunning`, `OneRunning_NamesIt_WithSizeAndSpeed`, `Several_CountsThem`, `AllPaused_SaysPaused`, `Failed_IsCounted`, `Click_OpensAndClosesThePanel`, `SfwMode_CountsOnlyWhatShows`; panel — `Queue_ShowsEachState_WithItsButtons`, `PauseAll_ThenContinueAll`, `TryAgain_QueuesIt`, `Cancel_WithBytes_Asks`, `Cancel_Queued_DoesNotAsk`, `NeedsKey_OffersSettings`, `Finished_NewestFirst_WithOpenFolder`, `ClearList`, `DriveLine_SumsWhatIsStillToCome`, `SfwMode_HidesNsfwJobs_AndSaysHowMany`, `Progress_RendersTheRowsOnly_NotThePage`; setting — `AtTheSameTime_SavesOnChange`; viewer — `AFreshDownload_IsMarkedNew_UntilOpened`, `TheTile_RendersAgainOnlyWhenTheMarkChanges`.
- [ ] **Step 2 to 4:** fail, implement, build 0 warnings, all tests pass.
- [ ] **Step 5:** Commit: `feat: the footer shows downloads, the panel lists them (#43)`

### Task 8: Docs

- [ ] `CLAUDE.md`: a section "Downloads" (the one way in; the two projects; who may call Civitai; the queue's file and its rules; how a page asks: `DownloadPrompt` and `IDownloads`; the kind handler; the texts' place), the two new rows in the project table, the feed token. The design's "As built". The shell section: the panel and the footer cell.
- [ ] Commit: `docs: the download system (#43)`

### Task 9: The check in the running app

Headless, with `DIFFUSIONNEXUS_STUDIO_DATA` set to an empty scratch folder and a scratch LoRA folder written into its `settings.json` (the recipe is in the plan of #42, Task 5). Anonymous: no key is entered. Pick a small public LoRA on Civitai that needs no key and is safe for work (under 100 MB if you can find one; ask the API through the app, do not scrape).

1. On the Datasets page, paste the model's link into the search box: the list shows "Civitai link" with the model; Enter opens the dialog with its versions and the path under the scratch LoRA folder.
2. Download: the footer shows it, the panel shows progress and the drive line. When it is done: the file is in the scratch folder under its real name with the right SHA-256 (compare with Civitai's), no `.part` is left, the LoRA Viewer shows the card with the chip "New", its picture, trigger words and tags.
3. Start a second, larger download, stop the app's process when it is at about a third, start the app again: the job continues by itself from its part and finishes with the right hash. Report the bytes the second run fetched.
4. Paste the same link again: the version is "Installed" and cannot be ticked.
5. The scratch data folder holds no key, and `downloads.json` reads as valid JSON after the kill.
6. With the window at 1,000 px: the header and the open panel do not overlap (a screenshot).

Screenshots of each into the scratch folder. Stop the app by its process id. Delete the downloaded files afterwards.

- [ ] Commit anything the check made you fix, each as its own `fix:` commit.

## Out of scope

Searching Civitai and bare ids (#44); other versions from the LoRA Viewer's panel (#45); models that are not LoRAs, Hugging Face and plain links (#46); waiting for early access (#47); picture links (#48). No logging framework: the app has none yet.
