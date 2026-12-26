# LoRA preview pictures on this PC (#51) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The pictures the LoRA Viewer's cards show are kept as small files on this PC, also for LoRAs that Studio downloaded, so a card shows its picture without an internet connection.

**Architecture:** A background service in the Downloads project asks the library which card pictures have no copy yet, fetches each one from Civitai's picture server through a new paced door in the Civitai project, and hands the bytes to the library, which writes the file into the thumbnail folder and names it on the picture's row. The picture endpoint is not changed: it already serves a row's thumbnail file before it redirects to Civitai.

**Tech Stack:** .NET 10, EF Core on SQLite, xUnit 2.9.3, Moq 4.21.0, FluentAssertions 7.2.2. No new package.

**Spec:** GitHub issue #51 of `Into-The-Latent/DiffusionNexus.Studio` ("Downloaded LoRAs: keep their preview pictures on this PC"). Its text, in full:

> After a LoRA has arrived, Studio fetches small copies of its preview pictures into the thumbnail folder, the way the import stores them. This never holds up or fails a download: it runs afterwards, and a picture that cannot be fetched keeps working as it does today. LoRAs that were downloaded before this exists get their copies the next time Studio starts, a few at a time.
> Rules: All requests go through the Civitai gateway, so they are paced with everything else. SFW mode decides what is shown, not what is fetched. Videos: the still picture Civitai offers, as the LoRA Viewer uses it today.
> Done when: A LoRA downloaded with Studio shows its picture in the LoRA Viewer with the network cable pulled.

Read before starting: `CLAUDE.md` sections "The log (Unified Console)", "Library data" and "Downloads".

## Decisions (all final; the reason in one sentence each)

1. **Which pictures get a copy: the ones a card shows.** For every card of `ILoraLibrary.GetCardsAsync`, its `PictureId` and its `SafePictureId`, both, whatever the content mode is. Not the other pictures of a version's strip. Reason: that is what the import brings (the old app kept a copy of the one picture it showed), it is what "Done when" asks for, and the first run after the update costs at most two requests per card. Cards of imported LoRAs whose shown picture has no copy get one too; that is wanted.
2. **What is fetched is the address the picture endpoint redirects to today:** `CivitaiImageUrls.ToThumbnailUrl(url)` for a still, `CivitaiImageUrls.ToVideoPosterUrl(url)` for a video. The bytes are stored as they come: no re-encoding, no SkiaSharp. Measured 2026-12-26: such an address answers 301 to `blobs-b2.civitai.com` and then a JPEG of about 46 KB.
3. **Only Civitai's own picture addresses** (`CivitaiSiteClient.IsPictureAddress`). Any other host keeps the redirect it has today and is noted as "not Civitai".
4. **Paced with everything else:** before every picture request, `CivitaiRateLimitCooldown.WaitAsync`, then `ICivitaiRequestPacer.WaitAsync(CivitaiApiGateway.BackgroundInterval * cooldown.IntervalMultiplier)`. One request at a time. A 429 is reported to the cooldown.
5. **At most 4 MB per picture** (`CivitaiPreviewPictures.MaxBytes = 4 * 1024 * 1024`), because the answer is held in memory.
6. **What a file is, is read from its first bytes, never from a header or a name:** JPEG, PNG, WebP, GIF, AVIF (the types `LibraryImageEndpoint.ContentTypeFor` serves). Anything else is not stored.
7. **The file's name is `{Guid:N}.{extension}`** in `StudioDataOptions.ThumbnailFolder`, as the import names its files; it goes into `ModelImage.ThumbnailFile`. No migration: the columns exist (`ThumbnailFile`, `ThumbnailMimeType`, `ThumbnailAttemptedAt`, `ThumbnailFailure`). `ThumbnailWidth` / `ThumbnailHeight` stay null (nobody reads them).
8. **A failure for good is noted on the row and tried again after 30 days** (`PictureCopies.RetryAfter`): `ThumbnailAttemptedAt` = now, `ThumbnailFailure` = one of `gone`, `not-civitai`, `too-large`, `not-a-picture` (the column holds 30 characters). The rule looks at the date and at "a failure is noted", never at the word, so a failure the old app noted long ago is tried once.
9. **A failure that may pass (no connection, a timeout, 429, 5xx) is noted nowhere.** After three of them in a row the pass ends; the next pass tries again.
10. **When a pass runs:** once at the start of Studio, when the library becomes `Ready`, and on `ILoraLibrary.CardsChanged` (a download that arrived raises it). One pass at a time and at most one after it, the pattern of `StillLook` (`src/DiffusionNexus.Studio.Electron/Services/Gallery/Tagging/StillLook.cs`, `Ask` / `RunAsync`). No timer.
11. **Newest first, and a running pass gives way:** the list is ordered by picture id, highest first, and a pass that sees another one is owed stops after the picture it works on. So a LoRA that has just arrived gets its picture before the hundreds of an older library.
12. **Storing a copy raises no event.** The card keeps its address: the endpoint serves the file for the old address too (`Decide` looks for the thumbnail file first; with the old token it is just not cached for good). `CardsChanged` here would also start the next pass for ever.
13. **Where the code lives:** the paced picture door in `DiffusionNexus.Studio.Civitai` (only that project talks to Civitai), the three library calls in `DiffusionNexus.Studio.Data` (no database context outside it), the service in `DiffusionNexus.Studio.Downloads/Civitai/` (it references both).

## Global Constraints

- Build with 0 warnings: `dotnet build DiffusionNexus.Studio.slnx`. Then the tests of the touched project.
- No new package, no change to `PACKAGE-INVENTORY.md` or the licence data.
- No test makes a request to Civitai, except the one opt-in test of task 2 (`STUDIO_TESTS_ONLINE=1`).
- Tests work on temp folders and temp databases only (`TempDir`, `StudioTestDb`). Never on `%LocalAppData%\DiffusionNexus.Studio`.
- Do not start the app, Electron or a browser. Nothing in this plan needs a window.
- Log through `Core/Logging/LoggerNotes.cs` only (`Step`, `Info`, `Warning`, `Debug`). A message is fixed words and numbers; addresses go into the detail, without their query (`DownloadLog.WithoutQuery`). Never a line per picture at Info.
- An `ILogger<T>` is an optional last constructor argument with the null logger as default.
- Async all the way, `CancellationToken` passed through, `ConfigureAwait(false)` where the neighbouring code of the project uses it.
- Match the style of the neighbouring files (comments say why, in plain sentences).
- Stage files by name (`git add <path>`), never `git add -A`. Commit and push after each task. Before every push: `gh auth switch --user Into-The-Latent`, in the same command.
- A new `ILoraLibrary` member gets no default implementation: `LoraLibrary` and `tests/DiffusionNexus.Studio.Electron.Tests/Support/FakeLoraLibrary.cs` implement it.

## Review Focus

