# The Recipes page (#49) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A page "Recipes" under Create that keeps every pasted picture: History and Kept, a status per card that follows the library, selection actions, search, and the old app's recipes brought over once.

**Architecture:** #48 already saves every opened recipe in the old app's store format. This issue adds what reads the whole store: plain code that lists, groups, filters and judges the saved recipes (a port of the logic in the old `RecipesTabViewModel`, without Avalonia), a one-time read-only import of the old app's folder, and a thin page on the shared grid.

**Tech Stack:** as #43 to #48. No new package.

**Spec:** `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md`; issue #49 (`gh issue view 49 -R Into-The-Latent/DiffusionNexus.Studio`, rules below); the mockup's screen "8 Recipes" (`E:\Repos\DiffusionNexus.Studio\.superpowers\brainstorm\downloads-mockup\`, git-ignored, read only).

Issue #49, rules: Studio never deletes a recipe by itself; the SFW / NSFW switch applies, with the number of hidden ones; hidden recipes are never deleted by "Clear history…" without being named in the question; the old app's recipes are brought over once, including which are kept, and its folder is only read; a LoRA that several recipes need is one download. Not in the issue: ComfyUI workflows from a recipe; recipes from your own pictures. Done when: a dozen pasted pictures are there after a restart, and a card turns to Ready when its last LoRA has arrived; the old app's recipes are there, with the same ones kept.

## What is there already (read before Task 1)

