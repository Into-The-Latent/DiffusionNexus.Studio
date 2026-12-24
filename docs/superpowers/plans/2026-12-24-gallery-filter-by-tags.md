# Gallery: filter by tags (#83)

Plan for issue #83 of `Into-The-Latent/DiffusionNexus.Studio`, milestone "Gallery". One issue, one PR, branch
`feature/83-gallery-filter-by-tags`.

**The branch starts from `feature/82-gallery-check-pictures`** ("Check my pictures", not merged when this was written;
it sits on `feature/99-unified-console`, pull request #100, not merged either). **Its own pull request is opened only
when both are in `main`,** with `main` as its base; the builder opens none.

## Goal

A **Tags** panel beside the Gallery's grid. It lists the tags of the pictures in view, each with how many of them carry
it. The user searches the list, ticks tags, and the Gallery shows the pictures that carry all ticked tags. The ticked
tags stand in a strip above the grid and can be removed there, also while the panel is closed. The line that says what
the filters hide names the tags' part, and every number agrees with the grid.

## What exists today (read before you start)

- **The issue:** #83 (scope and rules). The milestone design: `docs/superpowers/specs/2026-12-22-gallery-milestone-design.md`
  (line 63 and 886-888: this feature is "designed when its turn comes").
- **Old app, read-only reference** (`E:\Repos\DiffusionNexus`): `DiffusionNexus.UI/Views/GenerationGalleryView.axaml`
  (the "Advanced Search" panel 442-556, the "Filtered by:" strip 340-365), `ViewModels/GenerationGalleryViewModel.cs`
  (tag chips 1084-1178, the filter pass 1829-1915, counts 1943-1973), `ViewModels/TagCloudEntryViewModel.cs`. What it
  did: a 420 px panel on the right, a "Filter tags…" box, chips "name (count)" sorted by count, a click toggles, several
  tags = AND, a strip "Filtered by:" with a ✕ per tag and "Clear filters", nothing saved between sessions. What it did
  badly and is NOT copied: only the 200 most frequent tags could ever be reached; a chip's count ignored the other
  ticked tags; "long hair" did not find `long_hair`; the tag query ran in SQL without asking whether a rating still
  belongs to the file.
- **Studio's tag data** (#75, #82): tables `GalleryChecks` (`Id` AUTOINCREMENT, `PathKey` unique, …), `GalleryTags`
  (`Id`, `Name` unique), `GalleryCheckTags` (`CheckId`, `TagId`, `Confidence`; index on `TagId`); migration
  `src/DiffusionNexus.Studio.Data/Store/Migrations/20261222115200_AddGalleryChecksAndMarks.cs`. **No migration is
  needed.** `IGalleryMarks` (`src/DiffusionNexus.Studio.Data/Library/GalleryMarks.cs`): `GetAsync` loads ratings and
  marks only, `GetTagsAsync(path)` one file's tags, `SaveChecksAsync` deletes and re-inserts a check (so a re-checked
  file gets a NEW, higher `GalleryChecks.Id`), `Changed` after every mark, tagger batch (25 pictures or 10 s) and
  import batch. Measured size: about 30,600 ratings with 750,000 tags (25 per picture).
- **The session:** `src/DiffusionNexus.Studio.Electron/Services/Gallery/GallerySession.cs` (scoped, one per window):
  `Rebuild` (about line 1025, under `_gate`), `Basis`, `IdentityOf`, `ShowAllAsync`, `AddedIn`, `ChooseAsync`,
  `SearchAsync`, `MarkAsync`, the `View` getter (a mode switch and a mark rebuild synchronously on the caller's
  thread), `GalleryView`. `GalleryItem.Check` is null when the stored rating does not belong to the file as it is now
  (`GalleryNsfwRules.Belongs`): **tags count only for an item whose `Check` is not null.**
- **Filters and their numbers:** `src/DiffusionNexus.Studio.Core/Gallery/GalleryArrange.cs` (`Arrange`: sub-folders →
  kind → date → favorites → search, a file is counted once by the first filter that hides it; `GalleryFiltered`),
  `Services/Gallery/GalleryWords.cs` (`FilteredText` and the other sentences).
