# LoRA Viewer: newer and other versions (#45) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The LoRA Viewer's detail panel lists every version of the LoRA that Civitai has, announces a newer one, and downloads any of them through the download system of #43.

**Architecture:** The panel keeps showing the library's data at once, as today. Beside that it asks `ICivitaiOffers` for the card's Civitai page and shows the answer in a block of its own, which may fail without touching the rest. What counts as "newer" is plain code in the Downloads project, tested without Blazor. Nothing here downloads, queues or opens a dialog of its own: one click goes through `ICivitaiOffers.RequestsAsync` + `IDownloads.AddAsync`, every other version through `DownloadPrompt`.

**Tech Stack:** as #43 and #44 (.NET 10, Blazor Server, xUnit, bunit, FluentAssertions 7.2.2, Moq). No new package.

**Spec:** `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md`; issue #45 (text below); the mockup's screen "4 LoRA Viewer" (`E:\Repos\DiffusionNexus.Studio\.superpowers\brainstorm\downloads-mockup\index.html`, git-ignored, read only).

Issue #45, "Done when": for a LoRA with an older version installed, the panel offers the newest one, and one click later both are in the library.

## What is there already (read before Task 1)

- `src/DiffusionNexus.Studio.Electron/Components/Pages/LoraViewer/LoraDetailPanel.razor`: the panel. It loads `ILoraLibrary.GetDetailAsync(Card)`, drops a late answer (`IsCurrent`), and has a `<select class="lv-version">` that picks which **local** version's pictures, trigger words, files and description are shown. That select stays as it is: it answers "which version am I looking at". The new block answers "what else is there, and get it".
- `LoraCard` (`src/DiffusionNexus.Studio.Core/Library/LibraryModels.cs`) has `CivitaiPageId` (int?, the Civitai model page; null for a LoRA that is not on Civitai) and `FilePath` (the shown version's file, full path).
- `ICivitaiOffers` / `CivitaiOffers` (`src/DiffusionNexus.Studio.Downloads/Civitai/`): `FindAsync(string link)`, `RefreshAsync(ModelOffer)` (no call to Civitai), `RequestsAsync(offer, versionIds, folder, sort, askedBy)` (`folder` given and `sort: false` → the file goes exactly into `folder`), `OfferRefusedException`. `ModelOffer.Versions` is newest first; `VersionOffer.State` is judged against the whole library, not one folder.
- `DownloadPrompt` (scoped) opens the one download dialog (`Components/Downloads/DownloadDialog.razor`); `DownloadsPanelState.Open()` opens the downloads panel.
- How a page does a one-click download and treats a refusal: `Components/Pages/BrowseCivitai/BrowseCivitaiPage.razor`, the method around the line `Offers.RequestsAsync(card.Offer, [newest.VersionId], folder: null, sort: true, AskedBy)`. Follow it.
- `Services/Library/LoraCardList.cs` already reloads the cards on `ILoraLibrary.CardsChanged`; the page hands the panel a new `LoraCard` instance with the same key, and the panel then "keeps itself as it is" (`Card.Equals(_loadedCard)`).
- Test fakes: `tests/DiffusionNexus.Studio.Electron.Tests/Support/FakeDownloads.cs` (`FakeDownloads`, `FakeCivitaiOffers`); the panel's tests: `tests/DiffusionNexus.Studio.Electron.Tests/Components/LoraViewer/LoraDetailPanelTests.cs`.

## Global Constraints

- `CLAUDE.md` is binding, with its sections "Downloads" and "Browse Civitai": one way in. The panel has no queue, no transfer and no dialog of its own.
- Only `DiffusionNexus.Studio.Civitai` calls Civitai, and the panel reaches it only through `ICivitaiOffers`. Civitai is asked when a card's panel opens, never at app start and never for the whole library.
- Nothing is deleted or replaced: a new version goes beside the installed one.
- The local part of the panel never waits for Civitai and never changes because Civitai failed.
- A plain key never reaches rendered HTML, a log, a URL or an exception text.
- Texts given here are copy. Build 0 warnings, then all tests, after every task.
- Tests never call the real Civitai. Task 4's check is the one place that does, anonymously, without any key.

## Decisions

- **"Newer" is decided by Civitai's own order and by base model** (the issue's rule). Walk the offer's versions newest first. A version is announced when it is `Free` or `InQueue`, its base model equals (ignoring case) the base model of a version further down the list that is `Installed`, and no `Installed` version with that base model stands above it. The first such version is the one announced. A base model whose installed version Civitai no longer lists announces nothing: without the installed one in the list, "newer" cannot be known. Early-access and paid versions are never announced; they are listed with their chip.
- **Where it goes:** into the folder of the card's shown file (`Path.GetDirectoryName(Card.FilePath)`), not sorted. Reason: the card is one Civitai page in one LoRA folder, so only there does the new version join the same card. When that folder cannot be named (blank), the banner's button opens the dialog instead.
- **The dialog starts in that folder too.** `DownloadAsk` gets `Folder`; the dialog begins with it and with sorting off, and says "Beside the version you have." The user can still change both.
- **No toast.** After the click the banner's button reads "Downloading…" and opens the downloads panel; the footer shows the download. A toast would say the same a third time.
- **Long lists:** the first 5 rows, then "Show all {n}".
- **Two lists of versions stay two.** The select is for looking, the block is for getting. Merging them would make the local part wait for Civitai.

