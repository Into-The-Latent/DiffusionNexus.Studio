# Gallery milestone: design

Date: 2026-12-22. Milestone "Gallery" (#73 to #84). Owner's order: "continue with the gallery next, come up with issues
yourself and work your way through, and check the old DiffusionNexus to see if you have all the features it had."

Every decision below that is not marked "owner" is Claude's call and can be overruled.

## Intent

Studio's Gallery is a sample page (60 made-up tiles). The old app's "Generation Gallery" is where the owner looks at what
he generated: about 30,000 pictures and 2,300 videos in about 660 folders. The milestone replaces the sample page with the
real thing and carries over what the old gallery could do, on Studio's shared parts (grid, selection, viewer, one search
box, one SFW/NSFW switch).

## Goals

- The Gallery shows the real files of the gallery folders and stays fast with tens of thousands of them.
- Every feature of the old gallery is either in an issue of this milestone or listed under "Left out" with its reason.
- Both apps keep working side by side on the same folders: files the old app writes beside the pictures
  (`.favorites.json`, `.thumbnails\`) keep their format.

## Non-goals

- The Image Editor (owner, 2026-12-12: nothing is built for it until he says so), the Comparer, Batch Upscale, Batch Crop,
  Captioning, Workflows and Training: their "Send to" entries come back when those pages are real.
- Generating pictures.

## Anti-goals

- A Gallery that shows an NSFW picture in SFW mode although Studio knows it is NSFW.
- A filter that hides pictures without the page saying so, with numbers (the old gallery's "Last 3 months" default).
- A second search box, a second NSFW switch, a second viewer, selection code of the page's own.
- A delete that cannot be undone, or a tile that vanishes while its file is still there.
- An app start, or a page, that waits for 30,000 files to be read.

## What the old app has, and where it goes

Read from the old app's code (`GenerationGalleryViewModel`, `GenerationGalleryView.axaml`, `ImageFavoritesService`,
`TagIndexService`, `ContentRatingPolicy`, `ImageViewerDialog`) on 2026-12-22, branch `develop`.

| Old app | Studio |
|---|---|
| Settings → "Generation Galleries": add, enable, browse, remove, "Folder not found on disk" | #73, plus a button that removes the entries whose folder no longer exists |
| Scan of all enabled folders, sub-folders, on a pool thread; images `.png .jpg .jpeg .webp .bmp .gif`, videos `.mp4 .mov .webm .avi .mkv .wmv .flv .m4v`; `.thumbnails` skipped; creation date | #74 (same lists: `DatasetFiles`) |
| First 50 tiles, +50 per scroll step, never dropped | #74: windowed grid, the scroll bar covers the whole list |
| Thumbnails decoded into memory at every start (LRU 1,000) | #74: files in Studio's cache, made once |
| Video thumbnails made with a downloaded FFmpeg into `<folder>\.thumbnails` | #74 reads them when they are there; Studio makes none (see "Left out") |
| Layout Showcase / Grid | #74 (remembered) |
| Viewer: previous / next, video playback, counter | #74 (Studio's one viewer, which has them) |
| "Refresh" | #74, and by itself when the window gets the focus back |
| Tagger rating → NSFW; manual SFW/NSFW override in the viewer; "Content Tags" in the viewer | #75 (imported from the old database) |
| Drawer "Show all / Hide NSFW / NSFW only" | not carried over: the app's one switch decides (owner, 2026-12-07) |
| "Hide NSFW" shows a picture nobody has rated plainly, and says nothing of it | #89: SFW mode blurs it, says why, and shows it on a click (owner, 2026-12-22) |
| Search by file name | #76: the app's one search box (owner, 2026-12-12) |
| Sort Name / Creation date; date ranges; group by Day / Week / Month / Year / Folder; Show All / Images / Videos; "Include sub-folders"; tile height slider | #76, each choice saved (the old app saved none) |
| Favourites: `.favorites.json` per folder, star on the tile and in the viewer, "Favorites Only", "Select All Favorites" | #77 |
| Generation data panel (PNG only) | #78 (PNG and JPEG, with the readers ported for Recipes) |
| "X" on a tile, "Delete Selected": `File.Delete`, errors swallowed | #79: Recycle Bin, failures named |
| "Open Folder"; Ctrl+C copies the files | #79 |
| "Add Selected To… → Dataset" | #80 |
| Drag out to other programs | #81 |
| "Build Tag Index" / "Cancel" / "Rebuild" (WD14 through ONNX) | #82: "Check my pictures" / "Stop" / "Check all pictures again" |
| Tag cloud filter, "Filtered by" strip | #83 |
| Selection: click, Ctrl, Shift, Ctrl+A, Esc, "Select All", "Clear Selection" | already Studio's shared grid and bar |
| Home / End / PgUp / PgDn scroll | the browser's own, in a windowed list whose scroll bar covers everything |

New in Studio, not in the old app: #84 masonry layout (agreed with the shell's first mockups); oldest-first and Z–A sorts;
marking a picture the tagger never saw; marking videos.

### Left out, with the reason

| Old app | Why not now |
|---|---|
| "Add Selected To… → Training Run" | Training is not built in Studio. |
| "Send Selected To…": Image Editor, Comparer, Batch Upscale, Batch Crop/Scale, Captioning, Workflows (Anime-To-Real, Image Edit, Batch Metadata Distiller) | None of those pages is real yet; the Image Editor is the owner's to design. The real Gallery has no "Send to" menu until the first of them exists. The sample page's hand-off to the Image Editor sample goes with the sample page. |
| Gallery folders added by themselves for an installation (`LinkOutputFolderAsync`) and for `<exe>\outputs` | The Installer Manager is a sample page, and Studio generates nothing yet. |
| Video preview pictures made with FFmpeg | A downloaded FFmpeg is LGPL or GPL software: an exception to the licence rule, which is the owner's decision. Studio shows the old app's preview picture when it is there, else the video's first frame drawn by the window, else the file type. **Since #93 Windows makes the missing ones**, without FFmpeg. |
| Settings export / import of the folders | Studio has no settings export. |

## Decisions

1. **The folders are the data; the list is in memory.** `IGalleryList` (singleton) reads the enabled folders on the
   thread pool and keeps the entries (path, size, dates, kind). No database table of gallery files: 32,000
   `FileSystemInfo` reads take about a second on a local disk, and a table would have to be kept in step with folders
   both apps and ComfyUI write to. Not chosen: an index in `studio.db` (faster first paint, but a second truth), and a
   `FileSystemWatcher` (unreliable on network folders; the old app has none either). The list reads again on Refresh, on
   the window's focus coming back and when the folder list changes.
2. **Windowing belongs to the shared grid** (`SelectableGrid`, its design said so in slice 4). The items are cut into
   blocks; only blocks near the viewport hold tiles, the others are a placeholder of the block's height, so the scroll
   bar covers the whole list. The selection model still holds every visible item, so "Select all N", ranges and Ctrl+A
   work on tiles that are not drawn. Not chosen: Blazor's `Virtualize` (one fixed item height and no flowing rows: it fits
   neither Showcase nor masonry), and the old app's "add 50 more" (a page that only grows).
3. **Previews as files**, made on first use, as for datasets, and by the datasets' own classes: a gallery file is handed on as
   a `DatasetMedia`, and `DatasetMediaKeys`, `DatasetPreviews`, `DatasetMediaEndpoint` and the component `DatasetThumb` are
   reused as they are. They only ever knew "a file"; their names say "Dataset" for history. Not chosen: the same three parts
   again for the Gallery (a copy to keep in step), and renaming them (its own change).
4. **NSFW for gallery files** (#75): the tagger's rating through the old `ContentRatingPolicy` ("general", "sensitive"
   safe; "questionable", "explicit" NSFW), the user's mark above it. **A file nobody rated is safe** (the content-mode
   design of 2026-12-07: "an unrated local or user item is safe"; the old gallery's "Hide NSFW must not hide unindexed
   files"), and the page says how many are unrated. Since #89 SFW mode shows such a file blurred, with a button that shows it
   (the owner's answer of 2026-12-22 to the question at the end); it still counts as safe.
5. **Tagger data lives in `studio.db`** (#75), keyed by path with the file's size and time, as the old index. It is
   brought over by the existing import ("Import again" adds what is new). The marks the user sets are their own table,
   so a rebuild of the tag data never loses them.
6. **Favourites stay in `.favorites.json`** (#77), the old app's file, with a contract test against a copy of the old
   class, as the datasets' ratings.
7. **Order of the issues:** the folders first (a new user needs a way to name one), then the page, then SFW mode (so the
   page is honest in SFW mode as early as possible), then the toolbar, then the rest by how often the old app's parts
   are used.

## Per issue

Each issue's plan is `docs/superpowers/plans/2026-12-22-…` or later; an "As built" section per issue is added here when
it is done.

### #73 Settings: the gallery folders

`GalleryFoldersSection` beside `LoraFoldersSection`, on the same `FolderList` rows without the downloads column.
`IStudioSettingsStore.EditGalleryFoldersAsync`, `GalleryFolderChanges`. "Remove the folders that no longer exist (N)…"
counts an entry only when its folder is not there **and the root of its path is** (`IFolderReachability.FindGoneAsync`):
a folder whose drive or share is away is "not reachable", never "gone".

As built (2026-12-22): as planned. The clean-up's step looks at the named folders again and waits for that look before it
saves, the one exception to "a save never waits for a look at the folders"; its dialog stays open meanwhile, so no other
change can be clicked. "Not there" is decided on the error Windows gives, not on `Directory.Exists`, so a folder that may not
be read is not gone. Known limits, which do count as gone: another volume under the same drive letter, and a folder below a
junction or mount point whose target is away. The import section no longer counts the gallery
folders; they have their own section now.

### #74 Gallery: your real pictures and videos

Parts: `GalleryFiles` (Core: reads folders into entries, each file once), `IGalleryList` (one list, states NotRead /
Ready / NoFolders / NoneReachable), the datasets' media parts (decision 3), `GalleryItem` (viewer interfaces),
`GallerySession` (scoped: layout, selection, place), `GalleryPage` (replaces `Mockups/GalleryPage.razor` and
`MockGalleryStore`), the grid's windowing, the setting `galleryLayout`.

As built (2026-12-22): as planned, with these additions.

- **The tiles in view stay where they are when a block above is swapped.** The plan's near blocks flow on from the block before
  them, so a block whose predecessor was no longer drawn started a new row, and every tile in view changed its column (seen in the
  headless browser: at each swap in Grid with 7 columns, at some in Showcase). A drawn block now says how many tiles its group has
  before it, and the style sheet puts its first tile into the right column; in Showcase the script measures each block's indent
  while the block before it is there. After a jump into the middle of Showcase nobody knows that indent: the block then goes on
  starting a row, so a row above a jump may be short.
- **`keepScroll` keeps a windowed grid's place by its first visible tile.** The far blocks' heights are estimates, so the same scroll
  offset is another picture the next time.
- **"Once" also holds for a gallery folder that is a link to another one**, and for links below them. Known limit: a link above a
  gallery folder is not resolved (.NET tells the final path of a link only, and a call into Windows for it is not worth this
  case), so `link\sub` and `real\sub` list a file twice. Folders that are hidden and system (a drive's Recycle Bin) are left out.
- **The page looks at the folders again when it is opened again**, because the focus may have come back on another page.
- **The viewer gets a picture's size before it shows it**, and that of its neighbours.
- A settings file that cannot be read is an error of the list, never "No gallery folder is set."
- The selection bar writes thousands with a separator ("6,002 selected"), in every module, as the page's header does.

Review round 1 (2026-12-22):

- `Prepare` got a token, cancelled when other blocks are wanted. A drag from top to end in 3 s, each header read slowed to 15 ms,
  6,000 pictures: 7,529 reads and 24.7 s of blank view before, 1,127 reads and 0.5 s after.
- The sizes are read in both layouts, so a switch to Showcase draws no squares first.
- A folder that cannot be read is said: a gallery folder as one that could not be read, one inside it in a count.
- One item per path while the file is listed; a changed file changes it in place (the plan said a new item, which threw the picture out
  of the viewer and the selection).
- One press of End reaches the end. In NSFW mode the viewer without a picture says "There is nothing to show any more."

Review round 2 (2026-12-22):

- The page waits only while nothing is known. Before, the known empty states left the page at every focus, and with them the button
  a click was on.
- The page's empty sentence, and the viewer's (for a picture that left and for an empty list, round 3), say when folders could not be
  read, instead of that there is nothing.
- `ViewerLink` takes `whyEmpty`: the Gallery's viewer never blames SFW mode until #75.
- A picture that is locked at its first read is asked again. Only by the Gallery, which reads off the window's thread: `Dimensions`,
  which the dataset viewer asks on every render, keeps to one try per file (round 3).
- Round 3: a look over other folders starts from "not read" when the list is empty, so the first folder is never read under "No gallery
  folder is set."

Measured headless in a debug build with 32,000 pictures in 682 folders on a local disk: the page shown after 1.3 s, a look 0.55 s,
a click or Ctrl+A 20 to 30 ms, a jump to the middle 0.1 s, 360 tiles in the DOM.

### #75 SFW mode: NSFW marks and content tags

Parts: `GalleryNsfwRules` (Core: the verdict), the tables `GalleryChecks`, `GalleryTags`, `GalleryCheckTags` and `GalleryMarks` behind
`IGalleryMarks` (Data), `LegacyGalleryReader` and a phase of the import, the verdict and the shown list in `GallerySession`, "Mark
as…" in the bar, `ContentPanel` in the viewer.

As built (2026-12-22): as planned, with these additions.

- **A fourth state of the library, "not read yet":** open, and the first answer is on its way. SFW mode waits as while it opens; NSFW
  mode says nothing, or its note would flash at every first visit.
- **An open library that cannot be read** is tried again three times, then SFW mode shows no picture and says "could not be read".
  Every Refresh and focus asks again.
- A picture that changed on the disk shows no tags: they are another picture's.
- Known limits: a mark of the old app that the user took back in Studio comes over again with "Import again" (Studio has no mark for
  it then), and a rating the old app made anew for a changed file does not (Studio has one for that path). Videos always
  count among the not checked ones until somebody marks them, because no tagger looks at them.

Review round 1 (2026-12-22):

- **The marks asked for in a window are an overlay in its session**, by path, laid over the library's answer. Before, the viewer set the
  mark on the item: nothing rebuilt the view until it was saved and read again (up to 8.7 s while an import held the write lock), and
  a read that had begun before the save put the old answer back. An entry goes when its save fails, or with a read that started
  after its save had ended; a click number keeps an older save from speaking for a newer click.
- The viewer asks for a mark instead of setting one, for the picture the click was made on.
- **The import lets a waiting mark go first** (`UserWrites`): before each batch it waits until no write of the user does, 5 s at most.
  Smaller batches alone did not help, because the next one takes the write lock at once and SQLite asks for it only every 150 ms.
  Measured headless in one hour, 30,600 ratings with 750,000 tags, ten marks set during the import:

  | Import | Slowest save of the ten | Whole import |
  |---|---|---|
  | 1,000 per batch, as before | 6.1 s | 62 s |
  | 250 per batch | 5.9 s | 95 s |
  | 1,000 per batch, a mark goes first (two runs) | 3.3 s and 2.3 s | 53 s and 68 s |

  An hour earlier, with the PC slower, the first two took 13.6 s / 103 s and 7.5 to 10.8 s / 129 s. What is left is the batch that
  runs when the mark is set. The screen waits for none of it: the picture is gone within 4 to 29 ms (third row).
- **A second click within 400 ms after another picture came is ignored** in the viewer: a double-click on "NSFW" in SFW mode marked the
  next picture too. "Mark as…" in the bar is off, like the viewer's buttons, while the library cannot be asked.

Review round 2 (2026-12-22):

- After each save the session asks the library again: another window's newer mark of the same picture could stay hidden below this
  window's own.
- Why a mark failed stands until the user asks for another one, or until those files are saved after all.
- The tooltip and the viewer say of the library what holds: still opening, could not be opened, could not be read. The viewer's
  line for a file nobody judged is "Not checked".
- Known limit: a mark is on screen at once and in the library within about half a second, during an import within a few seconds.
  Closing Studio in that time loses it, without a word.
- What nobody checked is said for pictures and videos apart, without "yet". An open library that cannot be read is not said to be
  closed, and the viewer says that nothing is known instead of "Not checked yet".
- Known limit: when a mark fails to be saved right after an earlier one of the same picture was, the picture shows the library's
  older answer until the read of the earlier one lands.

### #76 Sort, date range, groups, pictures or videos, tile size, search

Parts: `GalleryViewSetting` and `GalleryArrange` (Core: the choices, and the filtering, sorting and grouping), the setting
`galleryView`, `TileSize` of the shared grid, the pipeline in `GallerySession`, `GalleryToolbar`, `GallerySearchSource`.

As built (2026-12-22): as planned. What differs from the old app:

| Old app | Studio | Why |
|---|---|---|
| Opens with "Last 3 months", newest first, and says nothing of what that hides | All time; whatever hides files is said with numbers, and "Show all" undoes it | Anti-goal: a filter that hides without a word |
| Ranges count from the very minute, in UTC; "This Year" starts at 1 January in UTC | From local midnight, whole days | The first day of a range lost pictures by the hour |
| Day headings are always dates ("Dec 22, 2026", in the PC's language) | "Today", "Yesterday", then "Dec 20", with the year when it is another one | The Recipes page's words |
| "Week 51 (2026)", "output/portraits" | "Week 51, 2026", `output\portraits` | One way to write a heading; Windows paths |
| Group by day to year only with a sort by date, by folder only with a sort by name | Every grouping with every sort | A grouping that vanishes with another choice surprises |
| Date groups always newest first | They follow "Oldest first" | The sort is what the user asked for |
| Nothing is remembered | Every choice is | |

- Names are compared as text ("pic_10" before "pic_2"): no page of Studio compares the numbers in a name as numbers.
- A picture hidden by a filter and by SFW mode counts as hidden by SFW mode alone.
- The windowed grid needed three things the plan did not expect, the last two seen in the headless browser: the rows of Showcase are
  measured anew for another tile size and for another order of the same number of files; the first visible picture is held in view while the
  tile size changes (each step moved the list on by a row or more); and another grouping keeps what is drawn by its place in the
  list and not by its block numbers, or switching the days off drew one block of 120 for each day near the view.
- "Search your gallery for …" stands before the Civitai row, so on a page without a list Enter opens the Gallery when nothing else
  matches; before #76 it opened Browse Civitai.

Measured headless in a debug build, from the change of a control to the frame that shows it, with a full view: 27 to 123 ms with 6,050
files, 43 to 176 ms with 32,000 in 660 folders; a step of the slider 6 to 25 ms; a picture marked NSFW in SFW mode is gone after 73 to
130 ms with 32,000. Never more than 480 tiles were drawn in any frame, also with the grouping switched 40 times while the list scrolled.

Review round 1 (2026-12-22):

- The script's report of a scroll could arrive after the list was cut elsewhere, and its block numbers were then taken for the new
  blocks: up to 2,400 tiles for a moment. A report now carries the number of the cut it is about. So do blocks that are still being
  prepared: they are asked for again by their places.
- A gallery folder inside another one lost its own files with "Include sub-folders" off, depending on the order of the two in the
  settings. A file's root is now the innermost gallery folder that holds it. Known limit: by the path a file is shown under, so of a
  gallery folder that is itself a link into another one, the files still belong to whichever is read first.
- One failed read of the settings when the window opened, and the next change saved the first start's choices over the user's.
- The viewer named the filters when SFW mode had taken the last picture.
- A text handed over to a Gallery that had been open before drew the whole gallery first.
- Known gap: nothing in the repository's tests runs `shell.js`, as with the rest of the windowed grid (#74). What #76 added there was
  seen in a headless browser, with scripts that are not kept. To check after a change, with some 6,000 pictures in Showcase and in Grid:
  1. Scroll to the middle and move the size slider from one end to the other: the picture that was first in view stays in the first row
     in view, and one press of End then reaches the last tile.
  2. Scroll to the middle, open another page and come back: the picture that was first in view is in the first row again. Choose
     another sort: the list starts at its top.
  3. Switch the grouping between Day and None again and again while the list scrolls, and count the tiles in every frame: never more
     than 480, and the view is full of tiles afterwards although nobody scrolls any more.

### #77 Favorites

Parts: `GalleryFavorites` (Core: the file), `GalleryRead.FavoriteLists`, the favorites in `IGalleryList` and its state, "Favorites only"
in `GalleryViewSetting` and `GalleryArrange`, the star in `GalleryTile`, the bar and the viewer (which asks for it, as for a mark).

As built (2026-12-22): as planned. What differs from the old app:

| Old app | Studio | Why |
|---|---|---|
| Keeps each folder's list in memory for as long as it runs | Reads the file again before each change, and at each look when its size or time is another one | The other app writes it too |
| A file that cannot be read, or is damaged, counts as "no favorites", and the next star overwrites it | One that cannot be read is never replaced, and the user is told why; a damaged one is set aside as `.favorites.json.bad` | A file that was locked for a moment lost its folder's stars |
| Drops the entries of files that are gone when a folder is loaded | Drops them with the next change of that folder | Reading writes nothing into the folders |
| A mixed selection is unmarked | A mixed selection gets stars | The shared button's rule in every module |
| "★ Favorites Only" is not saved | Saved like every choice of the toolbar, and what it hides is said with a number | #76 |
| "Select All Favorites" | "Select 12 favorites": those that are shown | SFW mode and the filters hold for it too |

- The star sits in the tile's lower right corner: the checkbox has the upper left one, "▶ video" and "NSFW" the upper right.
- A star looks up only the paths whose star changed. Asking for each of 32,000 files took longer than all the rest of a click.
- A save that finds a file of a folder gone saves nothing in that folder, as with the ratings of a dataset, and names the file.

Measured headless in a debug build, from the click on a star to the frame that shows it, with the save in between, 80 to 240 clicks each:

| Files | Median of 20 clicks | Slowest |
|---|---|---|
| 6,355 in 61 folders | 14 to 25 ms | 69 ms |
| 32,000 in 660 folders, 3,300 favorites | 26 to 44 ms | 104 ms |
| 32,000 in one folder, 800 favorites | 64 to 70 ms | 132 ms |

A folder is listed at each click, to drop the entries of files that are gone; that is the third row. 300 selected files in 20 folders: 0.2 to
0.4 s.

Known limits:

- The old app keeps each folder's list in memory while it runs: a star set in Studio meanwhile does not show there, and the old app's next
  change in that folder writes its own list over it.
- A file that is listed under a linked folder's path gets its star in the list of that path's folder.
- The star of a file that was moved or renamed outside Studio stays behind, and is dropped at the next change in its old folder.
- A favorites file that cannot be read at a look, and never was before, shows its files without a star until the next look.
- An entry with a path in it (`sub\pic.png`) shows a star on that file which cannot be taken back there: it goes with the next change in
  the folder of the list. Neither app writes such an entry.
- When the last star is taken back with "Favorites only" on, there is no grid left to take the keyboard focus.
- An entry written by hand that Windows reads as another file's name (`a.png.`, `a.png::$DATA`) stays in the list while that file is there.

Review round 1 (2026-12-22):

- **In SFW mode the sentence about a star that failed named a hidden picture**, or the path of its folder, after a switch from NSFW mode. It
  now says only "Some favorites could not be saved." while SFW mode hides one of the files that were asked for.
- **With "Favorites only" on, a double-click took two stars**, and S held in the viewer for a second took four. A star on a tile is not
  taken within 400 ms after the grid was given another list, also after a filter or a refresh, and S does nothing while it is held.
- The folder is listed before its favorites file is read, not between the read and the write: with 20,000 files that took long enough to
  lose what the old app wrote meanwhile. An entry the listing does not hold is looked for once more, because its picture may be new.
- After a save that failed the folders are looked at again: a selected file that was deleted meanwhile blocked its folder.
- A star that another program wrote no longer makes the window filter and sort everything anew.
- The keyboard focus goes to the grid when the tile of the star that was pressed leaves, and the star's name for a screen reader holds
  the file's name.

Review round 2 (2026-12-22):

- **The viewer's note went on naming a hidden picture, or its folder, after a switch to SFW mode**, when the switch left another picture on
  screen. A note is now about one picture and goes with it, in the viewer of every module; one about a picture that is no longer listed
  is not shown. A switch that changes nothing in the list of shown pictures is told to the viewer all the same.
- The grid took the keyboard focus also when the user had gone to the search box or opened the viewer while the star was saved: what was
  typed was lost. It takes it only when nothing has it.
- A favorites file with thousands of entries of gone files was slow between its read and its write again (one question to the disk for
  each). More than 16 are looked for in one listing.
- The Gallery's first render could wait for a whole arrangement, because a refresh took the session's lock.

Review round 3 (2026-12-22):

- A switch of the mode from another window, in the moment the viewer got its list, left the note about a hidden picture in place: the page
  noted the mode of that moment, not the one the list was made for.
- The viewer still said why a picture had left it when that picture was back ("… is hidden by SFW mode" after the switch back).
- A refresh waited for an arrangement all the same when the library could not be read before.

### #78 How a picture was made

Parts: `GenerationDataReader` (Downloads: the one public door to the Recipes' readers), `GenerationInfo` and `GenerationPanel` (the
viewer, for every module), `GalleryGeneration` (what the readers gave, in the panel's words), `GallerySession.LoadGenerationAsync`.

As built (2026-12-22): as planned. What differs from the old app:

| Old app | Studio | Why |
|---|---|---|
| Reads PNG only | PNG and JPEG (its EXIF comment) | The readers that came over for the Recipes know both |
| "No generation data found in this image" for every file without a result | Three answers: nothing in it, a kind of file Studio does not read, or why it could not be read | The user can tell a locked file from an empty one |
| A LoRA without a readable weight shows 1.00 | Its name alone; one that is loaded twice has one line with both weights | Never guess |
| "Checkpoint" | "Model" | The LoRA Viewer's label; it also stands for a UNET file |
| Resolution from the PNG's header, else from the settings text | From the file's header alone; none for a video | The text says what was asked for, not what the file is |
| The copy button shows ✓ for 1.5 s | "Copied" for 1.5 s | |
| Key M hides the panel | Key M and the button "Hide details" hide everything beside the picture, in every module | One viewer |

- A camera's or a phone's comment in a file ("Screenshot"), or the user's own words there, is no prompt: an EXIF comment that by itself
  gives not one setting does not count, also beside a workflow. A PNG's own settings text does, also without a setting.
- The sentence for a file that cannot be opened gives the system's reason and names the file, never its folder. When the readers fail on
  what is in a file, the panel says only "The generation data in this file could not be read.", without the parser's technical text.
- A file that cannot be read is tried again each time the viewer shows it or the page hears of a change; the same answer draws nothing.
- Nobody waits longer than 2 seconds for a file's data. After that the panel says that it could not be read and the next picture gets its
  turn; when the read ends after all, the panel shows what it gave, by itself.

Measured headless in a debug build, a gallery of 2,262 files:

| | |
|---|---|
| From the step to the drawn picture, 40 steps | median 13 ms, slowest 36 ms |
| From the step to the drawn panel, the same steps | median 14 ms, slowest 60 ms |
| Files read for the list | 0 |
| 200 steps with the arrow key held (9.3 s) | 200 files read, each once (a read that has not started when its picture leaves is dropped); the last picture's panel 2 ms after the key went up; 20 steps back read none |
| A PNG of 925 KB whose text inflates to 950 MB | the process went from 86 to 104 MB; the text behind it is shown |
| A file that takes 5 s to be read (31 MB of slow compressed text) | the panel says that it could not be read after 2.0 s, the next picture's panel is there after 34 ms; back at the slow one, its data comes by itself 5.0 s after the first step to it, and the process is idle 1.6 s later |
| A file another program holds, open for 3 s | read twice when it was opened, then not at all; the viewer was not drawn again |

Known limits:

- WebP pictures and videos: their generation data is not read.
- A ComfyUI graph with a bare `NaN` is no valid JSON for the reader: the settings text fills in when there is one, else the panel says that
  the generation data could not be read.
- A graph with a node that is no object makes the whole answer "could not be read", also when the file holds a settings text.
- Samplers the tracer does not know (custom sampler nodes) give no prompt from the graph; the LoRA scan still finds the LoRAs, except
  those of "Lora Loader Stack (rgthree)", which are never shown, whatever the sampler.
- The prompt is shown as the readers give it: `<lora:…>` tags are taken out and line breaks collapsed, as in the old app.
- Limits, far above any real picture: a text over 8 MB (also inflated) or over 2 MB compressed, more than 32 MB or 1,024 texts in one file, a
  settings text over 64,000 characters, a workflow over 1,000,000 characters, 1,000 nodes, 512 properties of one node or 64 characters of
  an id, or one with very many links or LoRAs: "The generation data in this file could not be read." unless the file holds something
  else. What lies behind 1,000,000 chunks of a PNG or the first 4 MB of a JPEG is not looked at.
- A workflow of more than 1,000,000 characters (for one, with a picture embedded in it as text) is not read, and then the picture's sampler,
  seed and model are not shown either.
- Settings another program writes as JSON (SwarmUI for one) are not read: "could not be read".
- A drive that does not answer costs each of its pictures 2 seconds, and they say "could not be read" until it does. After four of them no data is read, also not from other drives, until
  one of those reads ends; a picture that is looked at then gets its data at the next look. The sizes and the small pictures have no
  such limit.
- The time limit is the Gallery's. A recipe is read without one: a file made to be slow (32 MB of compressed text that inflates to
  nothing) takes about 5 s there.
- A seed above 2^63 − 1 gets no row.
- A JPEG whose read fails after its first bytes says "No generation data in this file", and that answer is kept until the file changes.
- A VAE is read and not shown. A file that names nothing else shows its size alone.
- A file that was locked when it was opened is not read again by itself while it stays on screen and nothing changes in the folders.

Review round 1 (2026-12-22):

- **A picture under 1 MB took about 5 GB of memory** when the viewer opened it: a compressed text was inflated without a limit.
- **A text of 1 to 2 MB kept a thread busy for a minute or more.** The limits of this round did
  not hold for every shape: round 2.
- **The user's own EXIF comment was shown as the prompt** when the PNG also held a workflow, and a workflow's prompt was thrown away when a
  comment was there too.
- Files are opened sharing everything: while Studio read one, it could not be deleted, renamed or written.
- A slow read held back the picture's proportions and tags, and stepping over slow files had all their reads running at once.
- "CFG scale: 1,5" was read as 15; numbers show the decimals they have; a LoRA row "None" is no LoRA.
- A clipboard that fails is said on the button and no longer stops the window. Undocking keeps the side hidden.

Review round 2 (2026-12-22):

- **Five new shapes took 4 to 31 s within all limits.** Now every read has a time limit, the two slow spots of the readers are fixed, and
  more cheap limits were added. In a release build, read without the time limit:

| File | Before | Now | What stopped it |
|---|---|---|---|
| One node with 185,000 inputs | 5 to 6 s | 0.06 s | 512 properties |
| One node with 185,000 properties | 5 to 6 s | 0.04 s | 512 properties |
| A node id of 900,000 characters | 3.6 s | 0.05 s | 64 characters |
| A LoRA stack node of 59,000 rows | 31 s | 0.01 s | 512 properties; without that limit 0.2 s |
| 50 LoRAs with long names against a long list of hashes | 6 s | 0.01 s | the look-up |
| 2,690 LoRA tags against a long `Hashes` list | 2 to 3 s | 0.06 s | the look-up |
| The same against `Lora hashes` | 2 to 3 s | 0.06 s | the look-up |

- **A PNG of 200,000 small chunks took 6 s** since the files are shared: 0.05 s now, 800,000 of them 0.2 s.
- **JSON settings with a LoRA tag in them were still shown as the prompt,** and a phone's JSON comment "could not be read".
- A text flagged as compressed was lost when it began like a compressed one ("(realistic", "80s"), and a workflow over 8 MB was "no
  generation data".

Review round 3 (2026-12-22):

- **A read that was given up could freeze the whole app for seconds.** Its thread had the lowest priority, and on a busy PC the garbage
  collector waited for it (6.5 to 21 s). It keeps the usual one now.
- **An ordinary picture could be called unreadable for good,** when a sleeping disk, a file in the cloud or a busy PC held it back for more
  than 2 seconds. Now its data is shown when it comes.
- A text flagged as compressed was lost when it was not clean (a zero at its end, Latin-1 letters), and JSON settings with a zero, a byte
  order mark or a comma too many were still a prompt.

Last round (2026-12-22):

- Two reasons that took turns ("the network path was not found", "the network name is no longer available") kept the page reading and drawing.
  A late reason is told once for the file as it is.
- Bytes flagged as compressed that are gzip or raw deflate became a prompt of garbage, in the place of a good one. They are left out.
- Without a test: `GalleryItem.ReadSize` puts size and data together also when the size is known already. The gap it closes lies between two
  lines of another call, and only a hook made for it could hit it.

### #89 In SFW mode, what nobody has checked is blurred

The owner on 2026-12-22: "In SFW Mode blurr unrated Images with the options to unblur and a hint why they are blurred."

Parts: `GallerySession.Blur` / `Unblur` / `BlurAgain` and `GalleryItem.IsBlurred` (who is blurred), the tile's words and its
button "Show", the line of the page with its button, `IBlurredItem` and `ViewerSession.RequestUnblur` (the viewer, for every module).

As built (2026-12-22): as planned, with these additions.

- **A blurred picture that is marked NSFW stays blurred until it is gone.** With the mark it was no longer "not checked", so for the moment
  until the viewer moved on nothing kept it from being drawn sharp, and its generation data was read (the headless check found the read).
  The same holds for one that an import rates NSFW.
- The button beside the line changes where it stands, so a second click within 400 ms is ignored: a double-click on "Show them" took itself
  back. "Show" on a tile is not taken within 400 ms after the grid was given another list, as a star.
- For one file the line and its button say "it" ("1 picture is not checked for NSFW, so SFW mode blurs it.", "Show it", "Blur it again"),
  and for a video the sentence says "this video".
- After "Show" the grid takes the keyboard focus when nothing else has it: the button that had it is gone.
- The blur grows with the tile (16 % of its height as it is drawn) and in the viewer with the stage (13 % of its shorter side, at least
  48 px).

Measured headless in a debug build on generated pictures with a big number on each. "Steepest change" is the largest difference of
brightness (0 to 255) between two neighbouring pixels of a tile, and across 6 % of the tile, about a stroke of the number:

| | Blurred | Sharp |
|---|---|---|
| Tiles of 120, 180 and 360 px, both layouts, 122 blurred and 51 sharp ones: neighbours | 1 to 3 | 94 to 220 |
| The same tiles: across a stroke | 5 to 15 | 127 to 231 |
| One column of 722 px (slider at 360 px, the Downloads panel open): neighbours / across a stroke | 1 / 15 | |
| The picture in the viewer: neighbours / across a stroke | 1 / 17 | 155 / 157 |

| | 6,000 files | 32,000 files |
|---|---|---|
| A click on "Show" to the sharp tile, 20 clicks | median 60 ms, slowest 233 ms | median 53 ms, slowest 186 ms |
| "Show them" to every drawn tile sharp, 10 clicks | median 62 ms, slowest 86 ms | median 57 ms, slowest 75 ms |
| "Blur them again", 10 clicks | median 56 ms, slowest 92 ms | median 65 ms, slowest 207 ms |

Known limits:

- The blur is drawn by the window; the picture's own address still gives the sharp file to anything that asks for it.
- Unblurring is not remembered across a restart, and not shared between two windows.
- With 32,000 files, what is on screen in NSFW mode (tiles and the open viewer) stays sharp for 2 to 5 frames, 16 to 67 ms, after the switch
  to SFW mode, because the page works out the new view first; with 306 files for none. The same has held for NSFW-rated tiles since #75.
  Not changed: until that click the user had them sharp on screen himself.
- Whether a file is still as listed is one question to the disk, without a time limit. On a drive that stops answering at that very moment
  the panels of other pictures wait until Windows gives up.
- A mark NSFW that another window sets and takes back before this one has asked the library is never seen here, so the choice to see the
  picture stays.
- Until the next look at the folders a tile whose picture was saved over keeps the old picture, or says "No preview" when it was not drawn
  before, and the viewer says that it cannot be shown right now. The verdict beside it is about the file before. Opening it starts that look; a tile does not.
- A picture that is saved over again within 5 s after such a look, while it is open, stays without its picture and its data until something
  else looks at the folders: the window's focus, Refresh, or a step to it later.
- A preview picture that the old app makes anew beside an unchanged video keeps its address, so the one before it is shown.
- A gallery file that is a symbolic link is not tested (making one needs a right this PC does not give). By the code it is judged by the link's
  own size and time, so another file behind the link is not noticed.
- Without a graphics card, scrolling over blurred tiles may be slower: in the headless browser, which has none, a frame took 50 to 67 ms
  in the first measurement and 17 ms, as over sharp tiles, in the last. Not measured in Studio's own window.

Review round 1 (2026-12-22):

- **"Show them" did more than its sentence said:** it switched the whole gallery, also what the search or a filter hid and what came later.
  Now there is no "all"; the button is about the files the line counts. The line says how many are blurred when it is not all of them.
- **A new picture under the name of a deleted one was sharp,** because the paths were remembered. Now the file as it was is (path, size,
  time). A file that leaves the list and comes back unchanged is blurred again: nobody can say what happened to it meanwhile, and one
  more click is all it costs.
- **A safe picture that was saved over was shown with its new content,** sharp, under the old one's rating, until the next look. The address
  of a picture is now for the file as it was listed, in every module that shows files.
- When the library could not be read any more, the blur was taken away while the pictures were still on screen.
- A changed file was without its blur for 3 to 22 ms. It gets it before it is published now.
- A double-click on "Show" opened the viewer; the tile takes no click within 400 ms after its "Show".
- The blur followed the slider, and one wide column was drawn with half the blur it needs.
- A picture that was shown, marked NSFW and unmarked again was sharp: the mark now takes back that he chose to see it.

After review round 1 (2026-12-22):

- **The panel beside a safe picture that was saved over showed the new one's prompt,** although the picture itself was not shown any more. Now
  nothing of another file is taken, and opening it starts a look at the folders: the new one is blurred a moment later. That look is
  started once for one listed file, and for the same picture not again within 5 s after it ended.

Review round 2 (2026-12-22):

- **A tile kept the wrong shape in Showcase** when its picture was saved over before it was drawn: the size of another file is not taken, and the
  grid never asks twice. The session reads the sizes of changed files again after a look, those somebody had asked for.
- "NSFW" said by another window, or by a rating, did not take back that the user chose to see the picture here.
- The viewer's stage was empty without a word when a picture could not be loaded, in every module. It says so now.
- The viewer read the blur before the picture. The other order is pinned by a test whose item changes in the middle of the render.

### #79 Delete, show in Explorer, copy files

Parts: `IGalleryList.DeleteAsync`, `GallerySession.DeleteAsync` / `OnlyShown`, `GalleryDeleteDialog`, `ExplorerWindows`,
`IClipboard.SetFilesAsync` with `WindowsFileClipboard`.

As built (2026-12-23): as planned. What differs from the old app:

| Old app | Studio | Why |
|---|---|---|
| "X" on a tile and "Delete Selected" delete for good (`File.Delete`) | "Delete…" for the selection (button, key Delete) and in the viewer, to the Recycle Bin | Anti-goal: a delete that cannot be undone |
| The tile goes also when its file could not be deleted, without a word | It stays, stays selected, and is named | Anti-goal: a tile that vanishes while its file is still there |
| A long deletion says nothing and cannot be stopped | "Moving 37 of 300…", and Cancel stops before the next file | |
| The star and the row of the tag index go with the file | The star and the NSFW mark go; the tagger's rating stays in Studio's library | It counts only for a file of the same size and time |
| "Open Folder" selects the file only when one is selected | Each folder's window selects the first selected file of it | More than three windows need a question, there as here |
| Ctrl+C copies the selected files | The same, and the page says how many, or that it did not work | |

- The dialog takes no "Cancel" within 400 ms after "Move to Recycle Bin", and no "Close" within 400 ms after its sentence came: each comes to
  the place of the button that was just clicked.
- After a stop the dialog names only what was tried and refused. The rest is still selected.
- A file that somebody else deleted in the meantime is not named among those that are "still in your gallery".
- The question about many Explorer windows follows the content mode too.
- When SFW mode hides one of the files that could not be moved while the sentence is open, it is counted there and not named.

**Never exercised for real: the Recycle Bin and Explorer.** They are only reached inside the Electron window. The tests use stand-ins (a bin that
deletes temp files, a shell and a clipboard that remember their calls), and in the headless browser both calls end nowhere. **The clipboard:**
the bytes are compared with bytes written by hand from Windows' documentation. Its Win32 calls ran twice by accident (next point) and Windows took the
files; nobody has pasted them, so that pasting copies is not shown.

- **The plan was wrong about the app without Electron:** it does not get the `Null…` stand-ins. `ElectronDetection.IsActive` says that the app was
  *built* for Electron, which is true of the exe in the headless check too. The bin and Explorer are asked through Electron, so nothing happens there. The
  file clipboard goes to Windows itself: the first headless run wrote over the owner's clipboard. Now it asks first whether Studio has a
  window. That is tested with stand-ins only; no headless check presses Ctrl+C in the Gallery any more.

Checked headless in a debug build on generated pictures, with a bin that refuses everything: 45 files in 5 folders (38 checks: the dialog's states,
the focus, the keys, the viewer, the switch to SFW mode while the question is open, the question about five windows, a window of 1,000 px),
and 20,000 files: the question is there 0.1 s after the key, all of them were asked for in 5.5 s, and Cancel stopped a second run after 1,310. The names,
sizes, times and contents of all files were the same before and after.

Known limits:

- A file on a drive without a Recycle Bin (some network drives, some removable media) is refused, not deleted for good.
- A mark that could not be taken back when its file was deleted counts for a later file of the same name. So does one that another window set
  after the deletion had begun, and one the library could not be asked for.
- A star that the old app wrote since the last look is not taken back with its file; it goes with the next change in that folder.
- Each file with a star or a mark costs a write of its own: during an import the progress stands still for it. Measured with stand-ins for the bin
  and the library, 300 files deleted: with 5 stars and 5 marks 0.2 s in a gallery of 300 files and 0.6 s in one of 32,000, all in one folder;
  with a star and a mark on every one of them 3.4 s and 29 s. A library that takes 0.2 s for each write adds 1 s for 5 marks.
- Each file is one call to the Recycle Bin. How long 300 of them take was not measured.
- A picture that was saved over since the last look is moved as it is now, not as it was shown. It is in the Recycle Bin then.
- Files in a folder that was deleted meanwhile are said to be "still in your gallery" until the look that follows: nobody can tell that folder
  from a drive that is away.
- The preview picture the old app made of a video stays in `.thumbnails` when the video is deleted, as in the old app.
- Files are copied by their paths, as in Explorer: one that is deleted before it is pasted cannot be pasted.

Review round 1 (2026-12-23):

- **While it worked, the dialog went on naming a file that SFW mode hid by then.** Each draw asks again now. What was shown when the user
  answered is still moved.
- A double-click on "Cancel" closed the sentence about what could not be moved before anybody had read it.
- Cancel had no effect while a mark or a star from before was still being saved.
- **A new file of the same name that came during a long deletion lost its own star and mark,** and wore the old file's until the run ended. Both are
  taken back right after each file now, and nothing is on its way any more when the deletion reports.
- Windows' clipboard is let go of on every path, also when there is no memory for the list.
- Four tests of the Gallery failed now and then; all four races were in the tests.

### #80 Add to a dataset

Parts: `AddToDatasetDialog` (where, copy or move, the NSFW mark), the datasets' own `AddPicturesDialog` and `DatasetImport` (the adding, the
question about names), `ImportResult.Arrived`, `GallerySession.TakeOriginalsAwayAsync` / `MovedTo` (a move), the page's note, and
`Destinations.Dataset` in the viewer's "Send To…".

As built (2026-12-23): as planned. What differs from the old app:

| Old app | Studio | Why |
|---|---|---|
| Its own copy and move code beside the datasets' import | The datasets' import and its question about names | One way into a dataset |
| "New dataset" and "new version" as radio buttons; the dataset is made after the dialog | Entries of the two dropdowns; the new dataset comes back chosen | |
| NSFW is not looked at: a safe version stays safe with an NSFW picture in it | The version is marked before the first file, and the dialog says why | Content made from NSFW content is NSFW |
| "Move" moves the file (its rating goes along) | A copy, then the original goes to the Recycle Bin | A delete can be undone; the original goes only when the copy is there |
| The number of files | "12 pictures and 3 videos", and afterwards what was added, replaced, ignored, moved and what was not | |
| No way to the dataset | "Open dataset" | |
| Only for the selection | Also for the picture in the viewer | |

- The note stays when a look at the folders finds other files, and goes when the user changes the mode, the toolbar, the search or the selection. A look
  follows every move: a picture that another program saved meanwhile would have taken away the sentence about what could not be moved.
- "Add" reads the dataset folder once more. A version that is gone by then is said ("What was chosen is no longer there."), and one that the old app
  marked NSFW meanwhile keeps its mark whatever becomes of the files.
- While Studio's library cannot be asked, the dialog says that nobody can tell which of the files are NSFW, so the version is not marked for them.
- A new dataset made for NSFW files keeps its mark also when none of them arrives: it was NSFW from its first moment.
- "Move" into the version a file lies in already (a gallery folder may hold the datasets, or lead to one through a link) leaves that file alone and counts it: "1
  in this version already". The viewer says "{name} is in that version already."
- A move leaves an original whose size or time is not that of "Add" any more: "1 file changed while it was added and is still in your gallery." What is there now may
  be in no dataset.
- After a copy from the viewer it says "{name} was added to the dataset." there, without the dataset's name, because that note may outlast a switch to SFW
  mode. Why something failed is on the page.
- The arrow keys went to the grid behind the viewer after a dialog that was opened from its "Send To…" (found by the headless check).

**Never exercised for real: the second half of a move, and "Override", which puts the replaced picture into the Recycle Bin.** The bin is only
reached inside the Electron window. The tests use a stand-in that deletes temp files; in the headless check the real class refused every file.

Checked headless in a debug build on 35 generated files and 4 generated datasets (63 checks), the numbers against the folders:

| | |
|---|---|
| 20 files, 3 of them videos, into a version with 2 | 22 there, the 20 with the content of their originals; "Open dataset" shows 22 |
| Into a new dataset / a new version | 4 / 5, and the version before it unchanged |
| Four files, three names taken: Override, Rename, Ignore | 2 added, 1 ignored; the Override was refused by the bin and the old picture stayed |
| "For all": Override, Rename, Ignore | 3 refused, 3 added, nothing |
| Three files, two rated explicit, into a safe version | marked before the first file, and the dataset is hidden on the Datasets page in SFW mode |
| The question about names answered with Cancel, or taken away by the switch to SFW mode | nothing added, and the mark is gone |
| Move of 3 | 3 added, "3 files could not be moved to the Recycle Bin and are still in your gallery: …" |

The names, sizes, times and contents of all gallery files were the same before and after.

Known limits:

- A move needs room for both files for a moment, also on one drive, and the originals can be found in the Recycle Bin.
- The originals are looked at once, when all copies are there. One that is saved over after that, while the ones before it go to the Recycle Bin, goes there as it is
  then, as with "Delete…".
- A picture that is marked or rated NSFW after everything is done does not mark the version.
- A mark that could not be written after the page was left is said nowhere: Studio has no log.
- The library answers only while the originals go: a file that has left the list by then is never judged, so the version can stay unmarked. The dialog said before "Add"
  that nobody can tell, and that the version is not marked for such files.
- A caption file beside a gallery picture is not taken along, and stays behind when the picture is moved.
- When Studio is closed while the question about names is open, the version keeps the mark that was made for it.
- Two windows that add to one version at the same time: a mark that one of them takes back is gone for the other's files too.
- "Training run" as a destination and the other "Send to" pages are not in this issue.

Review round 1 (2026-12-23):

- **A move emptied the version when the gallery showed its folder through a link.** By its path the version's picture looked like another file: "Override" wrote its
  copy over it, and the move deleted that copy as the original. With "Rename" the version's own picture went to the Recycle Bin. Windows is asked now which file a
  path leads to, in the import, in the dataset page's "Replace" and in the move, and once more right before the originals go.
- **A version could hold an NSFW picture and stay safe:** one that was marked while the question about the names was open or while the files were added, or whose
  rating the library knew only then. The files that arrived are judged again at the end.
- **The newer picture went to the Recycle Bin** when one was saved over between its copy and its turn, and the dataset had the one before. It stays now.
- In SFW mode the dialog still showed why adding to an NSFW dataset had failed, with its path, after a switch from NSFW mode.
- A file that somebody else deleted during a move was said to be still in the gallery.
- The viewer said "was not added" of a picture that is in that version already, and "Send To…" could be about the next picture when the user moved on in the same moment.

Review round 2 (2026-12-23):

- **"3 moved to the Recycle Bin" was said when the bin had taken one.** Whatever left the list during the move counted: a file somebody renamed, a gallery folder that
  went away. The viewer said "was moved to {dataset}" of it, and after "Delete…" that it is in the Recycle Bin. Now each file is known by what the bin answered.
- **The version stayed safe when one of its files was marked NSFW while the originals went,** or when the file had been away for one look at the folders: it has another
  item in the Gallery then, and the marks go to that one. The files are judged once more at the very end, each as it is listed by then.
- An original that Windows cannot identify was deleted; it stays. A file that another program holds for itself alone can be identified now.
- A file of the version under another name (a hard link) was counted twice, as added and as "in this version already". Its original is "still in your gallery".
- Nothing was on screen while a big version was looked through before the originals went.

Review round 3 (2026-12-23):

- The viewer said "was moved to {dataset}" of a picture that is in none: another program had written it under the name of one that had gone during the same move, and the
  user deleted it later.
- A version stayed safe when one of its files was marked NSFW while the version was looked through and then no original went, or the page was left.
- "Moving 0 of 3…" could turn into "Moving 0 of 2…". There is no number until it is known how many go.

### #81 Drag files out into other programs

Plan `docs/superpowers/plans/2026-12-23-gallery-drag-out.md`. Parts: `SelectableGrid.OnDragOut`, `TileTool.InDraggedTile`,
`GalleryPage.DragOutAsync`, `DragPicture`, `IFileDrag` (`ElectronFileDrag`), and `ElectronHostHook/`, Studio's own code in Electron's main process.

As built (2026-12-23): as planned. What differs from the old app:

| Old app | Studio | Why |
|---|---|---|
| Starts the drag itself, through Windows | Electron's own `webContents.startDrag`, called through a host hook | The .NET part is another process than the window that has the mouse |
| The selection, in its order | The selection, the file under the mouse first | It is the one in the picture, and the one a program that takes a single file gets |
| A window of its own follows the mouse with the thumbnail | One picture of 96 px, with the number of files | |
| The thumbnail, whatever is in it | A plain sign for a file that SFW mode blurs | Nobody has checked it |

- **A tile's tools needed a rule of their own.** The browser starts a drag on the next draggable element around the mouse, so a drag on the star
  would have taken the tile whatever the star did about it. The tools' wrapper and the checkbox are draggable themselves and cancel the drag.
- The click the browser sends when a drag ends over its own tile would have selected that tile alone. It is ignored, and only that one: pressing
  the mouse again makes the next click count.
- After the picture is made (up to 150 ms), the files are worked out once more. When they are others by then, or the file is blurred since, nothing is
  dragged.
- **Electron.NET 0.7.0 sends the arguments of `HostHook.Call` as one array,** not one by one as its documentation reads. Found by running its real .NET
  part against the real hook in plain Node. The hook takes both forms.
- **A message of more than 1,000,000 bytes ends the connection to Electron** (the default limit of its socket; shown the same way: 890 KB arrive, 1,100 KB
  cut it). A selection of thousands of files with long paths would have cut Studio off from its window. More than 5,000 files or 900,000
  bytes are not sent, so nothing is dragged, and the page says so (review round 1).
- `ElectronHostHook/` also holds a `tsconfig.json` that nothing uses: without it the build warns (`ELECTRON011`).

**Never exercised for real: the drag itself,** neither in Studio's window nor into Explorer nor into ComfyUI. What was shown:

| | |
|---|---|
| The hook is in the build | In `.electron/ElectronHostHook` and `.electron/node_modules/electron-host-hook` (a link to it), Debug and Release; and in the `app.asar` of a package made in a scratch folder |
| What the hook does | In plain Node with a stand-in for Electron: only existing files, in order; a relative path, a folder, a missing file are left out; no window with the focus, nothing; an error of `startDrag` does not get out. Since review round 1 a test of the repo does this |
| The way from .NET to the hook | Electron.NET's real `HostHook.Call` over a real socket, the stand-in for Electron at its end |
| The page | Headless in a debug build, on 25 generated files, both layouts, with the headless browser's own mouse: a drag on a tile reaches .NET once, the browser's own is cancelled, and the selection, the stars, the list and the address stay as they were, also when the mouse lets go over the same tile; one on the star, "Show" or the checkbox reaches nobody. There is no window there, so nobody was asked for a drag. A dataset's grid has nothing draggable; the LoRA Viewer's and the Recipes page's had no tiles there, so for them only the grid's own test speaks |

Known limits:

- A drag that does not start says nothing and leaves no trace: Studio has no log. Only one of too many files is said.
- Files cannot be moved out of the gallery by a drag, also not with Shift: Electron allows a copy or a link only (read in its source, not tried).
- The hook looks at each file on Electron's main thread before the drag starts, about 0.1 ms per file (5,000 files: 560 ms in plain Node): on a drive that
  does not answer, the window waits for it.
- **The mouse button is asked for right before the call, but not after it:** when it is let go of while the hook looks at the files, the drag begins with no
  button down, and Chromium drops it at once, wherever the mouse is. What a real mouse does in that gap is unknown until somebody tries.
- For as long as a drag lasts every other call to Electron waits.
- The viewer has no drag: its picture is panned with the mouse.
- A press on the star or on "Show" that is let go elsewhere on the same tile is a click on the tile, and selects it. Every grid with tools does that, also
  without a drag (seen in a dataset's grid); it is not of this issue.
- Only the window that has the focus can start one.

What the first real try has to look at (from the sources of Electron and Chromium, nothing of it was seen):

- Chromium draws the file's name beside the picture.
- A slightly shaky click on a tile counts as a drag now, and selects nothing.
- A quick flick out of the window, and one with many files: whether anything is dropped where nobody meant it.
- Whether the files arrive as copies, in Explorer and in ComfyUI, and that a second drag right after one works. A second `startDrag` **during** one would crash
  Electron. That cannot happen only because the hook's call holds Node's event loop for as long as the drag lasts; whoever moves the call out of it must add a guard.

Review round 1 (2026-12-23):

- **The sharp picture of a file nobody has checked could be beside the mouse in SFW mode:** when another window (the undocked viewer) switched the mode while the
  picture was made. The page asked for the blur before it asked for the files, and only the files bring the blur up to date.
- The mouse button may be up by the time the drag would start. No drag is started then.
- "Select all" and a drag in a big gallery did nothing and said nothing. Now: "Too many files for one drag. Select fewer: 5,000 at most, fewer when their paths are
  long."
- What the hook does was only tested by hand, and that a tile's tools cancel their own drag was not tested at all.

### #84 Masonry layout

Plan `docs/superpowers/plans/2026-12-23-gallery-masonry.md`. Parts: `MasonryLayout` (the geometry), `GridLayout.Masonry` in the shared windowed grid, the
grid's width in `shell.js`, `GalleryLayout.Masonry` and its button.

As built (2026-12-23): as planned, with these additions.

- **Another list drops the layouts only from its first change on.** The plan said a new list lays out anew. Then every picture marked, starred away or deleted
  in the middle of the list would have thrown the pictures above it about, and left a seam there.
- **A block is laid out anew when one of its pictures has another shape**, and with it those that go on from it: a new file is drawn before its size is read,
  and a changed one changes no list.
- **The room for the scroll bar is always kept.** The wall grows with its width: one that just fits would lose the bar, grow, get it back, and so on.
- **Columns count as equal within 0.001 px.** The same heights added in another order differ in the last digit; the wall in one piece and the same wall in
  blocks then put a tile into different columns, and everything below it too. Found by the random walls of the tests.
- A block starts a whole number of px below the one before it, so the tiles of both are rounded alike and the gap is 8 px across blocks too.
- The width is taken from every report of the script, also of one whose blocks nobody takes any more.
- "MKV" and "No preview" stand 18 % of the tile's height from its top there, not of its width: in a video's two columns they stood in "Not checked".

Changed after the first two builds, which had been looked at:

- **A picture is two columns wide only where no column of the wall ends more than a quarter column above its place there.** Two things are behind it:
  - It starts at the lower end of its two columns, and the other one stays empty down to there: about 4 % of the wall was empty, in holes of up to 1,087 px.
  - Landscape pictures alone fill the pairs from the left. With an odd number of columns nothing ever asked for the last one, and it stayed empty. Now 300
    pictures of 3:2 in seven columns fill all seven (measured in the page): 181 are two columns wide, the 119 others are all in the last column, no hole, and
    the columns end within 259 px of each other.

  The price: fewer landscape pictures get two columns (of about 1,640 in the generated gallery):

  | Columns | Empty part of the wall, first build (calculated) | Biggest hole | Empty now (measured in the page) | Biggest hole now | A quarter column | Two columns wide |
  |---|---|---|---|---|---|---|
  | 3 | 4.3 % | 1,087 px | 0.52 % | 98 px | 97.5 px | 512 |
  | 5 | 4.5 % | 666 px | 0.56 % | 51 px | 51.3 px | 666 |
  | 7 | 3.5 % | 334 px | 0.53 % | 46 px | 46.0 px | 711 |
  | 10 | 2.6 % | 184 px | 0.55 % | 32 px | 31.5 px | 837 |

- **A step of the slider that changes no column moves nothing.** It laid the wall out anew before.
- **The wall grows upward too.** Every block that was drawn on the way up from a jump started flat, so there was a seam at every one. Such a block is laid out
  backward now, on the upper edge of the block after it, and reaches down into its notches by a negative bottom margin of its own.

Checked headless in a debug build (the built exe without Electron, scratch data, 6,000 generated pictures from 1:5 to 7:1 and 50 videos over 51 days, window 1600 × 1000 with
seven columns unless said). Measured after review round 1, but for the first row and `NearAsync` (after the last change of the rule for two columns, as the table
above):

| | |
|---|---|
| From the top to the end | 379 steps of 600 px, 1,847 frames: no tile that stayed drawn moved in any frame, the view was never blank, 360 tiles drawn at most. In 63 looks no two tiles overlapped or were closer than 8 px, none lay outside the wall, and the columns filled the width. No block but the first started flat. Every gap that was not 8 px was above a wide picture |
| Grouped by day, from the top | 261 steps, 1,226 frames: nothing moved, 311 tiles at most. Each group starts flat 8 px under its heading, and the next heading stands 8 px under its lowest tile |
| End, and up to the top | One press reaches the last tile. 767 steps of 300 px: the view moved by the step alone each time, nothing overlapped, and there was **one seam in all** (blocks 2 and 3, up to 455 px of free space): the first blocks were known since the page was opened, so the next one went on from them and met the wall from below. After another tile size at the end nothing above is known, and the one seam is under the first block (992 pictures, up to 846 px, measured before the last change of the rule). **Gone since #97, below.** Down again over the first 120,000 px of it nothing moved in 813 frames |
| A jump into the middle, then 130 steps up and 260 down | The view was never off. 18 block boundaries, the biggest free space at one 40 px (a quarter column is 46): no seam |
| Down after a jump into the middle | 90 steps each, plain and grouped: the view was never off, though the heights above it changed 5 and 9 times |
| Another width | 1500, 1280, 1000, 1900, 2560 and 1600 px, one after the other in the middle of the list: the first picture in view stays, cut off by the same part of it |
| The slider | From 180 to 360 px, to 120 and back: the same, and End reaches the last tile afterwards |
| The list changes in the middle | A picture marked NSFW in SFW mode: all 17 pictures in view that stand before it in the list stayed where they were. A new file at the top of the list: 13 of 30 pictures were still in view, at other places |
| `NearAsync` | 91 calls on the way down, with the reading of the sizes and the drawing: median 40 ms, 95 % under 72 ms, at most 128 ms |
| Selecting, viewer, star, "Show", the mode, the three layouts | A click, Ctrl, Shift over blocks that are not drawn, Ctrl+A, Esc, a double-click and back: as in Grid. A star and "Show" move nothing |
| The mouse where two blocks overlap | 5,706 points on tiles: each hit its own tile. 601 points beside them: each hit the grid. Every tile is `draggable`; none was dragged |
| A tile's parts | Up to 90 looks through the list in each mode at 120, 180 and 360 px, down to tiles 31 px high: checkbox, star, badges, "▶ video", "MKV", "Not checked" and "Show" all inside their tile and clear of each other |
| A wall about as high as the view | 31 window heights from 500 to 1,100 px: the grid came to rest at each |
| The header at 1,000 px | Fits, with the third button |

Known limits:

- A big seam where a wall grown upward meets one grown downward, up to 846 px free in one column: **gone since #97**, "No seam where two walls meet" below.
- Leaving the Gallery page and coming back in the middle of the list lays the wall out anew: the first picture in view returns to its place, but its neighbours can sit in other columns.
- After a change of the list, pictures never seen before are drawn as squares first, and the visible wall rearranges once their sizes are read.
- A far block whose picture was replaced by one of another shape is laid out anew only when it is drawn again, and the blocks that went on from it with it.
- Files that arrive at the top of the list have every block laid out anew, so what is in view shifts and the pictures change places.
- The previews are 480 px on their long side: a wide picture is drawn larger than that from about 240 px of tile size on, and looks soft (889 px wide at 360 px).
- The view stays in place when far blocks above it change their height because Chromium anchors it (seen in the headless one), as long as a tile is in the view to hold on to.

- No test of the repository runs `shell.js` (as since #74): that a list which starts anew goes to its top before anything is measured or painted, and all else the script does for a wall, was
  seen in a headless browser only.

**Never exercised: Studio's real window,** a real mouse wheel or touch pad in it, and a real drag out of this layout.

Review round 1 (2026-12-23):

- **Scrolling down from the top could meet a seam** (133 to 329 px free) where the user had been before a change of the layout or the sort. The grid lays out what it had
  drawn as soon as the change arrives, and only then does the page go to its top; the wall that came down from there met those blocks. A kept wall that is not on the page
  now gives way to it. Seen in the page, 7 columns: 600 pictures down in Grid, "Masonry", and down again past that place: 104 steps, the view never off, the most free
  space at a boundary 33 px (a quarter column is 46). The same with another sort: 18 px. Ten columns, from 620 pictures down: 24 px of 32.
- That a block which is not drawn keeps its layout when a picture of it changes its shape was held by no test. It is needed: what goes on from such a block may be in the view.
- **A flat picture in one column is a quarter of a column high** (31 px at the smallest size), since not every landscape picture gets two. "Not checked" and "Show" stuck out of such a
  tile, the "NSFW" badge lay behind the star, and in a video of one column the words lay under "▶ video". Found while repeating the checks, not by the review. A low
  tile leaves out what has no room: the words (the button's tooltip says why), "MKV", and in the lowest the name (the tooltip has it); the badge stands beside the star.
- **A masonry list that starts anew is drawn from its first block** (another layout, sort, filter or search; `StartsAnew`). With ten columns at 120 px, 270 pictures down, another sort,
  block 1 of the old place was within reach of the top, stayed drawn and never gave way: 169 px were free under block 0. The grid now forgets the old place, and the
  script goes to the top in the same task as the new markup. Seen frame by frame with visible scroll bars, five changes at 120 and 180 px: no frame with an empty wall, none away
  from the top, nothing but the first blocks drawn. After another sort the pictures at the top changed places once, when the sizes of those never seen before were read.
  Down from there past the old place, seven changes, the view never off and no seam: with ten columns the most free space at a boundary was 16 to 30 px (a quarter column is 32), with
  seven 18 and 44 px (46).
- A test goes through the list in random steps and holds that no tile on the page moves.

Review round 2 (2026-12-23):

- **Grouped by day a new start left most of the view blank for a moment:** it drew two blocks, which are two days, however small (10 pictures where 75 had been). It draws as many first
  blocks now as it takes to hold 240 pictures. In the page, days of 5 pictures, ten changes of the sort and the search at 120 and 180 px: before, one or two frames in eight of them in
  which the pictures filled only 52 to 73 % of the view; now none.
- "Not checked" was missing on pictures of one column 53 to 82 px high too, although only a video's mark is in its way there.

No seam where two walls meet (#97, 2027-01-02, plan `docs/superpowers/plans/2027-01-02-gallery-wall-seam.md`):

- **A block between two edges that stay fits both.** When a block is laid out downward, or as a group's first, and the one after it belongs to a wall that is on the page, its middle
  pictures are shared out so that the columns end where the wall below begins. What is left is taken up by these pictures being a little higher or lower than their
  shape, an eighth at most; the tile crops them by that much, as it does with every picture beyond 0.4 to 4.
- That only the side which is not on the screen gives way was ruled out: it moves the seam up to the group's first block, whose upper edge is fixed too, and there it is as big.

| Most free space beside a picture, in the page (1600 × 1000, 4,000 generated pictures, a debug build of each) | Before | Now | A quarter column |
|---|---|---|---|
| End, and up to the top, seven columns | 191 px | 46 px | 46 px |
| The same, grouped by month | 656 px | 46 px | 46 px |
| The same in a window of 3440 × 1300, 16 columns | 655 px | 47 px | 48 px |
| Two walls that meet after three jumps, four columns (300 px) | 586 px | 81 px | 82 px |

- Calculated, 300 walls for each of 15 cases: before, up to 2,118 px; now 0 to 20 px in the middle one and the quarter column at most. The pictures of the middle give 1.6 to 3.9 % in the middle case of a mixed
  gallery, 2 to 9 % in one of 2:3 and 3:2 (the more, the more columns), and never more than an eighth.
- The price: none of the pictures that take part in the fit is two columns wide. In a gallery with a third of landscape pictures or more, a fitted block has 70 to 80 % of the wide ones it would have elsewhere in seven columns, 60 to 75 % in ten, 46 to 62 % in 16 and 24 to 45 % in 24,
  where it is only five rows high. The reviews found that it lost all of them where the fit was sought to the last percent; each picture that loses its second column has to spare the others 0.3 % now.
- Known limit: of few landscape pictures among portraits more lose their second column, because each has the same small price (one in ten: 55 % stay wide in seven columns, 39 % in ten, 15 % in 16).
- Known limits, in very wide windows. In a gallery of 16:9 alone such a block has few wide ones from 17 columns on (23 %), and none in 22. Above some 12 columns very flat pictures (4:1) with a few
  very high ones can leave more than a quarter column free (1.75 columns at most in the reviews' made-up walls), and above some 25 ordinary ones can too (0.7 columns at 40).
- Frame by frame over more than 1,000 steps, plain and grouped, up and down, at 120, 180 and 300 px: no tile that stayed drawn moved, none overlapped, and the view was never blank.
- **Known, as before #97:** who scrolls so fast that the blocks are not drawn in time (some 5,000 px a second in the check) sees an empty block for a moment, and when it is laid out while it
  is in the view the pictures below it shift by what its height was estimated wrongly (62 to 332 px, as often without #97). Chromium has no tile to hold on to then.

### #82 Check my pictures

Decided and built as in its plan, `docs/superpowers/plans/2026-12-23-gallery-check-pictures.md` ("As built" at its end).

### #101 A rating says "safe" only for a picture that is known to be still

Decided and built as in its plan, `docs/superpowers/plans/2026-12-24-gallery-animated-imported-ratings.md` ("As built" at its end). It narrows what #75 decided about ratings: a
tagger sees the first frame alone, so "safe" of a picture that moves, or that nobody has looked at, does not count.

| Known limit | Why it stays |
|---|---|
| During the one pass after the update, pictures with a safe rating are blurred in SFW mode until they were looked at (8,000 files: 3 s). | Content filtering fails closed. |
| During that pass the question of "Check my pictures" can name more pictures than the run then looks at. | The question comes at once; the run waits for the look. |
| A rated picture that cannot be read is looked at again by every pass. | It may be readable by then; such a pass costs one read of the library. |
| A picture a cloud folder keeps online only stays "not checked" until it is on the PC, also when its rating says safe. | Looking at it would download it, and nobody asked for that. |
| A file Studio cannot read as a picture stays "not checked" until it changes or is tagged, also when its rating says safe. | Nobody knows what the window makes of it. |
| An animated picture with a safe first frame and an NSFW one behind it is "not checked", not NSFW. | Nobody looks at the other frames. |

### #83

Designed when its turn comes; the issue holds scope and rules.

## Open questions to the owner

1. **Unrated pictures in SFW mode** (decision 4): shown and counted, or hidden until the tagger or the user has rated them?
   **Answered on 2026-12-22: blurred, with a way to show them and a hint why** (#89).
2. **#82's licences:** ONNX Runtime and the tagger model `wd-vit-tagger-v3` are new dependencies. Their licences are
   to be read from the sources before #82 is planned (expected: MIT and Apache-2.0, not verified here).
   **Answered on 2026-12-23: yes, the plain package**, with two exceptions for what its notices name (`docs/third-party-licenses.md`).
3. **Video previews with FFmpeg** (left out above): wanted as an exception, or not?
   **Answered on 2026-12-23: not for now.** Built on 2026-12-30 with the pictures Windows makes (#93), so no exception is needed.
