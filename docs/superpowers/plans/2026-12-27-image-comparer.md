# Image Comparer Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: `superpowers:executing-plans`, inline (the owner's rule for an Opus session). The review at the end goes
> to a fresh Opus subagent at high effort that gets this plan and the diff. Steps use checkbox (`- [ ]`) syntax.

**Goal:** `/image-comparer` becomes real: Studio finds Before/After pairs by file name in datasets, folders and sent or dropped pictures, and the user
steps through them.

**Architecture:** The matching rules and the reading of a folder are pure C# in Core. One scoped `ComparerSession` per window holds sources, pairs, the pair
on screen and the SFW verdicts, and publishes one immutable `ComparerState`. `CompareStage` draws two pictures and knows nothing else; `shell.js` does the
mouse work without a round trip per move.

**Tech Stack:** .NET 10, Blazor Server in Electron.NET, xUnit, bunit 2.15.2, FluentAssertions 7.2.2. No new package.

**Spec:** `docs/superpowers/specs/2026-12-27-image-comparer-design.md`. The approved look: `.superpowers/brainstorm/image-comparer/` (not in git).
**Issue:** #113. **Branch:** `feature/image-comparer`. One PR into `main`; nobody merges it without the owner's word.

## Global Constraints

- No file is changed, moved or deleted. Only the setting `comparerView` is saved.
- Header fits 1,000 px with the sidebar open; the page works at 1,000 × 650.
- One search box (`PageSearch`), one content mode (`ContentRules`), one JavaScript file (`wwwroot/shell.js`).
- What is hidden, blurred or left out is counted on the page. In SFW mode nothing hidden is named.
- Log through `ILogger<T>` with `LoggerNotes`: message = fixed words and numbers, names and paths in the detail.
- `dotnet build DiffusionNexus.Studio.slnx` with 0 warnings and green tests before every commit. Stage files by name. Commit and push after each task,
  with `gh auth switch --user Into-The-Latent` in the same command as the push.
- No test depends on the PC's speed (`Wait.Until`, `WaitForAssertion`), none touches the owner's data.

## Review Focus

1. The file on screen is replaced under its name (an upscale runs again): after the focus comes back the new picture is shown in the same pair, and one that
   was unblurred is blurred again. (Task 2)
2. SFW mode is switched on while an NSFW dataset version is open: nothing of it is drawn or named, and the way back shows the same pair. (Task 2)
3. A folder's drive is gone at a reread: the pairs stay, the page says so, and the next reread that works clears it. (Task 2)
4. A second choice while the first is still being read: the last choice wins, whatever ends first. (Task 2)
5. Both sides reach the same file (a dataset version and "Folder…" on that same folder): no picture is its own partner. (Task 1)

## Files

| File | Responsibility |
|---|---|
| `src/…Core/Comparing/PicturePairs.cs` (new) | The matching rules |
| `src/…Core/Comparing/ComparerFolder.cs` (new) | Pictures of a folder or of a list of paths |
| `src/…Core/Comparing/CompareLayout.cs` (new) | `enum CompareLayout { Slider, SideBySide }`, `enum CompareFit { Fit, Fill, One }` |
| `src/…Core/Settings/StudioSettings.cs`, `JsonStudioSettingsStore.cs` | `ComparerView`, key `comparerView` |
| `src/…Electron/Services/Gallery/GalleryKnowledgeReader.cs` (new) | Asking the library what is NSFW, taken out of `GallerySession` so that both use it |
| `src/…Electron/Services/Comparing/ComparerState.cs`, `ComparerSession.cs`, `ComparerJudge.cs`, `ComparerWords.cs` (new) | State, session, SFW verdict of a file, the page's sentences |
| `src/…Electron/Components/Comparing/CompareStage.razor` (new) | Two pictures, labels, slider, fit, zoom |
| `src/…Electron/Components/Pages/ImageComparer/` (new): `ImageComparerPage`, `ComparerSourcePicker`, `ComparerStrip`, `ComparerRow` | The page |
| `src/…Electron/wwwroot/shell.js`, `app.css` | `compareStage`, `compareRow`, a drop area in two halves; `.cmp-*` |
| `src/…Electron/Components/Shared/DropArea.razor` | Optional second half |
| `GalleryPage.razor`, `ImagesStep.razor`, `VersionView.razor`, `Destination.cs` | Sending |

