# Gallery: favorites (#77) — implementation plan

Issue: Into-The-Latent/DiffusionNexus.Studio #77, milestone "Gallery".
Branch: `feature/77-gallery-favorites`, on top of `feature/76-gallery-toolbar` (none of #74 to #76 is on `main` yet).
Design of the milestone: `docs/superpowers/specs/2026-12-22-gallery-milestone-design.md`. Read it, `CLAUDE.md` and the plans of
#74 to #76 (`docs/superpowers/plans/2026-12-22-gallery-*.md`) first.

## What the user gets

- A star on every tile of the Gallery. A click on it makes the picture or video a favorite, another click takes that back.
- The same in the viewer: the existing "★ Favorite" button and key **S**.
- The selection bar stars or un-stars all selected files ("★ Favorite" / "★ Unfavorite", the shared `FavoriteToggle`).
- "Favorites only" in the toolbar, and "Select N favorites" in the selection bar.
- The stars are the old app's: both apps read and write the same `.favorites.json` in each folder.

## What the old app does (read-only reference, `E:\Repos\DiffusionNexus`)

`DiffusionNexus.UI/Services/ImageFavoritesService.cs`, used by `GenerationGalleryViewModel` and `ImageViewerViewModel`:

- One `.favorites.json` per folder: a JSON array of file names (no paths), sorted without regard to case, indented, UTF-8 without
  BOM. Names compare without regard to case.
- An empty list deletes the file.
- A file that is no JSON, or cannot be read, counts as "no favorites", and the next change overwrites it.
- It keeps each folder's list in memory for as long as it runs and never reads the file again.
- When it loads a folder it drops the entries whose file is gone, unless the folder itself is missing.
- Selection: "any selected is a favorite → unmark all, else mark all". "Select All Favorites" replaces the selection.
- "★ Favorites Only" is a filter; nothing of it is saved.

## Decisions (all decided; do not reopen)

1. **Spelling:** the code and the screen say "favorite" (the existing `IFavoriteItem`, `FavoriteToggle`, the old app's words).
2. **The file's rules live in Core**, in a new static class `GalleryFavorites` beside `GalleryFiles`, built like
   `Core/Datasets/DatasetRatings.cs` (same states `Missing / Valid / Damaged / Unreadable`, same `AtomicFile` calls). Reason: the
   ratings file is the same kind of thing (a small JSON file both apps write) and its rules are tested and reviewed.
   - `Load(folder)`: the names, compared without regard to case. Valid = a JSON array; entries that are no strings are skipped.
     Anything else that parses or does not parse = Damaged = no favorites. An `IOException` / `UnauthorizedAccessException` =
     Unreadable.
   - `Set(folder, names, favorite)` returns the names that are in the file afterwards. It reads the file again first, so a change
     the old app made meanwhile stays.
     - Unreadable: throws, nothing is written ("an unreadable file is never replaced").
     - Damaged: the file is moved to `.favorites.json.bad` (overwriting an older one), then written, as the ratings do.
     - The folder's file names are listed first. A name to be starred that is not there: throws "{name} is no longer there, so it
       was not made a favorite." Entries whose file is gone are dropped in the same write. When the folder cannot be listed,
       nothing is written and it throws: so an unplugged drive never empties a list.
     - No change and nothing to drop: nothing is written.
     - An empty result deletes the file (`AtomicFile.TryDelete`; when that fails, throw).
     - Written with `JsonSerializer.Serialize(sorted, new JsonSerializerOptions { WriteIndented = true })`, sorted with
       `StringComparer.OrdinalIgnoreCase`, through `AtomicFile.WriteAllText`: the old app's bytes. Check that `AtomicFile` writes
       UTF-8 without a BOM; the contract test below proves it.
   - Errors are a new `GalleryFileException(string message, Exception? inner = null)` in `Core/Gallery`, the twin of
     `DatasetFileException`. Its message is a sentence for the user.
3. **The one list owns the favorites, reads and writes** (`IGalleryList`, the singleton). Reason: every window then shows the same
   stars, and one place can keep a look that began earlier from taking back a star that was saved meanwhile.
   - `GalleryFiles.Read` notes every `.favorites.json` it sees while it lists a folder (not inside `.thumbnails`), with the size
     and last-write time the listing gives: `GalleryRead.FavoriteLists` (`GalleryFavoriteList(string Folder, long Length, DateTime
     LastWriteUtc)`). No further question to the disk.
   - `GalleryListState` gets `IReadOnlySet<string> Favorites`: the full paths (`Path.Join(folder, name)`) of the starred files,
     compared without regard to case. `Same(…)` compares it with `SetEquals` (same instance first).
   - The list keeps what it read per folder with that size and time, and reads only the files that are new or changed. A file that
     is Unreadable at a look keeps what was known of its folder; a Damaged one has no favorites.
   - New member `Task SetFavoritesAsync(IReadOnlyCollection<string> paths, bool favorite, CancellationToken ct = default)`:
     groups the paths by folder, calls `GalleryFavorites.Set` per folder, **tries every folder**, then replaces `Current` with the
     favorites as they are now and raises `Changed`. When some folders failed it throws one `GalleryFileException` afterwards:
     "The favorites could not be saved: {reason}" for one folder, "The favorites of {n} folders could not be saved. The first
     reason: {reason}" for more. What was saved is in `Current` either way.
   - **Order rule:** one `SemaphoreSlim` in the list. A look holds it from before it reads the favorites lists until it has
     replaced `Current`; `SetFavoritesAsync` holds it from before it reads a file until it has replaced `Current`. Every
     replacement of `Current` that carries favorites takes them from what the list knows at that moment, under that semaphore
     (also `Current with { Error = … }`). The folders are listed before, without it: listing takes seconds, the favorites
     milliseconds. Never hold the `Lock` across an await.
4. **No star before it is saved.** The session asks the list and the star shows when `Current` says so (some milliseconds on a
   local disk). Reason: #75 needed a layer of "asked but not saved yet" marks because its saves can take seconds; a small file
   does not, and a second such layer is not worth its races. A click while a save of the same file runs asks for the same again
   and changes nothing.
5. **The viewer asks, it does not set** (as the NSFW mark since #75): `IFavoriteItem.Favorite` becomes read-only
   (`bool Favorite { get; }`), `ViewerSession.RequestFavorite(IViewerItem item, bool favorite)` raises `FavoriteRequested`,
   `ViewerLink<TItem>.FavoriteRequested` passes it on like `MarkRequested`. `RequestFavorite` uses the same 400 ms rule as
   `RequestMark` (one private check for both): with "Favorites only" on, un-starring moves the viewer on at once.
   `ImageViewer.ToggleFavorite` calls `Session.RequestFavorite(current, !favorite.Favorite)` and no longer `NotifyEdited`.
   Nothing but the test fake `GalleryLike` implements `IFavoriteItem` today.
6. **"Favorites only" is a filter like the others** (#76): a field `FavoritesOnly` (default false) in `GalleryViewSetting`, part
   of `ArrangesLike`, saved in `galleryView` as `favoritesOnly`, taken back by "Show all". Counted in `GalleryFiltered` as
   `NotFavorites`. **Filter order: sub-folders, kind, date, favorites, search** (search stays last: the search note's "N of M"
   is "shown + hidden by the search"). The filter line names it "{n} without a star"; fit it into `GalleryWords.FilteredText`.
   The old app saves nothing of its filters; Studio saves every choice of the toolbar since #76.
7. **A mixed selection gets stars** (`FavoriteToggle`: "★ Favorite" unless all selected are favorites). The old app unmarks a
   mixed selection; Studio's shared button already decided the other way. Goes into the design's table.
8. **"Select N favorites"** replaces the selection with the favorites that are shown (`Selection.Select`), so it follows SFW mode
   and the filters. Text: "Select 12 favorites", "Select 1 favorite", "Select favorites" and off when there is none.
   `GalleryView` gets `int Favorites`: how many of `Shown` are starred.
9. **A star with "Favorites only" off arranges nothing:** sorting, filtering and grouping do not depend on it then. Only the
   items' flags and `GalleryView.Favorites` change. With it on, the files are arranged again.

## Tasks

Each task: build with `dotnet build DiffusionNexus.Studio.slnx` (0 warnings, 0 errors), run the tests named, commit, push.

### Task 1: the file (`Core`)

- New `src/DiffusionNexus.Studio.Core/Gallery/GalleryFavorites.cs` and `GalleryFileException.cs` as in decision 2.
- `GalleryFiles.cs`: `GalleryRead.FavoriteLists` as in decision 3 (find `GalleryRead` in `GalleryModels.cs`). The file is seen in
  the listing `ReadPlace` already makes; a linked folder notes it under the path the files are shown under.
- Tests `tests/DiffusionNexus.Studio.Core.Tests/Gallery/GalleryFavoritesTests.cs`: the cases of the old app's
  `DiffusionNexus.Tests/Viewer/ImageFavoritesServiceTests.cs` as far as they are about the file, and one test per rule of
  decision 2 (read again before the change; unreadable never replaced, with the file held open without sharing; damaged set
  aside; a gone file's entry dropped at the next change; nothing dropped and nothing written when the folder cannot be listed;
  empty deletes; no change writes nothing, checked by the file's last-write time; a name with other case is the same entry).
- Contract test in a new `tests/DiffusionNexus.Studio.Core.Tests/Gallery/OldAppFavoritesContractTests.cs`, built like
  `Datasets/OldAppContractTests.cs`: a copy of the old app's `ImageFavoritesService` (the class, trimmed to what reads and
  writes) reads what Studio wrote and sees the same names; Studio reads what the copy wrote; and the bytes of both are equal
  for the same names, one of them with a non-ASCII letter and one with `&`.
- `GalleryFilesTests`: the favorites list of a folder, of a sub-folder and of a linked folder is noted with its size and time;
  none inside `.thumbnails`.
- Check: `dotnet test tests/DiffusionNexus.Studio.Core.Tests --no-build --filter "FullyQualifiedName~Gallery"` green.

### Task 2: the list (`Electron/Services/Gallery/GalleryList.cs`)

- Decision 3. Every fake `IGalleryList` in the tests gets the new member.
- Tests in `GalleryListTests`: a star saved shows in `Current` and raises `Changed`; another process's change shows at the next
  look and an unchanged file is not read again (count the reads through an internal seam, as `_read` is one); a look that
  listed the folder before a star was saved does not take the star back (hold the look with the `_read` seam, save, release);
  two folders of which one fails: the other is saved and shown, the exception names the reason; an unreadable file at a look
  keeps what was known; `Same` sees a changed star as a change and the same stars as none.
- Check: `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --no-build --filter "FullyQualifiedName~GalleryList"` green.

### Task 3: the filter and the session

- `Core/Gallery/GalleryViewChoices.cs`, `GalleryArrange.cs`, `Settings`: decision 6. `GalleryArrange.Arrange` gets
  `Func<T, bool> isFavorite`. `GalleryViewSetting.Over` (the merge with the saved choices after a failed read, #76) takes the
  new field like the others, with a test.
- `GalleryItem`: `public bool Favorite` (read by any thread), `internal bool SetFavorite(bool)`, implements `IFavoriteItem`.
- `GallerySession`:
  - `Rebuild` sets the items' flags from `state.Favorites` whenever that set or the files are another instance, and fills
    `GalleryView.Favorites`. Decision 9: the basis of an arrangement holds the favorites only while `FavoritesOnly` is on;
    `Arrangements` (the tests' counter) stays the same for a star otherwise.
  - `Task<string?> FavoriteAsync(IReadOnlyList<GalleryItem> items, bool favorite)`: on the window's thread; the save runs off it
    (`Task.Run`); answers a sentence when it failed, else null. `FavoriteProblem` holds that sentence until the next call, as
    `MarkProblem` does. Saves run one after the other in the order asked (the chain `_marking` shows how).
- Tests: `GalleryArrangeTests` (the count, the order of the filters with a file several filters hide, "the numbers add up" with
  the new filter in every combination the existing test goes through); `JsonStudioSettingsStoreTests` (`favoritesOnly` read and
  saved by itself, missing = false); `GallerySessionTests` (a star shows after the save, not before; "Favorites only" hides the
  rest and counts them; un-starring with it on takes the file from `Shown` and from the selection; decision 9; a failed save
  says why and shows no star; the other window's session follows).
- Check: the Gallery tests of Core and Electron green.

### Task 4: the page, the tile, the toolbar, the viewer

- `GalleryToolbar.razor`: a checkbox `ga-favorites-only` "Favorites only" after "Include sub-folders", built like it.
- `GalleryTile.razor`: a real `<button type="button" class="ga-star">` inside the shared `TileTool` (it keeps the click from the
  grid), `aria-pressed`, title "Favorite" / "Remove from favorites", "★" when starred and "☆" when not. A starred tile always
  shows it; the others on hover and on keyboard focus, as the grid's checkbox fades in. The tile gets an
  `EventCallback<GalleryItem> OnFavorite`; `ShouldRender` also looks at the flag.
- `GalleryPage.razor`:
  - `SelectionBar` tools: `FavoriteToggle` (`AllFavorite` = all selected are starred, `Disabled` without a selection) and the
    button `ga-select-favorites` of decision 8, before "Mark as…".
  - A note `ga-favorite-problem` (`role="alert"`) for `Session.FavoriteProblem`, beside `ga-mark-problem`.
  - "Show all" also takes "Favorites only" back; the place the grid keeps (`identity`) includes it.
  - The viewer: `_viewer.FavoriteRequested` → `Session.FavoriteAsync([item], value)`, a failed save is said in the viewer with
    `ShowNote` as a failed mark is; `Viewed` also holds the flag, so the open picture's button follows.
- Viewer: decision 5 (`ViewerItems.cs`, `ViewerSession.cs`, `ViewerLink.cs`, `ImageViewer.razor`, the fake in
  `ImageViewerTests`).
- `app.css`: the star, in the page's own block; no change to the shared grid's rules.
- Tests: `GalleryPageTests` (a click on the star asks the session and does not select or open the tile; the bar's button stars a
  mixed selection and un-stars one that is all starred; "Select N favorites" with its three texts; "Favorites only" with none
  shows "Nothing matches your filters." and the filter line with "Show all"; the problem note), `GalleryToolbarTests`,
  `ImageViewerTests` / `ViewerSessionTests` (the button and S ask and set nothing; the 400 ms rule), `ViewerLink` tests.
- Check: all tests of the solution green.

### Task 5: headless check, documents

- The recipe of #74 to #76 (read `…\scratchpad\g76\drive`): the built exe from a copy of the build output, started with
  `DIFFUSIONNEXUS_STUDIO_DATA` set for that one process to a new scratch folder `…\scratchpad\g77`, generated pictures only
  (6,000 in nested folders; a second run with 32,000), driven with playwright-core. Never `dotnet run`, never an Electron window,
  never the owner's settings or folders.
- Check and report, each number against a count made from the files on disk:
  - a click on a tile's star: the star is drawn; `.favorites.json` in that folder holds the name; the time from the click to
    the drawn star at 6,000 and at 32,000 files (aim: under 100 ms);
  - a list written by hand into another folder while the app runs shows after "Refresh";
  - "Favorites only": the header, "Select all N", the filter line and "Select N favorites" agree; with SFW mode on, all files =
    hidden by SFW mode + hidden by the filters + shown;
  - the selection bar on 300 selected files in 20 folders: every list is right, un-starring the last one of a folder deletes
    its file;
  - the viewer: S stars and un-stars; with "Favorites only" on the viewer moves on and says "… is hidden by your filters.";
  - a list held open without sharing by another process: the click says why and shows no star, and the file is unchanged.
- Screenshots (SFW mode, generated pictures) into `…\scratchpad\g77\shots`: starred tiles, "Favorites only" with its filter
  line, the viewer with its button.
- Documents: `CLAUDE.md` (the Gallery's part: the favorites, the order rule of decision 3, the viewer asking), and in the
  milestone design an "As built" section for #77 with the table "old app / Studio" and the known limits below.

## Known limits to write down (not to solve)

- The old app keeps each folder's list in memory while it runs: a star set in Studio meanwhile does not show there, and the old
  app's next change in that folder writes its own list over it.
- A file that is listed under a linked folder's path gets its star in the list of that path's folder.
- The star of a file that was moved or renamed outside Studio stays behind and is dropped at the next change in its old folder.

## Out of scope

Favorites anywhere but the Gallery (datasets, LoRA previews); a key for the star in the grid; any change to the old app; the
Image Editor; #78 and later.

## Rules for the builder

- Work only in the worktree of this branch. Commit and push after each task (`gh auth switch --user Into-The-Latent` right
  before every push). No pull request, no merge.
- Never run a check on the owner's settings, library, datasets or gallery folders; never read or write
  `%LocalAppData%\DiffusionNexus.Studio` or `%LocalAppData%\DiffusionNexus`. Stop only processes you started, by process id.
- No new package. FluentAssertions stays 7.2.2.
- A script over about 6,000 characters or with a double backslash goes into a file first. Read a file with the Read tool before
  you Edit or Write it. Never Read a file in the same step as the command that makes it.
- When the plan does not fit the code, stop and report instead of improvising.