- **The page:** `Components/Pages/Gallery/GalleryPage.razor` (notes 232-327, toolbar, selection bar and grid 68-109;
  line 64's comment on why the toolbar stays when nothing is shown), `GalleryToolbar.razor`, CSS in `wwwroot/app.css`
  from `.gallery-page`.
- **Patterns to reuse:** the column beside a grid with ✕ and Esc: `Components/Pages/LoraViewer/LoraDetailPanel.razor`
  with `LoraViewerPage.razor` 85-99 and `.lv-main.with-detail` / `.lv-detail*` in `app.css`. A search box over a tick
  list with focus rules: `Components/Pages/LoraViewer/BaseModelFilter.razor` (rows are `label` + checkbox with `@key`,
  `@bind:get`/`@bind:set` for the text, where the focus goes when a row disappears).
- **Rules in `CLAUDE.md`** (read the sections): the Gallery's numbers ("Every number is a file… they add up", "A filter
  that is added needs its number there"), "The filters never see, count or name what SFW mode hides", "The page draws…
  `GalleryView.Shown`", "once per change… never in a render", "stays the same instance", the content mode, library
  access (own context per call, `LibraryNotOpenException`, a deferred read transaction for a read of several
  statements), "The log (Unified Console)", the test rules ("No test of it counts on the PC's speed").
- **Tests to follow:** `tests/DiffusionNexus.Studio.Electron.Tests/Components/Gallery/GalleryPageTests*.cs`
  (`EveryNumberAgrees`, `TheFilterLine_NamesEachFilterThatHides`, `ShowAll_…`, `WhenTheFiltersHideEverything_…`),
  `Services/Gallery/GallerySessionTests.cs` (`TheNumbersAddUp_WhateverIsChosen`,
  `InSfwMode_AFilterCountsNothingThatSfwModeHides`, `NothingNew_IsNotWorkedOutAgain`),
  `Components/LoraViewer/BaseModelFilterTests.cs`, `tests/DiffusionNexus.Studio.Core.Tests/Gallery/GalleryArrangeTests.cs`,
  `tests/DiffusionNexus.Studio.Data.Tests/Library/GalleryMarksTests.cs`, `Support/GalleryFixture.cs`,
  `Support/FakeGalleryMarks.cs` (and the second `IGalleryMarks` stand-in in `GallerySessionTests.cs`), `TestLog`.

## Decisions (all decided)

1. **Several tags mean AND.** A picture is shown when it carries every ticked tag. No OR, no "not this tag", no
   confidence slider, no grouping of tags by kind: the old app had none of them and the issue asks for none.

2. **The tags of all files are held in memory by one service for the whole app,** `GalleryTagIndex` (singleton, in
   `Services/Gallery/`, interface `IGalleryTagIndex`), because a mark and a switch of the content mode rebuild the view
   synchronously and must not ask the library.
   - It is empty until somebody needs it: the first time a window opens the Tags panel or holds a ticked tag. From then
     on it stays loaded until Studio ends (some megabytes; nothing unloads it).
   - It reads through ONE new method of `IGalleryMarks` (name it in the pattern of the others, e.g.
     `GetTagsAfterAsync(int afterCheckId, ct)`): in one deferred read transaction, every check with an `Id` above the
     given one with its path and its tag ids, the names of the tag ids the caller does not know yet (or simply all
     names: at most some ten thousand), and the highest check id seen. The first read passes 0. It throws
     `LibraryNotOpenException` like the others. `FakeGalleryMarks` and the second stand-in follow.
   - **It follows `IGalleryMarks.Changed` by reading only what is new** (checks above the highest id it has seen): a
     tagger run raises `Changed` every few seconds, and reading 750,000 rows each time would be waste. A re-checked
     file has a new, higher id and replaces what was held for its path. A check that was deleted without a new one
     needs nothing: its item has no belonging `Check` any more, so its tags do not count (decision 3). One read at a
     time; a `Changed` that arrives during a read causes one more read after it, never two at once.
   - Per path (compared with `OrdinalIgnoreCase`, as `GalleryKnowledge` does) it holds the tag ids as a sorted
     `int[]`; names are held once (`id → name`). It has a `Version` that rises with every read that brought anything,
     and an event `Changed`.
   - It never throws into a caller: a read that fails writes a warning, sets a state "could not be read" and tries
     again at the next `Changed` or when asked. While the library is not open it is "not ready".

3. **Tags count only where the rating counts.** A file's tags are those the index holds for its path **and only while
   `GalleryItem.Check` is not null** (the stored rating belongs to the file as it is now). A video, a picture that
   changed since it was checked, and a picture nobody checked have no tags. Therefore every count is made in C# over
   the session's items, never in SQL.

4. **The ticked tags are a filter of the session,** beside `_choices` and `_search`: an immutable set of tag NAMES with
   value equality (its own small type, e.g. `GalleryTagChoice`, ordinal, kept in the order they were ticked for the
   strip). **Kept per window, for as long as the window lives; not saved in the settings and not emptied when the page
   is left.** Reason: the old app kept them the same way, and a filter that comes back at the next start and hides
   most of the gallery was its worst trap. A name the index does not know (any more) matches no picture.
   - New entry points on `GallerySession`: tick / untick one tag, clear the tags (each rebuilds off the caller's thread
     as `ChooseAsync` does), and "the panel is open / closed" for this window (per window, never saved, like the
     Downloads panel's state).
   - The ticked tags and the index's `Version` are part of `Basis` (so new tags with an unchanged rating are worked out
     again, and the same again is not), of `IdentityOf` (another arrangement: the grid starts anew), of `ShowAllAsync`
     ("Show all" clears the tags too) and of `AddedIn`. `Dispose` leaves them.

5. **Where it stands among the filters:** sub-folders → kind → date → favorites → **tags** → search. `GalleryArrange.
   Arrange` gets one more question, asked only while tags are ticked ("does this item carry all of them"), and
   `GalleryFiltered` one more number, `WithoutTheTags`, in that place, part of `Total`. Tags come before the search
   because the search's own note computes its total from "shown + hidden by the search", which is only right while the
   search is the last filter.
   - `GalleryWords.FilteredText` gets its part: "1,204 without the ticked tag" / "… without the ticked tags" (one tag /
     several). Its place in the sentence follows the size, as for the others.
   - When the tags are what leaves nothing, the page's existing "all hidden" sentence and "Show all" apply; no new
     empty state.

6. **What a tag's number means: how many of the pictures shown right now carry it** (`GalleryView.Shown`, after the
   content mode, every filter, the ticked tags and the search). So the number beside an unticked tag is exactly how
   many pictures would be left after ticking it, and a ticked tag's number is the number of pictures shown.
   - The list offers every tag with a number above 0, and every ticked tag whatever its number (so it can be unticked).
   - The numbers are worked out in `Rebuild`, once per change and only while this window's panel is open, into the
     view (a field of `GalleryView`, e.g. the tags in list order with their counts, the same instance when nothing
     changed). Never in a render.
   - Order: ticked tags first, in the order they were ticked; then by number, highest first; equal numbers by name
     (ordinal, case ignored).