---

### Task 1: Matching and reading (Core)

**Files:** Create `src/DiffusionNexus.Studio.Core/Comparing/PicturePairs.cs`, `ComparerFolder.cs`. Test `tests/DiffusionNexus.Studio.Core.Tests/Comparing/PicturePairsTests.cs`,
`ComparerFolderTests.cs`.

**Interfaces (produces):**
```csharp
public sealed record PicturePair(DatasetMedia Before, DatasetMedia After);
public sealed record PairResult(IReadOnlyList<PicturePair> Pairs, IReadOnlyList<DatasetMedia> UnpairedBefore, IReadOnlyList<DatasetMedia> UnpairedAfter);
public static class PicturePairs
{
    public static PairResult Between(IReadOnlyList<DatasetMedia> before, IReadOnlyList<DatasetMedia> after); // two sources
    public static PairResult Within(IReadOnlyList<DatasetMedia> pictures);                                   // one source; both unpaired lists are the same instance
    public static PicturePair OfTwo(DatasetMedia first, DatasetMedia second);                                // rule 6
}
public sealed record ComparerRead(IReadOnlyList<DatasetMedia> Pictures, int Videos);
public static class ComparerFolder
{
    public static ComparerRead Read(string folder);                          // throws the folder's IOException / UnauthorizedAccessException
    public static ComparerRead ReadPaths(IReadOnlyList<string> paths);       // files, and the files directly in folders; what is gone or no picture is left out
}
```

**Decisions**
- Ending: `[ _-](upscaled?|edit(ed)?)([ _-]?[0-9]+)?\z`, case ignored, culture-invariant, taken off again and again; an empty rest ends it.
- `Between`: first each After picture (same name, else its nearest original in Before), then each Before picture that is in no pair yet (its nearest original in After).
  Order: by After's name, then Before's, `OrdinalIgnoreCase`.
- Two files are one when their paths are equal without regard to case. A picture is never its own partner.
- Among several of one name: the same extension, else the first by name.
- `OfTwo`: the one whose nearest original is the other is After; else the older `LastWriteUtc` is Before; at the same time the first given.
- A file counts as a picture by `DatasetFiles.IsImage`, without `IsThumbnail` and `IsMacExtra`. Pictures are ordered by name, those of one name by path.

- [ ] **Step 1: tests.** `PicturePairsTests` works on names (`Media("x.png")`) and compares `"before>after"` texts:

| Test | Before | After | Pairs | Unpaired |
|---|---|---|---|---|
| same name, case, extension | `A.png b.jpg` | `a.PNG b.webp c.png` | `A.png>a.PNG b.jpg>b.webp` | After `c.png` |
| result endings (theory) | `x.png` | each of `x_upscaled x-upscale2 x_edited_001 x edited x_edit x_Upscaled_3` + `.png` | one pair | none |
| no result (theory) | `x.png` | each of `x_2 x (3) x_final xupscaled x_upscaledfoo` + `.png` | none | both |
| other direction | `x_upscaled.png` | `x.png` | `x_upscaled.png>x.png` | none |
| chain, nearest first | `x.png x_edited_001.png` | `x_edited_001_upscaled.png` | `x_edited_001.png>x_edited_001_upscaled.png` | Before `x.png` |
| chain, middle missing | `x.png` | `x_edited_001_upscaled.png` | one pair | none |
| several results | `x.png` | `x_edited_001.png x_edited_002.png` | two pairs | none |
| same extension first | `x.jpg x.png` | `x.png` | `x.png>x.png` | Before `x.jpg` |

  `Within`: `castle castle_upscaled forest harbour harbour_edited_001 harbour_edited_001_upscaled` gives three pairs and `forest` once in the shared unpaired list;
  `x.png x.jpg` gives none. `Between` with the same path on both sides gives no pair of a file with itself, and still finds `castle>castle_upscaled`. `OfTwo`: result given
  first or second; two strangers by time; same time keeps the order. 2,000 against 2,000 names gives 2,000 pairs (correctness, no time limit).
  `ComparerFolderTests` on a temp folder: pictures by name, videos counted, no sub-folder, no `x_thumb.webp`, no `._x.png`; `ReadPaths` with files, a folder and a path that is
  gone; a missing folder throws `DirectoryNotFoundException`; nothing is written (the folder's entries are the same afterwards).
- [ ] **Step 2:** `dotnet test tests/DiffusionNexus.Studio.Core.Tests --filter "FullyQualifiedName~Comparing"` fails to compile.
- [ ] **Step 3:** implement; dictionaries by base name, so the work grows with the number of files and not with its square.
- [ ] **Step 4:** the same command passes.
- [ ] **Step 5:** commit `feat: #113: pairs by file name, and reading a folder for them`.

### Task 2: The session

**Files:** Create `GalleryKnowledgeReader.cs`, `Services/Comparing/*`, `Core/Comparing/CompareLayout.cs`. Modify `GallerySession.cs` (`KnowledgeWithoutAnAnswer`, `AnswerAsync` move into the
reader), `StudioSettings.cs`, `JsonStudioSettingsStore.cs`, `HostServiceCollectionExtensions.cs` (`AddScoped<ComparerSession>()`), the three stand-ins of `IStudioSettingsStore` in the tests. Test
`tests/…Electron.Tests/Services/Comparing/ComparerSessionTests.cs` (sources, pairs), `ComparerSessionSfwTests.cs`, `ComparerWordsTests.cs`, `JsonStudioSettingsStoreTests.cs`.

**Interfaces (produces):**
```csharp
internal static class GalleryKnowledgeReader
{
    internal static GalleryKnowledgeState WithoutAnAnswer(IStudioDatabase database);
    internal static Task<(GalleryKnowledgeState State, GalleryKnowledge? Known)> AskAsync(
        IGalleryMarks marks, IStudioDatabase database, Action onRead, Func<TimeSpan, CancellationToken, Task> wait, CancellationToken ct);
}
public enum ComparerSide { Before, After }
public enum CompareStep { Previous, Next, First, Last }
public abstract record ComparerSource;
public sealed record DatasetSource(string Dataset, int Version) : ComparerSource;
public sealed record FolderSource(string Folder) : ComparerSource;
public sealed record PicturesSource(IReadOnlyList<string> Paths) : ComparerSource;    // sent or dropped
public sealed record ComparerPicture(DatasetMedia Media, string Place, bool IsBlurred, bool IsUnpaired);
public sealed record ComparerPair(ComparerPicture Before, ComparerPicture After, bool IsByHand) { public bool IsBlurred { get; } }
public sealed record ComparerState(…);      // the fields below
public sealed class ComparerSession : IDisposable
{
    ComparerState State { get; }  event Action? Changed;                   // any thread
    CompareLayout Layout { get; } Task SetLayoutAsync(CompareLayout layout); CompareFit Fit { get; set; }
    Task ShowAsync(); void Hide();                                          // the page is there / gone
    Task ChooseDatasetAsync(ComparerSide side, string dataset, int? version = null);
    Task ChooseFolderAsync(ComparerSide side, string folder);
    Task DropAsync(ComparerSide side, IReadOnlyList<string> paths);
    Task RefreshAsync(); void Clear(); void Swap();
    void Step(CompareStep step); void Open(ComparerPair pair); void Pick(ComparerSide side, ComparerPicture picture); void AddPair();
    void ShowAllPictures(bool all); void SearchFor(string text); void Unblur(); void UnblurAll();
}
```
`ComparerState`: `Mode`, `Before`, `After` (sources), `Pairs` (what the mode shows), `Listed` (what the search leaves of them), `BeforePictures`, `AfterPictures` (rows of "All pictures": unpaired
first, searched), `Unpaired`, `Pictures` (of both sides, each once), `Videos`, `HiddenPairs`, `HiddenPictures`, `BlurredPairs`, `BlurredPictures`, `NotAnswered`, `Knowledge`, `ShownBefore`, `ShownAfter`,
`Index` (in `Listed`, -1 for none), `IsPair` (what is shown is one of `Pairs`), `ShowsAll`, `Search`, `IsReading`, `Notice`, `Problem`; `IsEmpty` = no source.

**Decisions**
- **Threads:** commands come on the window's thread; files are read with `Task.Run`; the state is made under one lock and replaced as one value. The getter makes it anew when the content mode
  is another one than the state's, as `GallerySession.View` does, so no render ever draws the old mode's list.
- **A choice** takes a number; whatever comes back for an older number is dropped. `IsReading` is true meanwhile, and what was open stays.
- **First choice** (both sides empty): dataset → After = newest version the mode shows, Before = its `MadeFrom` if shown, else the next lower shown one; one version or a folder → both sides.
  A dataset chosen on one side without a version → its newest shown one.
- **Nothing in it:** `Notice` "No pictures in this folder." / "No pictures in this version." / "No pictures in what was dropped."; nothing else changes. Not readable: `Notice` "This folder cannot be read." and a warning.
  A notice goes with the next command.
- **What stays on screen** after another source: the pair with both paths; else the pair with the path that stayed and the other side's old base name; else the path that stayed; else After's base name; else
  Before's; else the first. `RefreshAsync` uses the same rule, and the nearest place in the list when the pair is gone.
- **No pairs at all:** `ShowsAll` turns on by itself; on the stage are the picture that stayed, else the first of each side (one source: the first two). A pair that appears turns it off again unless the user turned
  it on himself.
- **By hand:** `Pick` sets one side and leaves the other; `AddPair` keeps it in place of the automatic pairs of that After picture, until a source changes (a reread is no change). `Swap` turns kept pairs too.
- **One picture on both sides together** (two sources of one picture each, or one sent source of exactly two): always a pair.
- **SFW verdict of a file** (`ComparerJudge`, pure): below the folder of a dataset version marked NSFW, or of a dataset that counts as NSFW and has no readable version → NSFW. Directly in a safe version's
  folder → safe. Else `GalleryNsfwRules.Judge` with the library's knowledge; not known → not answered.
- **A pair is judged as one:** NSFW when one is; not answered when one is; blurred when one is unchecked and not unblurred. A picture alone (rows) is hidden when it is NSFW itself or every pair it is in is; the same for
  not answered and blurred. In NSFW mode nothing of this applies.
- **Unblurred** is a set of `DatasetMedia` (value equality of path, size and time): a changed file is blurred again. Lives as long as the session.
- **The library** is asked while the page is there and some picture needs it, in either mode, so a switch needs no wait. `Hide` lets go of the events and forgets the knowledge: a mark made meanwhile in the Gallery must count
  at once after the way back.
- **The focus / the way back:** `RefreshAsync` refreshes the dataset list, then both sources. A source that cannot be read keeps its pictures and sets `Problem` ("A folder cannot be read right now: its pictures are those of the last look."); one that can clears it.
- **The setting** is read once, at the first `ShowAsync`; a failed save keeps the choice and sets `Problem`.
- **Log:** Info "Comparer: 48 pairs, 2 unpaired" for a choice and for a reread that found something else; the sources in the detail. Warning for what cannot be read, not again for the same at the next reread.
- **`Place`:** "Portraits V2" for a file in a dataset version, else the name of its folder.
- `ComparerWords`: `CountText` ("48 pairs", "1 pair", "No pairs"), `HiddenText` ("5 pairs and 2 pictures hidden by SFW mode"), `BlurredText` ("3 pairs are blurred: nobody has checked them for NSFW yet."), `VideosText` ("2 videos left out"),
  `NotAnsweredText`, `PositionText` ("Pair 12 of 48", "Chosen by hand", "No pair").

- [ ] **Step 1: settings test and code.** `ComparerView_round_trips`, `_missing_loads_slider`, `_unusable_loads_slider`, as the three of `GalleryLayout`. Run the Core tests of the settings: red, then green.
- [ ] **Step 2: move the asking** out of `GallerySession` into `GalleryKnowledgeReader`; `GallerySessionTests` pass unchanged.
- [ ] **Step 3: tests of sources and pairs** on `DatasetFixture` folders and real `DatasetList`: first dataset choice gives V1>V2 and the first pair; `MadeFrom` beats the version before; one version → both sides; a folder → both sides; choosing a side alone;
  V2 → V3 stays on `img_012`; empty folder → notice, state otherwise the same; Clear; Swap swaps sources, pairs and kept pairs; Step, First, Last stop at the ends; by hand, added, gone after a source change, still there after a reread;
  no pairs → `ShowsAll` with the first two; dropping two files → a pair whatever their names; dropping on one side of a filled one; videos counted once when both sides are one place; search narrows `Listed` and keeps the pair on screen; `Next` from a pair that the
  search hides goes to the next listed one; reread finds a new upscale and stays; **Review Focus 1, 3, 4** (4 with a gate in an injected `Func<ComparerSource, …>` reader).
- [ ] **Step 4: tests of SFW:** NSFW version hides its pairs and counts them, **Review Focus 2**; hidden versions are never the first choice; folder of an NSFW version chosen as "Folder…" is hidden; a mark, a rating, an unchecked file in a plain folder; one unchecked in a pair
  blurs both; `Unblur`, `UnblurAll`; library opening → not answered, then known; a mark made while the page was away counts at once; NSFW mode hides and blurs nothing.
- [ ] **Step 5: implement** until `dotnet test tests/…Electron.Tests --no-build --filter "FullyQualifiedName~Comparing|FullyQualifiedName~GallerySession|FullyQualifiedName~DependencyInjection"` passes.
- [ ] **Step 6:** commit `feat: #113: the comparer's session: sources, pairs, SFW mode`.

### Task 3: Sending a picture finds its partner

**Files:** Modify `ComparerSession.cs`. Test `ComparerSessionSendTests.cs`.

**Interfaces (produces):** `public sealed record SentPicture(DatasetMedia Media, bool IsUnblurred);`
`Task SendAsync(IReadOnlyList<SentPicture> pictures, int videos)`.

**Decisions**
- Several pictures → one `PicturesSource` on both sides. Dropping files on an empty comparer goes the same way.
- One picture, and the comparer holds one side with one sent picture only → it becomes the empty side.
- Else one picture from a dataset version: its `MadeFrom`, then the next lower, then the next higher version, only those the mode shows; the first in which `PicturePairs.Between` finds a pair with it wins. Both versions become the sources, the earlier (or
  made-from) one Before, and that pair is on screen, so the user can go on from there.
- Else its own folder: `Within(folder)`, and those pairs that hold it. Found → `PicturesSource` of the pictures in these pairs; on screen is the pair in which it is After, else the first.
- Else Before = it alone, After empty, `ShowsAll`.
- `IsUnblurred` goes into the session's unblurred set: what the user chose to see in the Gallery is not blurred again.

- [ ] **Step 1: tests:** each line above; a partner only in a hidden version is not found in SFW mode; a video alone changes nothing and says "The comparer takes pictures only."; videos beside pictures are counted; what was open is replaced.
- [ ] **Step 2–4:** red, implement, green (`--filter "FullyQualifiedName~Comparing"`).
- [ ] **Step 5:** commit `feat: #113: one sent picture finds its partner`.

### Task 4: The stage

**Files:** Create `Components/Comparing/CompareStage.razor`. Modify `wwwroot/shell.js`, `wwwroot/app.css`. Test `tests/…/Components/Comparing/CompareStageTests.cs`.

**Interfaces (produces):**
```csharp
public sealed record StagePicture(string Url, string Name, string Place, (int Width, int Height)? Size);
// Parameters: StagePicture? Before, After; CompareLayout Layout; CompareFit Fit; EventCallback<CompareFit> FitChanged; bool IsBlurred; EventCallback OnUnblur;
// EventCallback<string> OnKey ("ArrowLeft", "ArrowRight", "Home", "End", "x"); IReadOnlyList<string> Ahead; string? KeepAs; RenderFragment? ChildContent (on the stage without a pair), Start, End (in the tools row)
```
`shell.js`: `compareStage(root, dotNetRef)`, `uncompareStage(root)`, `compareReset(root)`.

**Decisions**
- **A pair is a layer,** `@key`ed by both addresses. A new one is drawn invisible beside the old; when both pictures have loaded or failed (`@onload`, `@onerror`) it takes the old one's place, labels included. `decoding="sync"`, so there is no empty frame.
- **C# draws the markup and its `data-*`, the script draws the place.** A `MutationObserver` places everything in the same task as the markup, before it is painted. The script writes `style` only where C# writes none, and the zoom number into `.cmp-zoom`, which C# leaves empty.
- The frame is the picture with more pixels (equal: After). The other one fills it exactly when the proportions differ by at most 1 %, else it lies whole and centred in it. C# uses the same rule on `Size` for the line "Different proportions: the smaller picture is centred in the larger one."
- Zoom limits: a tenth of Fit; ten times own pixels, or the start size when that is more.
- Zoom, place and slider live in the script under `KeepAs`, so they stay for the next pair and for the way back to the page. Reset: Fit, no zoom, slider in the middle.
- The keys are heard on the document while the stage is there, but only when the focus is on the body or in the page's own area (`.cmp-page`), never in an input or a select. A click with the mouse on a button there takes no focus, and a select that was opened with the mouse gives it back,
  so ← → go on stepping pairs. A button that was reached with Tab keeps Space and Enter.
- Holding Space shows, in full, the picture of which less is visible; letting go, or the window losing the focus, ends it. Only in Slider.
- Blurred: both pictures with `.cmp-blur`, no zoom, no pan, no Space, a cover with `ViewerWords.WhyBlurred` and "Show". Never draggable.
- One picture alone: it stands on its side as in side by side, and `ChildContent` in the other half.

- [ ] **Step 1: tests:** both names and places; sizes when known; a new pair waits until both loaded, then replaces; one that fails says `ViewerWords.CannotBeShown` in its half and does not block; a pair that is asked for while another waits replaces that one; different proportions line at 1.02 and not at 1.005;
  blurred: cover, button, no neighbour loaded ahead; the three fits; Reset calls the script and goes back to Fit; the script's key reaches `OnKey`; nothing in the static prerender; disposed → `uncompareStage`.
- [ ] **Step 2–4:** red, implement, green (`--filter "FullyQualifiedName~CompareStage"`).
- [ ] **Step 5:** commit `feat: #113: the stage: two pictures over each other`.

### Task 5: The page

**Files:** Create `Components/Pages/ImageComparer/ImageComparerPage.razor`, `ComparerSourcePicker.razor`, `ComparerStrip.razor`, `ComparerRow.razor`. Delete `Components/Mockups/ImageComparerPage.razor`. Modify `DropArea.razor`, `shell.js`, `app.css`,
`SearchIndex.cs` (`SearchKind.Comparer`: heading and noun "pairs", placeholder "Search these pictures…"), `SearchNote.razor` (optional `Noun`), `MockPagesTests.cs` (placeholder example: `WorkflowsPage`, "Workflows"; `/image-comparer` joins the real modules' routes). Test
`tests/…/Components/ImageComparer/ImageComparerPageTests.cs`, `ComparerRowTests.cs`, `DropAreaTests.cs`.

**Decisions**
- Layout, texts and colours as in the sample. Header: one stable fragment with crumb, `Slider | Side by side`, count (`gives-way`).
- `ComparerSourcePicker` (one per side): a select of the datasets the mode shows, a select of the versions ("V2 · 50 pictures", highest first), "Folder…". A folder or sent pictures stand as the selected first entry ("Folder: Tests", "3 pictures"). Hidden ones are one disabled entry "2 hidden by SFW mode"; a hidden source is
  "Hidden by SFW mode". Both selects use `@bind:get` / `@bind:set`, so a refused choice jumps back.
- `ComparerRow<TItem>`: tiles of a fixed pitch at `left: index × pitch` in a box of `count × pitch`; C# draws those within one view's width of the view, `shell.js` (`compareRow`) reports place and width only when others are needed, turns the wheel sideways and scrolls the current tile into view. Before the first report: 30 tiles around the current one.
  Pitches: pair 137 px, picture 108 px, the same numbers in `app.css`.
- `DropArea` gets `RightText` and `OnRightPaths`: with them the area has two halves, `drag-left` / `drag-right` say which one, and `Dropped(paths, last, right = false)`. The page's whole area is one; empty comparer: one half ("Drop to compare"), filled: "Use as Before" / "Use as After".
- The search note stands above the strip. In "All pictures" its noun is "pictures".
- Sizes are read off the window's thread (`DatasetPreviews.ReadDimensions`) for the pair on screen.
- The page asks for `ShowAsync` when it is interactive, `Hide` on dispose, `RefreshAsync` on `WindowFocus.Returned`.

- [ ] **Step 1: tests:** empty page (its sentence, "Choose a folder…", no tools, no strip); choosing in the select shows pairs, header count = strip = position; keys ← → through `OnKey`; Folder… with an empty folder says so and the page stays; Clear; Swap; All pictures with unpaired first and both rows; Add as pair; the search narrows and says so; notes for videos,
  hidden, blurred with "Show them"; SFW mode names no hidden dataset or version; layout choice is saved; a disposed page lets go (`Mode.Listeners` as before); `ComparerRow` with 2,000 items draws fewer than 100 tiles and after `Near` those around the new place; `DropArea` halves.
- [ ] **Step 2–4:** red, implement, green (`--filter "FullyQualifiedName~ImageComparer|FullyQualifiedName~DropArea|FullyQualifiedName~MockPages|FullyQualifiedName~Search"`).
- [ ] **Step 5:** commit `feat: #113: the Image Comparer page`.

### Task 6: "Send To…" in the Gallery, the datasets and the viewer

**Files:** Modify `Destination.cs` (`Comparer` minimum 1; `ToComparer = [Comparer]`), `GallerySession.cs` (`internal bool IsUnblurred(GalleryItem item)`), `GalleryPage.razor`, `ImagesStep.razor`, `VersionView.razor`. Test `SelectionBarTests.cs`, `GalleryPageTests.Comparer.cs`, `DatasetPageTests.cs`.

**Decisions**
- Bars: `DestinationMenu Label="Send To…"` after the module's own tools; off with "The Image Comparer takes pictures only." when only videos are selected. Viewer: the Gallery's destinations are `[Dataset, Comparer]`, the datasets' `[Comparer]`. A video sent from the viewer changes nothing in the comparer; the page says "The comparer takes pictures only.".
- Sending starts `SendAsync` and goes to `image-comparer`. From an undocked viewer the main window comes to the front.

- [ ] **Step 1: tests:** menu fits one picture; Gallery bar sends the selected pictures in order and the videos' number, and navigates; an unblurred one arrives unblurred; viewer in both; datasets' bar.
- [ ] **Step 2–4:** red, implement, green (`--filter "FullyQualifiedName~Grid|FullyQualifiedName~GalleryPage|FullyQualifiedName~DatasetPage"`).
- [ ] **Step 5:** commit `feat: #113: send pictures to the comparer`.

### Task 7: Check it for real, write it down, open the PR

- [ ] **Step 1:** headless Edge against `dotnet run` outside Electron, or the running app, with a data folder of its own and copied pictures, at 1,000 × 650 and 1,400 × 860: an upscale lies exactly over its original in Fit, Fill, 1:1 and zoomed (same rectangle of both `img`); zoom at the pointer keeps the point under it; pan; slider; next pair keeps zoom and place; no empty frame on a step;
  ← → after a click on a tile, a button and a select; Space; blur has no sharp frame; strip with 2,000 pairs steps and scrolls; nothing overlaps.
- [ ] **Step 2:** once in the real app on the BenQ with `DIFFUSIONNEXUS_STUDIO_DATA` set to a scratch folder: open, choose a dataset, step, Folder…, drop from Explorer, send from the Gallery.
- [ ] **Step 3:** `CLAUDE.md`: section "Image Comparer", the `shell.js` list, search kinds, `DropArea`; the design's "As built" with what differs and what was measured.
- [ ] **Step 4:** full build (0 warnings), all tests, script tests, licence gate. Commit, push, PR "Image Comparer: before and after, pair by pair (#113)" with "Closes #113.".
- [ ] **Step 5:** code review by a fresh Opus subagent at high effort with this plan and the diff; check each finding, fix the confirmed ones, all tests again, push, CI green.

## Out of scope

Videos, a difference picture, more than two pictures at once, saving, rating or deleting from this page, anything for the Image Editor, the panels of Batch Upscale and Workflows, keeping hand-made pairs or the last comparison between two starts.