- `CLAUDE.md`, sections "Recipes" (#48), "Downloads", "Browse Civitai", and the shell's rules for pages (the shared grid, the header's one search box, the sidebar).
- #48's code: `src/DiffusionNexus.Studio.Downloads/Recipes/` (`RecipeStore` with `LoadAll`, `SetKept`, `Delete`, `Changed`; `SavedRecipe`, `StoredRecipe` with `IsBroken`; `RecipeStatus`; `IRecipes`), the recipe page `Components/Pages/Recipes/RecipePage.razor`, `RecipePictureEndpoint`.
- **Port source, read only** — `E:\Repos\DiffusionNexus\DiffusionNexus.UI\`: `ViewModels\CivitaiBrowser\RecipesTabViewModel.cs`, `RecipeCardViewModel.cs`, `Services\CivitaiRecipe\RecipeDateGrouper.cs`; tests `DiffusionNexus.Tests\Viewer\RecipesTabViewModelTests.cs` and `Viewer\CivitaiRecipe\RecipeDateGrouperTests.cs` (their cases, rewritten for the new types). The old app's recipes lie in `%LOCALAPPDATA%\DiffusionNexus\Recipes\{imageId}\` (`recipe.json`, `original.png|jpg|webp`).
- The shell's patterns: a list page that keeps its state for the window (`Services/Downloads/BrowseSession.cs`); the shared grid, selection model and selection bar every selectable list must use (as the LoRA Viewer and Browse Civitai use them); the sidebar's entries (`Services/NavItems.cs`); the header's box for a page (`PageSearch`); a question dialog (`Components/Shared/Dialog.razor`); how pictures get thumbnails elsewhere in the app (search for how the Gallery or the library endpoint makes or serves small pictures).
- Where the old app's files are looked for: the waitlist of #47 decided it in `CivitaiWaitlist.OldAppFile(databasePath, ownDataFolder, localAppData)` (read it and its tests, and the bullet in `CLAUDE.md`). The same rule holds here, for the folder `Recipes` in place of the file `civitai-waitlist.json`: a normal run always reads `%LOCALAPPDATA%\DiffusionNexus\Recipes`; a run with its own data folder (`DIFFUSIONNEXUS_STUDIO_DATA`) never reads that place, and reads `{folder above the database}\Recipes` only when the settings' old database lies in a folder named `Data` and its path is a plain local one. Move the folder part of that rule into one shared method that both the waitlist and the recipes use; do not write it a second time.

## Global Constraints

- Studio never deletes a recipe by itself. Every delete is a click and, for more than the open selection's "Delete…", a question that names what goes.
- The old app's folder is read only: nothing in it is written, moved or deleted.
- Every selectable list uses the shared grid, selection model and selection bar. No search box on the page: the header's box searches the recipes here.
- SFW mode hides (never blurs) and says how many.
- The page shows the saved recipes without waiting for the library; cards read "Checking your library" until it is known.
- Reading the store happens off the UI thread, and many changes in a row cost at most two reads.
- Downloads are requests from `ICivitaiOffers` added through `IDownloads`.
- Texts given here are copy. Build 0 warnings, then all tests, after every task. FluentAssertions stays 7.2.2.
- Tests never read the owner's real folders; they use folders they make themselves.

## Decisions

- **The sidebar:** "Recipes" is the first entry of Create (Create: Recipes, Image Editor, Workflows), route `recipes`.
- **No status filter chips** (the old app's All / Ready / Missing): the issue does not ask for them; the search and the status line on each card do the job. They can come later.
- **Grouping by day** as the old app: "Today", "This week", then the month, with the year for other years.
- **A recipe that cannot be read** is a card that says so ("Recipe could not be read" and why). It is never hidden, never counted as History for "Clear history…", and can be deleted by selecting it.
- **A recipe saved by a newer Studio** is listed and left alone: it cannot be kept, unkept or overwritten, and says "Made by a newer version of DiffusionNexus Studio".
- **Bringing the old app's recipes over** copies each recipe folder whose picture id Studio does not have yet (the JSON as it is, so "kept" comes with it), once; a marker in Studio's folder says it was done, so a recipe the user deletes afterwards does not come back.
- **"Download missing LoRAs"** for a selection asks for each missing LoRA version once, however many recipes need it; LoRAs not on Civitai, failed ones, early-access and paid ones are left out and counted in the button's title.

## Review Focus

1. Two hundred recipes: the page opens at once, typing in the box does not read the disk per key, and a download that finishes re-judges the cards without re-reading every `recipe.json`.
2. "Clear history…" while SFW mode hides some History recipes: the question names them; a recipe kept while the question is open survives; unreadable ones are not touched.
3. The old app's folder has a recipe Studio already has, an unreadable one, and a half-written one (`recipe.json.tmp`, a `.staging` folder): nothing is overwritten, nothing of the old folder changes, and the rest still comes over.
4. Opening a recipe and going back: the same view (History or Kept), search text, selection and scroll place.
5. A recipe is pasted while the page is open: it appears under "Today" without a reload; a re-paste of an old one moves it to "Today".
6. A file locked for a moment by another program while keeping or deleting: the sentence says so, the others are still done, nothing throws.

## File Structure

| Path | Responsibility |
|---|---|
| `src/DiffusionNexus.Studio.Downloads/Recipes/RecipeDateGrouper.cs` (port) | Day groups and the time label |
| `…/Recipes/RecipeList.cs` (new) | Cards from stored recipes: title, byline, status, search text, what is missing |
| `…/Recipes/OldAppRecipes.cs` (new) | The one-time copy from the old app's folder |
| `…/Recipes/IRecipes.cs`, `Recipes.cs` (modify) | List, keep, delete, the import at start |
| `src/DiffusionNexus.Studio.Electron/Services/Recipes/RecipesSession.cs` (new) | This window's view, search, selection and place |
| `…/Services/NavItems.cs` (modify) | The sidebar entry |
| `…/Components/Pages/Recipes/RecipesPage.razor`, `RecipeCard.razor` (new), `RecipePage.razor` (modify: Back, the star) | The page |

---

### Task 1: The list as plain code, and the old app's recipes

**Files:** port `RecipeDateGrouper` with its tests; create `RecipeList.cs`, `OldAppRecipes.cs`; modify `IRecipes.cs`, `Recipes.cs`; tests in `tests/DiffusionNexus.Studio.Downloads.Tests/Recipes/`.

**Interfaces — Produces:**

```csharp
public sealed record RecipeCardInfo(
    long ImageId, bool IsKept, bool IsBroken, bool IsNewerFormat, bool IsNsfw,
    string Title, string Byline, string RatingBadge, string? BaseModel, DateTimeOffset PastedAt, long SizeBytes,
    string SearchText, bool HasPicture, CivitaiImageRecipe? Recipe);

public sealed record RecipeNeeds(int Loras, int Missing, int NotOnCivitai, int Failed)
{ public bool IsReady { get; }  public string Text { get; } }      // RecipeStatus.Compute / Text of the old app

public static class RecipeList
{
    public static RecipeCardInfo Card(StoredRecipe stored, DateTimeOffset now);
    public static RecipeNeeds Needs(RecipeCardInfo card, InstalledLoras installed);
    /// The LoRA versions the given recipes miss and can be asked for, each once: (model, version id). Left out, and
    /// counted: not on Civitai, failed to load, early access, paid, a version its model does not list.
    public static RecipeMissing Missing(IReadOnlyList<RecipeCardInfo> cards, InstalledLoras installed);
    public static bool Matches(RecipeCardInfo card, string search);          // case ignored, anywhere in SearchText
}
public sealed record RecipeMissing(IReadOnlyList<(CivitaiModel Model, int VersionId)> ToAsk, int NotOnCivitai, int Failed, int EarlyAccessOrPaid);

public sealed record OldAppRecipesResult(int Copied, int AlreadyThere, int Skipped);

// IRecipes, added
Task StartAsync(CancellationToken ct = default);                      // brings the old app's recipes over once; asks Civitai nothing
Task<IReadOnlyList<StoredRecipe>> ListAsync(CancellationToken ct = default);   // off the caller's thread; unchanged recipes are not parsed again
Task<RecipeChange> SetKeptAsync(IReadOnlyCollection<long> imageIds, bool kept, CancellationToken ct = default);
Task<RecipeDelete> DeleteAsync(IReadOnlyCollection<long> imageIds, CancellationToken ct = default);
public sealed record RecipeChange(int Done, int NewerFormatLeft, string? Problem);     // Problem: "Could not change the recipe: {reason}"
public sealed record RecipeDelete(int Deleted, long BytesFreed, string? Problem);      // Problem: "Could not delete {N recipes}: {first reason}"
```

Rules (from `RecipeCardViewModel` and `RecipesTabViewModel`; keep their comments):
- `Title` = the first non-empty line of the prompt, cut to 60 characters, else "Image {id}"; `Byline` = "{creator or 'unknown creator'} · {time label}" plus " · no prompt"; `RatingBadge` as on the recipe page; `BaseModel` = the picture's, else a checkpoint resource's, else any resource's; `SearchText` = prompt, creator, picture id, the resources' model names, the file's LoRA names and the unlinked names. A broken card: title "Recipe could not be read", byline = the read error; a newer-format one: byline "Made by a newer version of DiffusionNexus Studio".
- `Needs.Text`: "Ready: all LoRAs are here"; "{m} of {n} LoRAs missing" (+ " ({k} not on Civitai)"); "1 resource could not be loaded" / "{f} resources could not be loaded"; parts joined with " · "; "No LoRAs" when there is nothing else to say. An unlinked LoRA counts as installed when the library has a file whose SHA-256 begins with its hash (10 characters or more).
- The old root comes from the shared rule above (none → nothing is copied and the marker is set).
- `OldAppRecipes.CopyAsync(oldRoot, newRoot)`: for each folder of the old root whose name is a picture id in the store's canonical form: skip when the new root has that id; skip when its `recipe.json` is missing; else copy `recipe.json` and the `original.*` file into a staging folder of the new root and move it into place (never a half-copied recipe folder). `.staging`, `.tmp` and `.download` files are not copied. Files are opened for reading with shared read/write; the old root is never written. Afterwards a marker file `old-app-recipes-read` in the new root; with the marker there, nothing is done. A missing old root also sets the marker.
- `SetKeptAsync` and `DeleteAsync` wrap the store's calls: a failure on one recipe does not stop the others (Review Focus 6); newer-format and unreadable recipes are not changed by keep; delete may delete an unreadable one.

- [ ] Failing tests: the ported `RecipeDateGrouperTests`; `RecipeListTests` — the title, byline and badge cases of the old `Title_Byline_AndRatingBadge`; `Search_MatchesPromptCreatorIdAndLoraName`; the ten cases of the old `RecipeStatusTests` through `Needs` (if #48 ported them against `RecipeStatus`, test `Needs` with three of them only); `Missing_AsksEachVersionOnce_AcrossRecipes`; `Missing_LeavesOutAndCounts_NotOnCivitai_Failed_EarlyAccess_Paid`; `Missing_AModelThatDoesNotListTheVersion_IsNeitherCountedNorAsked`; `ABrokenRecipe_IsACardThatSaysSo`; `ANewerFormat_SaysSo`. `OldAppRecipesTests` — `CopiesRecipeAndPicture_KeepsTheKeptFlag`; `ARecipeStudioHas_IsNotOverwritten`; `AnUnreadableOne_IsStillCopied_AsItIs`; `HalfWrittenFiles_AreNotCopied` (Review Focus 3); `TheOldFolder_IsNotChanged` (names, sizes and write times equal afterwards); `ASecondRun_DoesNothing`; `ADeletedRecipe_DoesNotComeBack`; `NoOldFolder_SetsTheMarker`. `RecipesTests` (added) — `List_ReusesUnchangedRecipes`; `SetKept_OneLocked_SaysSo_AndDoesTheOthers`; `SetKept_LeavesNewerFormatAlone_AndCountsIt`; `Delete_ReturnsWhatWasFreed`; `Start_BringsTheOldRecipesOver_Once`.
- [ ] Implement; build 0 warnings; all tests pass.
- [ ] Commit: `feat: the saved recipes as a list, and the old app's recipes brought over once (#49)`

### Task 2: The page

**Files:** create `Services/Recipes/RecipesSession.cs`, `Components/Pages/Recipes/RecipesPage.razor` (`@page "/recipes"`), `RecipeCard.razor`; modify `NavItems.cs` (+ a line icon in the style of the others), `RecipePage.razor`, the app's start (call `IRecipes.StartAsync` where the queue and the waitlist start), `app.css`; a small-picture path for the cards; tests `RecipesPageTests.cs`, and the sidebar's tests.

What the user sees (mockup "8 Recipes"):
- **Toolbar row:** a segmented control "History {n}" | "★ Kept {n}" (the counts are of what the content mode shows); "{N recipes} · {size} on disk" (1: "1 recipe"; all recipes, both lists); at the right "Clear history…" (History only; off when History is empty).
- **Notes line:** "{n} NSFW recipes hidden by SFW mode" (1: "1 NSFW recipe hidden by SFW mode") when the mode hides some of this view; a problem's sentence from the last action until the next one.
- **Groups:** a heading per day group with its count ("Today · 3 recipes"), newest first; under each its cards in the shared grid. If the shared grid cannot show headings between its items, use one grid per group, all bound to the **same** selection model, so the selection bar and "Select all" work across groups; if the selection model cannot be shared by several grids, stop and report.
- **A card** (`RecipeCard`): the picture (small; "No picture" without one; "Video post"), the star top right ("★" kept, "☆" not; title "Keep this recipe: clearing the history leaves it alone"; a click toggles and never opens or selects), the title, the byline, the base model chip, the rating badge, and the status line: "Checking your library" until it is known, then `Needs.Text` (green for ready, amber for missing, red for failed). A broken card shows its two lines and no star.
- **A click** opens the recipe (`/recipe/{id}`); the grid's own clicks select (as on the other pages). The recipe page gets "← Back to History" / "← Back to Kept" at its top when it was opened from here, and a star with the same meaning; Back returns to the same view, search, selection and scroll place (Review Focus 4). Opened from a pasted link it has "← Recipes".
- **Selection bar:** "★ Keep" (History) or "Move back to History" (Kept); "Download missing LoRAs ({n})" (n = the versions that would be asked for; off at 0 and while the library is not known; its title names what is left out: "{x} not on Civitai, {y} could not be loaded, {z} in early access or paid", parts with 0 left out; else "Downloads the LoRAs these recipes are missing, each once."); "Delete…".
- **Questions** (`Dialog`): Delete: title "Delete recipes", text "Delete {N recipes}? This frees {size}. The pictures are removed from disk."; Clear history: title "Clear history", text "Delete all {N recipes} in History? This frees {size}. Kept recipes are not touched." + " {n} of them are NSFW recipes that SFW mode hides." when so + " {n} unreadable recipes are not touched." (1: "1 unreadable recipe is not touched.") when there are some. After the answer, each recipe is checked again on disk and one that was kept meanwhile is left (Review Focus 2).
- **After "Download missing LoRAs":** the requests through `ICivitaiOffers.RequestsAsync` (one pick per model with its versions; folder null; sorted; asked by "Recipes") → `IDownloads.AddAsync` → a toast "{n} downloads added" with "Show"; the selection stays.
- **Empty states:** Kept: "Nothing kept yet. Use ★ on a recipe to keep it." History: "No recipes yet. Paste the link of a Civitai picture into the search box and it lands here." A search that matches nothing: "No recipe matches." plus the hidden line when the mode hides some.
- **The header's box on this page:** placeholder "Search recipes, or paste a link…"; the page registers with `PageSearch` and filters 250 ms after the last change (prompt, creator, LoRA names, picture id). A pasted picture link offers "Open its recipe" as everywhere.

Rules:
- `RecipesSession` (scoped): the view, the search text, the selection, the scroll place, the cards, and what is installed. Cards are rebuilt from `IRecipes.ListAsync` on `IRecipes.Changed` (coalesced: one read running and at most one more after it; Review Focus 1 and 5). What is installed is read as `BrowseSession` reads it, on `ILoraLibrary.CardsChanged` and `IDownloads.Changed`; a new answer re-judges the cards from memory, without reading the store (Review Focus 1).
- A card renders again only when its own values or its status changed; the grid keeps the same item instances for the same picture id.
- SFW mode: NSFW cards are left out of the groups, the counts on the segmented control and the search; unreadable cards are always shown.
- Small pictures: use what the app already has for making or serving small pictures (see "What is there already"); a card must not load the full original. If nothing in the app can make a small picture without a new package, stop and report.
- No store read and no library call in the static prerender.

- [ ] Failing tests (bunit; `FakeRecipes` extended, the library and downloads fakes): `TheSidebar_HasRecipes_FirstUnderCreate`; `History_GroupsByDay_NewestFirst`; `Kept_ShowsOnlyKept_AndTheCountsAgree`; `TheCounter_NamesAllRecipesAndTheirSize`; `ACard_ShowsTitleBylineBadgeAndStatus`; `BeforeTheLibraryIsKnown_CardsSayChecking_AndNothingCanBeDownloaded`; `ALoraThatArrives_TurnsItsCardToReady_WithoutReadingTheStore` (the fake counts `ListAsync` calls; the issue's "Done when"); `TheStar_KeepsOneCard_AndDoesNotOpenIt`; `KeepSelected_MovesThemToKept`; `MoveBackToHistory_DoesSo`; `DownloadMissing_AsksEachLoraOnce_AndToasts`; `DownloadMissing_NamesWhatIsLeftOut`; `Delete_AsksFirst_AndNoMeansNo`; `Delete_Yes_Deletes_AndSaysWhatFailed`; `ClearHistory_LeavesKeptAndUnreadable`; `ClearHistory_NamesTheHiddenNsfwOnes` (Review Focus 2); `ClearHistory_ARecipeKeptWhileTheQuestionIsOpen_Survives`; `SfwMode_HidesAndCounts`; `Typing_FiltersAfterThePause_WithoutReadingTheStore`; `ANewRecipe_AppearsUnderToday` (Review Focus 5); `QuickChanges_AreReadAtMostTwice`; `OpeningARecipe_AndBack_KeepsViewSearchSelectionAndPlace` (Review Focus 4); `ABrokenCard_SaysSo_HasNoStar_AndCanBeDeleted`; `ANewerFormatRecipe_IsLeftAlone_AndTheLineSaysSo`; `AFileLockedWhileKeeping_SaysSo` (Review Focus 6); `EmptyStates_SayWhy` (a theory); `NoRead_InThePrerender`. Recipe page: `OpenedFromTheList_HasBackToThatView_AndTheStar`.
- [ ] Implement; build 0 warnings; all tests pass.
- [ ] Commit: `feat: the Recipes page: History, Kept, status, selection and search (#49)`

### Task 3: Docs and the check in the running app

- `CLAUDE.md`, "Recipes": the page (plain-code list, the session, who reads the store when), the one-time copy of the old app's recipes and its marker, that nothing is deleted without a click. The design's "As built": "#49 Recipes page".
- Headless (the recipe of #43; scratch data folder; no key; SFW mode; safe-for-work pictures only). **The owner's old recipes must not be read in this run:** the shared rule gives a run with its own data folder no access to the old app's usual place; as a second guard write the marker `old-app-recipes-read` into the scratch recipes folder before the first start, and say in the report how you made sure. If you cannot make sure, do not start the app: stop and report. To see the import work, build a **made-up** old app folder `E:\Temp\studio49\oldapp\` with a `Recipes` folder holding two recipes (one kept) copied from recipes this scratch run saved itself, name `E:\Temp\studio49\oldapp\Data\Diffusion_Nexus-core.db` as `legacyDatabasePath` in the scratch settings (the file need not exist), and remove the marker for that one start.
  1. Paste six safe picture links (find them through `images?nsfw=None&limit=20` on Civitai's API): each opens its recipe; "Recipes" lists them under "Today" with status lines. Screenshots at 1,440 px and at 1,000 px with the sidebar and the downloads panel open.
  2. Star two; "★ Kept 2"; restart the app: all six are there, the two still kept.
  3. Search for a word of one prompt and for a LoRA name: the list narrows; clearing brings it back.
  4. Open a recipe from Kept, go back: the Kept view, the same place.
  5. Select two with missing LoRAs → "Download missing LoRAs ({n})": the toast and the panel; when a recipe's last LoRA has arrived its card reads "Ready: all LoRAs are here" without a reload (if Civitai refuses the anonymous downloads, say so; the tests cover the turn).
  6. "Clear history…": the question names the count and the size; after Yes the History is empty, Kept still holds two, the counter follows.
  7. The made-up old folder: after that start its two recipes are there, the kept one kept, and the made-up folder is unchanged (names, sizes, write times).
  Stop the app by its process id; delete what was downloaded and the scratch folders.
- [ ] Commit: `docs: the Recipes page (#49)`, and any `fix:` the check needed.

## Out of scope

Status filter chips; ComfyUI workflows from a recipe; recipes from own pictures; grouping by post; an export of recipes; changing the store's format.