## Review Focus

1. Another card is opened while Civitai's answer for the first is on its way: the answer never shows in the second card's panel, and "Asking Civitai" belongs to the newest card.
2. A download finishes while the panel is open: the version the user was looking at stays selected, the picture strip is not rebuilt, the focus does not jump, and the row turns to "Installed".
3. The installed version is no longer on Civitai, or a newer version is for another base model: no banner.
4. Civitai answers "too many requests" or not at all: one sentence and "Try again"; no retry loop; the local part is untouched.
5. The library changes under the click (the version was installed by another download a moment ago): no second download; the sentence of the refusal shows, and the rows are judged again.

## File Structure

| Path | Responsibility |
|---|---|
| `src/DiffusionNexus.Studio.Downloads/Civitai/NewerVersion.cs` (new) | Which version of an offer is announced as newer |
| `src/DiffusionNexus.Studio.Downloads/Civitai/ICivitaiOffers.cs`, `CivitaiOffers.cs` (modify) | An offer by model id |
| `src/DiffusionNexus.Studio.Electron/Services/Downloads/DownloadPrompt.cs` (modify) | `DownloadAsk.Folder` |
| `src/DiffusionNexus.Studio.Electron/Components/Downloads/DownloadDialog.razor` (modify) | Starts in the asked folder |
| `src/DiffusionNexus.Studio.Electron/Components/Pages/LoraViewer/LoraCivitaiVersions.razor` (new) | The banner and the block "On Civitai" |
| `…/LoraViewer/LoraDetailPanel.razor` (modify) | Hosts the block; reloads its detail quietly when the library changed |
| `src/DiffusionNexus.Studio.Electron/wwwroot/app.css` (modify) | The block's styles, from the mockup's `.upd` and `.ver` |

---

### Task 1: What is newer, and an offer by model id

**Files:** create `src/DiffusionNexus.Studio.Downloads/Civitai/NewerVersion.cs`; modify `ICivitaiOffers.cs`, `CivitaiOffers.cs`; tests `tests/DiffusionNexus.Studio.Downloads.Tests/Civitai/NewerVersionTests.cs` and the existing `CivitaiOffers` tests' file; `tests/DiffusionNexus.Studio.Electron.Tests/Support/FakeDownloads.cs` (`FakeCivitaiOffers` gets the new member: answers by id from a `Dictionary<int, OfferAnswer> ById`, counts in `IdLookups`, honours `Gate`).

**Interfaces — Produces:**

```csharp
public static class NewerVersion
{
    /// The version to announce, by the rule under "Decisions"; null when there is none.
    public static VersionOffer? Of(ModelOffer offer);
}

// ICivitaiOffers
/// The offer for a Civitai model page by its id (the LoRA Viewer, #45): the same answers as for a link.
Task<OfferAnswer> FindAsync(int modelId, CancellationToken ct = default);
```

- `FindAsync(int)` shares its code with `FindAsync(string)` (one private method that takes the model id and the linked version id); the same catch blocks, the same `LibraryNotReady` rule. `LinkedVersionId` is null. A model id ≤ 0 → `NotFound`.

