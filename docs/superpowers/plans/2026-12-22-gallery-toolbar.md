# Plan: Gallery toolbar, sort, date range, groups, pictures or videos, tile size, search (#76)

Design: `docs/superpowers/specs/2026-12-22-gallery-milestone-design.md` (anti-goals; the table "What the old app has").
Branch `feature/76-gallery-toolbar`, on top of `feature/75-gallery-sfw-marks` until #74 and #75 are merged. One PR.

## Goal

The Gallery gets the old app's toolbar: sort, a date range, groups with headings, pictures or videos, "Include
sub-folders", a tile size slider, and the app's one search box narrowing the Gallery by file name. Every choice saves
itself. Whatever hides pictures is said with numbers, and one button shows everything again.

## Decided (do not reopen)

- **Everything is worked out in `GallerySession`, once per change, off the window's thread** (as `Shown` is today):
  the files of the list → the content mode (#75) → the user's filters → the sort → the groups. The page and its render
  never filter, sort or count over the list (about 32,000 files).
- **The unit of every number is a file of the enabled gallery folders, and the numbers add up:**
  all = hidden by SFW mode + hidden by your filters + shown. The header's count, "Select all N", the grid and the viewer
  are the shown ones. "Not checked" (#75) counts among the shown.
- **Order of the filters, for the numbers:** SFW mode first (its count is of all files), then the user's filters on
  what is left; each of those says how many it hides alone in the order: sub-folders, kind, date, search (a file is
  counted by the first filter in that order that hides it).
- **The search is the app's one search box** (`PageSearch`, CLAUDE.md "One search box"): the page registers for
  narrowing and draws no box of its own. Match rule, the old app's: the file name without its extension contains the
  text, case ignored. The text is not saved.
- **From other pages** the search list gets one row "Search your gallery for "…"" (group "Gallery", a hand-over entry
  as "Search Civitai for …" is): it opens the Gallery narrowed by that text. **No row per file** (the names are
  machine-made, there are tens of thousands, and a row per file would need the NSFW verdict outside the window's
  session). This narrows the issue's sentence "finds gallery pictures from every other page"; the PR says so.
- **Real controls:** dropdowns in the app's select look, a tick, a range slider. No clickable words.
- **Every choice saves itself** on change into `settings.json`, one object key `galleryView`; a missing or unknown
  value of one field is that field's default alone. First start: Newest first, All time, no groups, All, sub-folders
  on, tile size 180.
- **Dates are the file's creation time, in the PC's local time**, as the old app (`GenerationGalleryViewModel`: read its
  date filter and its grouping for the exact cut-offs and labels, and port them with their comments; where this plan and
  the old code differ, this plan wins and the difference is named in the report).
- **Groups use the shared grid's headings** (`HeadingBefore`, `GroupKeyBefore` with a key that does not hold the
  count), which the windowed mode already supports. No new grid markup.
- No new NuGet or npm package.

## Out of scope

Favourites only (#77), tags (#83), a folder picker filter, a custom date range, sort by size or by modified date,
remembering the search text.

## Tasks

Each task ends with `dotnet build DiffusionNexus.Studio.slnx` (0 warnings) and its tests green, then a commit and push.

### 1. Core: the choices and the arranging (`DiffusionNexus.Studio.Core/Gallery/`)

Plain code, tested without Blazor (`tests/DiffusionNexus.Studio.Core.Tests/Gallery/`):

- `GalleryViewChoices`: `GallerySort { NewestFirst, OldestFirst, NameAToZ, NameZToA }`,
  `GalleryDateRange { AllTime, Last10Days, Last30Days, Last3Months, Last6Months, ThisYear }`,
  `GalleryGrouping { None, Day, Week, Month, Year, Folder }`, `GalleryKinds { All, Pictures, Videos }`, and the record
  `GalleryViewSetting(Sort, Date, Group, Kinds, bool IncludeSubFolders, int TileSize)` with `Default` and
  `TileSize` clamped to 120…360 in steps of 20.
- `GalleryArrange` (static): from files (each with what the session knows: path, name, root, created, is video) and a
  `GalleryViewSetting`, a search text and "now" (local): the files that pass, in order, with each file's group
  (heading label, stable group key) and the four counts of what each filter hid. Rules:
  - Sub-folders off: only files that lie directly in their gallery folder (`FolderPaths.Same(directory, Root)`).
  - Date ranges: "Last 10 days" and "Last 30 days" from local midnight that many days ago; "Last 3 months" and
    "Last 6 months" from the same day of the month that many months ago, local midnight; "This year" from 1 January.
  - Name sort: by file name, then by path, both `OrdinalIgnoreCase`; with numbers in a name compared as numbers
    (`pic_2` before `pic_10`): use the comparer the Datasets or the LoRA Viewer use for names if there is one, else
    `StringComparison.OrdinalIgnoreCase` plain and say so.
  - Groups: Day ("Today", "Yesterday", else the date as the Recipes page writes its day headings: reuse
    `RecipeDateGrouper`'s wording or move its label code where both can use it), Week ("Week 51, 2026", ISO week and
    ISO week year), Month ("December 2026"), Year ("2026"), Folder (the file's folder relative to its gallery folder,
    led by the gallery folder's own name, `\` between: "output\portraits"; files directly in it: "output").
  - Order of the groups: date groups follow the sort when it is by date (newest group first, or oldest first), else
    newest first; folder groups A to Z, or Z to A when the sort is Name Z–A. Inside a group the sort decides.
  - A heading's text is the label and the count: "Today · 13". The group key is the label alone.
- Tests: each rule above with fixed "now" values, including a month end (31 March minus 3 months), the year's first
  day, ISO week 1 and 53, DST change days, files created in the future, an empty result, counts that add up for every
  combination in a small table-driven test, and that 32,000 files are arranged in under a second (a loose guard).

### 2. Settings

`galleryView` in `StudioSettings` / `JsonStudioSettingsStore`: read field by field (words as the other keys write
enums; a missing or unknown one is its default), written whole by `SaveGalleryViewAsync(GalleryViewSetting, ct)`. Every
implementer of the store interface gets it. Tests beside the `browseCivitaiFilter` / `galleryLayout` ones: round trip,
each field's unknown word alone, a file without the key, other keys untouched.

### 3. The shared grid's tile size

`SelectableGrid` gets `[Parameter] public int? TileSize { get; set; }` (px). Null: exactly as today. Set: in Showcase
the row height is this value (today's constant 180 is the default), in Grid the columns are at least this wide (a CSS
variable on the grid element that the `.sgrid-grid` rule reads with today's value as its fallback). The windowed mode
needs nothing new (it measures). Tests: no parameter = the same markup as before (the existing byte-for-byte test); a
value sets the tile style in Showcase and the variable in Grid. The style-sheet test of #74 keeps passing.

### 4. The session and the page

- `GallerySession`: holds the `GalleryViewSetting` (read once at its start with the layout, saved on each change
  through the store, a failed save keeps the choice for the session and is said like the layout's:
  "The view could not be saved: …"), the search text (from `PageSearch`), and builds the view with `GalleryArrange`
  after the content mode. `GalleryView` gets: the shown items in order, a heading and a group key per item that starts
  a group, the counts (`HiddenBySfw`, and per filter), `Pictures` / `Videos` of the shown. A new local day rebuilds the
  view (a `TimeProvider` timer at local midnight, as `RecipesSession` has; and when the page is shown).
  Slider moves change the tile size at once and save when the slider is released (`change`, not every `input`).
- `Components/Pages/Gallery/GalleryToolbar.razor`, its own row between the notes and the selection bar (pattern:
  `BrowseToolbar`): labelled selects "Sort", "Date", "Group by", "Show"; the tick "Include sub-folders"; the slider
  "Tile size" with its value as text. Each `select` is keyed so it always shows its value (CLAUDE.md, "Downloads go
  to", says why).
- `GalleryPage`:
  - registers for narrowing in `OnInitialized` (`PageSearch.Register`, a new `SearchKind.Gallery`, placeholder
    "Search your gallery…") and shows `SearchNote` while there is a text, as the LoRA Viewer does;
  - one line when the user's filters hide something (`.ga-filtered`), naming each filter that hides, with its number,
    and the button "Show all" that sets date to All time, show to All, sub-folders on and empties the search box
    (the sort, the groups and the tile size stay): e.g. "Your filters hide 29,208: 29,000 older than Last 30 days,
    208 videos." The words per filter: "{n} in sub-folders", "{n} videos" / "{n} pictures", "{n} older than
    {the range's name}", "{n} by the search";
  - when the filters hide everything: that line and "Nothing matches your filters." instead of the grid;
  - passes `HeadingBefore`, `GroupKeyBefore` and `TileSize` to the grid;
  - the place it keeps (`keepScroll`) belongs to one arrangement: another sort, grouping, filter or search starts at
    the top; the same arrangement keeps its place (identity = layout + the setting's words + the search text).
- The search list on other pages: `GallerySearchSource` (a singleton `ISearchSource`, pattern `CivitaiSearchSource`):
  one hand-over row "Search your gallery for "…"" in the group "Gallery" for a non-empty text that is no link; left
  out on the Gallery page itself; picking it opens `/gallery` with the text (`PageSearch.Open`).
- The viewer and the selection get the shown items as today; a filter change drops hidden items from the selection
  and moves or closes a viewer that showed one (the existing sentence for a hidden picture must not say "SFW mode"
  when a filter hid it: "{name} is hidden by your filters.").

Tests (`GalleryPageTests`, `GallerySessionTests`, a `GalleryToolbarTests`, `GallerySearchSourceTests`): each control
changes the grid and saves; the saved choices are back in a new window; a failed save says so; the numbers of the
header, "Select all N", the SFW note and the filter line add up to all files in a table of combinations; "Show all";
everything hidden; headings and their counts for each grouping; a filter drops hidden items from the selection; the
viewer's sentence; a new day regroups; nothing is arranged in a render (count the calls through a seam); typing
narrows after the box's wait and reads no folder and no library; the hand-over row and its absence on the Gallery
page; SFW mode: the filter line never counts or names what SFW mode hides. Mutations for: the numbers adding up, a
hidden item staying selected, the search matching the extension, a choice not saved.

### 5. A check in a real browser, without a window

With the recipe of #74/#75 (scripts in the session scratchpad the handoff names): 6,000 generated pictures with
creation times spread over three years, 40 nested folders, 50 videos, a few rated NSFW through a generated old
database. Assert in SFW mode: each sort's first and last tile; each date range's count against a count made by the
script from the files; each grouping's first three headings with their counts, and that scrolling to the end shows
the last heading; kinds; sub-folders off; the slider changes the tile size in both layouts and the list still scrolls
to its end with one press of End; a search text narrows, the line's numbers add up to 6,050 minus the SFW-hidden ones;
"Show all"; a reload brings every choice back; the hand-over row on the LoRA Viewer page opens the Gallery narrowed;
the number of `.sgrid-tile` elements stays below 1,300 in every arrangement. Screenshots (SFW mode, generated
pictures): the toolbar with groups by day, and the filter line.

### 6. Documents

`CLAUDE.md` ("Gallery": the pipeline and the numbers' rule, the saved key, the search's two parts; "One search box":
the Gallery registers; "Selection": `TileSize`), the design's "As built" for #76 with what differs from the old app.

## What "done" means

All tasks done, committed and pushed; build with 0 warnings; all tests green; script tests and the licence gate green;
the headless check's numbers in the report.
