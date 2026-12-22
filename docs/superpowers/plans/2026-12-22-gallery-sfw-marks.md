# Plan: Gallery in SFW mode, NSFW marks and content tags (#75)

Design: `docs/superpowers/specs/2026-12-22-gallery-milestone-design.md` (anti-goals, decisions 4 and 5). Branch
`feature/75-gallery-sfw-marks`, on top of `feature/74-gallery-page` until #74 is merged. One PR for the issue.

## Goal

SFW mode works in the Gallery. The import brings over what the old app's tagger found (a content rating and tags per
picture). SFW mode hides the pictures known to be NSFW and says how many; NSFW mode shows a badge on them. The user can
mark any picture or video "NSFW" or "Safe" and take the mark back, in the viewer and for a selection. The viewer shows a
picture's content tags.

## Decided (do not reopen)

- **The verdict:** the user's mark wins. Without one, a tagger rating that still belongs to the file decides: "general"
  and "sensitive" are safe, anything else ("questionable", "explicit", an unknown or empty label) is NSFW. This is the old
  app's `ContentRatingPolicy` (`E:\Repos\DiffusionNexus\DiffusionNexus.Domain\Services\ContentRatingPolicy.cs`), ported
  with its tests (`DiffusionNexus.Tests\Domain\ContentRatingPolicyTests.cs`) and its comments.
