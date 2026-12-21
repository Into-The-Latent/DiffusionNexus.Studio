# Browse Civitai (#44) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A page that searches and filters LoRAs on Civitai and downloads them with one click, through the download system of #43; and the sidebar's new groups.

**Architecture:** The searching (query, paging, merging, sorting, what is hidden and why) is plain code in `DiffusionNexus.Studio.Downloads/Civitai/Browse/`, a port of the logic in the old app's `CivitaiBrowserViewModel`, tested without Blazor. The page is thin: the shared grid, selection bar, base-model panel, download dialog and queue. It keeps its state in a service that lives as long as the window, so coming back to the page asks Civitai nothing.

**Tech Stack:** as #43.

**Spec:** `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md`, issue #44 (`gh issue view 44 -R Into-The-Latent/DiffusionNexus.Studio`), the mockup's screen "3 Browse" (`.superpowers/brainstorm/downloads-mockup/index.html`).

## What #43 built (read this before Task 1)

This plan was written before #43 was finished. #43 is on this branch; where a name below differs from what #43 really built, **the code and `CLAUDE.md`'s "Downloads" section win**. Known differences:

- The queue's class is `DownloadQueue` (interface `IDownloads`). `DownloadRequest` has `CivitaiModelId`. `DownloadJob` has `HandOverOpen`.
- `ModelOffer` carries its source model (`internal CivitaiModel? Source`). `OfferProblem` has `LibraryNotReady`; `OfferAnswer` has `RetryAfter`.
- `DownloadPrompt` (scoped) has `Ask(string link)` and `Ask(ModelOffer offer, string askedBy)`; `DownloadsPanelState` opens the panel; the layout's `Toast` can carry a text button.
- `SearchKind.CivitaiLink` exists and is the first group; `SearchEntry` has `Model` (`CivitaiModelRef`); `CivitaiLinkSearchSource` looks a link up, one at a time.
- `IFreeSpace` gives the free space of a folder. `DownloadFolders.ForLoras` never returns a blank path.
- A model that is not a LoRA: the dialog says so (#46 lifts it).
- `LoraNsfwRules` and `CivitaiNsfw` judge NSFW; `CivitaiCategories` gives a model's category from its tags.

## Global Constraints

- `CLAUDE.md` is binding, with its "Downloads" section from #43: one way in. This page has no queue, no transfer and no dialog of its own.
- Only `DiffusionNexus.Studio.Civitai` calls Civitai. Nothing is asked at app start: the first request goes out when the page is opened or a search is handed to it.
- Every selectable list uses `SelectableGrid` + `SelectionModel` + `SelectionBar`. No search box on the page: the header's box searches Civitai here. No SFW switch on the page.
- SFW mode hides (never blurs) and says how many. A safe model never shows an NSFW picture: its first safe picture, else "No preview".
- Whatever is hidden is counted and said, with a way to show it.
- The header fits 1,000 px with the sidebar open; this page's controls sit in a toolbar row under the header, not in the header.
- Texts given here are copy. Build 0 warnings, then all tests, after every task. No new package.
- Tests never call the real Civitai. Task 6's check is the one place that does, anonymously.

## Review Focus

1. A second search starts while the first is still loading (typing on, a filter change, a pasted link): the first one's answers never land in the list, and "busy" belongs to the newest.
2. Civitai sends a model in a shape the client cannot read, or a page fails half-way: the models that did load stay, the rest is counted ("3 models could not be read"), and "Load more" still works.
3. Fifty cards, a download finishes: only that card changes; the grid's selection and scroll place stay.
4. A filter combination that hides everything that loaded: the page says how many were hidden by what, offers "Show them", and does not page through Civitai forever trying to fill the screen.
5. The saved filter names a base model that Civitai no longer lists: it is kept and shown as chosen, never silently dropped, and the search still runs.

## File Structure

| Path | Responsibility |
|---|---|
| `src/DiffusionNexus.Studio.Civitai/CivitaiBaseModelCatalog.cs`, `ICivitaiBaseModelCatalog.cs` (port) | The base models Civitai knows |
| `src/DiffusionNexus.Studio.Downloads/Civitai/Browse/BrowseFilter.cs` | The filter as data, its defaults, what counts as "saved" |
| `…/Browse/BrowseSearch.cs` | One search: pages, top-up, dedupe, tag fallback, local re-sort, counts |
| `…/Browse/BrowseVisibility.cs` | What a filter and the content mode hide, with the numbers |
| `…/Browse/CivitaiLinkLookup.cs` (port) | A link or a bare number as cards |
| `…/Civitai/CivitaiOffers.cs` (modify) | An offer from a model the search already has |
| `src/DiffusionNexus.Studio.Core/Settings/…` (modify) | `browseCivitaiFilter` |
| `src/DiffusionNexus.Studio.Electron/Services/NavItems.cs` (modify) | The new groups |
| `…/Services/Downloads/BrowseSession.cs` | Scoped: this window's filter, results and place |
| `…/Services/Downloads/CivitaiSearchSource.cs` | The search box's row "Search Civitai for …" |
| `…/Components/Pages/BrowseCivitai/BrowseCivitaiPage.razor`, `BrowseToolbar.razor`, `CivitaiCard.razor` | The page |
| `…/Components/Downloads/DownloadDialog.razor`, `Services/Downloads/DownloadPrompt.cs` (modify) | Several models in one dialog |

---

### Task 1: The sidebar's groups

**Files:** `Services/NavItems.cs`, `Components/Layout/Sidebar.razor`, their tests, `CLAUDE.md` (the shell section's line about the sidebar).

- `NavGroup`: `Train, Models, Images, Create, Bottom` ("Library" goes). Entries, in order: Train: Datasets, Training (planned) · Models: LoRA Viewer, Browse Civitai (`browse-civitai`, a new line icon in the style of the others) · Images: Gallery, Image Comparer · Create: Image Editor, Workflows · Bottom: Installer Manager, Updates, Settings. (Recipes joins Create with #49.)
- The search finds the new page by its name, like every sidebar page.

- [ ] Failing tests: `Sidebar_ShowsTheGroups_InOrder` (headings TRAIN, MODELS, IMAGES, CREATE and their entries); `BrowseCivitai_IsFoundByTheSearch`; update what names "Library".
- [ ] Implement; build; all tests pass.
- [ ] Commit: `feat: the sidebar's groups: Train, Models, Images, Create (#44)`

### Task 2: The search, as plain code

**Files:** the port of `CivitaiBaseModelCatalog` into the Civitai project with its tests (`E:\Repos\DiffusionNexus\DiffusionNexus.Civitai\CivitaiBaseModelCatalog.cs`, `ICivitaiBaseModelCatalog.cs`, `DiffusionNexus.Tests\Civitai\CivitaiBaseModelCatalogTests.cs`; a copy, namespaces only); `Browse/BrowseFilter.cs`, `BrowseSearch.cs`, `BrowseVisibility.cs`, `CivitaiLinkLookup.cs` and tests in `tests/DiffusionNexus.Studio.Downloads.Tests/Civitai/Browse/`.

**Port from** (read only): `E:\Repos\DiffusionNexus\DiffusionNexus.UI\ViewModels\CivitaiBrowser\CivitaiBrowserViewModel.cs` — `BuildQuery`, `LoadNextAsync`, `RunTagFallbackAsync`, `ResortResultsAsync`, `ApplyClientSideFilters`, `MaybeTopUpVisibleResults`, the constants `PageSize`, `TargetVisibleCount`, `MaxAutoPaginateIterations`, and their comments, which hold what Civitai really does; `Services\CivitaiBrowser\CivitaiSearchResultSorter.cs`, `CivitaiLinkLookup.cs`; and the tests `DiffusionNexus.Tests\Civitai\CivitaiSearchResultSorterTests.cs`, `Viewer\CivitaiLinkLookupTests.cs`, `Viewer\CivitaiBrowserResultVisibilityFilterTests.cs`, `Viewer\CivitaiBrowserViewModelQueryOptionCursorTests.cs` (their cases, rewritten for the new types).

**Interfaces — Produces:**

```csharp
public enum BrowseSort { Newest, MostDownloaded, HighestRated }            // default Newest
public enum BrowseTypes { AllLoras, Lora, LoCon, DoRA }                    // default AllLoras; #46 adds the model kinds
public sealed record BrowseFilter(
    BrowseTypes Types, IReadOnlyList<string> BaseModels, BrowseSort Sort, CivitaiPeriod Period,
    bool ShowInstalled, bool ShowEarlyAccess, bool ShowPaid)
{ public static BrowseFilter Default { get; } }                            // the old app's defaults, read from its view model

public sealed record BrowseResult(CivitaiModel Model, bool IsNsfw, bool IsInstalled, bool IsEarlyAccess, bool IsPaid, bool IsLinked);
public sealed record BrowseCounts(int Loaded, int HiddenByFilter, int HiddenBySfw, int Unreadable);
public sealed record BrowseView(IReadOnlyList<BrowseResult> Visible, BrowseCounts Counts, bool HasMore, bool IsLinkLookup, string? Problem);

public sealed class BrowseSearch   // one search; a new text, filter or link is a new instance
{
    public BrowseSearch(ICivitaiClient civitai, IApiKeys keys, BrowseFilter filter, string text);
    public Task LoadNextAsync(Func<BrowseResult, bool> isVisible, CancellationToken ct); // one batch: pages until enough are visible, the cursor ends or the cap is hit
    public IReadOnlyList<CivitaiModel> Models { get; }     // everything loaded, deduplicated, in the order to show
    public bool HasMore { get; }
    public int Unreadable { get; }
    public string? Problem { get; }                         // why the last batch ended early; null when it did not
}
public static class BrowseVisibility
{
    public static BrowseView View(IReadOnlyList<CivitaiModel> models, BrowseFilter filter, ContentMode mode, InstalledLoras installed, bool hasMore, bool isLink, int unreadable, string? problem);
}
```

Rules (all from the old app; keep them and their reasons):
- The API is always asked with NSFW included; hiding is done here. Types and base models go out as repeated parameters. A base-model selection that is empty or names every known base model is no filter.
- A model without versions or with a `Mode` (archived, taken down) is skipped; a model id is shown once.
- A batch pages on until `TargetVisibleCount` are visible, the cursor ends, or `MaxAutoPaginateIterations` pages were asked in this batch (Review Focus 4).
- With a text: when the first batch stays under the target, one more query with `tag=` the same text is merged in; then everything loaded is sorted locally by the chosen sort, because Civitai ignores `sort`, `period` and `baseModels` as soon as `query` is set. `BrowseView` therefore carries, for a text search, the note the page shows: "With a search text Civitai ignores the period and the base models; the sort order is applied here."
- Installed / early access / paid are judged per model as the card will show them (#43's offer rules): `IsInstalled` when its newest version is installed; hidden only by its own tick.
- A link (`CivitaiLinkQuery`): the lookup's models replace the search; filters and ticks do not apply (the content mode still does); a bare number that is both a model id and a version id gives both models. `IsLinked` marks them.
- Errors: "too many requests" → `Problem` "Civitai asks to wait a moment." and the batch is tried again once after the wait the gateway names; other failures → "Civitai could not be reached."; what loaded stays.

- [ ] Failing tests: the ported ones, plus `ASecondBatch_UsesTheCursor`; `ArchivedAndVersionlessModels_AreSkipped`; `AModelIsShownOnce`; `ABatch_StopsAtTheCap_WhenTheFilterHidesEverything`; `AText_MergesTheTagQuery_Once`; `AText_SortsLocally`; `AllBaseModelsChosen_IsNoFilter`; `AnUnreadableModel_IsCounted_AndTheRestStays` (Review Focus 2; if the client throws for the whole page, the page is counted as unreadable and the next cursor is still used when it is known); `TooManyRequests_TriesAgainOnce`; `View_HidesByTicks_AndCountsThem`; `View_HidesNsfwInSfw_AndCountsThem`; `View_ALink_IgnoresTheTicks_ButNotTheMode`; `ASavedBaseModelCivitaiNoLongerLists_IsKept` (Review Focus 5).
- [ ] Implement; build; pass.
- [ ] Commit: `feat: searching Civitai: pages, merging, sorting and what is hidden (#44)`

### Task 3: The saved filter

**Files:** Core settings (field `BrowseCivitaiFilter`, key `browseCivitaiFilter`, save `SaveBrowseCivitaiFilterAsync`, as the LoRA Viewer's saved base models are done); a plain record in Core (`BrowseFilterSetting`) mapped to and from `BrowseFilter` in the Downloads project; tests.

- Missing or unusable: no saved filter (the defaults apply). An unknown sort, type or period word makes the whole saved filter unusable, never a half-read one. Throws `InvalidDataException` for an unusable file, like the other saves.
- [ ] Failing tests: `Save_ThenLoad_RoundTrips`; `Missing_IsNoFilter`; `AnUnknownWord_IsNoFilter`; `UnusableFile_Throws`; `Save_KeepsUnknownKeys`.
- [ ] Implement; build; pass. Commit: `feat: the Browse Civitai filter can be saved (#44)`

### Task 4: The page

**Files:** `BrowseSession.cs`, `BrowseCivitaiPage.razor`, `BrowseToolbar.razor`, `CivitaiCard.razor`; `CivitaiOffers.cs` (add `ModelOffer OfferFor(CivitaiModel model, InstalledLoras installed, int? linkedVersionId = null)` and the card's numbers on `ModelOffer`: `DownloadCount`, `ThumbsUpCount`, the picture's aspect ratio); `app.css`; tests.

What the user sees (mockup "3 Browse"):
- **Toolbar row:** a select for the type ("All LoRA types", "LoRA", "LoCon", "DoRA"); the **base-model button with its panel** — the LoRA Viewer's `BaseModelFilter` component, fed with the catalog's names (make the component take its names and ticks as parameters if it does not yet; the LoRA Viewer keeps working unchanged); a select for the sort ("Newest", "Most downloaded", "Highest rated"); one for the period; a "Show" menu with three ticks, "Installed", "Early access", "Paid"; at the right "Save filter" (off while the filter equals the saved one; "Saved" beside it after a save) and "Reset" (back to the defaults; the saved filter is untouched).
- **Notes line:** "{n} results" (what is visible); "{n} hidden by the filter · Show them" (sets the three ticks on); "{n} hidden by SFW mode"; "{n} models could not be read"; for a text search the sentence from Task 2. While a batch loads: `LibraryWaiting` with "Asking Civitai". A problem: its sentence and "Try again".
- **Cards** in the shared grid (`SelectableGrid`, layout Grid, wider cells as the mockup: about 196 px): the picture (safe rule above; a video-only model shows "Video preview"); badges top right: "Your link", "Installed", "Older version installed", "Early access", "Paid"; over the picture's foot the base model chip and "↓ {downloads} ♥ {likes}"; under it the name, "{creator} · {category}", and the **split button**:
  - left part, by the newest version's state: `Free` → "Download {version} · {size}" (accent); `Installed` → "Installed" (off); `InQueue` → "Downloading…" / "In the queue" (opens the panel); `EarlyAccess` → "Early access" (off; the waitlist comes with #47); `Paid` → "Buy on Civitai" (opens the page).
  - right part "▾" (with the number of versions when there are several): opens the download dialog for that model.
  - A thin bar at the picture's foot while one of its versions downloads.
  - On hover, top left of the buttons' corner: "Open on Civitai".
  - All buttons sit in one `TileTool`, so they never select the card.
- **One click:** the left part asks `ICivitaiOffers.RequestsAsync` for the newest free version with the settings' folder and sorting, adds it to `IDownloads`, and toasts "{name} {version} is downloading to {last two folders}" with "Show". Without a LoRA folder it opens the dialog instead, which explains.
- **Selection:** the grid's clicks. The selection bar gets "Download {n}" (n = the selected models whose newest version is free): it opens the dialog for several models. Beside it, when some cannot be downloaded: "{m} of them cannot be downloaded now".
- **Double-click** opens the dialog for that model.
- **"Load more"** under the cards while there is more; it keeps the scroll place.
- **A link or id in the box:** the cards of the link, the note "Showing the model from your link. Filters do not apply. · Back to browsing" (clears the box).
- **The header's box on this page:** placeholder "Search Civitai, or paste a link…"; the page registers with `PageSearch` (a new `SearchKind.Civitai`, heading "Civitai") and searches 400 ms after the last change of the text; an empty text is browsing without a text.

Rules:
- `BrowseSession` (scoped) holds the filter, the text, the `BrowseSearch`, the installed snapshot and the scroll place. Leaving and coming back asks Civitai nothing. The first batch is asked when the page is first shown in the circuit.
- A new text, filter or link cancels the running batch; a cancelled batch's answers are thrown away, and "busy" is the newest batch's (Review Focus 1).
- The saved filter is read once per session, on the first visit, and becomes the session's filter.
- On `IDownloads.Changed` and `ILoraLibrary.CardsChanged` the installed snapshot is read again and the view rebuilt; a card renders again only when its own result or state changed (as `LoraTile` does), and the grid keeps the same item instances for the same model id (Review Focus 3). `IDownloads.Progressed` moves only the bars of cards that download.
- No library call and no request in the static prerender.

- [ ] Failing tests (bunit; fakes for the client, offers, downloads, library): `FirstVisit_AsksOnce_AndShowsCards`; `ComingBack_AsksNothing`; `ACard_ShowsStateBadgesAndButton` (a theory over the five states); `OneClick_AddsTheNewestFreeVersion_AndToasts`; `OneClick_WithoutALoraFolder_OpensTheDialog`; `TheArrow_OpensTheDialog`; `DoubleClick_OpensTheDialog`; `Selecting_ThenDownloadN_OpensTheDialogForSeveral`; `ADownloadThatFinishes_TurnsItsCardToInstalled_AndRendersOnlyThatCard`; `Typing_SearchesAfterThePause_AndDropsTheOlderAnswer`; `AFilterChange_StartsANewSearch`; `ShowTicks_HideAndCount_AndShowThemBringsThemBack`; `SfwMode_HidesAndCounts`; `SaveFilter_IsOffWhenNothingChanged_AndSaves`; `Reset_GoesToTheDefaults_NotTheSavedOnes`; `ALink_ShowsItsCard_AndTheNote`; `AProblem_ShowsTryAgain`; `LoadMore_AddsCards_AndKeepsTheOnesThere`; `NoRequest_InThePrerender`.
- [ ] Implement; build 0 warnings; all tests pass.
- [ ] Commit: `feat: the Browse Civitai page (#44)`

### Task 5: Several models in one dialog, and Civitai in the search box

**Files:** `DownloadDialog.razor`, `DownloadPrompt.cs` (`Ask(IReadOnlyList<ModelOffer> offers, string askedBy)`), `CivitaiSearchSource.cs`, `CivitaiLinkSearchSource.cs` (modify), `SearchIndex.cs`; tests.

- **Several models** (mockup: "Download selected"): title "Download selected"; heading "{n} LoRAs"; one row per model with its newest version: tick, name, "{version} · {base model}", size, and for a row that cannot be ticked its state ("Installed", "Downloading", "Early access", "Paid"). "Goes to": the root folder with "base model \ category" in the accent colour, the same two text buttons and "Change folder…". Foot: "{n} files · {size} · {free} free on {drive}"; "Download {n}". After Download the page's selection is cleared.
- **The search box on other pages:** `SearchKind.Civitai` is the **last** group. For a text that is not a link it holds one row, "Search Civitai for "{text}"", which opens `browse-civitai` with that text (`PageSearch.Open`). On the Browse page itself that row is left out. A model link keeps its row from #43 (the dialog) and gets a second one, "Show it in Browse Civitai".

- [ ] Failing tests: dialog — `Several_ListsEachModelsNewestVersion`, `Several_UntickableRows_SayWhy`, `Several_Download_AddsAll_AndClearsTheSelection`; box — `AText_OffersToSearchCivitai_AsTheLastGroup`, `ThatRow_OpensBrowse_WithTheText`, `OnBrowse_TheRowIsLeftOut`, `ALink_AlsoOffersBrowse`.
- [ ] Implement; build; pass. Commit: `feat: several LoRAs in one download, and Civitai in the search box (#44)`

### Task 6: Docs and the check in the running app

- `CLAUDE.md`: a short section "Browse Civitai" (the plain-code search and why its rules are what they are; the session; who renders when), the sidebar's groups; the design's "As built".
- Headless, scratch data folder with a scratch LoRA folder, anonymous, safe-for-work searches only (for example "pixel art"):
  1. The page opens with cards; the sidebar shows the four groups. Screenshots at 1,440 and at 1,000 px with the sidebar open and the downloads panel open: nothing overlaps.
  2. A text search narrows it; the note about the ignored filters shows; a base model and "Most downloaded" without a text change the cards.
  3. One click on a small free LoRA: toast, footer, panel; when it is done the card says "Installed", and the LoRA Viewer has it.
  4. Three cards selected → "Download {n}" → the dialog lists them.
  5. A model link pasted on the Browse page shows the one card and the note; the same link on the Datasets page offers both rows.
  6. Leave the page and come back: the same cards, no new request (count the requests through the gateway's cache or a counting handler in a debug build of the check, not by guessing).
  Stop the app by its process id; delete what was downloaded.
- [ ] Commit: `docs: Browse Civitai (#44)`, and any `fix:` the check needed.

## Out of scope

Checkpoints and other models (#46); the waitlist (#47): an early-access version is only marked; picture links (#48); the same order as civitai.com (the website uses another search).