1. **No connection at the start of Studio:** nothing is noted as failed, the pictures are tried by the next pass, one warning in all. (Task 4, `APassWithoutAConnection_EndsAfterThree_AndNotesNothing`.)
2. **The picture's row went, or got another address, while its picture was fetched** (a cleanup, a library started over): no row names a file that is not its picture, and no file is left behind. (Task 3, `Save_ForARowThatChangedMeanwhile_StoresNothing_AndLeavesNoFile`.)
3. **Civitai answers 200 with something that is no picture** (an error page): it is never stored and never served as a picture. (Task 1, `Of_AnHtmlPage_IsNull`; task 4, `AnAnswerThatIsNoPicture_IsNotedAndNotStored`.)
4. **A LoRA arrives while hundreds of older pictures are being fetched:** its picture is fetched next, not after them. (Task 3, `WithoutCopy_AreNewestFirst`; task 4, `APassGivesWayToTheOneThatIsOwed`.)
5. **A picture Civitai no longer has:** it is not asked for at every start. (Task 3, `WithoutCopy_LeavesOutAFailureOfTheLast30Days`.)
6. **The thumbnail folder cannot be written** (disk full, no rights): the pass ends with one warning, nothing is noted as failed, Studio goes on. (Task 4, `ASaveThatThrows_EndsThePass_WithOneWarning`.)

---

### Task 1: What a fetched file is (Core)

**Files:**
- Create: `src/DiffusionNexus.Studio.Core/Library/PreviewPictureType.cs`
- Create: `src/DiffusionNexus.Studio.Core/Library/PictureWithoutCopy.cs`
- Test: `tests/DiffusionNexus.Studio.Core.Tests/Library/PreviewPictureTypeTests.cs`

**Interfaces (Produces):**

```csharp
namespace DiffusionNexus.Studio.Core.Library;

/// What a fetched preview is, by its first bytes.
public sealed record PreviewPictureType(string Extension, string MimeType)
{
    /// Null for anything that is not a JPEG, PNG, WebP, GIF or AVIF.
    public static PreviewPictureType? Of(ReadOnlySpan<byte> bytes);
}

/// A picture a LoRA card shows that has no copy on this PC.
public sealed record PictureWithoutCopy(int PictureId, string Url, bool IsVideo);

/// The words noted in ModelImage.ThumbnailFailure (30 characters at most).
public static class PictureCopyFailure
{
    public const string Gone = "gone";
    public const string NotCivitai = "not-civitai";
    public const string TooLarge = "too-large";
    public const string NotAPicture = "not-a-picture";
}
```

Signatures: JPEG `FF D8 FF` → (`jpg`, `image/jpeg`); PNG `89 50 4E 47 0D 0A 1A 0A` → (`png`, `image/png`); `RIFF` at 0 and `WEBP` at 8 → (`webp`, `image/webp`); `GIF87a` or `GIF89a` → (`gif`, `image/gif`); `ftyp` at 4 and `avif` or `avis` at 8 → (`avif`, `image/avif`).

- [ ] **Step 1: Write the failing tests** in `PreviewPictureTypeTests`: one `[Theory]` `Of_KnowsTheFiveTypes` with the five byte starts above (each padded to 16 bytes) and the expected extension and MIME type; `Of_AnHtmlPage_IsNull` (`"<!DOCTYPE html><html>"u8`); `Of_AnMp4_IsNull` (`ftyp` at 4, `isom` at 8); `Of_TooFewBytes_IsNull` (empty, and `FF D8` alone); `EveryExtension_IsOneThePictureEndpointServes` is NOT written here (Core cannot see the endpoint; task 5 has it).
- [ ] **Step 2:** `dotnet test tests/DiffusionNexus.Studio.Core.Tests --filter "FullyQualifiedName~PreviewPictureTypeTests"` → fails to compile.
- [ ] **Step 3:** Implement the two files.
- [ ] **Step 4:** `dotnet build DiffusionNexus.Studio.slnx` (0 warnings), then the filter of step 2 → all pass.
- [ ] **Step 5:** Commit `feat: #51: what a fetched preview picture is, by its first bytes` and push.

---

### Task 2: The paced door to Civitai's preview pictures (Civitai)

**Files:**
- Create: `src/DiffusionNexus.Studio.Civitai/ICivitaiPreviewPictures.cs` (interface, outcome enum, result record)
- Create: `src/DiffusionNexus.Studio.Civitai/CivitaiPreviewPictures.cs`
- Modify: `src/DiffusionNexus.Studio.Civitai/CivitaiServiceCollectionExtensions.cs` (register it after `ICivitaiSiteClient`)
- Test: `tests/DiffusionNexus.Studio.Civitai.Tests/CivitaiPreviewPicturesTests.cs`
- Modify: `tests/DiffusionNexus.Studio.Civitai.Tests/CivitaiServiceCollectionExtensionsTests.cs` (it resolves, and shares the one pacer and cooldown)

**Interfaces:**
- Consumes: `ICivitaiSiteClient.DownloadImageAsync(string url, Stream destination, CancellationToken ct)`, `CivitaiSiteClient.IsPictureAddress` (internal static, same assembly), `ICivitaiRequestPacer`, `CivitaiRateLimitCooldown`, `CivitaiApiGateway.BackgroundInterval`, Core's `CivitaiImageUrls`.
- Produces:

```csharp
namespace DiffusionNexus.Studio.Civitai;

public enum PreviewFetchOutcome { Fetched, Gone, NotCivitai, TooLarge, NotReachable }

/// Bytes only for Fetched. Reason: one sentence for the log's detail, never for a page.
public sealed record PreviewFetch(PreviewFetchOutcome Outcome, byte[]? Bytes = null, string? Reason = null);

public interface ICivitaiPreviewPictures
{
    /// The small still of a picture (or of a video) as the LoRA Viewer shows it. Waits its turn first.
    /// Throws nothing but the caller's cancel.
    Task<PreviewFetch> FetchAsync(string pictureUrl, bool isVideo, CancellationToken ct = default);
}

public sealed class CivitaiPreviewPictures(ICivitaiSiteClient site, ICivitaiRequestPacer pacer, CivitaiRateLimitCooldown cooldown)
    : ICivitaiPreviewPictures
{
    public const long MaxBytes = 4 * 1024 * 1024;
}
```

Rules of `FetchAsync`, in this order:
1. The address: `ToVideoPosterUrl` for a video, `ToThumbnailUrl` otherwise. Null, or refused by `IsPictureAddress` → `NotCivitai`, **without waiting and without a request**.
2. `await cooldown.WaitAsync(ct)`, then `await pacer.WaitAsync(CivitaiApiGateway.BackgroundInterval * cooldown.IntervalMultiplier, ct)`.
3. `site.DownloadImageAsync` into a memory stream behind a write-only stream that throws its own private exception at the first byte past `MaxBytes` → `TooLarge`.
4. `HttpRequestException` with status 429 → `cooldown.OnRateLimited(null)` and `NotReachable`; with 408, a 5xx or no status → `NotReachable`; with any other status → `Gone`. `TimeoutException`, `IOException` → `NotReachable`. `InvalidOperationException` of the site client (sent to another site, too many redirects) → `Gone`. `OperationCanceledException` while `ct` is cancelled goes on to the caller; one while it is not → `NotReachable`.
5. No bytes at all (an empty 200) → `Gone`.