- [ ] Failing tests, `NewerVersionTests` (offers built by hand; `v(id, name, baseModel, state)`):
  - `ANewerFreeVersionOfTheSameBaseModel_IsAnnounced` — [v3 SDXL Free, v2 SDXL Installed] → v3.
  - `TheNewestOfSeveral_IsAnnounced` — [v4 Free, v3 Free, v2 Installed], all SDXL → v4.
  - `AVersionInTheQueue_IsStillAnnounced` — [v3 InQueue, v2 Installed] → v3.
  - `ANewerVersionForAnotherBaseModel_IsNot` — [v3 Pony Free, v2 SDXL Installed] → null.
  - `EarlyAccessAndPaid_AreNot_ButAFreeOneBelowThemIs` — [v5 EarlyAccess, v4 Paid, v3 Free, v2 Installed], all SDXL → v3.
  - `AnOlderVersion_IsNot` — [v2 Installed, v1 Free] → null.
  - `TheNewestInstalledCounts` — [v3 Installed, v2 Free, v1 Installed] → null.
  - `PerBaseModel` — [v4 Pony Installed, v3 SDXL Free, v2 SDXL Installed, v1 Pony Free] → v3.
  - `NothingInstalledInTheList_AnnouncesNothing` — [v3 Free, v2 Free] → null.
  - `BaseModelsCompareWithoutCase_AndAMissingOneNeverMatches` — "sdxl 1.0" vs "SDXL 1.0" → announced; null vs null → null.
  - `NoFile_IsNot` — [v3 NoFile, v2 Installed] → null.
- [ ] Failing tests for `FindAsync(int)` beside the existing ones for the link: `ById_GivesTheOffer_NewestFirst`; `ById_UnknownModel_IsNotFound`; `ById_TooManyRequests_IsTryLater_WithTheWait`; `ById_ABrokenConnection_IsFailed`; `ById_WhileTheLibraryOpens_IsLibraryNotReady`; `ById_AsksCivitaiOnce`.
- [ ] Run them: they fail (the type and the member do not exist).
- [ ] Implement. Build 0 warnings. `dotnet test tests/DiffusionNexus.Studio.Downloads.Tests --no-build --filter "FullyQualifiedName~NewerVersion|FullyQualifiedName~CivitaiOffers"` passes; then all tests.
- [ ] Commit: `feat: which version of a LoRA is newer, and an offer by model id (#45)`

### Task 2: The dialog can start in a given folder

**Files:** `Services/Downloads/DownloadPrompt.cs`, `Components/Downloads/DownloadDialog.razor`; tests in the dialog's existing test file.

**Interfaces — Produces:**

```csharp
public sealed record DownloadAsk(string? Link, ModelOffer? Offer, string AskedBy, IReadOnlyList<ModelOffer>? Several = null)
{
    /// The folder the dialog starts with, not sorted (the LoRA Viewer: beside the version the user has); null for the settings' folder.
    public string? Folder { get; init; }
}
// DownloadPrompt
public void Ask(ModelOffer offer, string askedBy, string? folder = null);   // blank counts as null
```

- The dialog, when `Ask.Folder` is set: `_folder = Ask.Folder`, `_sort = false` from the start, and the line under the path reads "Beside the version you have." while both are unchanged. "Sort into subfolders" and "Change folder…" work as before; after either the existing sentences apply. Everything else (the outside-the-LoRA-folders note, free space, the foot) follows from `_folder` as today.

