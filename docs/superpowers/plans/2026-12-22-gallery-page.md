# Plan: Gallery, your real pictures and videos (#74)

Design: `docs/superpowers/specs/2026-12-22-gallery-milestone-design.md` ("#74", decisions 1 to 3). Branch
`feature/74-gallery-page`. One PR for the issue. Depends on #73 (`GalleryFolderChanges`, the Settings section).

## Goal

`/gallery` shows the pictures and videos of the enabled gallery folders instead of sample data: read in the background,
newest first, in a grid that stays fast with tens of thousands of files, with small previews, Showcase and Grid, the
image viewer, a count in the header, Refresh, and honest empty states.

## Decided (do not reopen)

- **No database table of gallery files.** The folders are read into memory (`IGalleryList`, a singleton), on the thread
  pool, never at app start: the first visit of the page reads.
- **The dataset media parts are reused as they are:** a gallery file is handed to the page as a
  `DiffusionNexus.Studio.Core.Datasets.DatasetMedia` (name, path, video or not, size, time, the old app's preview picture
  of a video), and `DatasetMediaKeys`, `DatasetPreviews`, `DatasetMediaEndpoint` and the component `DatasetThumb` serve
  and draw it. No copy of those classes, no new endpoint, no new cache folder. (They only ever knew "a file"; their
  names say "Dataset" for history. Renaming them is not part of this issue.)
- **Windowing is a mode of the shared `SelectableGrid`** (`Windowed`), described under task 4. Not Blazor's
  `Virtualize`, not "load 50 more".