7. **SFW mode needs no new rule, the written ones do it.** "The filters never see, count or name what SFW mode hides":
   the numbers are made over `Shown`, so a tag that only hidden pictures carry is not in the list. A picture that is
   blurred as "not checked" has no tags. Tag words of pictures that ARE shown in SFW mode are shown as the viewer
   already shows them. One case is left and is decided like `BaseModelFilter` does it:
   - **A ticked tag that no picture carries among those the content mode leaves** (ticked in NSFW mode, then the switch
     to SFW) stays ticked and keeps filtering, **but is not named in SFW mode:** the list does not show it, and the
     strip shows one chip for all such tags, "1 tag not named in SFW mode" / "3 tags not named in SFW mode", whose ✕
     removes them. Back in NSFW mode they are named again. (Computed over the items after the content mode, before the
     other filters.)

8. **The panel.** A column on the right of the grid, about 300 px (`min(320px, 40%)`), built like `LoraDetailPanel`
   (an `aside` with a heading "Tags" and a ✕, Esc closes it and gives the focus back to its button). Not modal: the
   grid stays usable and takes the new width by itself.
   - **Opened by a real toggle button "Tags" at the end of `GalleryToolbar`** (`aria-pressed`; it shows the number of
     ticked tags when there are any: "Tags · 2"). No shortcut.
   - It sits beside everything below the toolbar and **outside** the `Shown.Count > 0` condition, so it stays (with the
     focus) when the ticked tags leave nothing.
   - Inside, from the top: a text box "Filter tags…" (`@bind:get`/`@bind:set`, narrows the list as one types, case
     ignored, **a blank and an underscore count as the same**, so "long hair" finds `long_hair`); one line that says
     what the list is, e.g. "312 tags in the 4,120 pictures shown"; the list: rows of `label` + real checkbox + name +
     number (`@key` = the name; names are shown as stored, with their underscores, as the viewer shows them).
   - **Every tag can be reached:** the list draws the first 200 rows of what matches, then a real button "Show 200
     more" (and says how many are not drawn). The text box searches all tags, not only the drawn ones.
   - Empty states, each one sentence in the list's place: the library is not open (the page's existing words for
     that); the tags are being read ("Reading the tags…"); they could not be read ("The tags could not be read. The
     console says why.") with a real button "Try again"; no shown picture has tags ("None of the pictures shown has
     tags yet. "Check my pictures" finds them." — text only, no second button for that job); nothing matches the text
     ("No tag matches."); only videos are shown ("Videos have no tags.").
   - A row that disappears while it has the focus (unticked, and its number is 0) gives the focus to the text box, as
     `BaseModelFilter` does.

9. **The strip above the grid,** between the toolbar and the selection bar, outside the `Shown.Count > 0` condition,
   only while tags are ticked (also with the panel closed): the words "Filtered by:", then one real button per ticked
   tag with its name and a ✕ (`aria-label` "Remove the tag long_hair"), then a real button "Clear tags". No count in
   the chips. Decision 7's chip stands in the same row.

10. **When the tags cannot be read while tags are ticked, the filter hides everything** (fails closed, as the old app
    did: showing everything would show what the user filtered away) and the page says so in its notes: "The tags
    could not be read, so the tag filter hides everything. Clear the tags to see the gallery." with the strip's "Clear
    tags" as the way out. While the index is still being read for the first time the same holds, with "Reading the
    tags…".

11. **The log** (`CLAUDE.md`, "The log (Unified Console)"; helpers of `Core/Logging/LoggerNotes.cs` only): a `Step`
    for the first read of the index ("Reading the gallery's tags: done in 0.8 s (750,000 tags of 30,600 pictures,
    10,412 words)"), Debug for each later read that brought something (counts), a warning where a read fails and the
    index goes on. A change of the ticked tags is one Debug line ("The tag filter changed (2 tags)") with the names in
    the DETAIL. **No message ever holds a tag name.** Tests with `TestLog`.

12. **Not changed:** the viewer's tag chips stay as they are (not clickable); the app's search box still searches file
    names only; nothing is saved in `galleryView`; no table, no migration.

## Out of scope

- OR, exclusion, a confidence threshold, tags grouped by kind, a rating filter (the content mode is the app's one
  switch), saved tag filters, clicking a tag in the viewer, tags in the search box.
- Issue #101 (the old app's ratings of animated pictures) and #97.

## Tasks

Each task: `dotnet build DiffusionNexus.Studio.slnx` (0 warnings), the tests named, commit, push.

1. **Data:** the new read of `IGalleryMarks` with its tests in `GalleryMarksTests` (everything from 0; only what is
   above an id; a re-checked file comes again with its new id and new tags; names; one transaction; "not ready"
   throws). Both stand-ins follow.
2. **The index** (`GalleryTagIndex`): lazy first read, following `Changed` by what is new, one read at a time, the
   failed read, the library not open, `Version` and `Changed`, the log lines. Tests on the stand-in marks, without
   sleeps (gates as `FakeGalleryMarks` has them). Registered as a singleton beside the Gallery's other services
   (`HostServiceCollectionExtensions`), and `DependencyInjectionTests` still resolves everything and reads nothing by
   itself.
3. **Core:** `GalleryArrange.Arrange` and `GalleryFiltered` with the tags' place and number; `GalleryArrangeTests`
   (the order, counted once, the numbers add up).
4. **The session:** the ticked tags, the panel's open state, `Rebuild` (the filter, decision 3's rule, the counts of
   decision 6, decision 7's unnamed tags, decision 10), `Basis`, `IdentityOf`, `ShowAllAsync`, `AddedIn`; the words
   in `GalleryWords`. Tests in `GallerySessionTests`: AND of two tags; a tag of a file whose rating no longer belongs
   does not count; the numbers add up whatever is chosen; in SFW mode nothing hidden is counted or named; a tag run's
   new batch changes the numbers without the rating changing; the same again is not worked out again; a mark and a
   mode switch with ticked tags; "Show all"; the index failing. Mutations per rule (in a scratch copy).
5. **The page:** the toggle in the toolbar, the panel, the strip, the notes; CSS in `app.css`. Tests in a new partial
   `GalleryPageTests.Tags.cs` and for the panel component: every number agrees with the grid; tick, untick, clear;
   the filter line names the tags' part; the text box (blank = underscore), "Show 200 more"; each empty state; the
   focus rules; Esc; the panel stays when nothing is shown; the strip without the panel. Mutations.
6. **Headless check and documents.** The built exe from a copy of the output with `DIFFUSIONNEXUS_STUDIO_DATA` on a
   scratch folder and generated pictures only. The tags come from a library the test prepares (write checks through
   Studio's own code in a small helper run or by a real "Check my pictures" run with the tagger file that already lies
   in the scratch folder of #82: `…\scratchpad\g82\`; no new download). Shown with numbers and screenshots: the panel
   open and closed at 1,000 px and at a wide window, two tags ticked (AND), the strip, the filter line, SFW mode with
   a tag ticked in NSFW mode, a gallery of 30,000 generated files with 25 tags each (how long the first read takes and
   how long a tick takes until the grid has followed: state both numbers). `CLAUDE.md` gets the feature's section (and
   line 702's sentence about when tags are read is brought up to date); "As built" at the end of this file.
   **Nothing may reach the real clipboard, Recycle Bin or mouse; never the owner's pictures.**

## Open points

None. If a decision turns out not to fit the code, stop and report instead of improvising.

## As built (2026-12-24)

All twelve decisions as written. What they left open, or what was found out while building.

### The data and the index

- `IGalleryMarks.GetTagsAfterAsync(int afterCheckId)` answers with `GalleryTagsRead` (files with their tag numbers, the names, the highest number). When nothing is
  new it reads no names. The names are always all of them: some ten thousand short words.
- `GalleryTagIndex.Current` is one immutable value (`GalleryTagsKnown`: status, version, files, names) that is replaced as a whole, so a view is never made of half a
  read. A read that brings something copies the table of files, about a millisecond for 30,000.
- A read that fails is said once in the log, not for every further try (the pattern of `FirstOfARow`), and once more when it works again.
- What was read before a failure is kept for the next try, but nobody relies on it until then: the status is "could not be read", and ticked tags hide
  everything (decision 10), also when only the newest batch is missing.

### The session

- `GalleryTagsView` is the part of the view about tags, and the only place that knows whose tags count, what the numbers are and what may be named. The two states "the
  ratings cannot be read" and "the library is not open" are states of the tags too: without the ratings no tag counts.
- `RefreshAsync` (Refresh, and the focus coming back) asks for tags that could not be read once more, as it does for the ratings.
- Two choices with the same tags ticked in another order are two values, because the page shows them in that order; `GalleryTagChoice.Identity` is the same for both,
  so the grid keeps its place.

### The page

- What the plan had no words for: "No picture is shown." where the list would count over nothing; "14 of 312 tags in the …" while a text narrows it; and
  while the library is not open the note says that the tag filter hides everything for that reason.
- The last button says how many it shows ("Show 50 more").
- **A double-click never ticks or removes a second tag.** A ticked row goes to the top and another one slides under the mouse, and so it is in the strip. Within
  400 ms no other row and no button of the strip takes a click, the Gallery's rule for stars. When the grid follows later than the second click, that one hits the same
  row and takes the tick back, as on any checkbox.
- **A tick moves its row, and the browser drops the focus of an element that is moved.** So the focus is given back to the row, not only (decision 8) to the text
  box when the row is gone. After a tag is taken off the strip it goes to the grid, unless something else has it.
- The box in a row shows what is ticked by now, not what the view was made for: it would flicker while the view is worked out.
- No JavaScript was needed: `dnShell.focusIfNone` was there.

### Measured, headless, on generated files

The built exe (Release) without Electron, 30,000 pictures and 40 videos; 29,500 pictures with 25 tags each (737,500), 10,413 words, 3,000 rated NSFW. The
library was written through `IGalleryMarks`.

- **The first read: 1.4, 1.5 and 1.8 s** in three starts (the log's own line); 1.9 s from the click on "Tags" until the list stands.
- **A tick until the grid has followed: 92 to 212 ms** in 20 ticks and unticks, from the click to the first frame with the new number. A switch to SFW mode with two tags ticked and
  the panel open: 81 ms.
- The panel is 320 px wide in a window of 1,600 px and 312 px in one of 1,000 px (the grid is 468 px then); nothing scrolls sideways. Showcase and Masonry
  take the new width by themselves.
- A real run of "Check my pictures" on 63 other generated pictures, with the panel open and one tag ticked: the grid and the numbers followed each batch by themselves.
- Known limits: with the panel open and tens of thousands of files a mark and a switch of the mode work the numbers out on the window's own thread, as they do
  everything else. The list jumps to its top when a tick reorders it.

### Review round 1

- **What was typed into the panel's text box goes with the switch to SFW mode:** it may be the name of a tag that mode does not name. No other change empties it.
- **A file's tags count only when they are of the very rating the session holds** (decision 3, narrowed): `GetTagsAfterAsync` gives each rating's file size and time, the
  index keeps them, and `TagsOf` compares them with `GalleryItem.Check`. Ratings and tags are read apart, so after a picture was saved over and checked again
  the old one's tags counted for the new one until the index had followed, in SFW mode too.
- **The focus stays in the panel whoever changes its list** (another window's switch of the mode, a batch of the tagger): the panel notes which row had it last, also while
  Studio's window is not in front (that only since review round 2: until then the row was forgotten as soon as the window lost the focus). The panel itself can have it as well (`tabindex="-1"`), so Esc closes it after a click on its heading.
- A first read that fails ends its step in the log. The index's tests wait for the word of a change, and "the index has not heard of the open library yet" has a test.
- **Ctrl+Shift+N leaves the focus in the panel** (one line in `shell.js`). Before it switches it leaves the field that has the focus, so that an edit in progress is saved, and
  the panel lost its focus by that. It no longer leaves a checkbox or the panel's text box: they hold nothing unsaved. A caption typed in a dataset is still saved by it (checked for a
  safe and for an NSFW version).
- **The selection bar takes no click within 400 ms after a tag was taken off the strip.** With its last tag the strip goes and the bar takes its place: the second click of a
  double-click hit "Select all N", and a selection of two pictures became one of all. `SelectionBar` has an optional `IgnoresClick` for its own two buttons, as
  `SelectableGrid` has one for its tiles, and the page asks the same for its tools in the bar. The "Mark as…" menu opens, and a pick in it is ignored.

### Review round 2

- **The panel forgets its row only when something else in it gets the focus.** The browser sends `focusout` also when the whole window loses the focus, though the row is still the
  active element: a switch of the mode in the undocked viewer's window, or a batch of the tagger while the user was in another program, left the focus nowhere. Checked in
  headless Edge with a page whose window was really in the background.
  - **Accepted:** when the user clicked an empty spot of the page, so that nothing has the focus, and the list of tags changes after that, the panel takes the focus.
- **No event that changes nothing draws the rows:** 0 renders for a step of the focus and for a key other than Esc. The panel handles its events as `SelectableGrid` does.
- **The text box takes the focus once per opening.** When all files went and came back (a drive), the panel was made anew and took the focus from wherever the user was typing.
- "Try again" leaves its focus to the text box when the tags come back by themselves.
- **Accepted without a change:** after "Check all pictures again" on an unchanged file, the old rating's tags count until the index has read the new one. They are the same picture's,
  so they name nothing that is hidden.