- [ ] Failing tests: `AnAskWithAFolder_StartsThere_Unsorted_AndSaysBeside`; `AnAskWithAFolder_RequestsGoThere_Unsorted` (the fake's `RequestCalls` has that folder and `Sort == false`); `AnAskWithAFolder_SortingOn_UsesTheOldSentence`; `AnAskWithoutAFolder_IsAsBefore`; `Prompt_ABlankFolder_IsNone`.
- [ ] Implement; build 0 warnings; all tests pass.
- [ ] Commit: `feat: the download dialog can start beside a file (#45)`

### Task 3: The block in the panel

**Files:** create `Components/Pages/LoraViewer/LoraCivitaiVersions.razor`; modify `LoraDetailPanel.razor`, `wwwroot/app.css`; tests `tests/DiffusionNexus.Studio.Electron.Tests/Components/LoraViewer/LoraCivitaiVersionsTests.cs` and `LoraDetailPanelTests.cs`.

**`LoraCivitaiVersions`** — parameters: `[EditorRequired] LoraCard Card`. Injects `ICivitaiOffers`, `IDownloads`, `DownloadPrompt`, `DownloadsPanelState`. It renders two things, in this order, and the panel places it right under the base-model chips, above the version select:

1. **The banner** (`div.lv-update`, only when `NewerVersion.Of(offer)` is a version and `offer.IsLora`):
   "A newer version is on Civitai: {version name}" and one button:
   - state `Free`: "Download · {size}" (accent; without " · {size}" when Civitai names none; sizes through `SizeText.Of`). Click → `Offers.RequestsAsync(offer, [id], folder: Beside, sort: false, "LoRA Viewer")`, then `Downloads.AddAsync(requests)`. `Beside` blank → `Prompt.Ask(offer with { LinkedVersionId = id }, "LoRA Viewer")` instead. No requests came back → the same dialog. The button is off while the click is at work.
   - state `InQueue`: "Downloading…" → `Panel.Open()`.
   - A refusal (`OfferRefusedException`) or another failure of the click: its sentence under the banner (`p.dl-error`, `role="alert"`), then the offer is judged again (`RefreshAsync`).
2. **The block** (`section.lv-detail-section.lv-civitai`, heading `h6` "On Civitai"):
   - `Card.CivitaiPageId` is null → "This LoRA is not on Civitai." No request.
   - While asking → `LibraryWaiting` with "Asking Civitai".
   - `OfferProblem.NotFound` → "This LoRA is no longer on Civitai." (no button). `TryLater` → "Civitai asks to wait a moment." `Failed` → "Civitai could not be reached." `LibraryNotReady` → the answer's text. The last three with a text button "Try again", which asks once more.
   - An offer that is not a LoRA (`!IsLora`) → its rows without buttons, and under them `CivitaiOffers.NotALoraText(offer.Type)`.
   - Otherwise one row per version, newest first (`div.lv-ver`): the name; "{base model} · {size}" (either part left out when unknown); and at the right, by state: `Installed` → chip "Installed"; `InQueue` → chip "Downloading"; `Free` → text button "Download…" → `Prompt.Ask(offer with { LinkedVersionId = v.VersionId }, "LoRA Viewer", Beside)`; `EarlyAccess` → chip "Early access", with the title "Free on {date}" (`d MMM yyyy`, invariant culture) when `FreeAt` is known; `Paid` → chip "Paid"; `NoFile` → chip "No file".
   - More than 5 rows: the first 5, then a text button "Show all {n}"; after it, all rows. A new card starts with 5 again.

Rules:
- A new `Card` (another key) cancels the running question, clears the block and asks for the new one; a late answer is dropped (the panel's `IsCurrent` pattern; Review Focus 1). A new instance with the **same key** asks nothing.
- On `IDownloads.Changed` and on `ILoraLibrary.CardsChanged`: `Offers.RefreshAsync(offer)` (no call to Civitai), through `InvokeAsync`; only the newest refresh's answer is taken. A refresh that answers with a problem keeps the rows that are shown. Unsubscribe in `Dispose`.
- `Beside` = `Path.GetDirectoryName(Card.FilePath)`; null or blank counts as none.

**`LoraDetailPanel`** — changes:
- Hosts `<LoraCivitaiVersions Card="Card" />` as placed above, inside the branch that shows the detail: "no longer in the library", a failed load and the wait for the local detail show no block.
- Subscribes to `ILoraLibrary.CardsChanged`: reads the detail again **quietly**. What is shown stays until the new detail is there; then `_detail` is replaced and `_version` becomes the version with the same `Id` (else the first). `_error`, `_gone` and the focus are not touched by a quiet read, and a quiet read that fails or is cancelled changes nothing (Review Focus 2). The strip keeps its `@key="version.Id"`, so it is not rebuilt. A switch of the card cancels a quiet read like any load.

**Styles:** take `.upd` and `.ver` from the mockup's `mock.css` as `.lv-update` and `.lv-ver`, with the panel's existing variables and chip classes; the banner's button and the rows must not overflow the panel at its narrowest width (the window at 1,000 px with the sidebar open).

- [ ] Failing tests, `LoraCivitaiVersionsTests` (bunit; `FakeCivitaiOffers.ById`, `FakeDownloads`):
  - `ACardWithoutAPage_SaysNotOnCivitai_AndAsksNothing`
  - `WhileAsking_ShowsAskingCivitai`
  - `ListsEveryVersion_NewestFirst_WithBaseModelSizeAndState` (a theory row per state for the chip or button)
  - `ANewerVersion_ShowsTheBanner_WithItsSize`; `NoNewerVersion_NoBanner`
  - `TheBannersButton_AddsThatVersion_BesideTheShownFile_Unsorted` (`RequestCalls`: the folder of `Card.FilePath`, `Sort == false`, asked by "LoRA Viewer"; `FakeDownloads` got the requests)
  - `TheBanner_WhileItsVersionIsQueued_ReadsDownloading_AndOpensThePanel`
  - `TheBanner_WithoutAFolder_OpensTheDialog`
  - `DownloadOnARow_OpensTheDialog_ForThatVersion_BesideTheShownFile` (`Prompt.Current.Offer.LinkedVersionId`, `.Folder`)
  - `ARefusal_ShowsItsSentence_AndJudgesAgain` (Review Focus 5; `InstalledNow` holds the version)
  - `AnotherCard_DropsTheFirstAnswer` (Review Focus 1; the fake's `Gate`)
  - `TheSameCardAgain_AsksNothing`
  - `TooManyRequests_ShowsTheSentence_AndTryAgainAsksOnce` (Review Focus 4); `NotFound_HasNoTryAgain`
  - `ADownloadsChange_JudgesAgain_WithoutAskingCivitai` (`IdLookups` stays 1; the row turns to "Installed")
  - `ARefreshThatFails_KeepsTheRows`
  - `MoreThanFive_ShowsFive_AndShowAll`
  - `NotALora_ListsWithoutButtons_AndSaysWhy`
- [ ] Failing tests, `LoraDetailPanelTests`: `TheLibraryChanged_ReadsAgain_KeepsTheSelectedVersion_AndTheFocus` (select the second version, raise `CardsChanged`, the second is still selected and `FocusAsync` was not called again); `AQuietReadThatFails_KeepsWhatIsShown`; `TheBlock_IsNotShown_WhenTheLoraIsGone`; the existing tests pass unchanged (register the fakes they now need in their setup).
- [ ] Run them: they fail.
- [ ] Implement; build 0 warnings; all tests pass.
- [ ] Commit: `feat: the detail panel lists the versions on Civitai and gets them (#45)`

### Task 4: Docs and the check in the running app

- `CLAUDE.md`: under "Downloads" or the LoRA Viewer's part, three lines: the panel's block asks through `ICivitaiOffers` only when a card opens; "newer" is `NewerVersion.Of` and why (Civitai's order, per base model, nothing announced when the installed version is not listed); a version from the viewer goes beside the shown file. The design's "As built" gets a section "#45 LoRA Viewer versions".
- Headless check (the recipe in `CLAUDE.md`'s "Downloads" section and in the design's "As built" for #43: a copy of `bin/Debug/net10.0/win-x64` without `.electron` on `E:\Temp\…`, `DIFFUSIONNEXUS_STUDIO_DATA` = a scratch folder, `ASPNETCORE_ENVIRONMENT=Development`, the port from "Now listening on", Python Playwright with the installed headless shell). Scratch data folder with one scratch LoRA folder, no key, safe-for-work models only:
  1. Find a small free LoRA with at least two versions of the same base model that Civitai lets download without a key (try through Browse Civitai or a link; several tries are fine). Paste the link of its **older** version (`?modelVersionId=`) into the search box and download it.
  2. Open its card in the LoRA Viewer: the local part is there at once; "Asking Civitai", then the rows; the banner names the newest version. Screenshot at 1,440 px and at 1,000 px with the sidebar open: nothing overlaps or is cut.
  3. Click the banner's button: it reads "Downloading…"; when the download is done the banner is gone, the row says "Installed", the version select lists both as installed, and both files lie in the same folder. No reload of the page in between.
  4. "Download…" on another row: the dialog opens with that version ticked, "Goes to" = that folder, "Beside the version you have."
  5. A LoRA without a Civitai page: if the scratch library can hold one without a call to Civitai (a small `.safetensors` copied into the scratch LoRA folder and imported), open its card: "This LoRA is not on Civitai." If it cannot, skip this step and say so. A failing Civitai is covered by the tests only.
  If Civitai refuses every anonymous download, say so in the report and name what was seen and what was not; do not use a key. Stop the app by its process id; delete what was downloaded.
- [ ] Commit: `docs: LoRA Viewer versions (#45)`, and any `fix:` the check needed.

## Out of scope

Checking the whole library for updates and marks on the cards (the issue excludes it); checkpoints and other models (#46); the waitlist for early-access versions (#47): they are only marked; deleting or replacing an older version; changing the version select.
