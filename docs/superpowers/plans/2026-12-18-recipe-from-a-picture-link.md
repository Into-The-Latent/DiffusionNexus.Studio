# Recipe from a Civitai picture link (#48) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Civitai picture link pasted into the search box opens that picture's recipe: prompt, settings, and the LoRAs and models it used with their weights and whether they are installed; one click downloads the missing LoRAs through the download system.

**Architecture:** The old app's recipe code has no Avalonia in it below its view models, so it is **carried over, not rewritten**: the file readers, the ComfyUI graph scan and trace, the matcher, the merge, the loading service and the store, with their tests and the two fixture files. It goes into `DiffusionNexus.Studio.Downloads/Recipes/`; the two HTTP calls that are not in Studio's Civitai client yet go into the Civitai project. New is only the shell: a row in the search box, a page that shows one recipe, and the rows' states and downloads through `ICivitaiOffers` + `IDownloads`.

**Tech Stack:** as #43 to #47. No new package.

**Spec:** `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md`; issue #48 (`gh issue view 48 -R Into-The-Latent/DiffusionNexus.Studio`, rules below); the mockup's screen "7 Recipe" (`E:\Repos\DiffusionNexus.Studio\.superpowers\brainstorm\downloads-mockup\`, git-ignored, read only).

Issue #48, rules: **never guess** (what is not known is said, never filled with a usual value); sources in the order the old app found to work (the original picture file: ComfyUI workflow or settings text, PNG and JPEG; with a Civitai key also Civitai's own data for the picture); LoRAs a workflow has switched off are not part of the recipe; LoRAs not on Civitai are listed and marked; the SFW / NSFW switch applies; the old app's readers and their test files are carried over. Not in the issue: keeping recipes (#49), ComfyUI workflows from a recipe, links to whole posts. Done when: the old app's example picture shows the same five LoRAs with the same weights; a picture without any data still lists its LoRAs and says there is no generation data.

## What is there already (read before Task 1)

