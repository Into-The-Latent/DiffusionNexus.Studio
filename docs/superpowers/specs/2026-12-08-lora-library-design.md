# DiffusionNexus Studio, slice 6: the LoRA library (own database, import, real LoRA Viewer)

Date: 2026-12-08. Status: approved by the owner on 2026-12-08, with the missing-files cleanup added at
approval.

## Intent

Studio is rebuilt next to the old Avalonia app (`Little-God1983/DiffusionNexus`), and the owner does not want
to reinvent what the old app already solved well. Claude reviewed the old app's Entity Framework layer on
2026-12-08 (`DiffusionNexus.DataAccess`, `DiffusionNexus.Domain/Entities`) against the owner's live database
(3,190 models, 26,557 preview pictures, 185 MB, of which 149 MB are thumbnails stored as BLOBs). The verdict,
and the owner's decisions on it (2026-12-08):

- **The table layout is good and is copied:** Model → Version → Files / Images / Trigger words, Creator, Tags,
  the one-to-one sync state; enums stored as text; filtered unique indexes on Civitai IDs; user data kept apart
  from rebuildable data. A few faults are fixed on the way (dead columns, case-sensitive paths, mixed-case
  hashes, a duplicated size, dates SQLite cannot compare).
- **Studio gets its own database and imports the old data once** (owner: "One own database is fine"). The
  old app's startup deletes migration records it does not know (`CleanStaleMigrationHistory`), so a shared
  file would break one of the two apps. The import never changes the old file.
- **Thumbnails become files in a cache folder,** served to the page by URL (owner: "Cache folder is good").
- **No repository and no unit of work** (owner: "Remove the repository and unit of work layer"). The old
  layer kept one context per view model for the whole session, which showed rows another part of the app
  had deleted and made every later save fail. In Blazor Server a scoped service lives as long as the window,
  so the same mistake would come back. Studio uses short-lived contexts and one query class per feature.
- **Settings live in `settings.json`,** never in a settings table (owner: "Settings, move to the settings
  JSON"). About 25 of the old app's 40 migrations only added a settings column.
- **The old startup "repair" code is not copied.** It stamps migrations as applied after any error, adds
  columns from hand-written lists and silences EF's model-drift warning. Only two parts are kept: the backup
  before migrating, and WAL mode.

The slice ends on screen with the **real LoRA Viewer** (owner: "please end it with a real LoRA viewer"). It
replaces the mock slice 6 that was planned, because real data is available. Its scope is **viewing only**
(owner: "Yeah, okay" to the proposed cut):

- **Cards:** thumbnail, name, base-model chips. Filtered by the one SFW switch, with "N hidden".
- **Finding:** search, base-model filter, sort.
- **Selection:** through the shared grid.
- **Card buttons:** the ones that need no Civitai call (copy trigger words, copy filename, open folder,
  open on Civitai).
- **Double-click:** a read-only detail view. Its preview pictures open in the image viewer.

**How the import starts** (owner, 2026-12-08):
- It starts from the **empty LoRA Viewer grid**. There is **no pop-up**: the import offer is painted on the
  grid itself, and the grid is clickable (owner: "paint it on the grid. Makes the grid clickable").
- **Settings** gets a section to import again.
- **"Import again" adds only new LoRAs** (owner: "add only new ones"). It never changes a LoRA that Studio
  already has.

## Goals

1. Studio has its own SQLite database with the cleaned-up schema, created and migrated at startup without
   ever blocking the app.
2. One click on the empty grid imports the old library. The old file stays byte-for-byte unchanged, and
   progress shows on the grid while cards fill in.
3. The LoRA Viewer shows the imported LoRAs as cards, fast enough with the owner's library (1,815
   cards, from 3,190 imported models).
4. Thumbnails load from Studio's cache folder by URL; pictures that only exist on Civitai load from its CDN.
5. "Import again" in Settings adds LoRAs that are new in the old app and leaves the others alone.
6. The data-access rules hold everywhere: no database context outside the Data project, no context that
   outlives one operation, no migration stamped by hand.

## Non-goals (this slice)

- Editing anything: name, base model, category, thumbnail, trigger words, the user's SFW / NSFW rating.
- Deleting a LoRA or any file on disk. (Removing library entries for files that are **already gone** is in
  scope: see "Missing files" below.)