- **A file is listed once**, also when gallery folders overlap or a link leads back into one.
- **Reading changes nothing in the folders.** No file is written beside the pictures.
- **SFW mode hides nothing here yet** (#75 brings the marks) and the page says so in SFW mode.
- **No "Send to", no "Add to", no delete, no favourite, no generation data, no search, no sort control** in this issue:
  #75 to #80. The selection bar only selects.
- No new NuGet or npm package in the repo.

## Out of scope

Everything in the bullet above; the tile size slider; a folder filter; masonry; video previews made by Studio.

## Tasks

Each task ends with `dotnet build DiffusionNexus.Studio.slnx` (0 warnings) and its tests green, then a commit and push.

### 1. Core: reading the folders (`DiffusionNexus.Studio.Core/Gallery/`)

New `GalleryModels.cs` and `GalleryFiles.cs`, tests in `tests/DiffusionNexus.Studio.Core.Tests/Gallery/GalleryFilesTests.cs` on
temp folders.

```csharp
/// One picture or video of the gallery.
public sealed record GalleryFile(DatasetMedia Media, DateTime CreatedUtc, string Root);   // Root: the gallery folder it was found under, as the settings spell it

public sealed record GalleryRead(
    IReadOnlyList<GalleryFile> Files,          // newest first: CreatedUtc descending, then Media.Path ascending (OrdinalIgnoreCase)
    int Pictures, int Videos,
    IReadOnlyList<string> NotReachable);       // enabled folders that were not there, as the settings spell them

public static class GalleryFiles
{
    /// Reads every folder in <paramref name="folders"/> with its sub-folders. Never throws for a folder or a file.
    public static GalleryRead Read(IReadOnlyList<string> folders, CancellationToken ct = default);
}
```

Rules:

- Which file is what: `DatasetFiles.IsImage` / `IsVideo` / `IsMedia` (the old app's lists; a `*_thumb.webp|jpg|png` is the
  old app's preview picture, not a picture) and `DatasetFiles.IsMacExtra` (skipped). Make members of `DatasetFiles` that
  are `internal` and needed here usable from the same assembly as they are (same project: nothing to change).
- Enumerate with `System.IO.Enumeration.FileSystemEnumerable<T>` (one pass, no `FileInfo` per file): size, creation time
  and last write time come from the `FileSystemEntry`. `IgnoreInaccessible = true`. Blank entries and entries that are
  not full paths are skipped; a folder that is not there goes into `NotReachable`.
- **`.thumbnails` folders are not searched for pictures.** Their `*_thumb.webp` files, and `*_thumb.webp` files lying
  beside a video, are collected in the same pass, and a video's `DatasetMedia.VideoPreviewPath` is
  `{folder}\.thumbnails\{base}_thumb.webp` when collected, else `{folder}\{base}_thumb.webp` when collected, else null
  (the order of `DatasetFiles.VideoPreviews`). No `File.Exists` per video.
- **Each file once:** by full path, `OrdinalIgnoreCase`; the first folder of the list that reaches it gives its `Root`.
- **Directory links** (a directory with `FileAttributes.ReparsePoint`: junction or symbolic link) below a gallery folder
  are followed only when their final target (`Directory.ResolveLinkTarget(path, returnFinalTarget: true)`) can be read,
  exists, and neither lies inside one of the given folders, nor is one, nor contains one (`FolderPaths.Same` /
  `FolderPaths.IsInside`), and was not followed before in this read. So a link back into the gallery neither loops nor
  shows a file twice. A gallery folder that is itself a link is read as usual.
- `CreatedUtc` is the file's creation time (the old app's date); `Media.LastWriteUtc` and `Media.Length` as on disk;
  `Media.Name` the file name.
- `ct` is observed between directories; a cancelled read throws `OperationCanceledException`.

Tests (names say the rule): pictures and videos of nested folders are found; other files are not; newest first, ties by
path; `.thumbnails` is not searched and gives a video its preview; an old `_thumb.webp` beside a video is its preview and
no picture; a Mac extra is skipped; overlapping folders list a file once with the first folder as root; the same folder
twice in another spelling lists once; a missing folder is `NotReachable` and the others are still read; a blank or
relative entry is ignored; a junction back to the gallery folder is not followed (create it with
`Directory.CreateSymbolicLink`; when that throws `UnauthorizedAccessException` or `IOException` for lack of the
privilege, end the test early with a comment, as other tests in the solution do for links, if any; else `cmd /c mklink /J`);
a junction to a folder outside is followed once; counts are right; a cancelled token throws.

Check: `dotnet test tests/DiffusionNexus.Studio.Core.Tests --no-build --filter "FullyQualifiedName~Gallery"`.

### 2. The one list (`DiffusionNexus.Studio.Electron/Services/Gallery/GalleryList.cs`)

Pattern: `Services/Datasets/DatasetList.cs` (one look at a time and at most one after it, `Current` replaced whole,
`Changed` raised handler by handler, never for a look that found nothing new). Tests like `DatasetListTests`, in
`tests/DiffusionNexus.Studio.Electron.Tests/Services/Gallery/GalleryListTests.cs`.

```csharp
public enum GalleryStatus { NotRead, Ready, NoFolders, NoneReachable }

/// The gallery as it was at the last look. Never changed, only replaced.
public sealed record GalleryListState(
    GalleryStatus Status, IReadOnlyList<GalleryFile> Files, int Pictures, int Videos,
    IReadOnlyList<string> NotReachable, string? Error);

public interface IGalleryList
{
    GalleryListState Current { get; }
    bool IsReading { get; }                       // a look is under way
    event Action? Changed;                        // Current or IsReading is different; on any thread
    Task<GalleryListState> RefreshAsync(CancellationToken ct = default);   // never throws for the folders
}
```

- `NoFolders`: no enabled entry with a path. `NoneReachable`: there are enabled folders and none is there. `Ready`
  otherwise, also with no file. `Error`: the settings could not be read, or the read failed as a whole (its message);
  the files of the last good look stay.
- The folders come from `IStudioSettingsStore.LoadAsync()` at each look: `Imported.GalleryFolders`, enabled ones, in order.
- Two states are the same when status, counts, `NotReachable`, `Error` and the files (`SequenceEqual`, the records
  compare by value) are the same: then `Current` keeps its instance and `Changed` is raised only for `IsReading`.
- It listens to `GalleryFolderChanges.Changed` and looks again, **but only once it has been read at all** (a change in
  Settings before the first visit reads nothing).
- Registered as a singleton in `HostServiceCollectionExtensions` (`services.AddSingleton<IGalleryList, GalleryList>();`),
  with a comment like the datasets' block. `DependencyInjectionTests` covers it.

Tests: first look reads and is `Ready`; no folders; none reachable; one reachable of two (the other in `NotReachable`);
an unchanged second look raises no change of the files and keeps the instance; a new file makes a new state and raises;
two calls during a look share the next one; `GalleryFolderChanges` before the first look reads nothing, after it reads
again; a settings store that throws gives `Error` and keeps the files.

### 3. The remembered layout

- Core, `Settings/StudioSettings.cs`: `public enum GalleryLayout { Showcase, Grid }` and a property on `StudioSettings`
  (`GalleryLayout GalleryLayout`, default `Showcase`), key `galleryLayout`, read and written exactly as `loraViewerSort` /
  `LoraSort` is (an unknown word is the default); `IStudioSettingsStore.SaveGalleryLayoutAsync(GalleryLayout layout, CancellationToken ct = default)`
  through `SaveKeyAsync`. Every implementer of the interface gets it.
- Tests beside the `LoraViewerSort` ones in `JsonStudioSettingsStoreTests`, written like them (round trip, unknown word,
  other keys untouched).

### 4. The shared grid's windowed mode

Files: `Components/Grid/SelectableGrid.razor`, `wwwroot/shell.js`, `wwwroot/app.css`, tests in
`tests/DiffusionNexus.Studio.Electron.Tests/Components/Grid/` (beside the existing grid tests, same style).

**Rule zero: a grid without `Windowed` renders byte for byte as before.** Every existing grid test passes unchanged.

Parameters:

- `[Parameter] public bool Windowed { get; set; }` — read at the first render; a later change is ignored.
- `[Parameter] public Func<IReadOnlyList<TItem>, Task>? Prepare { get; set; }` — windowed only: called with the items of
  blocks that are about to be drawn and were not drawn before; the grid draws them when the task has completed (the
  Gallery reads picture sizes there). An exception goes to `DispatchExceptionAsync` and the blocks are drawn anyway.

How it works:

- The items are cut into **blocks** of `BlockSize = 120` items, in order. With `HeadingBefore`, a block never spans a
  heading: each group's items are cut on their own, and the group's `div.sgrid-group` holds its heading (always drawn)
  and its blocks.
- A block is `div.sgrid-block` with `data-b="{block index}"` and `role="presentation"`, keyed by its index.
  - **Near** (class `near`, CSS `display: contents`): it holds its tiles, drawn by the existing `RenderTile`, each with
    `data-i="{index in Items}"`, `aria-setsize="{Items.Count}"` and `aria-posinset="{index + 1}"`.
  - **Far** (class `far`, `aria-hidden="true"`): no children; `style="height:{count × per-item height}px"`; it takes the
    whole row (`.sgrid-grid .sgrid-block.far { grid-column: 1 / -1; }`, `.sgrid-showcase .sgrid-block.far { flex-basis: 100%; }`).
- State in the component: the near range `(first, last)` of block indices, at the start `(0, 1)`; and the per-item
  height in px, at the start `12`.
- **JavaScript measures, C# decides what is drawn.** `shell.js` gets `windowGrid(grid, dotNetRef)`,
  `windowGridRendered(grid)`, `unwindowGrid(grid)` and `scrollToTileAt(grid, index)`:
  - `windowGrid` finds the scroller (the grid or its nearest ancestor whose computed `overflow-y` is `auto` or `scroll`,
    else the document's), listens to its `scroll` (passive) and puts a `ResizeObserver` on the grid and the scroller;
    each event asks for one check per animation frame. `windowGridRendered` asks for a check too.
  - A check walks the grid's `.sgrid-block` elements in order. A far block's box is its own; a near block's box runs
    from its first child's top to its last child's bottom. A far block counts as wanted when its box lies within **two**
    scroller heights of the view, a near block as long as it lies within **three** (so a block does not flip back and
    forth). The wanted range is first wanted to last wanted (contiguous). The per-item height is
    `(bottom of the last near tile − top of the first near tile + the grid's row gap) / number of near tiles`.
  - It calls `dotNetRef.invokeMethodAsync('NearAsync', first, last, perItem)` only when the range differs from the last
    one sent or the per-item height differs by more than 2 %. Nothing is sent while the grid has no size (hidden).
  - `unwindowGrid` removes the listeners and observers. One registration per grid element, whatever the calls.
- `[JSInvokable] public async Task NearAsync(int first, int last, double perItem)`: clamps the range to the blocks there
  are, ignores a per-item height that is not a positive finite number, runs `Prepare` for the newly near blocks' items
  (a newer call supersedes an older one that still prepares: only the newest range is applied), then renders.
- `OnAfterRenderAsync`: at the first render `windowGrid`; after a render in which the blocks, the range or the per-item
  height changed, `windowGridRendered`. `Dispose` (make the component `IAsyncDisposable` or fire and forget, as other
  components with a `DotNetObjectReference` in this project do: follow `DropArea`) calls `unwindowGrid` and disposes
  the reference; a `JSDisconnectedException` is swallowed.
- When `Items` changes, the range is clamped to the new blocks; nothing else is reset.
- `ScrollToAsync(item)` in windowed mode: when the item's block is not near, the range becomes that block and its two
  neighbours and the grid renders first; then `scrollToTileAt(grid, index)` scrolls the tile with that `data-i` to the
  centre. Not windowed: unchanged.
- The selection is untouched by all of this: `Selection.SetItems(Items)` still gets every item, so Ctrl+A, "Select all
  N", ranges and the viewer work on items that are not drawn. The handler cache keeps only handlers of items that are
  drawn or selected (prune it when it holds more than 4 × the drawn tiles).
- The static prerender draws the start state (two blocks, placeholders).
- The existing `.sgrid-group { display: contents; }` and heading rules stay; add the block rules beside them with a
  comment that says why far blocks take a whole row and why near blocks have no box.

Tests (bunit, `JSInterop.Mode = Loose`, calling `NearAsync` on the instance through `cut.InvokeAsync`):

- not windowed: markup is unchanged for the existing cases (the existing tests) and has no `.sgrid-block`;
- windowed, 500 items: 5 blocks, the first two hold 240 tiles, the others are far with `height:1440px` and
  `600px` (120 and 20 items × 12);
- `NearAsync(2, 3, 20)` draws blocks 2 and 3 only, the far ones have `count × 20` px; an out-of-range call is clamped;
  NaN, 0 and a negative per-item height keep the old one;
- tiles carry `data-i`, `aria-setsize`, `aria-posinset`; a far block is `aria-hidden`;
- Ctrl+A selects all 500 although 240 are drawn; a Shift range from a drawn tile to one drawn after `NearAsync` spans the
  blocks between;
- a shorter list clamps the range and never throws;
- with `HeadingBefore`: a block never spans a heading, every heading is drawn also above far blocks, a group of 250 has
  three blocks;
- `Prepare` gets exactly the items of the newly near blocks, the tiles appear after it completes, a second `NearAsync`
  during a slow `Prepare` wins, a throwing `Prepare` still draws;
- `ScrollToAsync` of an item in a far block draws its block and calls `dnShell.scrollToTileAt` with its index
  (bunit's planned invocations);
- the first render calls `dnShell.windowGrid`, disposing calls `dnShell.unwindowGrid`;
- a click, a toggle and a selection change in windowed mode render the grid once each (the existing render-count tests'
  style).

### 5. The page

New in `DiffusionNexus.Studio.Electron`:

- `Services/Gallery/GalleryItem.cs`: `public sealed class GalleryItem : IViewerItem` over one `GalleryFile`. `Key` is the
  full path, `Title` the file name. `AspectRatio`: the size read by `DatasetPreviews.Dimensions(media)` once it was asked
  for (a picture: of the file; a video: of its preview picture when it has one, else 16:9; unknown: 1) — **never read
  inside a render**: `GalleryItem` has `bool SizeKnown` and `void ReadSize(DatasetPreviews previews)`, and `AspectRatio`
  answers 1 (16:9 for a video) until it was read. `Picture` as `DatasetPictureItem.Picture` (a video the window cannot
  play has no address). The thumb's address comes from `DatasetMediaKeys`.
- `Services/Gallery/GallerySession.cs` (scoped, registered beside `RecipesSession`): the layout (read once from the
  settings, saved on change through `SaveGalleryLayoutAsync`; a failed save keeps the choice for the session and the
  page says "The layout could not be saved: …"), the `SelectionModel<GalleryItem>`, and the items: one `GalleryItem`
  per path, **kept while its `GalleryFile` is equal** (so a refresh that found nothing new keeps every tile and the
  selection), replaced when the file changed, in the list's order. It subscribes to `IGalleryList.Changed` and raises its
  own `Changed`; it starts the first read (`StartAsync`, idempotent). `PrepareAsync(items)` reads the sizes of items
  whose size is not known, on the thread pool, at most 8 at a time. Disposed with the window.
- `Components/Pages/Gallery/GalleryPage.razor` (`@page "/gallery"`), replacing the mock:
  - Nothing is read in the static prerender (`RendererInfo.IsInteractive`), as the library pages.
  - Header (`SectionContent` of `MainLayout.HeaderSection`): `<span class="crumb"><b>Gallery</b></span>`, the count
    (`.ga-count`: "12,480 pictures · 310 videos", singular forms "1 picture", "1 video"; a kind with none is left out;
    nothing while unknown), the layout switch (`div.seg`, "Showcase" | "Grid", as the mock), and
    `<button type="button" class="ga-refresh">Refresh</button>` (off while a look runs). Numbers with the current
    culture's thousands separator, as `LibraryText.Number` does it.
  - Body, by state:
    - nothing known yet (no look has succeeded, and one runs or none has failed): `LibraryWaiting` with the text "Reading your
      gallery". A known state keeps its text and its controls while a further look runs (corrected in review round 2);
    - `NoFolders`: "No gallery folder is set." and `<a class="ga-settings" href="settings">Open Settings</a>` styled as the
      other "Open Settings" links or buttons of the app (search for "Open Settings" and use the same element and class);
    - `NoneReachable`: "None of your gallery folders is there right now." with the same link;
    - `Ready` with no file: "No pictures or videos in your gallery folders yet.";
    - else the notes, the bar and the grid.
  - Notes above the grid (each its own `p`): `Error` when there is one (`role="alert"`); "{n} of your gallery folders
    {is|are} not there right now: {paths, comma separated}" when some are missing but not all; and in SFW mode only,
    `.ga-sfw-note`: "Studio does not know yet which gallery pictures are NSFW, so SFW mode hides none of them here."
    The page re-renders on `IContentModeService.Changed`.
  - `<SelectionBar Selection="…">` with no tools.
  - `<SelectableGrid TItem="GalleryItem" Windowed="true" Layout=… Items=… Selection=… SelectionChanged="() => { }"
    Title="i => i.Title" AspectRatio="i => i.AspectRatio" Prepare="@(showcase ? Session.PrepareAsync : null)"
    OnOpen="i => _viewer.Open(i)">` with the tile `GalleryTile`.
  - The viewer: a `ViewerLink<GalleryItem>` as the mock page makes it, with an **empty** destination list (so the
    viewer shows no "Send To…") and no handlers for sending.
  - The page reads again on `WindowFocus.Returned` and on the Refresh button (`IGalleryList.RefreshAsync`), and renders
    on the session's `Changed` through `InvokeAsync`; events after `Dispose` do nothing (the `Post` helper of
    `LoraFoldersSection` is the pattern).
  - The grid is the scroller (`.gallery-page .sgrid { flex: 1; overflow: auto; }`, kept from the mock's CSS) and keeps
    its place per window with `dnShell.keepScroll(grid element, "gallery", layout name)` as Browse Civitai does for its list.
- `Components/Pages/Gallery/GalleryTile.razor`: `<DatasetThumb Media="Item.File.Media" />` and the file name
  (`span.ga-name`, shown on hover as the mock's `.gname`). It renders only when it gets another item instance
  (`ShouldRender` with a reference compare, as `LoraTile`).
- CSS in `app.css`: rename the block "Mock Gallery (slice 4)" to "Gallery (#74)", keep `.gallery-page` and its grid
  rule, drop `.gthumb`, `.fav-badge` and what only the mock used; add `.ga-*` rules;
  `.gallery-page .sgrid-grid { grid-template-columns: repeat(auto-fill, minmax(180px, 1fr)); }`; the thumb fills its
  tile in both layouts (in Showcase the picture is not cropped: `object-fit: cover` on a tile that has the picture's own
  proportions).
- Remove `Components/Mockups/GalleryPage.razor`, `Mockups/MockGalleryStore.cs` and its registration in
  `MockupServiceCollectionExtensions`; tests that used the mock gallery as their sample (`GalleryPageTests` of the
  mockups, parts of `MockPagesTests`, `DependencyInjectionTests`, any grid or viewer test) are rewritten on a small
  sample item of the test project or removed when the real page's tests cover the same thing. `ImageEditorPage` (mock)
  stays as it is; if it names the mock store, give it what it needs without the store.
- `NavItems`: unchanged.

Tests in `tests/DiffusionNexus.Studio.Electron.Tests/Components/Gallery/GalleryPageTests.cs` (bunit, a fake `IGalleryList`
or the real one over temp folders, the real `DatasetMediaKeys` and a `DatasetPreviews` on a temp folder, a fake settings
store): each state's text; the count line's forms; notes for a missing folder and for an error; the SFW note only in SFW
mode and following a switch; the layout switch saves and survives a new page; a failed save says so; Refresh calls the
list and is off meanwhile; a refresh without changes keeps the tile instances and the selection; a new file appears
first; a deleted file leaves the grid and the selection; the grid is windowed (`.sgrid-block`); a double-click opens the
viewer with the file's address; a video's tile says "▶ video"; nothing is read in a static prerender; no "Send To…" in
the viewer. `GallerySessionTests` for the item reuse and `PrepareAsync`.

### 6. A check in a real browser, without a window

The windowing's JavaScript is not covered by bunit. Check it headless (no Electron window, nothing on screen):

1. Make a scratch folder **outside the repo** (under `%TEMP%`), with a data folder and a gallery of **6,000 small PNG
   files** (e.g. 64 × 64 to 256 × 128, mixed proportions, a few colours; Python with PIL is on this PC) in about 40
   nested folders, creation times spread out, plus two `.mp4` names (empty files are fine).
2. Write `settings.json` into the scratch data folder with `"galleryFolders": [{ "path": "…", "enabled": true }]` (look at
   `JsonStudioSettingsStore` for the exact shape) and `"contentMode": "sfw"`.
3. Copy `src/DiffusionNexus.Studio.Electron/bin/Debug/net10.0/win-x64` **without its `.electron` folder** to
   `<scratch>\rel\resources\bin`, set `DIFFUSIONNEXUS_STUDIO_DATA` to the scratch data folder **for that process only**,
   and start `DiffusionNexus.Studio.Electron.exe` there; it finds no Electron and serves on the port its log names
   ("Now listening on"). Never start it without that variable: it would read the owner's real profile.
4. Drive it with `playwright-core` (install it with npm **in the scratch folder**, never in the repo) and the headless
   Chromium at `%LocalAppData%\ms-playwright\chromium_headless_shell-1234` (pass its `executablePath`), viewport
   1600 × 1000. Open `/gallery` and assert, in both layouts:
   - the header says "6,000 pictures · 2 videos";
   - at the top, in the middle (`scrollTop = scrollHeight / 2`) and at the very end, after things settle: tiles are on
     screen (no empty viewport), the number of `.sgrid-tile` elements is below 1,300, and at the end the last file's
     tile is there;
   - scrolling from top to end in 40 steps never throws in the console and ends with the scroll bar at its end;
   - Ctrl+A makes the bar say "6,000 selected";
   - a double-click on a tile opens the viewer; Esc closes it;
   - thumbs load (`img.naturalWidth > 0` for visible tiles).
   Save one screenshot per layout into the scratch folder.
5. Stop the process **by its process id** (never by name: the owner's own Studio may be running), and report the
   numbers. A failure here is a bug to fix in task 4 or 5.

### 7. Documents

- `CLAUDE.md`: under "The shell" → Selection: the windowed mode in four or five lines (what a block is, that C# draws
  and JavaScript measures, that the selection holds all items, `Prepare`); a new section "## Gallery" after "Datasets":
  the one list and when it reads, a file once, links, the reused dataset media parts and why, the session's item reuse,
  SFW until #75, what is not there yet; in "Mockups": the Gallery is real. Keep the file's style.
- The design document: "As built" under "#74" for what differs from this plan; change decision 3 to what was built
  (the dataset parts are reused as they are).

## What "done" means

All tasks done, committed and pushed; build with 0 warnings; all tests green; script tests and the licence gate green;
the headless check's numbers in the report.