- [ ] **Step 1: Write the failing tests** with a hand-written fake `ICivitaiSiteClient` in the test file (records the addresses, writes given bytes or throws a given exception) and a recording pacer (see how `CivitaiApiGatewayTests` and `CivitaiRequestPacerTests` build theirs; the cooldown is the real class):
  - `AStill_IsAskedForAt450Px`: for `https://image.civitai.com/x/guid/original=true/1.jpeg` the fake is asked for `https://image.civitai.com/x/guid/width=450/1.jpeg`, the result is `Fetched` with the fake's bytes.
  - `AVideo_IsAskedForItsPoster`: for `…/original=true/clip.mp4` the address is `…/width=450,anim=false,transcode=true/clip.jpeg`.
  - `EveryRequest_WaitsForThePacer_WithTheBackgroundInterval`: the pacer was asked once with `CivitaiApiGateway.BackgroundInterval` before the site client was called (order recorded).
  - `AnAddressOfAnotherHost_IsNotCivitai_WithoutARequest`: `https://example.com/a.jpg` and `http://image.civitai.com/a/b/c.jpeg` → `NotCivitai`; the fake and the pacer were not called.
  - `Statuses`: a `[Theory]` over 404 → `Gone`, 403 → `Gone`, 410 → `Gone`, 408 → `NotReachable`, 500 → `NotReachable`, 503 → `NotReachable`, no status → `NotReachable`.
  - `A429_TellsTheCooldown`: `NotReachable`, and `cooldown.IntervalMultiplier` is above 1 afterwards.
  - `MoreThan4Mb_IsTooLarge`: the fake writes `MaxBytes + 1` bytes in chunks → `TooLarge`, no bytes in the result.
  - `ATimeout_IsNotReachable` (`TimeoutException`), `SentToAnotherSite_IsGone` (`InvalidOperationException`), `AnEmptyAnswer_IsGone`.
  - `TheCallersCancel_GoesOn`: a cancelled token → `OperationCanceledException`.
  - `TheRealServer_SendsASmallJpeg`: opt-in, runs only when the environment variable `STUDIO_TESTS_ONLINE` is `1` (make it opt-in the way the tagger's `TheRealModel` tests in `tests/DiffusionNexus.Studio.Electron.Tests` are made opt-in by `STUDIO_TESTS_TAGGER`): the real `CivitaiSiteClient` built as `AddStudioCivitai` builds it, a real pacer, for `https://image.civitai.com/xG1nkqKTMzGDvpLrqFT7WA/217179cb-87a0-4e96-8d77-e410f757aba0/original=true/1917130.jpeg` → `Fetched`, fewer than 1,000,000 bytes, and `PreviewPictureType.Of(bytes)` is a JPEG.
- [ ] **Step 2:** `dotnet test tests/DiffusionNexus.Studio.Civitai.Tests --filter "FullyQualifiedName~CivitaiPreviewPicturesTests"` → fails to compile.
- [ ] **Step 3:** Implement the two files and the registration (`services.AddSingleton<ICivitaiPreviewPictures>(…)` from the registered site client, pacer and cooldown).
- [ ] **Step 4:** Build (0 warnings); `dotnet test tests/DiffusionNexus.Studio.Civitai.Tests --no-build` → all pass (the opt-in test reports as skipped or passes empty, as the tagger's do).
- [ ] **Step 5:** Commit `feat: #51: a paced door to Civitai's preview pictures` and push.

---

### Task 3: The library says which pictures lack a copy, and keeps one (Data)

**Files:**
- Create: `src/DiffusionNexus.Studio.Data/Library/PictureCopies.cs` (internal static, like `LoraLibraryWriter`)
- Modify: `src/DiffusionNexus.Studio.Data/Library/LoraLibrary.cs` (three members on `ILoraLibrary` and `LoraLibrary`)
- Modify: `tests/DiffusionNexus.Studio.Electron.Tests/Support/FakeLoraLibrary.cs` (the three members: an empty list, `true`, a completed task)
- Test: `tests/DiffusionNexus.Studio.Data.Tests/Library/LoraLibraryPictureCopyTests.cs` (set up like `LoraLibraryDownloadTests`: `StudioTestDb`, `TempDir`, LoRAs added with `AddDownloadedAsync` into an enabled LoRA folder)

**Interfaces:**
- Consumes: task 1's `PictureWithoutCopy`, `PreviewPictureType`.
- Produces, on `ILoraLibrary`:

```csharp
/// The pictures the cards show (each card's PictureId and SafePictureId) that have no copy on this PC
/// and a web address, newest row first. Left out: one whose copy failed for good in the last 30 days.
Task<IReadOnlyList<PictureWithoutCopy>> GetCardPicturesWithoutCopyAsync(CancellationToken ct = default);

/// Writes the bytes into the thumbnail folder and names the file on the picture's row. False, and no
/// file left, when the row is gone, has another address by now, or has a copy already.
Task<bool> SavePictureCopyAsync(PictureWithoutCopy picture, ReadOnlyMemory<byte> bytes, PreviewPictureType type, CancellationToken ct = default);

/// Notes that the copy failed for good (a word of PictureCopyFailure), on the same conditions.
Task NotePictureCopyFailedAsync(PictureWithoutCopy picture, string failure, CancellationToken ct = default);
```

All three call `LibraryNotOpenException.ThrowUnlessReady(database)` first. None raises `CardsChanged` (decision 12).

`PictureCopies` holds the work; `internal static readonly TimeSpan RetryAfter = TimeSpan.FromDays(30);`
- **The list:** the ids come from `GetCardsAsync` (the card rules are not repeated). One query on `ModelImages` for those ids with `ThumbnailFile == null`, ordered by `Id` descending; in memory: keep `LoraNsfwRules.IsWebImage(url)`, drop a row with `ThumbnailFailure != null` and `ThumbnailAttemptedAt` later than now minus `RetryAfter`. `IsVideo` is `MediaKinds.IsVideoLike(row.MediaType, row.Url)`. A picture that is both a card's `PictureId` and a `SafePictureId` is listed once.
- **The save:** `Directory.CreateDirectory(options.ThumbnailFolder)`; write `{Guid.NewGuid():N}.{type.Extension}` there; then one `ExecuteUpdateAsync` on the row with `Id == picture.PictureId && Url == picture.Url && ThumbnailFile == null` that sets `ThumbnailFile`, `ThumbnailMimeType = type.MimeType`, `ThumbnailAttemptedAt = now`, `ThumbnailFailure = null`. No row changed, or any exception: delete the file (an `IOException` or `UnauthorizedAccessException` of that delete is swallowed, as `MissingLoraFiles.DeleteThumbnails` does), then return false or rethrow.
- **The note:** one `ExecuteUpdateAsync` on the same condition: `ThumbnailAttemptedAt = now`, `ThumbnailFailure = failure` (cut to 30 characters).

- [ ] **Step 1: Write the failing tests:**
  - `WithoutCopy_ListsTheCardsPictureAndItsSafePicture`: a LoRA whose first picture is NSFW and second is safe → both ids are listed; a LoRA whose shown picture is safe → listed once.
  - `WithoutCopy_LeavesOutOtherPicturesOfTheVersion`: a version with five pictures → only the card's one or two.
  - `WithoutCopy_LeavesOutAPictureThatHasACopy` (after `SavePictureCopyAsync`).
  - `WithoutCopy_LeavesOutALoraOutsideTheEnabledFolders` (no card, so no picture).
  - `WithoutCopy_AreNewestFirst`: two LoRAs added one after the other → the later one's picture is first.
  - `WithoutCopy_LeavesOutAFailureOfTheLast30Days`, `WithoutCopy_ListsAFailureOlderThan30DaysAgain` (the second sets `ThumbnailAttemptedAt` 31 days back directly in the database), `WithoutCopy_SaysWhatIsAVideo`.
  - `Save_WritesTheFile_AndThePictureSourceNamesIt`: after the save, `GetPictureSourceAsync(id).ThumbnailFilePath` is a file in the thumbnail folder with exactly the saved bytes, named `<32 hex>.jpg`; the card's `PictureVersion` is that name without its extension; the row has `image/jpeg`, a date and no failure.
  - `Save_ForARowThatChangedMeanwhile_StoresNothing_AndLeavesNoFile`: three cases, each returns false with an empty thumbnail folder: an unknown picture id; a `PictureWithoutCopy` with another `Url` than the row's; a row that has a copy already (and that first copy's file is still there).
  - `Save_ClearsAFailureNotedBefore`.
  - `NoteFailed_SetsTheWordAndTheDate`, `NoteFailed_OnARowWithACopy_ChangesNothing`.
  - `Save_RaisesNoCardsChanged`, `NoteFailed_RaisesNoCardsChanged`.
  - `WhileTheLibraryOpens_AllThreeThrowLibraryNotOpen` (as `Add_WhileTheLibraryOpens_Throws_AndWritesNothing` does it).
  - `Removing a LoRA's files removes its copy too`: after a save, `RemoveMissingFilesAsync` of that LoRA's (deleted) file leaves no file in the thumbnail folder. Name: `ACopy_GoesWithItsPicture_InTheMissingFilesCleanup`. (Existing behaviour; this pins that the new files are covered by it.)
- [ ] **Step 2:** `dotnet test tests/DiffusionNexus.Studio.Data.Tests --filter "FullyQualifiedName~LoraLibraryPictureCopyTests"` → fails to compile.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Build (0 warnings); `dotnet test tests/DiffusionNexus.Studio.Data.Tests --no-build` → all pass, `SchemaTests.Model_HasNoPendingChanges` included (no entity changed).
- [ ] **Step 5:** Commit `feat: #51: the library lists the cards' pictures without a copy and keeps one` and push.

---

### Task 4: The service that fetches them (Downloads)

**Files:**
- Create: `src/DiffusionNexus.Studio.Downloads/Civitai/LoraPreviewCopies.cs`
- Modify: `src/DiffusionNexus.Studio.Downloads/DownloadsServiceCollectionExtensions.cs` (one singleton)
- Test: `tests/DiffusionNexus.Studio.Downloads.Tests/Civitai/LoraPreviewCopiesTests.cs` (`Mock<ILoraLibrary>`, `Mock<IStudioDatabase>` or the tests' existing fake of it, a hand-written fake `ICivitaiPreviewPictures`, `TestLog` for the lines)

**Interfaces:**
- Consumes: task 2's `ICivitaiPreviewPictures`, `PreviewFetch`, `PreviewFetchOutcome`; task 3's three `ILoraLibrary` members; task 1's `PreviewPictureType.Of`, `PictureCopyFailure`; `IStudioDatabase.Status` / `Changed`; `ILoraLibrary.CardsChanged`.
- Produces:

```csharp
namespace DiffusionNexus.Studio.Downloads.Civitai;

public interface ILoraPreviewCopies
{
    /// From now on it follows the library by itself: one pass now, one when the library opens, one after
    /// every change of the cards. Only subscribes and asks; never throws; a second call does nothing.
    void Start();

    /// Ends with the pass that begins after this call (StillLook.Ask's rule). For tests and for whoever
    /// wants to wait. Never throws for a picture, Civitai or the library.
    Task RunAsync(CancellationToken ct = default);
}

public sealed class LoraPreviewCopies(
    ILoraLibrary library, IStudioDatabase database, ICivitaiPreviewPictures pictures,
    ILogger<LoraPreviewCopies>? logger = null) : ILoraPreviewCopies, IDisposable
{
    internal const int GiveUpAfter = 3;
}
```

The constructor subscribes to nothing and starts nothing (resolving a service must do nothing: `DependencyInjectionTests`). `Dispose` unsubscribes and cancels what runs.

**One pass:**
1. `database.Status != DatabaseStatus.Ready` → end, no line.
2. `GetCardPicturesWithoutCopyAsync`. Empty → end, no line at Info.
3. A step in the log: `logger.Step("Keeping the LoRA Viewer's pictures on this PC")`.
4. For each picture, in the list's order: if another pass is owed, stop here (the owed one starts with a fresh list). `FetchAsync(picture.Url, picture.IsVideo, life)`, then:
   - `Fetched`: `PreviewPictureType.Of(bytes)` null → `NotePictureCopyFailedAsync(picture, PictureCopyFailure.NotAPicture)`, counted as refused. Else `SavePictureCopyAsync` → true counts as kept; false counts as nothing.
   - `Gone` / `NotCivitai` / `TooLarge` → `NotePictureCopyFailedAsync` with the word of that name, counted as refused.
   - `NotReachable` → nothing is noted. The third in a row (any other answer sets the row back to zero) ends the pass.
5. The end of the step:
   - all done: `step.Done("12 kept, 2 could not be fetched")` (only the parts that are not zero; `LogText.Count` for the plural), detail: `LogText.List` of the refused addresses, each as `"{word}: {address without query}"`.
   - gave way to an owed pass: `step.Stopped` with the same counts.
   - not reachable: `step.Stopped` with the counts, and **once per row of such passes** (`FirstOfARow`) `logger.Warning("Civitai's pictures could not be reached. The LoRA Viewer's pictures are fetched later.", detail: last reason)`. A pass that reached Civitai calls `Worked()`.
6. `LibraryNotOpenException` anywhere, or the service's own cancel → the pass ends quietly. Any other exception of a library call → the pass ends, and once per row (`FirstOfARow`, a second one) `logger.Warning("A LoRA picture could not be kept on this PC. Studio tries again later.", exception: ex)`. Nothing is noted as failed for it.

**Registration:** `services.AddSingleton<ILoraPreviewCopies>(sp => new LoraPreviewCopies(…, sp.GetService<ILogger<LoraPreviewCopies>>()))`, placed after the LoRA handler's line.

- [ ] **Step 1: Write the failing tests** (each awaits `RunAsync()`; the fake `ICivitaiPreviewPictures` answers per address and records its calls):
  - `APass_KeepsEveryPictureTheLibraryLists`: two pictures, both `Fetched` with JPEG bytes → `SavePictureCopyAsync` once each with type `jpg`; the log has one "… started" and one "… done" line whose message holds "2 kept".
  - `NothingToDo_WritesNoLineAtInfo`.
  - `WhileTheLibraryOpens_APassDoesNothing`: status `Opening` → the library was not asked.
  - `AGonePicture_IsNoted_AndThePassGoesOn`: outcomes `Gone`, `NotCivitai`, `TooLarge` → `NotePictureCopyFailedAsync` with `"gone"`, `"not-civitai"`, `"too-large"`; a fourth picture is still kept; the message holds "1 kept, 3 could not be fetched"; the addresses are in the detail and `TestLog.NoMessageHolds` them.
  - `AnAnswerThatIsNoPicture_IsNotedAndNotStored`: `Fetched` with `"<html>"u8` → noted `"not-a-picture"`, `SavePictureCopyAsync` never called.
  - `APassWithoutAConnection_EndsAfterThree_AndNotesNothing`: five pictures, all `NotReachable` → exactly three fetches, `NotePictureCopyFailedAsync` never, one warning.
  - `ASecondPassWithoutAConnection_WarnsNotAgain`, and `AfterAPassThatReachedCivitai_ItWarnsAgain`.
  - `TwoUnreachable_ThenOneFetched_ThenTwoUnreachable_GoesOn`: the row of three is not reached, all five are asked.
  - `APassGivesWayToTheOneThatIsOwed`: the fake's first fetch waits on a gate; while it waits the library raises `CardsChanged` (after `Start()`); the gate opens → the first pass asked for one picture only, and a second pass ran with a list read after the first.
  - `ASaveThatThrows_EndsThePass_WithOneWarning`: `SavePictureCopyAsync` throws `IOException` → no further fetch, one warning, `NotePictureCopyFailedAsync` never.
  - `ASaveThatSaysFalse_IsNotCounted_AndThePassGoesOn`.
  - `Start_RunsAPassNow_AndOneWhenTheLibraryOpens`: status `Opening` at `Start()` (nothing fetched), then `Ready` and `Changed` raised → the picture is kept.
  - `Start_Twice_SubscribesOnce`; `WithoutStart_AChangeOfTheCards_RunsNothing`.
  - `AfterDispose_NothingRuns`.
  - `TheLibraryClosingDuringAPass_EndsItQuietly`: `SavePictureCopyAsync` throws `LibraryNotOpenException` → no warning.
- [ ] **Step 2:** `dotnet test tests/DiffusionNexus.Studio.Downloads.Tests --filter "FullyQualifiedName~LoraPreviewCopiesTests"` → fails to compile.
- [ ] **Step 3:** Implement, following `StillLook`'s `Ask` / `RunAsync` / `NewPass` for "one pass and one more".
- [ ] **Step 4:** Build (0 warnings); `dotnet test tests/DiffusionNexus.Studio.Downloads.Tests --no-build --filter "FullyQualifiedName~LoraPreviewCopiesTests|FullyQualifiedName~LoraDownloadHandlerTests"` → all pass.
- [ ] **Step 5:** Commit `feat: #51: the cards' pictures are fetched in the background, newest first` and push.

---

### Task 5: Started with Studio, and written down (Electron, docs)

**Files:**
- Modify: `src/DiffusionNexus.Studio.Electron/Program.cs` (one start line after the recipes' line)
- Modify: `tests/DiffusionNexus.Studio.Electron.Tests/` — the existing `DependencyInjectionTests` (the service resolves; resolving it starts nothing) and a new test in the file that holds `LibraryImageEndpoint`'s tests
- Modify: `CLAUDE.md` (section "Library data", a new bullet block after "Pictures")
- Modify: `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md` (the bullet "Thumbnails of downloaded LoRAs are left for their own issue": add that #51 built it, with this plan's path)
- Modify: this plan (a section "As built" at its end: what differs from the plan, known limits)

**Interfaces:** Consumes task 4's `ILoraPreviewCopies.Start()`.

- [ ] **Step 1:** In `Program.cs`, after the "Bringing over the old app's recipes" line:

```csharp
// The LoRA Viewer's pictures (#51): the ones without a copy on this PC are fetched in the background, paced like every
// call to Civitai. It only subscribes here; the first pass begins when the library is open.
_ = StartUp.RunAsync(app.Services, "Starting to keep the LoRA Viewer's pictures",
    () => { app.Services.GetRequiredService<ILoraPreviewCopies>().Start(); return Task.CompletedTask; });
```

- [ ] **Step 2: Tests.** In `DependencyInjectionTests`: `ILoraPreviewCopies` resolves from the app's services (follow how the neighbouring singletons are checked there). Beside the endpoint's tests: `EveryPreviewType_IsServedAsAPicture`: for each of `jpg`, `png`, `webp`, `gif`, `avif`, `LibraryImageEndpoint.ContentTypeFor("x." + extension)` equals the MIME type `PreviewPictureType.Of` gives for that type's first bytes, and is not `application/octet-stream`. And `ACopyStoredForACard_IsServed_ForTheAddressThePageAlreadyHas`: `LibraryImageEndpoint.Decide` with a `PictureSource` that has a thumbnail file path and a web address, size `thumb`, and the **old** version token (the address hash) → a `FileAnswer` for that path with `CacheForever` false; with the new token → `CacheForever` true.
- [ ] **Step 3:** `CLAUDE.md`, section "Library data", after the "Pictures" bullet block, a block "**Copies of the cards' pictures** (#51, plan `docs/superpowers/plans/2026-12-26-lora-preview-pictures.md`)" that says, in the file's own style: which pictures (decision 1); the one door `ICivitaiPreviewPictures` and that it is paced and holds a picture in memory, 4 MB at most; that the type is read from the bytes; the three library calls and their condition (row, address, no copy yet), file first, then the row; the failure words and the 30 days; that a failure that may pass is noted nowhere and three in a row end a pass; when a pass runs, newest first, giving way; **that storing a copy raises no event, and why** (decision 12); that nothing here may run in a constructor; the known limits below.
- [ ] **Step 4:** The design's bullet and the plan's "As built".
- [ ] **Step 5: The whole check.** `dotnet build DiffusionNexus.Studio.slnx -c Release` (0 warnings), `dotnet test DiffusionNexus.Studio.slnx -c Release --no-build`, the script tests (`foreach ($t in Get-ChildItem Scripts/Tests -Filter *.Tests.ps1) { pwsh -NoProfile -File $t.FullName }`), `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check`. All green. A test that fails and is not of this plan: run it once more alone, and report it with its output either way.
- [ ] **Step 6:** Commit `feat: #51: Studio keeps the LoRA Viewer's pictures from its start on` (code and tests) and `docs: #51: copies of the cards' pictures` (CLAUDE.md, design, plan), push.

## Known limits (go into "As built" and CLAUDE.md)

- Only the pictures a card shows get a copy. The other pictures of a version's strip in the detail panel still come from Civitai, as for imported LoRAs.
- Without a connection at the start, the next try is the next change of the cards (a download that arrives, a missing-files check) or the next start. There is no timer.
- Cards an import adds while Studio runs are looked at with the next change of the cards or the next start (the import raises `BatchCommitted`, not `CardsChanged`).
- A copy is the picture as Civitai sent it on that day. A picture Civitai changes later under the same address is not fetched again.
- Studio is killed when its window closes: a file written a moment before its row is saved stays in the thumbnail folder without a row. It costs its bytes and nothing else.

## Out of scope

- Any change to `LibraryImageEndpoint`, to the cards' rules or to the LoRA Viewer's components.
- Copies of the strip's other pictures, of Browse Civitai's cards, of recipes or of the waitlist.
- A settings switch, a progress display, a page note. The log's step is all there is to see.
- A migration.

## As built

What differs from the plan, or was left open by it:

- **`WithoutCopy_ListsTheCardsPictureAndItsSafePicture` uses an NSFW still and a safe video.** With two stills the card's picture is the safe
  one already (`LoraNsfwRules.PrimaryPictureIndex` takes the first safe still), so the two ids differ within one version only when the safe
  picture is a video. A second test holds the other case: the shown version has NSFW pictures only and an older one has a safe picture.
- **The log's counts have a third part, "2 could not be reached".** One or two pictures that cannot be reached do not end a pass and are
  noted nowhere: without it a pass that got none of them would only say "done".
- **What ends a pass the same way again and again** (no connection, a full disk) writes its "stopped" line at Debug after the first time, as
  `StillLook` does.
- **An address of another host does not count as having reached Civitai:** nothing was asked. It does set the row of three back.
- **The write of the row cannot be cancelled:** a cancel that came back after it would delete the file the row names.
- An exception nobody thought of in `CivitaiPreviewPictures` is `NotReachable`, never `Gone`: it throws nothing but the caller's cancel.
- The registration stands after the line of the Civitai offers, whose comment covers the LoRA handler's line too.

The known limits are those above. Not checked: the running app, and Civitai's real server (the opt-in test was not run in this work).

## Review round 1: what changes (decided 2026-12-26)

A fresh reviewer ran the built code against a fake server. Four findings are important, and all four come from this plan's decisions 4, 8,
9 and 11, not from how they were built. They are replaced by R1 to R5 below. Afterwards the opt-in test against Civitai's real server was
run once by the planner and passed (a small JPEG).

**What was wrong**

1. Every answer but 408, 429 and 5xx was "gone for 30 days", and "gone" never ended a pass: one start behind a filter that answers 403 (or
   a block page, or a proxy's 407) marked every picture for a month, with a request every 1.5 s.
2. A failure that may pass was noted nowhere, the list is newest first, and three in a row end a pass: three pictures that always answer
   5xx at the top of the list kept everything below them from ever being fetched.
3. The pacer waits **inside** its one slot. A pass asked for 1.5 s each time, so a call the user waits for (a search in Browse Civitai) was
   held back by what was left of that, then by its own 750 ms: 2.2 s measured instead of 0.75 s at most, for as long as a pass runs.
4. A 429 of the picture server was reported to the cooldown all Civitai calls share: user calls stood still for 30 s at a time, and the
   pass drew two more 429s before it ended.

**R1. What a fetch can come to** (replaces the mapping of task 2). `PreviewFetchOutcome` is:

| Outcome | When | The service |
|---|---|---|
| `Fetched` | bytes came | keeps them, or notes `not-a-picture` when they are no picture |
| `Gone` | status 404 or 410, and nothing else | notes `gone` |
| `NotCivitai` | after the rewrite the address is not https on the host `image.civitai.com` (asked of `IsPictureAddress` and of the host itself): nothing is asked | notes `not-civitai` |
| `TooLarge` | more than 4 MB | notes `too-large` |
| `Refused` | any other 4xx (401, 403, 407, …), the site client's `InvalidOperationException` (sent on to another site, too many redirects), an empty answer | notes `refused` |
| `Failed` | 408, a 5xx, `TimeoutException`, and any exception nobody thought of | notes `not-now` |
| `RateLimited` | 429 | notes nothing, the pass ends at once |
| `NoConnection` | an `HttpRequestException` without a status, an `IOException` | notes nothing, the pass ends at once |

`NotReachable` is gone. **A 429 of the picture server is not reported to the shared cooldown** (`OnRateLimited` is not called): it is
another server than the API's, and the pass ending is answer enough. The door still waits for a cooldown the API drew.

**R2. Two kinds of noted failure** (replaces decision 8 and 9). `PictureCopyFailure` gets `Refused = "refused"` and `NotNow = "not-now"`,
and `public static TimeSpan RetryAfter(string? word)`: one day for `not-a-picture`, `refused` and `not-now` (it may be the surroundings: a
filter, a block page, a server that is ill); 30 days for every other word, the old app's too. `PictureCopies.RetryAfter` goes. So nothing
about the surroundings costs more than a day, and nothing is asked for at every pass.

**R3. The list's order** (replaces "highest id first" of decision 11): first the pictures without a noted failure, highest id first; after
them the ones whose noted failure is due again, the oldest try first. A picture that keeps failing is thus tried last and can keep nothing
behind it. Due: no date, or the date is `RetryAfter(word)` or longer ago.

**R4. What ends a pass** (replaces "three unreachable in a row"):
- `RateLimited` and `NoConnection`: at once. Nothing is noted.
- Three pictures in a row that were noted with a word of one day (`refused`, `not-now`, `not-a-picture`): the surroundings look broken.
  `Fetched` (a picture that is one) and `Gone` set the row back: both are an answer about the picture. `NotCivitai` and `TooLarge` set it
  back too.
- One `FirstOfARow` for these three endings: a warning the first time, the step's "stopped" line at Debug after that, until a pass gets a
  `Fetched` picture or a `Gone`. The messages, fixed words:
  - "Civitai's pictures could not be reached. The LoRA Viewer's pictures are fetched later."
  - "Civitai asked to wait. The LoRA Viewer's pictures are fetched later."
  - "Civitai did not send three pictures in a row. The LoRA Viewer's pictures are fetched later."
  Each with the last reason, or the three reasons, as the detail.
- The counts are "N kept, N could not be fetched" (what was noted). The part "could not be reached" goes: such a pass ends at the first.
- The detail of a noted picture is `"{word}: {address without query} ({reason})"`, so a log tells a 403 from a 404 (finding 5).

**R5. Pacing without holding anybody back** (replaces decision 4). In `CivitaiPreviewPictures.FetchAsync`, after the address check:
1. One request at a time through the door (a `SemaphoreSlim(1, 1)` over steps 2 to 4, not over the download).
2. `cooldown.WaitAsync(ct)`.
3. Its own interval, waited **outside the pacer**: what is left of `CivitaiApiGateway.BackgroundInterval * cooldown.IntervalMultiplier`
   since the door's own last request. Clock and delay are constructor seams exactly as `CivitaiRequestPacer` has them
   (`Func<long>? clock`, `Func<TimeSpan, CancellationToken, Task>? delay`).
4. `pacer.WaitAsync(TimeSpan.Zero, ct)`: a turn in the one slot and its time stamp, with no wait inside the slot. Then the door notes its
   own time.
So pictures keep 1.5 s from each other, every API call keeps its interval from the last picture, and a call the user waits for is held
back by its own interval at most.

**Also fixed in this round**

- The service follows `LoraFolderChanges.Changed` (Core, a registered singleton; a new constructor argument) besides the two it follows:
  switching on a LoRA folder makes new cards (finding 8).
- `PictureCopies.SaveAsync` writes through a `FileStream` and flushes it to the disk (`Flush(flushToDisk: true)`) before the row is
  written: after a power cut no row names an empty file (finding 11).
- Comments that say what is not so: the class remark of `CivitaiApiGateway` ("a user never waits behind a sync's longer interval"), the
  remark on `ICivitaiRequestPacer.WaitAsync(TimeSpan, …)` ("spaces itself behind interactive work"), and the comment of the test
  `ThePreviewPictures_ShareThePacerAndTheCooldownOfTheGateway`. Each gets the true sentence: the wait is spent inside the slot, so a caller
  with a long interval holds back whoever comes next; one that must not waits out its own interval first and asks with zero
  (`CivitaiPreviewPictures`). Comments only: no change to the pacer or the gateway.
- `CLAUDE.md`: the block "Copies of the cards' pictures" follows R1 to R5; the sentence that `ILoraCardList` is "the only caller of
  `ILoraLibrary.GetCardsAsync`" and that cards are read "never at startup" names the second caller (finding 10).

**Tests of this round** (each fails before its change)

- Core: `RetryAfter_IsADayForWhatMayPass_And30DaysForEveryOtherWord` (the three words, `gone`, `too-large`, `not-civitai`, a word of the
  old app, null).
- Civitai (`CivitaiPreviewPicturesTests`): the `Statuses` theory with 404 and 410 → `Gone`; 401, 403, 407 → `Refused`; 408, 500, 503 →
  `Failed`; 429 → `RateLimited`; no status → `NoConnection`. `A429_DoesNotTellTheSharedCooldown` (the multiplier stays 1).
  `SentToAnotherSite_IsRefused`, `AnEmptyAnswer_IsRefused`, `ATimeout_IsFailed`, `AnExceptionNobodyThoughtOf_IsFailed`,
  `ABrokenConnection_IsNoConnection` (`IOException`). `AnAddressOnCivitaisDomainsThatIsNotThePictureServer_IsNotCivitai`
  (`https://civitai.com/a/b/c.jpeg`: no request). `ItsOwnInterval_IsWaitedOutsideThePacer`: the recording pacer is asked with
  `TimeSpan.Zero` every time; the delay seam gets nothing for the first request and what is left of 1.5 s for the second.
  `ACallTheUserWaitsFor_IsHeldBackByItsOwnIntervalAtMost`: the real `CivitaiRequestPacer` on a clock and a delay the test owns; a picture
  goes out, then `pacer.WaitAsync(CivitaiApiGateway.InteractiveInterval)` is asked for a delay of 750 ms at most.
  `TwoCallsAtOnce_GoOutOneAfterTheOther`. `OverTheRealSiteClient…`: three tests with the real `CivitaiSiteClient` on a fake
  `HttpMessageHandler`: a 301 to `https://blobs-b2.civitai.com/…` and then a JPEG → `Fetched`; a 403 → `Refused`; a 301 to
  `https://example.com/…` → `Refused`.
- Data (`LoraLibraryPictureCopyTests`): `WithoutCopy_ListsAFailureThatMayPassAgainAfterADay_NotBefore`,
  `WithoutCopy_PutsTheOnesThatFailedLast_TheOldestTryFirst`; the two 30-day tests use the word `gone`.
- Downloads (`LoraPreviewCopiesTests`): `ALibraryThatIsRefusedEverywhere_NotesThree_AndEndsThePass` (200 pictures, all `Refused`: three
  requests, three notes `refused`, one warning). `ThreePicturesThatAlwaysFail_KeepNothingBehindThem` (two passes on a small fake library
  that lists by what was noted, as R3 says: the second pass keeps the rest). `A429_EndsThePassAtOnce_AndNotesNothing`,
  `WithoutAConnection_ThePassEndsAtOnce_AndNotesNothing` (in place of `APassWithoutAConnection_EndsAfterThree…`).
  `AGonePictureBetweenTwoThatFailed_SetsTheRowBack`. `TheDetail_SaysWhyAPictureWasNotKept`. `AChangeOfTheLoraFolders_RunsAPass`.
  `Dispose_WhileAnotherPassIsOwed_EndsBoth`. Tests of the old counting go or are rewritten.

**Known limits added by this round** (CLAUDE.md and here)

- A copy whose file was deleted from the thumbnail folder is not fetched again: the row still names it. With a connection the card shows
  Civitai's picture as before; without one it shows none (finding 6; the import's own thumbnails have always been so).
- A LoRA that is downloaded again, or whose version the library had already, keeps its old picture rows and is not at the top of the list
  (finding 7).
- While an import runs, a save may be refused by the database: the pass ends with one warning and the next one goes on.

**Not taken from the review:** a still on one of Civitai's domains other than `image.civitai.com` is now `not-civitai` (R1), so finding 12
needs nothing more.

### Review round 1 as built

R1 to R5, the other fixes and all tests named are built. Of the first "As built", the points about "could not be reached", about
`NotReachable` and about an address of another host are replaced by R1 and R4. What the section left open, or where the code says more:

- `PictureCopyFailure.MayPass(word)` is the one place that knows the three words of one day: `RetryAfter` and the service's row of three both
  ask it.
- A status below 400 that is no success (a redirect without an address, say) is `Failed`, as anything nobody thought of. The site client's
  refusal of a file that declares more than 200 MB is an `InvalidOperationException` too, so it is `Refused`.
- The reason of `not-a-picture` is the service's own sentence, "What came is not a picture.": the door says nothing about the bytes.
- `ThePreviewPictures_ShareThePacerAndTheCooldownOfTheGateway` now holds the cooldown the other way round: the door waits for the one the
  API drew, and its own 429 leaves it as it was.
- `AGonePictureBetweenTwoThatFailed_SetsTheRowBack` is a theory over the four answers that set the row back.
- The flush to the disk has no test: a power cut cannot be played in one.
- **Changed after the fix round (the planner, 2026-12-26):** an answer that breaks off (an `IOException` while the bytes come) is `Failed`,
  not `NoConnection` as R1's table says. As `NoConnection` one picture whose connection breaks off every time ended every pass at its place
  and was noted nowhere, so nothing below it was ever fetched: the fault of finding 2 again, smaller. `NoConnection` is now only "no answer
  at all" (an `HttpRequestException` without a status). When the line is really down, one picture is noted `not-now` for a day and the next
  one ends the pass.

## Review round 2: what changes (decided 2026-12-26)

A second fresh reviewer ran HEAD `93a1a18` with real sockets, the real site client, door, pacer and service. Round 1's findings 1, 3 and 4
are closed by measurement (three requests per pass under a server that refuses everything; a user's call held back by its own interval
alone; a 429 of the picture server touches nothing else). Finding 2 is only partly closed, and one new test is unsteady.

**What was wrong**

1. **Important.** An `HttpRequestException` without a status is not always the line: .NET throws it too when the server closes the
   connection without an answer for one address, and when the host a picture is sent on to cannot be reached. Such a picture, and one that
   always draws a 429, ended every pass at its place and was noted nowhere: 0 of 99 pictures below it were kept in 40 passes.
2. **Important.** `TwoCallsAtOnce_GoOutOneAfterTheOther` records from two threads into a plain list: 182 failures in 100,000 runs. The
   owner's build script stops at any failed test.
3. Small: a library that is complete but for three pictures that always fail warned at every day's first start, though nothing was cut short.
4. Small: a pass gave way before its first picture, so a steady stream of events fetched nothing, with an Info line each time.
5. Small: the door looked at the cooldown before its own 1.5 s wait and not after it: a picture still went out into a cooldown the API drew meanwhile.
6. Small: a noted date in the future (a PC clock that was ahead) left a picture alone until that date plus its day or 30 days.
7. Small: two sentences (`ICivitaiPreviewPictures`: "or it broke off"; `CLAUDE.md`: the folders' change is a next try too).
8. Not a finding, but what is left of round 1's first: a server that answers **404 to everything** has every picture asked for in one pass
   and noted `gone` for 30 days.

**S1. Nothing ends a pass without a note** (replaces "notes nothing" in R1's table and R4). `NoConnection` and `RateLimited` note `not-now`
on the picture they came for, and then end the pass at once as before. So **every answer but a kept picture is noted on its row**, and no
picture can stand in the way twice: it is tried last, a day later. A start without a connection costs one picture one day.

**S2. A warning is for news.** `PictureWithoutCopy` gets a fourth value, `bool FailedBefore = false`: a failure was noted on the row before
(any word, the old app's too); `PictureCopies.ListAsync` sets it. Every ending of R4 and S3 warns only when at least one of the pictures
that brought it about has `FailedBefore` false. Otherwise the pass ends with its "stopped" line at Debug and no warning: three pictures that
fail every day are no news. The one `FirstOfARow` stays as it is on top of that.

**S3. Ten "gone" in a row end a pass too** (`LoraPreviewCopies.GoneInARow = 10`): ten answers `Gone` with no kept picture between them.
The ten stay noted for their 30 days; the rest is not asked. The message: "Civitai says ten pictures in a row are gone. The LoRA Viewer's
pictures are fetched later." So a picture server that answers 404 to everything (another address scheme, say) costs ten pictures per pass,
not the library. Only a kept picture sets this row back.

**S4. A pass gives way only after it asked for one picture,** and its "stopped" line for that is at Debug: under a stream of events every
pass still gets one picture further, and the console is not filled.

**S5. The door's order is: its own interval, then the cooldown, then the pacer's turn** (`WaitForTheTurnAsync`), so a cooldown the API
drew during the 1.5 s is waited out as well. The interval is still measured from the door's own last request.

**S6. A noted date in the future is due** (`PictureCopies.ListAsync`).

**S7. Sentences and tests**
- `ICivitaiPreviewPictures`: `NoConnection` is "no answer at all" and nothing else; `RateLimited` and `NoConnection` say that the picture
  is noted. `LoraPreviewCopies.cs`: the comment "Neither is about this picture" goes. `CLAUDE.md`: the block follows S1 to S6 (the rule
  "whatever ends a pass without a note must not be about one picture" becomes "nothing ends a pass without a note"), and a change of the
  LoRA folders is named among the next tries.
- `TwoCallsAtOnce_GoOutOneAfterTheOther` records under a lock (or into a concurrent collection); look at every other test of
  `CivitaiPreviewPicturesTests` that records from more than one thread and do the same there.

**Tests of this round** (each fails before its change, but the two marked "holds")
- Civitai: `ACooldownTheApiDrewDuringItsOwnInterval_IsWaitedOutToo` (the order of the recorded steps: own delay, cooldown, pacer).
  `ACallCancelledWhileItWaits_LeavesTheSlotFree` (holds: a second call goes through after a first one was cancelled in its own delay).
- Data: `WithoutCopy_ListsADateInTheFutureAsDue`; `WithoutCopy_SaysWhatFailedBefore` (a row with a failure word, also one of the old
  app's, has `FailedBefore` true; a row without has false).
- Downloads (`LoraPreviewCopiesTests`): `WithoutAConnection_ThePictureIsNotedForADay_AndThePassEnds` and
  `A429_ThePictureIsNotedForADay_AndThePassEnds` (in place of the two "…NotesNothing" tests).
  `OnePictureThatNeverGetsAnAnswer_KeepsNothingBehindIt` (the small fake library that lists by what was noted: the picture at the top
  always answers `NoConnection`; after two passes every other picture is kept). `ThreeThatFailedBefore_EndThePassWithoutAWarning`.
  `TwoThatFailedBeforeAndOneNewOne_Warn`. `TenGoneInARow_EndThePass_WithAWarning` (30 pictures all `Gone`: ten requests, ten notes).
  `AKeptPictureBetweenThem_SetsTheRowOfGoneBack`. `APassAsksForOnePicture_BeforeItGivesWay` (an owed pass from before the first picture:
  one request, then it gives way; its line is at Debug). `Dispose_TakesItsHandlersOff` is **not** written: after `Dispose` nothing runs
  whether or not the handler is still on the event, so there is nothing to see without reflection.

**Left as it is**
- Nine pictures that always fail at the top of the list need four passes until everything else is fetched (three per pass), and a pass
  needs an event or a start. Since S2 they warn once, not daily.
- Passes that each give way after one or two pictures never reach three in a row and never warn. Each picture is noted all the same.

### Review round 2 as built

S1 to S7 and all tests named are built. What the section left open, or where the code says more:

- **A picture that came sets the row of "gone" back,** also when it was not kept because its row went meanwhile: the server sent it.
- **An ending that is no news does not use up the warning:** the next one that is news is said.
- **Changed after the fix round (the planner, 2026-12-26): only a picture that came sets the one warning back,** not a `Gone` as R4 says.
  As built first, a `Gone` set the `FirstOfARow` back, so the tenth "gone" found it set back: under a picture server that answers 404 to
  everything each pass wrote a warning, for ten other pictures each time. `TenGoneInARow_PassAfterPass_WarnOnce` holds it.
- The own interval comes before the cooldown now, so `ACooldownOfTheApi_…` expects the two in that order.
- `ThreeThatFailedBefore_…` and `OnePictureThatNeverGetsAnAnswer_…` are theories over the endings. Three tests are more than named: a failed
  picture between the "gone" ones does not set their row back, a save finds the row of a picture that failed before, and
  `ACallCancelledWhileItWaits_…` made the test's own delay follow its token.
- `AKeptPictureBetweenThem_…` and `TwoThatFailedBeforeAndOneNewOne_Warn` passed before the change too: there was no ending by "gone" and no
  silence to break. They hold the new rules from the other side.
- `TwoCallsAtOnce_…` 100,000 times in one process: 55 failures before, none after.

## Review round 3 (2026-12-26): nothing that stops a merge

A third fresh reviewer ran HEAD `dab5ac6`: the real library on SQLite, the real service, door, pacer, cooldown and site client, loopback
sockets, 29 kinds of answer for one bad picture on top of 100, 40 passes each. Round 2's two important findings are closed by measurement:
after two passes the other 99 were kept for every kind of answer, each bad picture is noted, and the two test classes ran 200 times each
(and every case 1,000 times in one process) without a failure. No important finding; five small ones.

**Fixed by the planner**

- An address whose host .NET cannot read as an international name (`UriFormatException` from `IdnHost`) threw out of the door before its
  `try`, and ended every pass at that row without a note. `IsOnThePictureServer` throws nothing now: such an address is `NotCivitai`.
  `AnAddressThatCannotBeRead_IsNotCivitai_AndThrowsNothing` failed before.
- `too-large` counts in the row of ten with `gone`: a picture server that sends every picture whole had every picture asked for in one
  pass, up to 4 MB read each. `TenTooLargeInARow_EndThePass_AsTenGoneDo`. The message names both.
- Sentences in `CLAUDE.md` and the comments that said more than is so: how many pictures a pass gives up on (three, one or ten, by the
  ending), that the library refusing a write ends a pass without a note, that the warning is once per run of Studio, and what
  `NoConnection` covers.

**Left as it is, and written down in `CLAUDE.md`**

- One row whose save or note the database always refuses ends every pass at its place. No cause that hits one row alone is known; what
  hits all rows (a full disk, a busy database) passes, and the next pass goes on.
- A library whose pictures all failed in the old app warns of nothing under a filter: by S2 none of it is news.
- Scattered pictures that always draw a 429 or no answer each end their pass, so the rest fills up over as many passes.