- Any Civitai API call: metadata sync, the update check and "+N versions", downloads. (Loading a picture from
  Civitai's CDN by its stored URL is not an API call and is in scope.)
- Scanning the LoRA folders for new files. Until that slice, the library grows only through the import.
- The duplicate finder, the LoRA Sorter, the masonry layout (slice 7), video playback, remembering the
  search text and the sort order between sessions, LoRAs in the Ctrl K search. (The base-model filter is
  saved with "Save filter": see "As built". The sort order is saved since #30. LoRAs in the search came with #29, which also replaced the viewer's own
  search box: `2026-12-13-one-search-box-design.md`.)
- Importing the image tag index and the rating overrides (they come with the Gallery slice).
- A real Settings page. Only the new "Data from DiffusionNexus" section is real; the rest stays a mockup.

## Anti-goals (a failure even if it technically works)

- The import writes to, locks or migrates the old database, or makes the running old app wait.
- A database context injected into a component or kept in a service field: the long-lived-context bug again.
- A migration marked as applied without having run, or a failed migration that Studio patches around
  silently.
- NSFW cards or pictures visible in SFW mode, or blurred instead of hidden; unrated counts as hidden.
- VAEs, text encoders, ControlNets and upscalers shown as LoRAs.
- A pop-up or dialog for the import offer.
- A second "Import again" that changes a LoRA Studio already has, or adds one twice.
- The user's real library (paths, names, keys) committed to this public repository, in fixtures or tests.

## Approaches considered

| Part | Picked | Ruled out, and why |
|---|---|---|
| Reading the old database | A small read-only EF model of the old tables inside Studio, reading a snapshot copy, converted in C# | Plain SQL `INSERT … SELECT` across attached files: fast, but thumbnails cannot be written out as files in SQL and the cleanup becomes string-built SQL. Referencing the old `DataAccess` project: brings the repair code and its package versions along. |
| Where the code lives | A new project `DiffusionNexus.Studio.Data` | Inside Core: Core stays framework-free (CLAUDE.md), and database packages do not belong there. |
| Grid data | One query returning one small row per card; search, filter and sort in memory | Paging from the database: only worth it at far larger libraries, and it makes search and filters slower to build. The old app's cost was loading every model's whole graph, not the number of rows. |
| Thumbnails | Files in a cache folder behind one picture endpoint | BLOBs in the database: 80% of the old file; every backup copies them; needs the "not loaded" sentinel and hand-copied projections. |

## Decided

### The Data project

- **New project:** `src/DiffusionNexus.Studio.Data` (`net10.0`, Nullable + ImplicitUsings, like the others).
  - It references Core.
  - Packages: `Microsoft.EntityFrameworkCore.Sqlite` and `Microsoft.EntityFrameworkCore.Design` (private
    assets), both 10.0.x.
  - A design-time factory makes `dotnet ef migrations add` work.
- **New test project:** `tests/DiffusionNexus.Studio.Data.Tests` (xUnit 2.9.3, FluentAssertions 7.2.2).
- Both projects go into `DiffusionNexus.Studio.slnx`, and the Electron project references Data.
- **Licence gate:** the new packages (EF Core and Microsoft.Data.Sqlite: MIT; SQLitePCLRaw: Apache-2.0;
  the native SQLite library: public domain) must pass `Generate-ThirdPartyNotices.ps1 -Check`, and
  `PACKAGE-INVENTORY.md` is regenerated. If any of them needs an entry in `exceptions.json` or a change to
  the allow-list, **stop and ask the owner** (CLAUDE.md: any exception is the owner's decision).
- **Visibility is the guard against the long-lived-context bug.** These are `internal`, with
  `InternalsVisibleTo` for the Data tests only:
  - `StudioDbContext`;
  - the entities;
  - the legacy context.

  The Electron project therefore *cannot* name a context. It gets only public, stateless services that
  return plain data objects.
- **Registration:** `AddStudioData()` (pattern: `CoreServiceCollectionExtensions.AddStudioCore`) registers:
  - `AddDbContextFactory<StudioDbContext>`;
  - the public services, as singletons. Every method creates its own context with
    `await factory.CreateDbContextAsync(ct)` and disposes it before it returns.
- **Paths:** extend `StudioPaths` (Core) with:
  - `DatabaseFile` = `%LocalAppData%\DiffusionNexus.Studio\studio.db`;
  - `ThumbnailFolder` = `%LocalAppData%\DiffusionNexus.Studio\cache\thumbnails`.

  Tests pass their own temp paths in and never touch these.
- **Connection string:** `Data Source=<path>;Mode=ReadWriteCreate;Default Timeout=30`. WAL is set once
  after migrating (`PRAGMA journal_mode=WAL`), as in the old app.

### The schema (one `InitialCreate` migration)

The old entities are copied with these changes. Table names stay as in the old app (`Models`,
`ModelVersions`, `ModelFiles`, `ModelImages`, `TriggerWords`, `Creators`, `Tags`, `ModelTags`,
`ModelSyncStates`), so old and new are easy to compare.

**Rules for every table:**
- **Dates:** every `DateTimeOffset` is stored as a UTC number. A model-wide convention in
  `ConfigureConventions` uses `DateTimeOffsetToBinaryConverter`, so SQLite can compare and sort dates in a
  query. `Model.LastCheckedForUpdatesUtc` becomes a `DateTimeOffset?` too.
- **Enums** are stored as text with a max length, as in the old configurations.
- **Each table** gets its own `IEntityTypeConfiguration`, applied with `ApplyConfigurationsFromAssembly`.
- **Audit fields:** `CreatedAt` / `UpdatedAt` are filled in by a `SaveChangesAsync` override (copied). The
  importer sets the old values explicitly, and the override only fills `CreatedAt` when it is still default.
- **No display properties on entities:** no `SizeDisplay`, `TriggerWordsText`, `IsPortrait`, `PrimaryImage`
  and the like. What the page needs is computed in the query services or in Core.

**`Models`** keeps every old column, minus nothing, plus:
- `LegacyId` (`int?`, indexed): the old app's `Models.Id`, used to recognise an already imported row.

**`ModelVersions`** drops the dead `BaseModel` column (#553). Everything else stays, including
`BaseModelRaw` and the statistics.

**`ModelFiles`:**
- `LocalPath` uses `NOCASE` collation and is indexed (Windows paths ignore case).
- `HashSHA256` is stored lower case: the importer lower-cases it, and `HashSHA256` gets a value converter
  that lower-cases on write. The other hashes stay as Civitai sends them.
- `SizeKB` is dropped; `FileSizeBytes` (`long?`) remains. When an old row has no `FileSizeBytes`, the
  importer computes `round(SizeKB × 1024)`.
- The scan results, `IsLocalFileValid` and `LocalFileVerifiedAt` stay.

**`ModelImages`:**
- Dropped:
  - the dead `IsNsfw` and `NsfwLevel` text columns (#631);
  - `ThumbnailData` (it becomes a file);
  - `LocalCachePath`, `IsLocalCacheValid`, `CachedAt`, `CachedFileSize`: never filled in the owner's
    database.
- Kept: `NsfwRating` (int, the Civitai bitmask; the old app named the C# property `NsfwLevel`), `Url`,
  `MediaType`, size, `SortOrder`, generation metadata, statistics, `ThumbnailWidth`, `ThumbnailHeight`,
  `ThumbnailAttemptedAt`, `ThumbnailFailure`.
- New: `ThumbnailFile` (`string?`, max 100): the thumbnail's file name inside `ThumbnailFolder`, for example
  `3f2a….webp`. Null means there is no stored thumbnail.

**`ModelSyncStates`, `Creators`, `Tags`, `ModelTags`, `TriggerWords`:** copied as they are.

**`LegacyImports`** (new): one row per import run, for the Settings section.
- When: started and finished.
- Where from: the source path.
- What came over, counted: LoRAs added, LoRAs skipped as already present, pictures and thumbnails written.
- An outcome: `Completed` / `Failed`, plus an error message.

**`DismissedLegacyModels`** (new): `LegacyId` (primary key) and `DismissedAt`. These are old model IDs the
missing-files cleanup removed, so "Import again" does not bring them back.

**Not created:** a settings table, the tag index tables, `ImageRatingOverrides`, `InstallerPackages`,
`DisclaimerAcceptances`.

### Creating and migrating at startup

`IStudioDatabase.InitializeAsync()` runs in `Program.cs` after the settings are loaded and before
`app.Run()`.

1. **Nothing pending:** it only sets WAL.
2. **Migrations pending and the file already exists:** it first makes a consistent copy,
   `studio.db.before-<first pending migration id>.bak`, with SQLite's backup API
   (`SqliteConnection.BackupDatabase`). Then it migrates. A brand-new file gets no backup (the old app's
   `PreMigrationBackup` rule).
3. **If migrating throws:** the file is restored from that copy and the error is kept.
   `IStudioDatabase.Status` becomes `Unavailable` with the message. Nothing is stamped, no column is added
   by hand, and no warning is silenced.
4. **The app still starts** (no startup deadlock). Every page that needs the library says "Studio's library
   could not be opened: <message>" instead of its content. The Updates page still works, so a fixed version
   can arrive.

### Importing from the old app

A singleton `LegacyImportService` (public; it follows the pattern of `Updates/UpdaterLog`) holds the one
import state that the grid and Settings both show. It raises a `Changed` event, and pages re-render
through `InvokeAsync`. Only one import runs at a time: a second start while one runs is ignored.

**Finding the old database.**
- The `legacyDatabasePath` key in `settings.json` wins when it is set.
- Otherwise the default is used: `%LocalAppData%\DiffusionNexus\Data\Diffusion_Nexus-core.db`.
- The store gets `SaveLegacyDatabasePathAsync` (one field per call, like the existing saves) and
  `StudioSettings` a `LegacyDatabasePath` property.

**Looking before importing.** `ProbeAsync()` answers one of these:
- `Found`, with counts of LoRAs and pictures;
- `NotFound`;
- `TooOld`: a column the importer reads is missing. The page then says "Open DiffusionNexus once so it
  updates its database, then import." The check is `PRAGMA table_info` for exactly the columns the legacy
  model maps.
- `Unreadable`, with the message.

The probe opens the old file with `Mode=ReadOnly` and runs `COUNT` queries only.

**Reading.**
- **Copy first.** The import first copies the old database to a temp file with SQLite's backup API,
  opening the source `Mode=ReadOnly`. It then reads only that copy, so the old app is never locked or
  slowed and the snapshot is consistent even while it writes.
- **The temp copy** is deleted at the end, also on failure.
- **The legacy context** (`LegacyDbContext`, internal) maps only the old columns the importer needs, with
  the old table names. Its entities are separate small classes, not Studio's entities.

**What counts as "already in Studio"** (the add-only rule). The run reads Studio's state **once, before
the first batch**. It compares every old model against that state only, never against rows the same run has
added. The old database's own duplicates (rows sharing a path or a hash) are therefore all brought over as
they are; the card rules above decide what is shown. A first import skips nothing, and the result does not
depend on where batches split.

An old model is skipped when Studio held any of these before the run:
- a model with `LegacyId` equal to its `Id`, or that ID in `DismissedLegacyModels` (removed by the
  missing-files cleanup);
- a file whose `LocalPath` equals one of the old model's file paths (case-insensitive);
- a model whose `CivitaiId` equals the old model's, or a version whose `CivitaiId` equals one of the old
  model's version IDs. Those columns are unique, so without this rule a single such model would fail its
  batch on every retry, for good.

A matching hash alone is **not** a reason to skip. The same file copied into a second folder is a second
install, and the owner's database has 213 hashes shared by more than one model. A skipped model is not read
further, not compared and not changed. If a batch still fails, the import stops with the message (the
"Failed" state) and keeps the batches already saved.

**What is imported.**
- **All old models**, including VAEs and text encoders. The LoRA Viewer filters them out, and later slices
  show them elsewhere.
- **For each model, its whole graph:** creator (reused by username, case-insensitive), tags (reused by
  normalized name), versions, files, images, trigger words and sync state.
- **Kept exactly as they were:** `IsUserEdited`, `UserNsfwRating`, `OriginalNsfwRating` and `UserCategory`.
- **Thumbnails.** An old image with a non-empty `ThumbnailData` is written as a file named
  `<new GUID>.<jpg|webp>`, chosen by the old `ThumbnailMimeType` (anything else: `.bin`, and the picture
  endpoint serves it as `application/octet-stream`). The file is written before its batch is saved. If the
  batch fails, the batch's files are deleted.

**Batches and progress.**
- **Batches:** 100 old models per `SaveChangesAsync`, each batch in its own transaction, with a fresh
  context per batch, so memory stays flat.
- **Progress:** after each batch, the progress (`n of N LoRAs`, the phase) and a `BatchCommitted` signal are
  published. The grid then reloads its cards, so they fill in during the import.
- **Cancel:** the import can be cancelled from the grid surface and from Settings. Batches already saved
  stay, and the next import adds the rest (the add-only rule makes that safe).

**Settings brought over** (only into keys that are still absent in `settings.json`, the same add-only
rule):
- the LoRA source folders, image gallery folders and base model folders (path, enabled; base model
  folders also `isDefault`), in their old `Order` as list order;
- the dataset storage path and the dataset categories (name, description, `isDefault`), in their old
  `Order` as list order;
- the encrypted Civitai and HuggingFace keys.

The keys are copied as the encrypted text, unchanged. The old app encrypts them with Windows DPAPI for the
current user, without extra entropy (`DiffusionNexus.Infrastructure/Services/SecureStorageService.cs`), so
the same Windows user can decrypt them later in Studio. Nothing in this slice decrypts them, so no
cryptography package is added.

Each list gets its own store save method and `StudioSettings` property. The card query reads `loraFolders`;
the other keys are read only by the Settings section's summary in this slice. Key names (camelCase, as the
existing keys):

| Key | Contents |
|---|---|
| `loraFolders` | list of `{ path, enabled }` |
| `galleryFolders` | list of `{ path, enabled }` |
| `baseModelFolders` | list of `{ path, enabled, isDefault }` |
| `datasetStoragePath` | text |
| `datasetCategories` | list of `{ name, description, isDefault }` |
| `civitaiApiKeyProtected` | the DPAPI text |
| `huggingfaceApiKeyProtected` | the DPAPI text |
| `legacyDatabasePath` | text |
| `loraViewerBaseModels` | list of base model names (the LoRA Viewer's saved filter; not imported, written by "Save filter") |
| `loraViewerSort` | `NameAsc`, `RecentlyAdded` or `RecentlyPublished` (#30; not imported, written on every change of the sort menu) |

**The log of the run:** one `LegacyImports` row per run, completed or failed.

### Pictures: one endpoint

`GET /library/images/{imageId:int}?size=thumb|full` is a minimal API in the Electron host (registered next
to `MapRazorComponents`). It reads the picture's row through a Data service. It **serves only pictures that
exist in the database, by ID, never a path from the request.**

- **`thumb`, in this order:**
  1. the thumbnail file (with `Cache-Control: max-age=31536000, immutable`, because the GUID name never
     changes);
  2. else a local preview (`Url` starting with `file://`): that file, when it exists;
  3. else a web picture: a 302 redirect to Civitai's CDN thumbnail URL. Copy `CivitaiImageUrls`
     (`DiffusionNexus.Service/Services/Sync/Thumbnails/CivitaiImageUrls.cs`, 78 lines) into Core: its 450 px
     transform for stills, and its poster transform when `ModelImage.IsVideoLike` (copied too) says video;
  4. else 404.
- **`full`:** a local file, or a redirect to the original web URL (a poster for video; playing video is a
  non-goal). Else 404.

Content types come from the file extension. A missing file is a 404, never an exception page. Cards and the
image viewer show "No preview" for a 404.

### The LoRA Viewer page

`Components/Mockups/LoraViewerPage.razor` is deleted. The real page is
`Components/Pages/LoraViewer/LoraViewerPage.razor` (route `/lora-viewer`, the same sidebar entry in
`NavItems`). The mock-page tests that name it are updated.

**Cards** come from `ILoraLibrary.GetCardsAsync()` (public, in Data), one query plus in-memory grouping.
These rules copy the old viewer's tile building (`LoraViewerViewModel.BuildPerLocationTiles`, fed by
`ModelFileSyncService.LoadCachedFilesAsync`), because the old app settled them with the owner:

- **Which files count as installed:**
  - a non-empty `LocalPath`;
  - not verified missing: a file with `IsLocalFileValid == false` and a `LocalFileVerifiedAt` is left out.
    1,138 of the owner's 3,309 file rows are such ghosts;
  - lying under an **enabled** folder of `loraFolders` in `settings.json` (case-insensitive prefix, the
    longest matching folder wins). When `loraFolders` is empty or missing, every installed file counts.
- **Rows sharing a path:** when several model rows point at the same `LocalPath` (78 paths in the owner's
  database), only the most recently verified row counts.
- **Only the LoRA family:** the file's model type is `LORA`, `LoCon`, `DoRA` or `Unknown` (the old
  `ModelFileSyncService.IsLoraFamily` set). VAEs, text encoders, ControlNets and upscalers are left out.
- **Grouping:** one card per **Civitai model page and LoRA folder** (old #380). A model without a page ID is
  grouped by its own ID. A LoRA kept in two LoRA folders is two cards, each acting on its own folder's file.
  The owner's database gives **1,815 cards** this way (1,801 by page alone).
- **The card's shown version** is the newest installed version by `PublishedAt`, then by `CreatedAt`.
- **The card's picture** is that version's primary picture. The rule is copied from
  `ModelVersion.PrimaryImage`: the first non-NSFW still, then any still, then any non-NSFW, then any.
- **A card is a class** (`LoraCard`) with a `Key` (`page:<id>|<folder>` or `model:<id>|<folder>`, folder
  lower-cased), and `Equals` /
  `GetHashCode` compare the key only. The selection model needs the same item for the same LoRA across
  reloads.

  It carries:
  - the name, the base models (the distinct `BaseModelRaw` of its installed versions; empty or `???`
    counts as "Unknown");
  - the picture's image ID;
  - the trigger words of the shown version;
  - the primary file's name and full path;
  - the Civitai page ID and version ID;
  - the added date (the oldest `CreatedAt` of its models) and the published date;
  - the NSFW verdict.

**NSFW: the old rule, ported to Core** as `Core/Library/LoraNsfwRules` (framework-free, plain inputs):
`NsfwPolicy.IsSafe`, `IsNsfwImage`, `Judge` and `JudgeCivitai` from
`DiffusionNexus.Domain/Services/NsfwPolicy.cs`, with the same outcomes.
- The user's rating wins: the first non-null `UserNsfwRating` among the card's models.
- Then the creator's flag, then the shown picture's Civitai rating.
- An unrated card is hidden (owner rule from slice 3, as old #631).
- `IsNsfw` for `ContentRules.Filter` is `verdict.IsHidden`, and the page shows "N hidden by SFW mode".

The old tests for these rules are ported along with the rules.

**The page:**
- **Header** (`SectionContent`): the crumb "LoRA Viewer", the search box, the "Base Model" filter button,
  the sort menu and the Grid / Showcase switch. Showcase uses the picture's aspect ratio.
- **Search:** case-insensitive, matching the name, any trigger word or the file name. It updates while
  typing, debounced to 200 ms.
- **Base-model filter:** one "Base Model" button in the header, with a count of the base models that are on.
  It opens a panel with a search box and a tick list of every base model among the visible cards, "Unknown"
  last. Several may be on, and a card matches when it has any of them. The panel always says how many are on
  ("3 of 38 selected"), "Unselect all" removes the ticks the user can see, and "Show only selected" narrows
  the list to the ticked ones (it goes off by itself when nothing is ticked, and with the panel). The ticks
  are kept in every mode: SFW hides a tick it cannot show, and does not list it, count it or filter by it;
  back in NSFW it is ticked again. A "Save filter" button under the list saves the selection as it is (also
  the ticks SFW hides; names no LoRA has any more are dropped) in Studio's settings file under
  `loraViewerBaseModels`, and the viewer opens with it the next time; an empty selection removes the key.
  The button is off while the selection is what is saved; the note beside it says "Saved filter" when it is
  and something visible is ticked, and "Could not save the filter" after a failed save while the button is
  still on. "Show only selected" and the search text are not saved; the sort order saves itself (#30).
- **Sort:** Name A–Z (default), Recently added, Recently published.
- **Grid:** `SelectableGrid<LoraCard>` with `SelectionBar` (frame only, no module tools in this slice).
- **Tile:**
  - the picture, `<img loading="lazy">` from `/library/images/{id}?size=thumb`, or "No preview";
  - the name;
  - the base-model chips;
  - "N versions" when more than one is installed.
- **Card buttons,** each inside `TileTool`, shown on hover:
  - **Copy trigger words:** the shown version's, joined with ", " through the existing `IClipboard`. The
    button is disabled when there are none.
  - **Copy filename:** the primary file's name without its extension, through `IClipboard`.
  - **Open folder:** the file selected in Explorer, through Electron's `Shell.ShowItemInFolderAsync`
    behind a small host interface. Outside Electron (tests, the browser) it does nothing, checked with
    `ElectronDetection.IsActive`.
  - **Open on Civitai:** `https://civitai.com/models/<pageId>?modelVersionId=<versionId>` through
    `Shell.OpenExternalAsync`, behind the same interface. It is disabled without a page ID.
- **Speed.** The grid renders every visible card, with `content-visibility: auto` on tiles and lazy images.
  The check (see Tests) is the owner's library. If a click on a tile does not visibly respond within about
  150 ms there, the builder **stops and reports** instead of adding virtualization on its own. Row
  virtualization in `SelectableGrid` affects every grid and is a decision for the session model and the
  owner.

**The painted import surface.** It is shown *instead of the grid* while Studio has no LoRA cards at all. It
is one large clickable area (`role="button"`, Enter / Space work too), not a dialog:

| State | What the surface says | Click |
|---|---|---|
| Found | "Bring over your library from DiffusionNexus" · "3,190 LoRAs · 26,557 preview pictures found" · "DiffusionNexus itself stays untouched." · "Click anywhere here to import" | starts the import |
| Importing | "Importing… 1,200 of 3,190" with the phase (copying the database / LoRAs / settings), and a Cancel link | none (Cancel only) |
| Not found | "No DiffusionNexus library found at <path>." · "Choose its location in Settings." with a link to `/settings` | none |
| Too old | "Open DiffusionNexus once so it updates its database, then come back." | checks again |
| Failed | "The import stopped: <message>" · "Click to try again" | starts the import |
| Library unavailable | "Studio's library could not be opened: <message>" | none |

While importing, cards appear behind the progress text as batches commit. Once Studio has at least one
card, the page shows the grid, and from then on the import lives in Settings only.

### Missing files: a list and a cleanup

Owner, 2026-12-08, on leaving missing files out of the grid: "there needs to be a cleanup button that gives a
list". The owner's database has 1,138 file rows the old app already found missing on disk.

**The way in.** Under the LoRA Viewer header, next to "N hidden by SFW mode", the page shows
"N files no longer on disk · Review and clean up" whenever the stored flags count any. The link opens the page
`/lora-viewer/missing`. The count uses the same rule as the cards: `IsLocalFileValid == false` with a
`LocalFileVerifiedAt`, LoRA family only.

**Checking first.** Opening the page runs a fresh check before it lists anything. Studio's flags come from
the old app's last check, and a file may have come back since or gone missing since.
- `ILoraLibrary.VerifyFilesAsync(progress, ct)` checks `File.Exists` for every LoRA-family file row with a
  path.
- It writes `IsLocalFileValid` and `LocalFileVerifiedAt` back in batches (`ExecuteUpdateAsync`, one short
  context per batch).
- The page shows "Checking 1,200 of 3,309 files…" with Cancel.
- A file that is back turns valid, and its card returns to the grid. A newly missing file joins the list.

**The list.** One row per missing file:
- the LoRA's name;
- the file name;
- its folder;
- when it was last checked.

The rows filter through `ContentRules` by their LoRA's verdict, with "N hidden by SFW mode". It is a plain
list without selection, so `SelectableGrid` is not needed. Each row has a **Remove** button, and the list
has **Remove all N from the library**.

**Removing.**
- Both buttons first show a confirmation **inline, in the list**, not as a pop-up: "Remove N entries from
  Studio's library? The files are already gone from disk. Nothing on disk and nothing in DiffusionNexus is
  changed." with Remove / Cancel.
- Remove all acts only on the rows that are visible. Rows hidden by SFW mode stay.
- `ILoraLibrary.RemoveMissingFilesAsync(fileIds, ct)` deletes those file rows. A version left with no file
  is deleted with its pictures and trigger words. A model left with no version is deleted with its sync
  state. Thumbnail files of deleted pictures are deleted from the cache folder.
- Before removing a file, it checks the file again. A file that exists again is not removed, and the page
  says how many came back.

**Import again must not bring them back.** A new table, `DismissedLegacyModels` (`LegacyId`, primary key),
records the old model ID of every model the cleanup deleted completely. The add-only rule gets a fourth
reason to skip: the old model's ID is in that table. A model that only lost some of its files keeps its
`LegacyId` and is skipped by the first rule anyway.

### The read-only detail view

A double-click on a card opens a panel on the right side of the page; the grid narrows and stays usable. It
is not a dialog. Esc or ✕ closes it, and a double-click on another card switches it. The data comes from
`ILoraLibrary.GetDetailAsync(cardKey)`, which loads one card's graph with `AsNoTracking` and split queries.

It shows:
- the name, creator, type and base models;
- a version selector: installed versions first, marked "installed";
- for the selected version:
  - the files (name, size from `FileSizeBytes`, full path, the first 10 characters of the SHA-256);
  - the trigger words, with a copy button;
  - the tags;
  - the description;
  - the preview pictures as a strip of thumbnails.
- **The description** is Civitai HTML. It is shown as **plain text**: tags removed, `<p>`, `<br>` and list
  items turned into line breaks, entities decoded. It is never rendered as HTML, because that would be
  script injection in an Electron window, and no sanitizer package is added.
- **The picture strip** filters through `ContentRules` with `IsNsfwImage` (in the version's context),
  showing "N hidden by SFW mode". A double-click on a picture opens the image viewer through a
  `ViewerLink<LoraPicture>` that lives in the detail panel, with the version's visible pictures as the list.
  `LoraPicture` implements `IViewerItem` (`ViewerPicture` URL = `?size=full`) and `IGenerationInfoItem`
  (prompt, negative prompt, generation model, seed, width, height; LoRAs empty). It is read-only: no rating,
  no favourite, no caption.

### Settings: "Data from DiffusionNexus"

The mock `SettingsPage` gets one real section at the top. It carries no mockup label, while the rest of the
page stays marked as mockup. The section contains:

- **The old database's path,** with "Choose file…". That opens the Electron open-file dialog (filter
  `*.db`) through the host interface above and saves `legacyDatabasePath`. A "Use default" link clears it.
- **The probe result** for that path (found with counts, not found, too old, unreadable).
- **The last import,** from `LegacyImports`: date, LoRAs added, skipped, thumbnails, outcome.
- **What was brought into settings:** "3 LoRA folders, 2 gallery folders, Civitai key, …" (counts and
  names, never key values).
- **"Import again"** with the same progress and Cancel as the grid surface. It shares the one
  `LegacyImportService`.

### Tests

- **Data.Tests** (temp-file SQLite databases, deleted after each test; never the real paths):
  - The migrations create an empty database, and `HasPendingModelChanges()` is false. This test is the guard
    the old app switched off.
  - `InitializeAsync`:
    - a new file gets no backup;
    - an existing file with a pending migration gets the backup first;
    - a migration that throws restores the file and reports `Unavailable`;
    - nothing is stamped.
  - **The importer, against a fixture database** that the test builds with `CREATE TABLE` statements for
    the old columns. The statements are copied from the old migration snapshot
    (`DiffusionNexus.DataAccess/Migrations/Core/DiffusionNexusCoreDbContextModelSnapshot.cs`), plus a few
    extra old columns to prove they are ignored. The sample rows are made up. The tests check:
    - the counts;
    - graph fidelity;
    - hashes lower-cased;
    - `FileSizeBytes` from `SizeKB`;
    - dates round-trip;
    - user rating and user-edited flags kept;
    - thumbnails written with the right extension, and no file for an empty BLOB;
    - a batch failure deletes its files;
    - the add-only rule: skipped by legacy ID, by path with a different case, and by a model or version
      Civitai ID; **not** skipped by a hash alone; rows sharing a path or a hash inside the old database
      all come over on a first import, whatever the batch size (run the test with a batch size of 1 and
      of 100);
    - settings filled only where absent;
    - `TooOld` for a missing column;
    - **the fixture file's bytes are unchanged after the import.**
  - `ILoraLibrary`:
    - grouping by page and LoRA folder, and by model ID without a page;
    - the LoRA-family filter;
    - installed only: verified-missing files left out, files outside enabled `loraFolders` left out, all
      files counted when `loraFolders` is empty;
    - one row per shared path, the most recently verified;
    - the missing-files check: flags written back, a file that came back turns valid;
    - removal cascades (file → empty version → empty model, with thumbnail files), a file that exists
      again is not removed, a fully removed model's `LegacyId` lands in `DismissedLegacyModels`, and the
      next import skips it;
    - the shown version and the picture choice;
    - base models with "Unknown";
    - the detail graph.
  - The picture endpoint's lookup: thumbnail file, local file, web redirect (still and video), 404 for an
    unknown ID and for a missing file.
- **Core.Tests:**
  - `LoraNsfwRules`, with the old `NsfwPolicy` cases ported;
  - `CivitaiImageUrls`;
  - the new settings keys in `JsonStudioSettingsStoreTests` (each saves only its own key; unknown keys
    survive).
- **Electron.Tests (bunit):**
  - the import surface in each state of the table above (with a fake `LegacyImportService` state);
  - cards render through `SelectableGrid`;
  - the SFW hidden count;
  - search, base-model filter and sort;
  - card buttons are `TileTool`s and call the clipboard / host interface;
  - a double-click opens the detail panel;
  - a picture double-click opens the viewer;
  - the description renders as text (a `<script>` in it shows as text);
  - the missing-files note and page: the check's progress, the list, the hidden count, the inline
    confirmation, Remove and Remove all (visible rows only);
  - the Settings section;
  - `DependencyInjectionTests` resolves the new services.
- **On screen, with the owner's real library (BenQ monitor, never committed):**
  - Start Studio with an empty `%LocalAppData%\DiffusionNexus.Studio\studio.db` (move an existing one aside
    first), click the surface and time the import.
  - Check that the card count matches the old app's count of tiles. It was 1,815 on 2026-12-08: page and
    enabled LoRA folder, LoRA family, verified-missing files left out.
  - Check that the old file's hash is unchanged.
  - Scroll the grid, click tiles (the 150 ms check), toggle SFW, search, filter, open the detail view and a
    picture.
  - Click "Import again" in Settings: it adds 0 and skips all.
  - Open the missing-files page: see the check run and the list fill. Then, **only after asking the owner**
    (it changes his Studio library), Remove all, and check that "Import again" still adds 0.
  - The owner's installed Studio may be open: never close it (CLAUDE.md, single-instance); ask instead.

### Delivery

- One issue in this repository, "LoRA library: own database, import from DiffusionNexus, real LoRA Viewer";
  one branch, `feature/<issue>-lora-library`; one PR.
- A green build with 0 warnings, all tests and the licence gate pass.
- `CLAUDE.md` gains a "Library data" section:
  - the Data project and its rules (contexts internal, one short-lived context per operation, no DbContext
    in components or fields);
  - the migration rule (backup, migrate, restore on failure; never stamp);
  - the picture endpoint;
  - the add-only import.

  The project table gets the two new projects.
- The PR text says what was measured on the owner's library (import time, card count, click response).

## Left to the builder

- CSS: the tile, chips, the painted surface and the detail panel, in the style of the existing grid and
  shell.
- Column max lengths not named above (copy the old configurations).
- The phase wording on the progress surface, within the states given.
- How the minimal API reads its row (a small public Data service method is fine).
- Test helper structure and file layout inside the new projects, following the existing test projects.

## As built (2026-12-11)

Where the build departed from the text above, and why. Each point was decided while building; the
reviews that led to it are in the PR.

**Corrections (the text above was wrong)**
- **Dates** are stored as UTC ticks through Studio's own `UtcTicksConverter`, not through
  `DateTimeOffsetToBinaryConverter`. EF's converter stores local clock ticks plus the offset, so two
  dates saved with different offsets sort wrongly; the old database holds a mix of +00, +01 and +02.
  Only the instant is kept, not the original offset.
- **A card's user rating** is the rating of the card's own row (the shown version's model) when it has
  one, else the first rated row among the others. That is what the old viewer did; "the first non-null
  among the card's models" could show a LoRA the owner had rated NSFW.
- **Settings saves:** one add-if-absent save (`SaveImportedIfAbsentAsync`) for all imported keys, not
  one save method per list, so "only where absent" is one locked write.
- `ILoraLibrary.GetDetailAsync` takes the card, not its key (the card carries its model ids).
- **Picture URLs carry a version token** (`library/images/{id}?size=thumb&v=<token>`, built only by
  `LibraryImageUrls`): the thumbnail's file name without its extension, else the first 16 hex characters
  of the SHA-256 of the picture's URL. The GUID name alone did not make the thumbnail answer safe to
  cache for good: the URL carried only the row id, and a library started over counts its ids from 1
  again while Electron keeps its disk cache, so a SFW card could have shown a cached NSFW picture. An
  answer is `immutable` only for the thumbnail file asked for with the row's current token; every other
  file answer is `no-cache` with an ETag of the token, the file's length and its last write.
- **Settings come first**, after the copy and before any model, not last: during a first import the LoRA
  folders were absent, so the cards that filled in claimed every file, and files outside the enabled
  folders vanished at the very end. A failing settings step fails the run before any model is imported;
  a retry starts again.
- **The primary picture** is chosen among the version's pictures by id, as the old
  `ModelVersion.PrimaryImage` walks them (it deliberately ignores `SortOrder`, and fetched a thumbnail only
  for the picture it picked). The detail's strip still shows them by `SortOrder`, then id.

**Gaps the text did not cover**
- **A drive that is not connected.** A file whose drive or share cannot be reached is "unknown": the
  check leaves its flags alone, the cleanup never removes it, and the missing-files page shows
  "Drive not connected" instead of Remove. Without this an unplugged drive would have had its LoRAs
  removed and dismissed for good.
- **A link whose target is offline.** A file found absent whose nearest existing folder is a junction or
  symbolic link with an unreachable final target (or one that cannot be resolved) is "unknown" too: the
  link exists while nothing under it does, which looks exactly like a deleted file. Linking model folders
  to another drive is common. The roots of the files found absent are also asked once more, uncached,
  before a check writes a batch or the cleanup deletes, so a drive that drops out meanwhile is not
  "absent" either.
- **Backups at startup** never replace an older backup of the same migration; a second one is
  `….2.bak`. A failed restore followed by another start would otherwise have overwritten the only good
  copy.
- **Reading the old database** leaves its folder as it was: the empty `-wal` / `-shm` that a read-only
  open of a WAL database creates are removed again, but never a `-wal` with data and never a
  `-journal`.
- **One snapshot per read.** Cards, their pictures and trigger words are read in one deferred read
  transaction, so a check or a cleanup running at the same moment cannot produce a card without its
  pictures (and so without its NSFW verdict).
- **The picture endpoint:** `size=full` falls back to the stored thumbnail when a picture has nothing
  else (not cached for good); a local preview is served only as a picture or video type; a file that is
  gone or locked falls through to the next source.
- **Import surface, three more states:** "Looking for your DiffusionNexus library…" while it checks;
  an old database that cannot be read ("The DiffusionNexus library at <path> could not be read:
  <message>" · "Choose its location in Settings."); and an import that completed without any LoRA
  file being found on this PC ("Your DiffusionNexus library is imported." · "None of its LoRA files
  were found on this PC." · "You can import again in Settings."), which is not clickable.
- **While an import runs** and cards are already there, the progress line with Cancel sits above the
  grid.
- **Missing-files page:** a check the user cancels shows the list of the last finished check and says
  so, with "Check again"; the confirmation for one entry is in the singular.
- **One number for the missing files** (owner's standing rule: the same unit and scope everywhere, and a
  count is the length of the list it stands for). "Missing" is a file flagged missing, on a drive that is
  connected, and visible in the current mode. The LoRA Viewer's note, the missing page's heading and
  "Remove all N" all show that number (`MissingFilesView`); the note and the heading are gone at 0. Rows
  on a drive that is not connected are counted only in their own note, rows SFW hides only in "N hidden
  by SFW mode". The note counts the missing-files list (`ILoraLibrary.CountMissingFilesAsync` is gone).
- **The local server answers only to localhost names** (`AllowedHosts` "localhost;127.0.0.1;[::1]",
  `LocalHosts`). It listens on loopback only, but without host filtering a page in the browser whose
  domain was rebound to 127.0.0.1 would be same-origin with it and could read the library, run the
  cleanup or start an import. ElectronNET.Core binds `http://127.0.0.1:0` and loads the main window at
  `http://localhost:{port}`; the undocked viewer loads the server's own address.
- **No library work in the static prerender:** the LoRA Viewer and the missing-files page render their
  header and the waiting line there ("Loading", or "Opening your library" while the library opens) and
  read only in the circuit, so a full reload neither waits for the library nor checks the disk twice.
- **Numbers** are always written like `3,190`, whatever the PC's locale.
- **`shell.js` rule:** the "No preview" fallback is one inline `onerror` class swap on the picture, the
  one allowed inline handler (CLAUDE.md).

**Decided by the owner on 2026-12-11**
- **In SFW mode a visible card never shows an NSFW picture.** "When the LoRA itself is safe for work, but
  the image itself is not safe for work, then hide the image. Some LoRAs have multiple images. Pick a
  safe-for-work image, and if there is none, show a placeholder." The card keeps its primary picture (the
  rule above) for NSFW mode, and its NSFW verdict is unchanged. It gains a safe picture for SFW mode
  (`SafePictureId`, `SafePictureVersion`, `SafePictureAspectRatio`): the shown version's first safe still,
  else its first safe picture (a video shows its poster), else the same through the card's other installed
  versions, newest first, else none ("No preview"). Each picture is judged in its own version's context, as
  the detail's strip judges it. A mode switch re-renders only the tiles whose two pictures differ; Showcase
  uses the ratio of the picture shown.
- **The library opens in the background; the window never waits for it.** "Creating and migrating at
  startup" above said `Program.cs` awaits it before `app.Run()`; now it only starts it
  (`LibraryStartup.StartOpening`). The status has a fourth value, `Opening`, and `IStudioDatabase` a
  `Changed` event. While the library opens (`NotInitialized` or `Opening`), the LoRA Viewer, the
  missing-files page and the Settings section's "Last import" say "Opening your library", followed by
  three pulsing dots that are its ellipsis (CSS only, still under reduced motion; the accessible name keeps
  the "…"), and load once it is ready; the Settings section shows the old database's path and probe
  meanwhile, with "Import again" off. An import started meanwhile fails with "Studio's library is still
  opening." and writes no log row (the file may be mid-backup or mid-migration, or not created yet). The
  picture endpoint answers 404 until the library is ready, without touching the file. A splash window
  before any window exists is its own issue.
- **A LoRA without Civitai metadata** (no pictures, no creator flag) stays visible in SFW mode unless the
  owner rates it NSFW, as in the old app (its rule calls a LoRA unrated only when it has an unrated
  picture).

**Decided by the owner on 2026-12-12**
- **The base-model filter is one button, not a row of chips.** The chip row (about 40 chips, three rows
  high) looked bloated; the owner asked for the old app's search box with multi-select. `BaseModelFilter`
  is a "Base Model" button in the header with a count; its panel has a search box (it narrows the list as
  you type, case ignored), "N of M selected" with "Unselect all", "Show only selected", and a tick list. The panel closes on a click outside
  or Esc, and the next opening shows the whole list again. The page still owns the selection and drops a
  click on a base model SFW just hid. Not taken over from the old app: "Only models I have installed"
  (Studio's list already holds only the base models of LoRAs in the library).
- **The base-model filter is saved with a button, as in the old app.** "Save filter" in the panel writes
  the selection to the settings file (`loraViewerBaseModels`, in the list's order); the viewer reads it once
  per visit, on its first successful card load, and it becomes the ticks. The ticks are the user's selection
  in every mode: a mode switch or a reload never changes them. SFW hides a tick it cannot show and does not
  count it or filter by it; "Unselect all" removes the visible ticks and the ticks for names no LoRA has (a saved name whose LoRAs are gone or not imported yet); "Save filter" saves the selection as it
  is, dropping names no LoRA of the library has any more. "Show only selected" and the search text are not
  saved. Follow-ups, both built: one search box for the whole app (#29); remembering the sort order (#30).