- `CLAUDE.md`, sections "Downloads" (with "Models" and the waitlist) and "Browse Civitai". They win over this plan where a name differs.
- **Port source, read only** — `E:\Repos\DiffusionNexus\`:
  - `DiffusionNexus.UI\Services\CivitaiRecipe\`: `CivitaiImageRecipeService.cs`, `CivitaiSiteData.cs`, `CivitaiImageRecipe.cs`, `ImageRecipeData.cs`, `ImageRecipeReader.cs`, `RecipeFileReader.cs`, `JpegExifReader.cs`, `ComfyLoraScan.cs`, `RecipeResourceMatcher.cs`, `RecipeMerge.cs`, `RecipeStore.cs`, `SavedRecipe.cs`, `RecipeStatus.cs`.
  - `DiffusionNexus.UI\Services\PngChunkReader.cs`; `DiffusionNexus.UI\Services\Distiller\ComfyUiPromptTracer.cs`; `DiffusionNexus.UI\Services\ImageMetadataParser.cs` (only its static members `LoraTagRegex`, `ParseA1111Parameters`, `ReadA1111Settings` and what they need); `DiffusionNexus.UI\Models\ImageGenerationData.cs` and `LoraInfo`.
  - Tests: `DiffusionNexus.Tests\Viewer\CivitaiRecipe\*.cs` (among them `RecipeTestFiles.cs`, which builds PNG and JPEG bytes in code) and the fixtures `DiffusionNexus.Tests\Viewer\TestData\CivitaiRecipe\143992601-prompt.json` and `143992601-parameters.txt`.
  - For the page's texts and row rules: `DiffusionNexus.UI\ViewModels\CivitaiBrowser\CivitaiRecipeViewModel.cs`, `CivitaiRecipeResourceRowViewModel.cs` and the view `DiffusionNexus.UI\Views\CivitaiBrowser\CivitaiRecipeView.axaml`.
  - The comments in these files hold what Civitai really does (the `nsfw=X` rule, the PNG under a `.jpeg` address, parameters only in `eXIf`, the zeroed negative prompt, …). They come over with the code.
- Studio's Civitai project already has `CivitaiLinkQuery` (`IsImageLink`, `ImageId`), `ICivitaiClient.GetImagesAsync`, `GetModelVersionAsync`, `GetModelAsync`, the gateway, `CivitaiNsfw`. Check that `CivitaiImagesQuery` has `ImageId` and `NsfwLevel` and that `CivitaiModelImage` has `BrowsingLevel`, `Username`, `BaseModel`, `Type`, `ModelVersionIds`; port what is missing from `E:\Repos\DiffusionNexus\DiffusionNexus.Civitai` with its tests.
- Offers and the queue: `ICivitaiOffers.OfferFor(model, installed, linkedVersionId)`, `RefreshAsync(offers)`, `RequestsAsync(picks, …)`, `OfferState`; `ILoraLibrary.GetInstalledAsync` (`InstalledLoras`: version ids and SHA-256 values); `IDownloads`; `DownloadPrompt` (the dialog); `WaitButton` (#47); how Browse refreshes what is installed without one read per event: `Services/Downloads/BrowseSession.cs`.
- The search box: `Services/Downloads/CivitaiLinkSearchSource.cs` (a model link's row), `SearchIndex.cs`, `PageSearch.cs`.
- Content mode: how a page reads the SFW / NSFW mode and follows its change (`ContentModes`, `ContentRules.IsVisible`), and `NsfwPolicy`-like rules in `LoraNsfwRules` / `CivitaiNsfw`.
- Where the app keeps its data: `StudioPaths`.

## Global Constraints

- **Never guess.** A value that was not read is null in the data and "unknown" on the page. No default weight, no default sampler.
- The readers are carried over with their rules and their tests. A reader's behaviour changes only when a ported test demands it; a rule you think is wrong is reported, not changed.
- Only `DiffusionNexus.Studio.Civitai` talks to Civitai's servers. The Civitai key goes only to `civitai.com`; it is never sent with the download of the picture file, and never reaches a file, a log, a URL, rendered HTML or an exception text.
- Downloads from a recipe are requests from `ICivitaiOffers` added through `IDownloads`. No second way in.
- The page shows what is saved at once and never waits for the library: rows read "Checking your library" until it is known.
- Nothing is asked of Civitai while the user types: the request goes out when the recipe is opened.
- Texts given here are copy. Build 0 warnings, then all tests, after every task. FluentAssertions stays 7.2.2.
- Tests never call the real Civitai. Task 5's check is the one place that does, anonymously, without a key.

## Decisions

- **Where the code lives:** `src/DiffusionNexus.Studio.Downloads/Recipes/`, namespace `DiffusionNexus.Studio.Downloads.Recipes`; internal types stay internal, with `InternalsVisibleTo` as the project already does for its tests. `RecipeStatus` loses its reference to the old view model (`LoraTypes` becomes its own list: LORA, LoCon, DoRA).
- **The store comes with this issue.** The loading service caches the original picture in the store's folder and the old pipeline saves every loaded recipe; both stay. The folder is `{Studio's data folder}\Recipes` (`StudioPaths.RecipesFolder`), the layout and the JSON are the old app's, unchanged (`SavedRecipe.CurrentFormat` stays 1), so #49 can bring the old app's recipes over as they are. There is no page to manage them until #49; nothing is ever deleted by itself.
- **A recipe is a page of its own,** `/recipe/{imageId}`, titled "Recipe" in the header, without a sidebar entry (the sidebar's "Recipes" comes with #49 and will open this same page).
- **SFW mode and an NSFW picture:** the whole recipe is withheld, not only the picture (a prompt is as explicit as its picture). The page says: "This picture is rated {label}. In SFW mode Studio does not show its recipe." with "Open on Civitai" left out. Switching to NSFW shows it without a reload. An unrated picture counts as NSFW, as in the old app.
- **Early access:** no question dialog as in the old app. An early-access LoRA cannot be ticked; its row has the `WaitButton` of #47. A paid one says "Paid" with "Open on Civitai".
- **The checkpoint** (and any other model Studio downloads since #46) has a "Download…" button that opens the download dialog for it. It is never part of "Download the missing".
- **Retry:** a row that failed for a passing reason (not "not found", not "no longer available") is asked again once when the recipe is opened again, as the old app does; and the page has "Try again" on such rows.

## Review Focus

1. The same link pasted twice quickly, or a second link while the first loads: one load per picture, the newer page never shows the older answer, no half-written picture is left in the store.
2. A picture whose file has no data and whose resources Civitai lists only on its page: without a key the page says so and points to the key; with the list empty nothing claims "no LoRAs".
3. A LoRA used twice with two weights; a weight given as a link in the graph; a `<lora:>` tag with an unreadable weight: "1 / 0.8", "weight unknown", never 1.
4. A LoRA arrives while the page is open: its row turns to "Installed", the ticks the user set stay, the foot's count and size follow, without one library read per event.
5. A file that is not a picture (a web page instead of the image), a video post, a download that breaks: the resources are still listed, the sentence says what happened, nothing broken is cached.
6. An NSFW picture in SFW mode: neither picture nor prompt nor names reach the HTML.
7. A model that is not a LoRA among the resources never becomes a LoRA download.

## File Structure

| Path | Responsibility |
|---|---|
| `src/DiffusionNexus.Studio.Civitai/CivitaiSiteClient.cs`, `ICivitaiSiteClient.cs` (new) | Civitai's page data for a picture (with a key), and the picture file |
| `src/DiffusionNexus.Studio.Downloads/Recipes/*` (port) | Readers, scan, trace, matcher, merge, model, status, store, loading service |
| `src/DiffusionNexus.Studio.Downloads/Recipes/IRecipes.cs`, `Recipes.cs` (new) | The one service the shell uses: open, try again, what is saved |
| `src/DiffusionNexus.Studio.Core/…/StudioPaths.cs` (modify) | `RecipesFolder` |
| `src/DiffusionNexus.Studio.Electron/Services/Downloads/CivitaiLinkSearchSource.cs` (modify) | "Open its recipe" |
| `…/Services/Recipes/RecipePictureEndpoint.cs` (new) | Serves a saved recipe's picture to the page |
| `…/Components/Pages/Recipes/RecipePage.razor`, `RecipeResourceRow.razor` (new) | The page |
| `tests/…Downloads.Tests/Recipes/*` (port), `TestData/Recipes/*` | The carried-over tests and fixtures |

---

### Task 1: The readers, carried over

**Files:** port into `src/DiffusionNexus.Studio.Downloads/Recipes/`: `RecipeFileReader`, `PngChunkReader`, `JpegExifReader`, `ImageRecipeReader`, `ComfyLoraScan`, `ComfyUiPromptTracer`, the static half of `ImageMetadataParser` (as `A1111Parameters`), `ImageGenerationData` + `LoraInfo`, `ImageRecipeData` (+ `RecipeLoraUse`, `RecipeDataSource`, `RecipeFileFormat`); tests into `tests/DiffusionNexus.Studio.Downloads.Tests/Recipes/`: `ComfyLoraScanTests`, `ImageRecipeReaderTests`, `JpegExifReaderTests`, `RecipeFileReaderTests`, `RecipeTestFiles` (helper); the two fixture files into `tests/…/TestData/Recipes/`, copied to the output as the test project already copies its other fixtures. If the old app has tests of the tracer and the A1111 parser beside the recipe tests (search its test project for `ComfyUiPromptTracer` and `ParseA1111Parameters`), bring those too.

- A copy: namespaces, `internal`/`public` and the test framework's usings change; logic, comments, enum orders and member names do not. `RecipeFileFormat` and `RecipeDataSource` keep their member order (the saved JSON holds their numbers).

- [ ] Bring the tests first; they fail to compile. Bring the code; build 0 warnings; all pass, among them `ComfyLoraScanTests.ExampleGraph_FindsTheFiveSwitchedOnLoras` and `ImageRecipeReaderTests.ExampleFile_SettingsFromText_WeightsFromGraph_HashesFromText` (the issue's first "Done when").
- [ ] Commit: `feat: the recipe readers of the old app, carried over with their tests (#48)`

### Task 2: Loading a recipe, and the store

**Files:** create `ICivitaiSiteClient.cs`, `CivitaiSiteClient.cs` in the Civitai project (+ registration where the Civitai client is registered, + tests with a fake handler); port `CivitaiSiteData` (the parsing half), `CivitaiImageRecipe`, `CivitaiImageRecipeService`, `RecipeResourceMatcher`, `RecipeMerge`, `RecipeStatus`, `RecipeStore`, `SavedRecipe`; create `IRecipes.cs`, `Recipes.cs`; `StudioPaths.cs`; `DownloadsServiceCollectionExtensions.cs`; tests: the ported `CivitaiImageRecipeServiceTests`, `RecipeResourceMatcherTests`, `RecipeMergeTests`, `RecipeStatusTests`, `RecipeStoreTests`, and new `RecipesTests`.

**Interfaces — Produces:**

```csharp
// Civitai project
public interface ICivitaiSiteClient
{
    /// Civitai's own data for a picture, as its page shows it: the raw JSON of image.getGenerationData. Needs a key
    /// (anonymous calls are refused); null for any failure or refusal. Not a public API: a changed shape is "nothing".
    Task<string?> GetGenerationDataJsonAsync(long imageId, string apiKey, CancellationToken ct = default);
    /// The picture file behind an address Civitai's API named, written to the stream. No key is sent.
    Task DownloadImageAsync(string url, Stream destination, CancellationToken ct = default);
}

// Downloads project
public enum RecipeOpenProblem { None, NotFound, TryLater, Failed }
/// Recipe: the loaded or the saved one; null when there is neither. Notice: why a saved copy is shown, or why nothing is.
public sealed record RecipeOpened(CivitaiImageRecipe? Recipe, RecipeOpenProblem Problem, string? Notice, bool FromSavedCopy);

public interface IRecipes
{
    /// Loads the picture's recipe from Civitai, saves it, and returns it. One load per picture at a time: a second call
    /// for the same picture gets the first one's answer. When the load fails and a saved copy exists, that copy.
    Task<RecipeOpened> OpenAsync(long imageId, CancellationToken ct = default);
    /// The saved copy, without asking Civitai; null when there is none or it cannot be read.
    Task<CivitaiImageRecipe?> SavedAsync(long imageId, CancellationToken ct = default);
    /// Asks again for the resources that failed for a passing reason, saves, and returns the recipe.
    Task<CivitaiImageRecipe> RetryFailedAsync(CivitaiImageRecipe recipe, CancellationToken ct = default);
    /// Where the saved picture of a recipe lies; null when it has none (a video, a failed download).
    string? PictureFile(long imageId);
    event Action<long>? Changed;      // a recipe was saved or changed; not on the UI thread
}
```

Rules:
- `CivitaiSiteClient.GetGenerationDataJsonAsync`: the old `CivitaiSiteDataReader.GetAsync`'s request, exactly (address, `Authorization: Bearer`), only to `https://civitai.com`. `DownloadImageAsync`: the address must be https and its host one of Civitai's (`CivitaiLinkQuery`'s host rule or `image.civitai.com`-style hosts as the API names them; refuse anything else with `InvalidOperationException`), no authorization header, `ResponseHeadersRead`, the caller's token, a 2-minute timeout.
- `CivitaiImageRecipeService` is the port with two seams changed: it asks `ICivitaiSiteClient` in place of its own `HttpClient`, and the key comes from `IApiKeys` (none → the site is not asked). Everything else stays: `nsfw=X`, the merge order ("the file wins"), per-resource failures, magic bytes for the format, staging and adoption of the original, no caching of a file that is not a picture.
- `Recipes`: a singleton; the store's root is `StudioPaths.RecipesFolder`; `OpenAsync` = the old browser's steps (`LoadImageRecipeAsync`): load, save with the time now (a re-paste moves the date, as the old store does), on failure the saved copy with the notice "Could not refresh this recipe from Civitai ({reason}). Showing the saved copy.", always discard what was staged. Problems: no public picture → `NotFound` "Civitai has no public image with ID {id}."; "too many requests" → `TryLater` "Civitai asks to wait a moment."; else `Failed` "Civitai could not be reached." A save that fails still returns the recipe, with the notice "The recipe could not be saved: {reason}".

- [ ] Bring the tests first (they fail to compile), adapt their construction to the new seams, add: `CivitaiSiteClientTests` — `GenerationData_AsksCivitaiWithTheKeyAsBearer`; `GenerationData_AFailure_IsNull`; `DownloadImage_SendsNoKey`; `DownloadImage_RefusesAnotherHost`. `RecipesTests` — `Open_LoadsSavesAndReturns`; `Open_TheSamePictureTwiceAtOnce_LoadsOnce` (Review Focus 1); `Open_WhenCivitaiFails_ShowsTheSavedCopy_WithTheNotice`; `Open_UnknownPicture_IsNotFound`; `Open_TooManyRequests_IsTryLater`; `Open_WithoutAKey_DoesNotAskTheSite`; `Open_ASaveThatFails_StillReturnsTheRecipe`; `Open_LeavesNoStaging` (after success, failure and cancellation); `Retry_AsksOnlyTheFailedOnes_AndSaves`; `TheSavedFile_HoldsNoKey`.
- [ ] Implement; build 0 warnings; all tests pass.
- [ ] Commit: `feat: loading and saving a picture's recipe, carried over from the old app (#48)`

### Task 3: "Open its recipe" in the search box

**Files:** `CivitaiLinkSearchSource.cs`, `SearchIndex.cs` if a kind is needed, `ICivitaiOffers`'s comment (a picture link is not a model link; unchanged behaviour); tests beside the search box's.

- A text that `CivitaiLinkQuery` reads as a picture link (`/images/{id}` on a Civitai host): one row in the Civitai link group, "Open its recipe", with the detail "Picture {id} on Civitai"; choosing it navigates to `/recipe/{id}` and clears the box as the model link's row does. No request while typing. The model-link rows and the "Search Civitai for …" row are not offered for a picture link. A link to a post (`/posts/…`) gets no row of this kind (not in the issue).

- [ ] Failing tests: `APictureLink_OffersToOpenItsRecipe`; `ChoosingIt_OpensTheRecipePage`; `APictureLink_AsksCivitaiNothingWhileTyping`; `APictureLink_GetsNoModelOrSearchRow`; `APostLink_GetsNoRecipeRow`; `ABareNumber_IsNeverAPicture`.
- [ ] Implement; build; pass. Commit: `feat: a pasted picture link offers its recipe (#48)`

### Task 4: The recipe page

**Files:** create `Components/Pages/Recipes/RecipePage.razor` (`@page "/recipe/{ImageId:long}"`), `RecipeResourceRow.razor`, `Services/Recipes/RecipePictureEndpoint.cs` (as `Services/Library/LibraryImageEndpoint.cs` serves library pictures: only a path built from the id through `IRecipes.PictureFile`, never one taken from the request); `app.css` (the mockup's `.recipe`, `.resbox`, `.res`, `.resfoot`, `.facts`, `.prompt`); tests `RecipePageTests.cs`.

What the user sees (mockup "7 Recipe"; texts of the old app unless given otherwise):
- **While loading:** `LibraryWaiting` with "Asking Civitai". When a saved copy exists it is shown at once and replaced by the fresh one. A problem without a saved copy: its sentence and "Try again".
- **A notice line** under the header when a saved copy is shown or the save failed.
- **Left:** the picture (from the endpoint; "Video post" for a video; nothing when there is no file); under it "by {creator}" (or "by an unknown creator") " · " the rating badge ("SFW · PG", "NSFW · X", "NSFW · unrated"); "{w} × {h} · {base model}" (parts left out when unknown); the source note with a tick ("Read from the original image file (ComfyUI workflow embedded)", "… (settings text)", "… (settings text; LoRA weights from the ComfyUI workflow)", "Read from Civitai's data for this image (the file itself carries none)"); the button "Open on Civitai".
- **Right, "Generation data":**
  - No data: "This image's file carries no generation data, and Civitai does not publish it either. The prompt, settings and LoRA weights are unknown." + " The file was last saved by {program}, which may have removed it." when known + " The list of resources below still comes from Civitai, so the LoRAs can be downloaded." when there are resources. A read error's sentence under it.
  - "Prompt" and "Negative prompt": the text with "Copy" (off when there is none) and "Show all" / "Show less" for a long one; "unknown" when not read; "none given" for settings text without one; "none (the workflow zeroes out the negative prompt)".
  - Facts, each with "unknown" when not read: "Steps", "CFG", "Sampler", "Scheduler", "Seed", "Size", "Checkpoint", "VAE", and "Flux guidance" only when set.
- **Right, "LoRAs and models used":**
  - No resources: "Civitai lists no resources for this image." — without a key: "Civitai's public API lists no resources for this image. With your Civitai key (Settings) Studio can read the list the image page shows. Until then, open the image on Civitai to see it."
  - A row per resource (`RecipeResourceRow`): a tick (only a LoRA that is `Free`; ticked at first), a small picture by the content mode's rule, the name, "{version} · {base model} · {size}", a type chip for what is not a LoRA ("Checkpoint", …), the state — `Installed` chip "Installed"; `InQueue` chip "Downloading"; `Free` chip "Missing"; `EarlyAccess` chip "Early access" and the `WaitButton`; `Paid` chip "Paid" and "Open on Civitai" — and the weight: "weight 0.65", "weight 1 / 0.8", "weight unknown"; nothing for a resource that is not a LoRA. Until the library is known: "Checking your library" in place of the state, and no ticks.
  - A model Studio downloads (#46): the button "Download…" (opens the dialog for it) when its file is free.
  - Notes in place of the state: "not found on Civitai", "model no longer available on Civitai", "version not listed on the model page"; a passing failure: its message and "Try again".
  - A LoRA from the file that Civitai does not list: its name, "not linked on Civitai", its weight; "Installed" when the library has a file whose SHA-256 begins with its hash (10 characters or more), else nothing more. Never tickable.
  - **Foot:** "{n} LoRAs · {size}" for what is ticked, and the button "Download the {n} missing" (accent; "Download the missing one" for 1); nothing ticked or tickable: "Nothing left to download" and the button off.
- **Download:** `Offers.RequestsAsync` for the ticked versions (one pick per model, folder null, sorted, asked by "Recipe") → `IDownloads.AddAsync` → a toast "{n} downloads added" (1: "1 download added") with "Show" (opens the panel). A refusal's sentence shows above the foot; then the rows are judged again.
- **SFW mode and an NSFW picture:** only the header and "This picture is rated {label}. In SFW mode Studio does not show its recipe."

Rules:
- A row's state comes from `Offers.OfferFor(resource.Model, installed, resource.VersionId)`: that version's `OfferState`. What is installed is read once when the page opens and again, coalesced as `BrowseSession` does it, on `ILoraLibrary.CardsChanged` and `IDownloads.Changed` (Review Focus 4). A tick the user changed is kept; an untouched tick follows the state.
- A new `ImageId` (another link while the page is open) cancels what runs and starts over; a late answer is dropped (Review Focus 1).
- "Copy" goes through `IClipboard`. "Open on Civitai" opens `civitai.com/images/{id}` the way the app opens other Civitai pages.
- No request and no library call in the static prerender.

- [ ] Failing tests (bunit; fakes `FakeRecipes`, `FakeCivitaiOffers`, `FakeDownloads`, the library fake): `ShowsThePromptSettingsAndTheSourceNote`; `UnknownValues_ReadUnknown` (a theory over the facts); `NoData_SaysSo_AndStillListsTheLoras` (the issue's second "Done when"); `NoResources_WithoutAKey_PointsToTheKey` (Review Focus 2); `ARow_PerState_ShowsItsChipAndWeight` (a theory: Installed, Missing, Downloading, Early access with the wait button, Paid); `ALoraUsedTwice_ShowsBothWeights`; `AWeightThatWasNotRead_ReadsUnknown` (Review Focus 3); `AnUnlinkedLora_IsListed_NotTickable_AndInstalledByItsHash`; `AFailedResource_SaysWhy_AndTryAgainAsksOnce`; `TheCheckpoint_HasItsOwnButton_AndIsNeverInTheMissingOnes` (Review Focus 7); `DownloadTheMissing_AddsTheTickedLoras_AndToasts`; `ARefusal_ShowsItsSentence`; `ALoraThatArrives_TurnsInstalled_KeepsTheUsersTicks_AndTheFootFollows` (Review Focus 4); `ManyEvents_AreReadAtMostTwice`; `BeforeTheLibraryIsKnown_RowsSayChecking_AndNothingCanBeDownloaded`; `ASavedCopy_ShowsAtOnce_ThenTheFreshOne`; `AFailedLoad_WithASavedCopy_ShowsItWithTheNotice`; `AFailedLoad_WithoutOne_SaysWhy_AndTryAgain`; `AnotherPicture_DropsTheFirstAnswer` (Review Focus 1; the first answer released last); `AnNsfwPicture_InSfwMode_ShowsOnlyTheSentence` (the HTML holds neither the prompt nor a LoRA name nor the picture's address; Review Focus 6); `SwitchingToNsfw_ShowsIt`; `AVideoPost_SaysVideoPost`; `NoRequest_InThePrerender`. Endpoint: `ServesTheSavedPicture`; `UnknownId_Is404`; `NeverServesAPathFromTheRequest`.
- [ ] Implement; build 0 warnings; all tests pass.
- [ ] Commit: `feat: the recipe page (#48)`

### Task 5: Docs and the check in the running app

- `CLAUDE.md`: a section "Recipes" (carried over, not rewritten, and where from; never guess; the source order; the store's folder and that its format is the old app's; who talks to Civitai; the SFW rule; that the page judges rows through the offers). The design's "As built": "#48 Recipe".
- Headless (the recipe of #43; scratch data folder with a scratch LoRA folder; no key; SFW mode; safe-for-work pictures only):
  1. Paste `https://civitai.com/images/143992601` (the old app's example; if Civitai rates it above PG-13, do not switch to NSFW: note the sentence the page shows and use another, safe picture with LoRAs for the next steps, found through a safe search on civitai.com's API such as `images?nsfw=None&limit=20`). The box offers "Open its recipe"; the page shows prompt, settings, the source note and the LoRAs with weights. For 143992601 in particular, if it can be shown: five LoRAs, weights 1, 0.5, 3, 0.65, 1.
  2. Screenshots at 1,440 px and at 1,000 px with the sidebar and the downloads panel open: nothing overlaps or is cut.
  3. "Download the {n} missing" on a recipe with small free LoRAs (if Civitai lets an anonymous client download them): the toast, the panel, the rows turn to "Installed" without a reload. If Civitai refuses, the failed rows in the panel are the expected end; say so.
  4. Paste the same link again: the saved copy is there at once.
  5. A picture without data (a re-saved JPEG; try a few): the no-data sentence, and its LoRAs if Civitai lists them without a key.
  Say for each step what was seen and what was not. Stop the app by its process id; delete what was downloaded and the scratch recipes.
- [ ] Commit: `docs: recipes (#48)`, and any `fix:` the check needed.

## Out of scope

The Recipes page, keeping, deleting and the old app's recipes (#49); a ComfyUI workflow from a recipe; post links; reading the editor's `workflow` chunk, WebP or video data; looking up a LoRA that Civitai does not list by its hash.