- **A rating belongs to a file as it was:** same size, and last-write time equal within one second. A changed file is
  "not checked" again. (Checked on real data: the old index's sizes and times match the files exactly.)
- **A file without mark and without a rating that belongs to it is "not checked" and counts as safe.** The owner's rule
  for local content (content-mode design, 2026-12-07) and the old gallery's rule. It lives in ONE place
  (`GalleryNsfwRules.UncheckedIsNsfw`, a constant, false), because the owner has been asked whether to turn it round.
  The page always says how many are not checked.
- **One switch for the whole app.** The Gallery gets no NSFW toggle or filter of its own. Everything goes through
  `ContentRules.Filter`. What SFW mode hides is never selected, counted as shown, opened or sent.
- **SFW mode never shows a picture while Studio cannot ask its library.** While the library opens, the Gallery in SFW mode
  waits ("Opening your library"); when the library is unavailable, the Gallery in SFW mode shows nothing but the sentence
  that says why. NSFW mode shows the files either way (the folders are the data).
- **The ratings and marks live in `studio.db`**, in a new migration, behind a public singleton service of
  `DiffusionNexus.Studio.Data`; no context outside that project (CLAUDE.md, "Library data"). Paths are compared in
  memory, `OrdinalIgnoreCase`, never in SQL.
- **The old database is only read**, from the import's snapshot copy. **Its tag tables are optional:** an old database
  without them is not "too old"; the step is skipped.
- **The import stays add-only:** a path Studio already has a rating for is skipped; a mark of the old app
  (`ImageRatingOverrides`) is taken only where Studio has no mark for that path.
- The marks are the user's data: nothing but the user (and the add-only import) writes or removes them.
- No new NuGet or npm package.

## Out of scope

Tagging in Studio (#82), filtering by tags (#83), clickable tags, sort and filters (#76). Deleting a picture's rating
with the picture (#79 does that). Videos get no tagger rating (the old tagger never saw them); they can be marked.

## Tasks

Each task ends with `dotnet build DiffusionNexus.Studio.slnx` (0 warnings) and its tests green, then a commit and push.

### 1. Core: the rule and the plain data (`DiffusionNexus.Studio.Core/Gallery/`)

- `GalleryNsfwRules.cs`:
  - `IsNsfwLabel(string? label)`: the port of `ContentRatingPolicy.IsNsfw` with `SfwRatingLabels`.
  - `const bool UncheckedIsNsfw = false;` with a comment that names the owner's rule and says this is the one place.
  - `GalleryVerdict Judge(DatasetMedia media, GalleryCheck? check, bool? mark)` → `GalleryVerdict(bool IsNsfw, GalleryVerdictSource Source, string? RatingLabel)`
    with `GalleryVerdictSource { Mark, Tagger, NotChecked }`. A check that does not belong to the file (size, time) is
    ignored: `NotChecked`. A video is never `Tagger`.
- `GalleryMarkModels.cs`: `GalleryCheck(string RatingLabel, double RatingScore, long FileSize, DateTime FileLastWriteUtc)`;
  `GalleryKnowledge(IReadOnlyDictionary<string, GalleryCheck> Checks, IReadOnlyDictionary<string, bool> Marks)` (both by
  full path, `OrdinalIgnoreCase`; `GalleryKnowledge.None` is empty); `GalleryTag(string Name, double Confidence)`.
- Tests `tests/DiffusionNexus.Studio.Core.Tests/Gallery/GalleryNsfwRulesTests.cs`: the old policy tests ported one to one,
  then: the mark wins both ways; a rating of another size or of a time two seconds off is not used; within one second it
  is; a video with a rating row is not judged by it; not checked is safe (through the constant).

### 2. Data: the tables and the service (`DiffusionNexus.Studio.Data`)

- Entities and configurations (follow `Tag`, `ModelTag`, `DismissedLegacyModel` and their configuration classes):
  - `GalleryChecks`: `Id`, `PathKey` (the full path in upper case, `ToUpperInvariant()`, unique index), `FilePath`,
    `FileSize`, `FileLastWriteUtcTicks` (long), `RatingLabel`, `RatingScore`, `CheckedAt` (through `UtcTicksConverter`),
    `Source` ("DiffusionNexus").
  - `GalleryTags`: `Id`, `Name` (unique index).
  - `GalleryCheckTags`: `CheckId`, `TagId` (the key is both), `Confidence`; deleted with their check.
  - `GalleryMarks`: `PathKey` (the key), `FilePath`, `IsNsfw`, `MarkedAt`.
  - `LegacyImports` gets `GalleryChecks` (int, 0 for old rows): how many ratings the run added.
- One migration, made with the command in CLAUDE.md ("Library data"): `AddGalleryChecksAndMarks`.
  `SchemaTests.Model_HasNoPendingChanges` must pass; the startup's backup-before-migrate applies as for every migration
  (a test that an existing database of the first migration is migrated with a backup, written like the existing one if
  there is one for the mechanism).
- `Library/GalleryMarks.cs`, public interface in the same file or beside `ILoraLibrary`, registered as a singleton in
  `AddStudioData`:

  ```csharp
  public interface IGalleryMarks
  {
      /// The ratings or the marks changed (an import, a mark). On any thread.
      event Action? Changed;
      /// Everything Studio knows, read in one read transaction. Throws LibraryNotOpenException while the library is not ready.
      Task<GalleryKnowledge> GetAsync(CancellationToken ct = default);
      /// Sets the user's mark for these paths; null takes it back. One transaction; raises Changed when something changed.
      Task SetMarkAsync(IReadOnlyCollection<string> paths, bool? isNsfw, CancellationToken ct = default);
      /// The tags of the rating that is stored for the path, strongest first; empty when there is none.
      Task<IReadOnlyList<GalleryTag>> GetTagsAsync(string path, CancellationToken ct = default);
  }
  ```

  Every method opens its own context and disposes it (the rule of the project). `SetMarkAsync` with 30,000 paths must
  not take minutes: one transaction, no query per path.
- Tests in `tests/DiffusionNexus.Studio.Data.Tests` on temp-file databases, as the library tests: round trips; a mark
  set, changed, taken back; paths that differ only in case are one path, also with an umlaut; `Changed` raised once per
  change and not for a call that changed nothing; not ready throws `LibraryNotOpenException`; tags come strongest first.

### 3. The import step

- `Legacy/LegacyGalleryReader.cs`: reads from the snapshot copy, through `ReadOnlyDatabase` as the other legacy reads:
  whether the tables `ImageMediaTagIndexes`, `ImageTags`, `ImageMediaTagAssignments` exist (`sqlite_master`), and the rows
  (path, size, last-write time, rating label, rating score, indexed-at; the tags with their confidence), and
  `ImageRatingOverrides` (path, IsNsfw) when that table exists. Date texts are the old app's (`LegacyDateConverter` shows
  how the importer reads them; the last-write time is stored as `yyyy-MM-dd HH:mm:ss.fffffff` UTC).
  **These tables are not added to `LegacyDbContext.RequiredColumns`.**
- `LegacyImporter.RunAsync`: after the models, a new phase `ImportPhase.ImportingGalleryRatings` (append it to the enum
  before the end states, check every `switch` over the enum and the import section's texts). It adds, in batches of
  1,000 pictures (250 since review round 1; each batch its own context and transaction): every old rating whose path Studio has no rating for,
  with its tags (tag names are created once); then the old marks for paths Studio has no mark for. Progress is reported
  as done of total pictures. A cancelled or failed step keeps the batches saved by then and ends the run as cancelled or
  failed, as the models do. An old database without the tables: the step does nothing and the run completes.
- `ImportRunSummary` gets `GalleryRatings` (int); the `LegacyImports` row stores it; `LegacyImportSection` shows it in
  the run's counts line ("… · 4,120 gallery ratings", left out when 0) and names the phase while it runs ("Bringing
  over the gallery's ratings · 3,000 of 4,120", in the style of the existing progress line).
- `IGalleryMarks.Changed` is raised when the step ended and after each batch (the Gallery then judges again).
- Tests in the Data tests, with the fixture the importer tests build the old database from (extend it with the three
  tag tables and the override table in the old app's shape: see
  `E:\Repos\DiffusionNexus\DiffusionNexus.DataAccess\Configurations\ImageMediaTagIndexConfiguration.cs` and its
  neighbours): ratings, tags and marks come over; a second run adds nothing; a path Studio has is skipped; a Studio mark
  is not replaced; an old database without the tables completes with 0; the old file is unchanged byte for byte (the
  existing guard); a cancel between batches keeps what was saved.

### 4. The Gallery knows what is NSFW

In `DiffusionNexus.Studio.Electron`:

- `GalleryItem` gets `GalleryVerdict Verdict` (replaced as one value, as its file) and implements two new viewer
  capabilities (task 5).
- `GallerySession` takes `IGalleryMarks`, `IStudioDatabase` and `IContentModeService`:
  - It reads the knowledge when the library is ready (and again on `IGalleryMarks.Changed` and on
    `IStudioDatabase.Changed`), off the dispatcher, one read at a time and at most one after it, and judges every item
    (`GalleryNsfwRules.Judge`) when the knowledge, the list or a file changed.
  - `GalleryView` gets what the page needs, **worked out once per change, never per render**: `Shown` (the items the
    content mode shows, through `ContentRules.Filter`), `HiddenBySfw` (count), `NotChecked` (count among the shown),
    `Pictures` and `Videos` among the shown, and `Knowledge` state (`Known`, `Opening`, `Unavailable` with its sentence).
    A mode switch makes a new view from memory.
  - `MarkAsync(IReadOnlyList<GalleryItem> items, bool? isNsfw)`: through `IGalleryMarks.SetMarkAsync`; a failure is a
    sentence for the page ("The mark could not be saved: …") and changes nothing on screen.
- `GalleryPage`:
  - The header's count, "Select all N" and the grid are of `Shown`. The grid, the selection and the viewer get `Shown`.
  - Notes: "{n} hidden by SFW mode" (the class and wording the other pages use: search for "hidden by SFW mode"), and
    `.ga-unchecked`: "1,400 pictures and 2 videos are not checked for NSFW." (in both modes, a kind with none left out; its
    first wording, "{n} not checked for NSFW yet", promised videos a check that never comes). The sentence of #74 ("Studio does not
    know yet which gallery pictures are NSFW…") goes.
  - SFW mode while the library opens: `LibraryWaiting` "Opening your library" instead of the grid. SFW mode with the
    library unavailable: "Studio's library could not be opened, so SFW mode cannot tell which pictures are NSFW: {reason}"
    instead of the grid. NSFW mode: the grid, with the note "Studio's library is not open: NSFW marks are not shown."
    while it is not ready.
  - When everything is hidden by SFW mode: the note with the count and "Nothing else to show in SFW mode." instead of
    the grid.
  - The selection bar gets one tool: `Mark as…` with the entries "NSFW", "Safe" and "As the tagger says" (the last one
    takes the mark back). Use the shared `DestinationMenu` if its entries fit (it is the bar's menu); if it cannot do
    plain entries, a small menu of the same look in `Components/Grid/`. Off while nothing is selected.
  - Keys on the grid (through `OnOtherKey`): none new.
- `GalleryTile`: in NSFW mode an NSFW item has the badge `chip nsfw` ("NSFW") in its corner (the class the other pages
  use); it renders when the item's verdict changed as well.
- The viewer's `whyGone` for an item SFW mode hid: the default sentence ("hidden by SFW mode") is right again for that
  case; keep the two sentences of #74 for a file that is gone and for folders that could not be read. `whyEmpty`: the SFW
  sentence again when SFW mode hides everything.

### 5. The viewer: the mark and the tags

- `Services/Viewer/ViewerItems.cs`: two capabilities, in the style of the existing ones:
  - `INsfwMarkItem { GalleryVerdict Verdict { get; } bool? Mark { get; set; } }` — "Can be marked NSFW or safe: the
    viewer shows the control. It only sets; the page that opened it saves." (as `IRateableItem`). **Read-only since review
    round 1:** the viewer asks (`ViewerSession.RequestMark`), and the session decides which mark counts.
  - `IContentTagsItem { IReadOnlyList<GalleryTag>? Tags { get; } }` — null: not loaded yet.
- `Components/Viewer/ContentPanel.razor` (beside `GenerationPanel`), shown when the item has one of the two:
  - a line that says what counts: "NSFW · your mark", "Safe · your mark", "NSFW · the tagger says explicit",
    "Safe · the tagger says general", "Not checked yet";
  - the control, real buttons in a `div.seg`: "Safe" | "NSFW", the one that is the user's mark is on; and a button
    "As the tagger says" that is there only while there is a mark. A click on the side that is already the mark does
    nothing (the old app's rule: it must not create a mark);
  - the tags as chips (`span.chip`), strongest first, at most 40, then "+ {n} more" as text; "No tags" when the list is
    empty; nothing while null. Not clickable.
- The page loads the tags of the picture the viewer shows (`IGalleryMarks.GetTagsAsync`) when the viewer opens or moves,
  and saves a mark the viewer set (`ViewerLink.Edited`), through the session. The page's rule for drawing the viewer
  again (`Viewed`) includes the verdict, the mark and the tags.
- In SFW mode a picture marked NSFW in the viewer is hidden at once: the viewer goes on to the next and says so with
  the existing sentence.
- The undocked viewer is another Blazor session reading the same `ViewerSession`: the panel works from the item's data
  only.

### 6. Tests of the page and the viewer

`GalleryPageTests`, `GallerySessionTests`, `ImageViewerTests` / a new `ContentPanelTests`, with a fake `IGalleryMarks`:

- SFW mode hides the NSFW items, the count line, "Select all N" and the note agree; NSFW mode shows them with the badge;
- a switch of the mode needs no read of the folders or the library, drops hidden items from the selection, and closes
  or moves a viewer that showed one;
- not checked: counted in both modes, shown in both;
- a mark from the bar: saved for every selected item, the grid follows on `Changed`; in SFW mode the marked ones go;
- "As the tagger says" takes the mark back; a failed save says so and changes nothing;
- the library opening and unavailable, in both modes, with the texts above; ready later: the page follows without the
  user doing anything;
- an import batch (`Changed`) judges again without reading the folders, and an unchanged verdict renders no tile;
- everything hidden: the text, no grid;
- the viewer panel: each line, the control's states, the click on the active side, tags at most 40 and "+ n more",
  "No tags", nothing while not loaded;
- a file that changed on disk is "not checked" again;
- mutation check for the rules that guard what is shown: break each once and see a test fail (SFW mode shows an NSFW
  item; a hidden item stays selected; the mark does not win; a rating of another file is used; the library opening
  shows the grid in SFW mode; the import replaces a Studio mark).

### 7. A check in a real browser, without a window

With the recipe of #74 (CLAUDE.md, "Gallery"; scripts of the earlier checks are in the session scratchpad the handoff
names): a generated gallery of about 2,000 small pictures, a scratch data folder, and an **old database made for the
check** (the importer tests' fixture builder, or SQL by hand) that rates 600 of them (200 "explicit", 100
"questionable", 200 "sensitive", 100 "general") with a few tags each. Run the import from the Settings page, then:

- SFW mode: 1,700 shown, "300 hidden by SFW mode", "1,400 pictures are not checked for NSFW."; the header count and "Select all"
  say 1,700; no NSFW-rated file's tile or address is in the page;
- NSFW mode: 2,000 shown, 300 badges reachable by scrolling;
- mark three selected safe pictures NSFW in SFW mode: they go, the counts follow; switch to NSFW mode: badges; take the
  mark back;
- the viewer on a rated picture shows its line and tags; mark it there; an undocked viewer cannot be opened headless,
  say so;
- "Import again" adds nothing.

Screenshots only in SFW mode and only of the generated pictures.

### 8. Documents

`CLAUDE.md`: "Gallery" gets the verdict, the one place of the unchecked rule, what the session works out once per
change, the library states in both modes; "Library data" gets the new tables, `IGalleryMarks` and the import step
(optional tables, add-only, marks never replaced); "The shell" → content mode: the Gallery's rule in the list of
modules. The design: "As built" for #75.

## What "done" means

All tasks done, committed and pushed; build with 0 warnings; all tests green; script tests and the licence gate green;
the headless check's numbers in the report.
