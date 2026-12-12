# Slice 6: LoRA library Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Studio gets its own SQLite library, imports the old DiffusionNexus library once (read-only), and shows
it in a real, view-only LoRA Viewer, with a missing-files cleanup and a Settings section to import again.

**Architecture:**
- **`DiffusionNexus.Studio.Data`** (new) holds everything EF: the internal `StudioDbContext`, its migration,
  the internal legacy context, the importer and the library queries. Pages only get plain data objects (in
  Core) from public singleton services; each method opens and disposes its own context.
- **Core** gains the settings keys, the ported NSFW rule, the Civitai URL helper and the card filter.
- **Electron** gains the picture endpoint, the desktop-shell interface and the pages.

**Tech Stack:** .NET 10, EF Core 10 + Microsoft.Data.Sqlite, Blazor Server on Electron.NET 0.7.0, xUnit
2.9.3, FluentAssertions 7.2.2, bunit 2.15.2, Moq 4.21.0.

**Spec:** `docs/superpowers/specs/2026-12-08-lora-library-design.md` (approved 2026-12-08). Read it before
each task; this plan does not repeat its reasons.

## Global Constraints

- Issue #24, branch `feature/24-lora-library`, one PR. Commit and push after each task.
- `dotnet build DiffusionNexus.Studio.slnx` with **0 warnings** after every task, then `dotnet test
  DiffusionNexus.Studio.slnx --no-build`.
- FluentAssertions stays **7.2.2**. Any licence exception or allow-list change: **stop and ask the owner**.
- `StudioDbContext`, entities, `LegacyDbContext`: `internal` (InternalsVisibleTo the Data tests only).
- Never inject or keep a database context in a component or a field; one context per operation
  (`await factory.CreateDbContextAsync(ct)`, disposed before return).
- Never stamp a migration, never add columns by hand, never ignore `PendingModelChangesWarning`.
- The old database is opened only with `Mode=ReadOnly`, and the import reads only a backup-API copy of it.
- Tests use temp folders and temp files only; never `StudioPaths` real locations and never the owner's data;
  nothing from the owner's library is committed.
- UI tests on screen: BenQ monitor only; never close the owner's installed Studio (single-instance).
- Copy for the import surface and the missing-files confirmation is fixed by the spec's tables and quotes.
- Long scripts go into files; Read before Edit/Write.

## Review Focus

1. **Old rows with odd values** (null `Url`, empty `ThumbnailData`, `FileSizeBytes` and `SizeKB` both 0,
   unparsable `file://` URL, dates without offset). Expect: the import succeeds and the row comes over with
   nulls. Test in Task 6 (`Import_TolerantOfOddOldValues`).
2. **The old app writes while Studio imports.** Expect: no lock error, a consistent snapshot. Test in Task 5
   (`Snapshot_WhileWriterHoldsTransaction`: a second connection holds an open write transaction on the
   source while the snapshot is taken).
3. **A LoRA folder setting with or without a trailing backslash, different case** (`D:\Models\Lora` vs
   `d:\models\lora\x.safetensors`). Expect: the file belongs to that folder. Test in Task 7
   (`Cards_FolderMatchIgnoresCaseAndTrailingSlash`), and `D:\Models` must not claim `D:\ModelsOld\a`.
4. **Picture endpoint asked for a thumbnail file that was deleted by hand.** Expect: falls through to the
   local file / web redirect, never a 500. Test in Task 8 (`Decide_ThumbnailFileMissing_FallsThrough`).
5. **The page left while an import or a check runs.** Expect: the import keeps running (singleton) and the
   page shows its state when opened again; a missing-files check started by the page is cancelled when the
   page is disposed. Tests in Task 9 (`Surface_ShowsRunningImport_AfterReopen`) and Task 11
   (`Dispose_CancelsCheck`).

## File structure

```
src/DiffusionNexus.Studio.Core/
  Settings/StudioSettings.cs              (modify: new properties, StudioPaths, ImportedSettings, records)
  Settings/JsonStudioSettingsStore.cs     (modify: read new keys, SaveLegacyDatabasePathAsync, SaveImportedIfAbsentAsync)
  Library/NsfwLevel.cs                    NsfwLevel, NsfwHideReason, NsfwVerdict
  Library/LoraNsfwRules.cs                the ported NsfwPolicy, PictureFacts
  Library/CivitaiImageUrls.cs             copied
  Library/MediaKinds.cs                   IsVideoLike (copied from ModelImage.IsVideoLike)
  Library/DescriptionText.cs              Civitai HTML -> plain text
  Library/LibraryModels.cs                LoraCard, LoraDetail, …, MissingFile, PictureSource, LegacyProbe, import state records
  Library/LoraCardFilter.cs               search / base-model filter / sort
src/DiffusionNexus.Studio.Data/
  DiffusionNexus.Studio.Data.csproj
  DataServiceCollectionExtensions.cs      AddStudioData(StudioDataOptions)
  StudioDataOptions.cs
  Store/StudioDbContext.cs, Store/Entities/*.cs, Store/Configurations/*.cs, Store/DesignTimeFactory.cs
  Store/Migrations/*                      one InitialCreate
  Store/StudioDatabase.cs                 IStudioDatabase
  Legacy/LegacyDbContext.cs, Legacy/LegacyEntities.cs, Legacy/LegacySnapshot.cs, Legacy/LegacyProber.cs
  Legacy/LegacyImporter.cs                (internal; batch size injectable)
  Legacy/LegacyImportService.cs           (public singleton state + Changed/BatchCommitted)
  Library/LoraLibrary.cs                  ILoraLibrary
tests/DiffusionNexus.Studio.Data.Tests/   (new) + Support/LegacyFixture.cs, Support/TempDir.cs
src/DiffusionNexus.Studio.Electron/
  Services/DesktopShell.cs                IDesktopShell + Electron/Null
  Services/Library/LibraryImageEndpoint.cs
  Services/Library/LoraPicture.cs
  Components/Pages/LoraViewer/LoraViewerPage.razor, ImportSurface.razor, LoraDetailPanel.razor, MissingFilesPage.razor
  Components/Pages/Settings/LegacyImportSection.razor
  Components/Mockups/LoraViewerPage.razor (delete), Components/Mockups/SettingsPage.razor (modify)
  Program.cs, Services/HostServiceCollectionExtensions.cs (modify)
```

---

### Task 1: The Data project, schema and migration

**Files:**
- Create:
  - `src/DiffusionNexus.Studio.Data/DiffusionNexus.Studio.Data.csproj`;
  - `Store/StudioDbContext.cs`, `Store/Entities/{Model,ModelVersion,ModelFile,ModelImage,Creator,Tag,ModelTag,TriggerWord,ModelSyncState,LegacyImport,DismissedLegacyModel}.cs`;
  - `Store/Configurations/*.cs`, `Store/DesignTimeFactory.cs`, `Store/Migrations/<ts>_InitialCreate.cs`;
  - `tests/DiffusionNexus.Studio.Data.Tests/DiffusionNexus.Studio.Data.Tests.csproj`;
  - `tests/…Data.Tests/Store/SchemaTests.cs`, `tests/…Data.Tests/Support/TempDir.cs`.
- Modify:
  - `DiffusionNexus.Studio.slnx` (both projects);
  - `src/DiffusionNexus.Studio.Electron/DiffusionNexus.Studio.Electron.csproj` (ProjectReference Data);
  - `PACKAGE-INVENTORY.md` and `THIRD-PARTY-NOTICES.txt` (regenerated).

**Interfaces:**
- Produces: `internal sealed class StudioDbContext : DbContext` with these DbSets: `Models`, `ModelVersions`,
  `ModelFiles`, `ModelImages`, `Creators`, `Tags`, `ModelTags`, `TriggerWords`, `ModelSyncStates`,
  `LegacyImports`, `DismissedLegacyModels`.
- Produces: the entity property names, as the spec's schema section gives them:
  - `Model.LegacyId`;
  - `ModelFile.FileSizeBytes`;
  - `ModelImage.NsfwRating` (type `NsfwLevel` from Core, stored as int), `ModelImage.ThumbnailFile`.
- Produces: the old enums (`ModelType`, `ModelMode`, `DataSource`, `CommercialUse`, `CivitaiCategory`,
  `FileFormat`, `FilePrecision`, `FileSizeType`, `ScanResult`, `MetadataOutcome`) copied into
  `Store/Entities/Enums.cs` as `internal`, with the same member names. They are stored as text, so the
  names are the contract with the old database.

- [ ] **Step 1: Projects.**
  - Data csproj: `net10.0`, Nullable, ImplicitUsings, ProjectReference Core,
    `Microsoft.EntityFrameworkCore.Sqlite` and `Microsoft.EntityFrameworkCore.Design` (`PrivateAssets=all`),
    both at the newest 10.0.x patch that restores, and `InternalsVisibleTo DiffusionNexus.Studio.Data.Tests`
    (plus `DynamicProxyGenAssembly2` only if Moq needs it).
  - Test csproj: copy `tests/DiffusionNexus.Studio.Core.Tests` (same package versions), referencing Data
    and Core.
  - Add both to the `.slnx`.
- [ ] **Step 2: Write the failing tests** in `SchemaTests` (temp file DB via `TempDir`):
  - `Migrate_CreatesEveryTable`: after `Database.MigrateAsync()`, `sqlite_master` holds the 11 tables.
  - `Model_HasNoPendingChanges`: `ctx.Database.HasPendingModelChanges().Should().BeFalse()`.
  - `Dates_AreComparableInQueries`: save two models with `CreatedAt` 2026-01-01 and 2026-06-01 (+02:00);
    `Models.Where(m => m.CreatedAt > new DateTimeOffset(2026,3,1,0,0,0,TimeSpan.Zero)).Count()` is 1, and
    `OrderBy(m => m.CreatedAt)` translates without throwing.
  - `Sha256_IsStoredLowerCase`: save `"ABCDEF…"`, read raw via SQL, get lower case.
  - `LocalPath_ComparesWithoutCase`: save `D:\A\x.safetensors`; `ModelFiles.Count(f => f.LocalPath ==
    @"d:\a\X.SAFETENSORS")` is 1.
  - `CivitaiIds_AreUnique`: two models with the same `CivitaiId` → `DbUpdateException`; two with null are
    fine.
- [ ] **Step 3: Run:** `dotnet test tests/DiffusionNexus.Studio.Data.Tests --filter SchemaTests`. Expected:
  compile failure / FAIL.
- [ ] **Step 4: Implement the entities, configurations and context.**
  - Copy the old configurations (`E:\Repos\DiffusionNexus\DiffusionNexus.DataAccess\Configurations\`) with
    the spec's schema changes.
  - `ConfigureConventions`: `Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>()`
    and the same for `DateTimeOffset?`.
  - `HashSHA256`: a converter `v => v == null ? null : v.ToLowerInvariant()` (both ways).
  - `LocalPath`: `.UseCollation("NOCASE")` + index.
  - The `SaveChangesAsync` override fills `CreatedAt` when it is default and `UpdatedAt` on modify; copy it
    from the old `DiffusionNexusCoreDbContext`.
  - `DesignTimeFactory : IDesignTimeDbContextFactory<StudioDbContext>` points at a temp file.
  - Generate: `dotnet ef migrations add InitialCreate --project src/DiffusionNexus.Studio.Data
    --output-dir Store/Migrations` (install `dotnet-ef` 10.x as a local tool if missing; do not commit a
    tool manifest unless the repo already has one).
- [ ] **Step 5: Run the tests.** Expected: PASS. Build with 0 warnings. Exclude `Store/Migrations` from
  analyzers only if generated code warns.
- [ ] **Step 6: Licence gate.**
  - Run `pwsh Scripts/Generate-ThirdPartyNotices.ps1` (regenerate), then `… -Check`. Expected: exit 0.
  - If any new package needs an exception: **stop and report** (owner decision).
- [ ] **Step 7: Commit** `feat: Studio's own library database: Data project, schema, InitialCreate (#24)`
  and push.

### Task 2: Creating and migrating at startup

**Files:**
- Create: `src/DiffusionNexus.Studio.Data/Store/StudioDatabase.cs`,
  `src/DiffusionNexus.Studio.Data/StudioDataOptions.cs`,
  `src/DiffusionNexus.Studio.Data/DataServiceCollectionExtensions.cs`,
  `tests/…Data.Tests/Store/StudioDatabaseTests.cs`.
- Modify: `src/DiffusionNexus.Studio.Electron/Program.cs`,
  `tests/DiffusionNexus.Studio.Electron.Tests/DependencyInjectionTests.cs`.

**Interfaces:**
- Consumes: `StudioDbContext` (Task 1); `StudioPaths.DatabaseFile`, `StudioPaths.ThumbnailFolder` (added
  here to `StudioSettings.cs`, next to `SettingsFile`, same folder).
- Produces:
  - `public sealed record StudioDataOptions(string DatabaseFile, string ThumbnailFolder, string? LegacyDefaultDatabaseFile = null)`.
    A null legacy default means `%LocalAppData%\DiffusionNexus\Data\Diffusion_Nexus-core.db`.
  - `public static IServiceCollection AddStudioData(this IServiceCollection services, StudioDataOptions options)`.
  - `public enum DatabaseStatus { NotInitialized, Ready, Unavailable }`.
  - `public interface IStudioDatabase { DatabaseStatus Status { get; } string? Error { get; } Task InitializeAsync(CancellationToken ct = default); }`.

- [ ] **Step 1: Write the failing tests** (`StudioDatabaseTests`):
  - `NewFile_IsCreated_WithoutBackup`: `Ready`, and no `*.bak` in the folder.
  - `ExistingFile_WithPendingMigration_IsBackedUpFirst`.
    - Create the DB, then delete the `InitialCreate` row from `__EFMigrationsHistory` and drop one table.
      That simulates a pending migration whose tables partly exist.
    - Expected: a `studio.db.before-<InitialCreate id>.bak` exists afterwards.
    - Status `Unavailable` (the migration fails: the table exists).
    - The DB file's bytes equal the backup's (restored).
    - `__EFMigrationsHistory` still lacks the row (nothing stamped).
  - `NothingPending_SetsWal`: `PRAGMA journal_mode` is `wal`.
  - `Unavailable_KeepsMessage`: `Error` is non-empty.
- [ ] **Step 2: Run:** `dotnet test tests/DiffusionNexus.Studio.Data.Tests --filter StudioDatabaseTests`.
  Expected: FAIL.
- [ ] **Step 3: Implement `StudioDatabase : IStudioDatabase`.**
  - The flow is the spec's "Creating and migrating at startup".
  - The backup and the restore both use `SqliteConnection.BackupDatabase`.
  - Run `SqliteConnection.ClearAllPools()` before restoring.
  - Catch `Exception` (not cancellation) only to set `Unavailable` + `Error`.
  - `AddStudioData` registers:
    - `AddDbContextFactory<StudioDbContext>` with the spec's connection string;
    - `IStudioDatabase` as a singleton;
    - the options.
- [ ] **Step 4: `Program.cs` and the DI test.**
  - `Program.cs`: `builder.Services.AddStudioData(new StudioDataOptions(StudioPaths.DatabaseFile,
    StudioPaths.ThumbnailFolder))`.
  - Then `await app.Services.GetRequiredService<IStudioDatabase>().InitializeAsync();` after the two
    existing loads.
  - `DependencyInjectionTests` must not touch the real path: give it a temp `StudioDataOptions`, following
    how it already builds the container.
- [ ] **Step 5: Run all tests.** Expected: PASS, 0 warnings.
- [ ] **Step 6: Commit** `feat: create and migrate the library at startup, backup first, never stamp (#24)`
  and push.

### Task 3: Settings keys

**Files:**
- Modify: `src/DiffusionNexus.Studio.Core/Settings/StudioSettings.cs`,
  `src/DiffusionNexus.Studio.Core/Settings/JsonStudioSettingsStore.cs`,
  `tests/DiffusionNexus.Studio.Core.Tests/Settings/JsonStudioSettingsStoreTests.cs`.

**Interfaces:**
- Produces:
  - `public sealed record FolderSetting(string Path, bool Enabled);`
  - `public sealed record BaseModelFolderSetting(string Path, bool Enabled, bool IsDefault);`
  - `public sealed record DatasetCategorySetting(string Name, string? Description, bool IsDefault);`
  - `public sealed record ImportedSettings(IReadOnlyList<FolderSetting>? LoraFolders, IReadOnlyList<FolderSetting>? GalleryFolders, IReadOnlyList<BaseModelFolderSetting>? BaseModelFolders, string? DatasetStoragePath, IReadOnlyList<DatasetCategorySetting>? DatasetCategories, string? CivitaiApiKeyProtected, string? HuggingfaceApiKeyProtected);`
  - `StudioSettings` gains, with default null:
    - `string? LegacyDatabasePath`;
    - `ImportedSettings Imported`, whose fields are null where the key is absent.
  - `IStudioSettingsStore` gains:
    - `Task SaveLegacyDatabasePathAsync(string? path, CancellationToken ct = default)`. Null removes the
      key; `replaceUnusableFile: false`.
    - `Task<IReadOnlyList<string>> SaveImportedIfAbsentAsync(ImportedSettings settings, CancellationToken ct = default)`.
      It writes, in **one** read-change-write under the gate, each non-null field whose key is absent, and
      returns the keys it wrote. The key names are the spec's table.
- Decision (deviation from the spec's "one save method per list"): one add-if-absent save. The import writes
  all keys at once, and a single locked write makes "only where absent" atomic. `CLAUDE.md`'s note on
  one-field saves still holds for user changes.

- [ ] **Step 1: Write the failing tests:**
  - `SaveImportedIfAbsent_WritesOnlyAbsentKeys`: a file with `loraFolders` already set and `channel`;
    import all fields. Expected: `loraFolders` unchanged, the others written, `channel` kept, the returned
    list excludes `loraFolders`.
  - `SaveImportedIfAbsent_NullFieldsWriteNothing`.
  - `Load_ReadsImportedKeys_AndToleratesBadShapes`: a key of the wrong shape (a number for `loraFolders`)
    loads as null without a reset.
  - `SaveLegacyDatabasePath_NullRemovesKey`.
  - `SaveImportedIfAbsent_UnusableFile_Throws` (`InvalidDataException`, like the sidebar save).
- [ ] **Step 2: Run:** `dotnet test tests/DiffusionNexus.Studio.Core.Tests --filter JsonStudioSettingsStoreTests`.
  Expected: FAIL.
- [ ] **Step 3: Implement.** Use `JsonSerializer` with camelCase for the lists. Reading uses the same
  per-key tolerance as `ReadEnum` (a bad shape means null).
- [ ] **Step 4: Run the Core tests.** Expected: PASS.
- [ ] **Step 5: Commit** `feat: settings keys for imported folders, categories and keys (#24)` and push.

### Task 4: The NSFW rule, Civitai URLs, description text (Core)

**Files:**
- Create: `src/DiffusionNexus.Studio.Core/Library/{NsfwLevel,LoraNsfwRules,CivitaiImageUrls,MediaKinds,DescriptionText}.cs`,
  `tests/DiffusionNexus.Studio.Core.Tests/Library/{LoraNsfwRulesTests,CivitaiImageUrlsTests,MediaKindsTests,DescriptionTextTests}.cs`.

**Interfaces:**
- Produces:
  - `[Flags] public enum NsfwLevel { None = 0, PG = 1, PG13 = 2, R = 4, X = 8, XXX = 16, Blocked = 32 }`.
  - `NsfwHideReason` and `NsfwVerdict`, copied unchanged.
  - `public sealed record PictureFacts(NsfwLevel Rating, string? Url, bool IsVideo);`
  - `public static class LoraNsfwRules`, with:
    - `const string UserThumbnailScheme = "user-thumbnail://"`;
    - `bool IsSafe(NsfwLevel)`;
    - `bool IsWebImage(string?)`;
    - `bool IsNsfwImage(NsfwLevel level, string? url, bool versionHasCivitaiImages)`;
    - `int? PrimaryPictureIndex(IReadOnlyList<PictureFacts> pictures)`, the order of `ModelVersion.PrimaryImage`;
    - `NsfwVerdict Judge(bool? userRating, bool creatorFlag, IReadOnlyList<PictureFacts> shownVersionPictures, bool shownVersionHasCivitaiId, bool imagesStepChecked)`.
  - `public static class CivitaiImageUrls`: copied from
    `E:\Repos\DiffusionNexus\DiffusionNexus.Service\Services\Sync\Thumbnails\CivitaiImageUrls.cs`.
  - `public static class MediaKinds { bool IsVideoLike(string? mediaType, string? url) }`: copied from
    `ModelImage.IsVideoLike`.
  - `public static class DescriptionText { string ToPlainText(string? html) }`.

- [ ] **Step 1: Port the tests.**
  - Copy the cases of `E:\Repos\DiffusionNexus\DiffusionNexus.Tests\Domain\NsfwPolicyTests.cs`,
    `NsfwVerdictTests.cs` and `Sync\Service\Thumbnails\CivitaiImageUrlsTests.cs`, rewritten against the
    plain-input signatures above. The same inputs must give the same verdicts.
  - `DescriptionTextTests`:
    - `"<p>a</p><p>b</p>"` → `"a\n\nb"`;
    - `"x<br>y"` → `"x\ny"`;
    - `"<ul><li>a</li><li>b</li></ul>"` → `"• a\n• b"`;
    - `"&amp;&lt;"` → `"&<"`;
    - `"<script>alert(1)</script>hi"` → `"hi"` (script and style content dropped);
    - null → `""`.
- [ ] **Step 2: Run:** `dotnet test tests/DiffusionNexus.Studio.Core.Tests --filter "FullyQualifiedName~Library"`.
  Expected: FAIL.
- [ ] **Step 3: Implement.**
  - `Judge` follows `NsfwPolicy.Judge` / `JudgeCivitai` (old file in the spec). The shown picture is
    `PrimaryPictureIndex` of `shownVersionPictures`.
  - `DescriptionText` uses regex steps:
    1. drop script and style blocks;
    2. turn block tags into line breaks;
    3. strip the remaining tags;
    4. `WebUtility.HtmlDecode`;
    5. collapse three or more line breaks to two;
    6. trim.
- [ ] **Step 4: Run.** Expected: PASS.
- [ ] **Step 5: Commit** `feat: the LoRA NSFW rule, Civitai image URLs and description text in Core (#24)`
  and push.

### Task 5: Reading the old database (probe and snapshot)

**Files:**
- Create: `src/DiffusionNexus.Studio.Data/Legacy/{LegacyDbContext,LegacyEntities,LegacySnapshot,LegacyProber}.cs`,
  `tests/…Data.Tests/Support/LegacyFixture.cs`, `tests/…Data.Tests/Legacy/LegacyProberTests.cs`.
- Modify: `src/DiffusionNexus.Studio.Core/Library/LibraryModels.cs` (create here).

**Interfaces:**
- Produces:
  - `public enum LegacyProbeOutcome { Found, NotFound, TooOld, Unreadable }`.
  - `public sealed record LegacyProbe(LegacyProbeOutcome Outcome, string Path, int LoraCount, int PictureCount, string? Message);`
    in Core `Library/LibraryModels.cs`.
  - `internal static class LegacyProber { Task<LegacyProbe> ProbeAsync(string path, CancellationToken ct) }`.
  - `internal static class LegacySnapshot { Task<string> CopyAsync(string sourcePath, string tempFolder, CancellationToken ct) }`.
    It returns the copy's path; the caller deletes it.
  - `internal sealed class LegacyDbContext`, constructed from a connection string. It maps the old tables
    `Models`, `ModelVersions`, `ModelFiles`, `ModelImages`, `TriggerWords`, `Creators`, `Tags`,
    `ModelTags`, `ModelSyncStates`, `AppSettings`, `LoraSources`, `ImageGalleries`, `BaseModelFolders`,
    `DatasetCategories`, only the columns the importer reads, keyless where convenient. Old dates are TEXT
    there; map them as `DateTimeOffset?` with EF's default SQLite text conversion.
  - `internal static IReadOnlyList<(string Table, string Column)> LegacyDbContext.RequiredColumns`, used
    by the prober.
  - `LegacyFixture` (tests): `static string Create(string folder, Action<LegacyFixtureBuilder>? seed = null)`.
    - It builds the old schema with `CREATE TABLE` statements copied from
      `E:\Repos\DiffusionNexus\DiffusionNexus.DataAccess\Migrations\Core\DiffusionNexusCoreDbContextModelSnapshot.cs`.
      Old column names and types, including the dead columns and a few not mapped.
    - It also creates `__EFMigrationsHistory`.
    - The builder offers `AddModel(...)`, `AddVersion(...)`, `AddFile(...)`, `AddImage(...)`, `AddSetting(...)`.
    - All values are made up (paths under `X:\Fixture\`).

- [ ] **Step 1: Write the failing tests:**
  - `Probe_NoFile_NotFound`.
  - `Probe_Fixture_Found_WithCounts`: 3 models, 5 images → `(Found, …, 3, 5, null)`.
  - `Probe_MissingColumn_TooOld`: a fixture with `Models.UserNsfwRating` dropped.
  - `Probe_Garbage_Unreadable`: a text file named `.db`.
  - `Probe_DoesNotChangeTheFile`: SHA-256 of the fixture before equals after.
  - `Snapshot_CopiesConsistently`: the copy has the same counts.
  - `Snapshot_WhileWriterHoldsTransaction` (Review Focus 2).
  - `Snapshot_DoesNotChangeTheSource` (hash before and after).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~Legacy"`. Expected: FAIL.
- [ ] **Step 3: Implement.** Probe and snapshot open the source with
  `Data Source=<path>;Mode=ReadOnly;Pooling=False`. `TooOld` is decided by `PRAGMA table_info` per required
  table against `RequiredColumns`.
- [ ] **Step 4: Run.** Expected: PASS.
- [ ] **Step 5: Commit** `feat: read the old library read-only: probe and snapshot (#24)` and push.

### Task 6: The importer

**Files:**
- Create: `src/DiffusionNexus.Studio.Data/Legacy/{LegacyImporter,LegacyImportService}.cs`,
  `tests/…Data.Tests/Legacy/LegacyImporterTests.cs`, `tests/…Data.Tests/Legacy/LegacyImportServiceTests.cs`.
- Modify: `LibraryModels.cs`, `DataServiceCollectionExtensions.cs`.

**Interfaces:**
- Consumes: Tasks 1, 3 (`IStudioSettingsStore.SaveImportedIfAbsentAsync`), 5.
- Produces (records in Core `LibraryModels.cs`):
  - `public enum ImportPhase { Idle, CopyingDatabase, ImportingLoras, ImportingSettings, Completed, Failed, Cancelled }`.
  - `public sealed record ImportProgress(ImportPhase Phase, int Done, int Total, string? Message);`
  - `public sealed record ImportRunSummary(DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string SourcePath, int Added, int Skipped, int Pictures, int Thumbnails, string Outcome, string? Error, IReadOnlyList<string> SettingsWritten);`
- `internal sealed class LegacyImporter(IDbContextFactory<StudioDbContext> factory, StudioDataOptions options, IStudioSettingsStore settings, int batchSize = 100)`
  with `Task<ImportRunSummary> RunAsync(string sourcePath, IProgress<ImportProgress> progress, Action batchCommitted, CancellationToken ct)`.
- `public interface ILegacyImportService`, implemented by `public sealed class LegacyImportService` and
  registered as a singleton under the interface, so bunit tests can fake it. It has:
  - `ImportProgress Current { get; }`;
  - `event Action? Changed`, `event Action? BatchCommitted`;
  - `string ResolveSourcePath()`: the settings' `LegacyDatabasePath`, or the default;
  - `Task<LegacyProbe> ProbeAsync(CancellationToken ct = default)`;
  - `void Start()`: ignored while running; runs on `Task.Run`, never throws out;
  - `void Cancel()`;
  - `Task<ImportRunSummary?> GetLastRunAsync(CancellationToken ct = default)`: the newest `LegacyImports` row.

- [ ] **Step 1: Write the failing tests** (`LegacyImporterTests`, fixture + temp Studio DB + temp thumbnail
  folder):
  - `Import_BringsTheWholeGraph`: counts per table equal the fixture's. Creator and tags are reused across
    two models. `IsUserEdited`, `UserNsfwRating`, `OriginalNsfwRating`, `UserCategory` and the dates are
    equal.
  - `Import_LowerCasesHashes_AndFillsBytesFromKb`: `SizeKB` 2.5 and no bytes → 2560.
  - `Import_WritesThumbnails`: jpeg → `.jpg`, webp → `.webp`, other → `.bin`. The file bytes equal the
    BLOB; an empty BLOB gets no file and `ThumbnailFile` stays null.
  - `Import_DropsDeadColumns`: the fixture's dead columns are set to odd values and are ignored.
  - `Import_FirstRun_SkipsNothing` `[Theory] [InlineData(1)] [InlineData(100)]`: two old models sharing a
    path and two sharing a hash. All four are added and `Skipped == 0`.
  - `Import_Again_AddsNothing`.
  - `Import_SkipsByLegacyId`, `Import_SkipsByPathIgnoringCase`, `Import_SkipsByModelCivitaiId`,
    `Import_SkipsByVersionCivitaiId`, `Import_SkipsDismissedLegacyId`.
  - `Import_DoesNotSkipByHashAlone`.
  - `Import_SettingsOnlyWhereAbsent`: delegates to the store; the returned keys land in the summary.
  - `Import_BatchFailure_DeletesThatBatchsFiles_AndFails`.
    - Make batch 2 fail: an entity configured to violate a NOT NULL, or an injected `SaveChanges`
      interceptor.
    - Expected: batch 1 is kept, batch 2's thumbnail files are gone, the outcome is `Failed`.
  - `Import_Cancel_KeepsSavedBatches`.
  - `Import_TolerantOfOddOldValues` (Review Focus 1).
  - `Import_LeavesTheSourceUnchanged` (file hash).
  - `Import_WritesALegacyImportsRow`.
- [ ] **Step 2: Write the failing `LegacyImportServiceTests`:**
  - `Start_WhileRunning_IsIgnored`;
  - `Progress_RaisesChanged`;
  - `Batch_RaisesBatchCommitted`;
  - `Failure_EndsInFailedWithMessage`;
  - `ResolveSourcePath_PrefersSetting`.
- [ ] **Step 3: Run** `--filter "FullyQualifiedName~Legacy"`. Expected: FAIL.
- [ ] **Step 4: Implement.**
  - Flow: snapshot → read Studio's skip sets once (legacy IDs, dismissed IDs, paths, model and version
    Civitai IDs) → page through old model IDs in `batchSize` chunks.
  - Per chunk:
    1. load the old graph `AsNoTracking`;
    2. map;
    3. write thumbnails;
    4. one transaction with a fresh `StudioDbContext`;
    5. `SaveChangesAsync`;
    6. commit;
    7. `batchCommitted()`;
    8. report progress.
  - Creator and tag reuse: look up by username / normalized name in the batch context, plus a run-level
    dictionary of the IDs already created.
  - Settings last: map the old rows by `Order`; the keys are passed through unchanged.
  - The temp snapshot is deleted in `finally`.
  - Register `LegacyImportService` as a singleton in `AddStudioData`. `IStudioSettingsStore` comes from
    Core's registration.
- [ ] **Step 5: Run.** Expected: PASS, 0 warnings.
- [ ] **Step 6: Commit** `feat: import the old library add-only, thumbnails as files (#24)` and push.

### Task 7: The library queries and the missing-files operations

**Files:**
- Create: `src/DiffusionNexus.Studio.Data/Library/LoraLibrary.cs`, `tests/…Data.Tests/Library/LoraLibraryTests.cs`.
- Modify: `LibraryModels.cs`, `DataServiceCollectionExtensions.cs`.

**Interfaces:**
- Produces (Core `LibraryModels.cs`):
  - `public sealed class LoraCard`. `Equals` and `GetHashCode` compare `Key` only (ordinal). Properties:
    - `string Key`, `IReadOnlyList<int> ModelIds`, `string Name`, `IReadOnlyList<string> BaseModels`;
    - `int? PictureId`, `double PictureAspectRatio`;
    - `IReadOnlyList<string> TriggerWords`;
    - `string FileName` (no extension), `string FilePath`, `string FolderPath`;
    - `int? CivitaiPageId`, `int? CivitaiVersionId`;
    - `DateTimeOffset AddedAt`, `DateTimeOffset? PublishedAt`;
    - `int VersionCount`;
    - `NsfwVerdict Verdict`, `bool IsNsfw => Verdict.IsHidden`.
  - `public sealed record LoraDetail(string Name, string? Creator, string Type, IReadOnlyList<string> BaseModels, IReadOnlyList<string> Tags, IReadOnlyList<LoraVersionDetail> Versions);`
  - `public sealed record LoraVersionDetail(int Id, string Name, string? BaseModel, bool IsInstalled, IReadOnlyList<LoraFileDetail> Files, IReadOnlyList<string> TriggerWords, string DescriptionText, IReadOnlyList<LoraPictureDetail> Pictures);`
  - `public sealed record LoraFileDetail(string Name, long? SizeBytes, string? Path, string? HashPrefix);`
  - `public sealed record LoraPictureDetail(int Id, double AspectRatio, bool IsNsfw, bool IsVideo, string? Prompt, string? NegativePrompt, string? Model, long? Seed, int? Width, int? Height);`
  - `public sealed record MissingFile(int FileId, string LoraName, string FileName, string Folder, DateTimeOffset? LastCheckedAt, bool IsNsfw);`
  - `public sealed record PictureSource(string? ThumbnailFilePath, string? LocalFilePath, string? WebUrl, bool IsVideo);`
  - `public sealed record RemoveResult(int Removed, int CameBack);`
- Produces: `public interface ILoraLibrary`, a singleton in `AddStudioData`. Its methods:
  - `Task<IReadOnlyList<LoraCard>> GetCardsAsync(CancellationToken ct = default)`;
  - `Task<int> CountMissingFilesAsync(CancellationToken ct = default)`;
  - `Task<LoraDetail?> GetDetailAsync(LoraCard card, CancellationToken ct = default)`;
  - `Task<PictureSource?> GetPictureSourceAsync(int imageId, CancellationToken ct = default)`;
  - `Task VerifyFilesAsync(IProgress<(int Done, int Total)>? progress, CancellationToken ct = default)`;
  - `Task<IReadOnlyList<MissingFile>> GetMissingFilesAsync(CancellationToken ct = default)`;
  - `Task<RemoveResult> RemoveMissingFilesAsync(IReadOnlyCollection<int> fileIds, CancellationToken ct = default)`.
- `GetCardsAsync` reads `loraFolders` through `IStudioSettingsStore.LoadAsync()`.

- [ ] **Step 1: Write the failing tests** (seed Studio's DB directly through the internal context):
  - `Cards_GroupByPageAndFolder`;
  - `Cards_ModelWithoutPage_IsOwnCard`;
  - `Cards_OnlyLoraFamily`;
  - `Cards_LeaveOutVerifiedMissing_KeepUnverified`;
  - `Cards_OnlyUnderEnabledFolders_AllWhenNoFolders`;
  - `Cards_FolderMatchIgnoresCaseAndTrailingSlash` (Review Focus 3);
  - `Cards_SharedPath_MostRecentlyVerifiedWins`;
  - `Cards_ShownVersion_NewestPublishedThenCreated`;
  - `Cards_Picture_FollowsPrimaryRule`;
  - `Cards_BaseModels_EmptyAndQuestionMarksAreUnknown`;
  - `Cards_Verdict_UserRatingFromAnyGroupedModel`;
  - `Cards_SameKeyAcrossReloads_Equal`;
  - `Detail_HasVersionsFilesPicturesAndPlainDescription`;
  - `PictureSource_ResolvesThumbnailLocalAndWeb`;
  - `MissingCount_UsesStoredFlags`;
  - `Verify_WritesFlags_FileBackTurnsValid`;
  - `Remove_CascadesAndDeletesThumbnailFiles`;
  - `Remove_SkipsFilesThatCameBack`;
  - `Remove_FullModel_IsDismissed`, followed by an importer run that skips it (reuse `LegacyFixture`).
- [ ] **Step 2: Run** `--filter LoraLibraryTests`. Expected: FAIL.
- [ ] **Step 3: Implement.** The spec's card rules apply as written.
  - One `AsNoTracking` projection of file rows joined to version and model: only scalars and picture facts,
    with picture IDs, never BLOBs or whole graphs. Group in memory.
  - `VerifyFilesAsync` writes per batch of 200 with `ExecuteUpdateAsync`.
  - `RemoveMissingFilesAsync` uses one context and one transaction.
- [ ] **Step 4: Run.** Expected: PASS.
- [ ] **Step 5: Commit** `feat: LoRA library queries and missing-files check and cleanup (#24)` and push.

### Task 8: Picture endpoint and desktop shell (Electron)

**Files:**
- Create: `src/DiffusionNexus.Studio.Electron/Services/Library/LibraryImageEndpoint.cs`,
  `src/DiffusionNexus.Studio.Electron/Services/DesktopShell.cs`,
  `tests/DiffusionNexus.Studio.Electron.Tests/Services/LibraryImageEndpointTests.cs`.
- Modify: `Program.cs` (map), `HostServiceCollectionExtensions.cs` (register `IDesktopShell`, as
  `IClipboard` is).

**Interfaces:**
- Produces:
  - `public abstract record PictureAnswer`, with three cases:
    - `sealed record FileAnswer(string Path, string ContentType, bool CacheForever)`;
    - `sealed record RedirectAnswer(string Url)`;
    - `sealed record NotFoundAnswer`.
  - `public static PictureAnswer LibraryImageEndpoint.Decide(PictureSource? source, string? size, Func<string, bool> fileExists)`.
  - `public static void LibraryImageEndpoint.Map(WebApplication app)`, which maps
    `/library/images/{imageId:int}`.
  - `public interface IDesktopShell { Task ShowItemInFolderAsync(string path); Task OpenExternalAsync(string url); Task<string?> PickDatabaseFileAsync(); }`,
    implemented by `ElectronDesktopShell` and `NullDesktopShell`.

- [ ] **Step 1: Write the failing tests:**
  - `Decide_Thumb_PrefersThumbnailFile_CachedForever`;
  - `Decide_ThumbnailFileMissing_FallsThrough` (Review Focus 4);
  - `Decide_Thumb_LocalPreviewFile`;
  - `Decide_Thumb_WebStill_RedirectsTo450`;
  - `Decide_Thumb_WebVideo_RedirectsToPoster`;
  - `Decide_Full_WebStill_RedirectsToOriginal`;
  - `Decide_UnknownImage_NotFound`;
  - `Decide_NothingUsable_NotFound`;
  - `ContentType_FromExtension` (jpg, webp, png, bin).
- [ ] **Step 2: Run** `--filter LibraryImageEndpointTests`. Expected: FAIL.
- [ ] **Step 3: Implement.**
  - `Map` resolves `ILoraLibrary`, calls `Decide` with `File.Exists`, and returns `Results.File(...)` /
    `Results.Redirect(...)` / `Results.NotFound()`. With `CacheForever`, set
    `Cache-Control: public, max-age=31536000, immutable`.
  - Turn a `file://` URL into a path with `new Uri(url).LocalPath` inside `TryCreate`.
  - `ElectronDesktopShell` uses `Electron.Shell.ShowItemInFolderAsync`, `Electron.Shell.OpenExternalAsync`
    and `Electron.Dialog.ShowOpenDialogAsync` (main window, filter `*.db`).
- [ ] **Step 4: Run.** Expected: PASS.
- [ ] **Step 5: Commit** `feat: library picture endpoint and desktop shell actions (#24)` and push.

### Task 9: The LoRA Viewer page and the painted import surface

**Files:**
- Create:
  - `src/DiffusionNexus.Studio.Core/Library/LoraCardFilter.cs`,
    `tests/DiffusionNexus.Studio.Core.Tests/Library/LoraCardFilterTests.cs`;
  - `src/DiffusionNexus.Studio.Electron/Components/Pages/LoraViewer/{LoraViewerPage,ImportSurface}.razor`;
  - `tests/DiffusionNexus.Studio.Electron.Tests/Components/LoraViewer/LoraViewerPageTests.cs`;
  - fakes in `tests/…Electron.Tests/Support/`: `FakeLoraLibrary`, `FakeLegacyImportService`
    (`ILegacyImportService`, with a settable `Current` and raisable events), `FakeStudioDatabase`.
- Delete: `Components/Mockups/LoraViewerPage.razor`.
- Modify:
  - `MockPagesTests.cs` (drop the LoRA Viewer cases);
  - `wwwroot/app.css` (tile, chips, surface; outside the MOCKUP block);
  - `_Imports.razor` if needed.

**Interfaces:**
- Produces:
  - `public enum LoraSort { NameAsc, RecentlyAdded, RecentlyPublished }`;
  - `public static IReadOnlyList<LoraCard> LoraCardFilter.Apply(IEnumerable<LoraCard> cards, string? query, IReadOnlySet<string> baseModels, LoraSort sort)`.
    An empty set means all; "Unknown" is a base model name.
  - `public static IReadOnlyList<string> LoraCardFilter.BaseModelsOf(IEnumerable<LoraCard> cards)`: sorted,
    with "Unknown" last.

- [ ] **Step 1: Write the failing `LoraCardFilterTests`:**
  - search matches name, trigger word or file name, ignoring case;
  - several base models match any;
  - the three sorts (name sort uses `StringComparer.OrdinalIgnoreCase`; dates newest first);
  - `BaseModelsOf` puts Unknown last.
- [ ] **Step 2: Write the failing `LoraViewerPageTests`:**
  - one test per surface state of the spec's table, with the exact copy: Found, Importing (with Cancel),
    Not found (link to `settings`), Too old, Failed, Library unavailable;
  - `Surface_ClickStartsImport`; `Surface_EnterStartsImport`; `Surface_HasButtonRole`;
  - `Surface_ShowsRunningImport_AfterReopen` (Review Focus 5);
  - `Cards_RenderInSelectableGrid`;
  - `Sfw_HidesNsfwCards_AndShowsCount`;
  - `Search_Filter_Sort_ChangeTheGrid`;
  - `LayoutSwitch_GridAndShowcase` (Showcase passes the picture's aspect ratio);
  - `CardButtons_AreTileTools`;
  - `CopyTriggerWords_UsesClipboard_DisabledWhenNone`;
  - `CopyFilename_UsesClipboard`;
  - `OpenFolder_CallsShell`;
  - `OpenOnCivitai_BuildsUrl_DisabledWithoutPage`;
  - `MissingNote_ShowsCount_LinksToMissingPage`;
  - `BatchCommitted_ReloadsCards`.
- [ ] **Step 3: Run** both filters. Expected: FAIL.
- [ ] **Step 4: Implement `LoraCardFilter`, then the page.**
  - Follow `Components/Mockups/GalleryPage.razor` for: header section, `ContentRules.Filter`, the hidden
    note, `SelectionBar` + `SelectableGrid` with `SelectionChanged="() => { }"`, `ContentModes.Changed`
    subscription and dispose.
  - The search is debounced 200 ms with a `CancellationTokenSource`.
  - Images: `<img loading="lazy" src="library/images/@id?size=thumb">`, with "No preview" on error (an
    `onerror` class swap in markup, no new JS file).
  - Tiles get `content-visibility: auto`.
  - Subscribe to `ILegacyImportService.Changed` / `BatchCommitted`, and read `IStudioDatabase.Status` on
    render.
  - Delete the mock page.
- [ ] **Step 5: Run all tests.** Expected: PASS.
- [ ] **Step 6: Commit** `feat: the real LoRA Viewer with the import painted on the empty grid (#24)` and
  push.

### Task 10: The read-only detail panel

**Files:**
- Create: `src/DiffusionNexus.Studio.Electron/Components/Pages/LoraViewer/LoraDetailPanel.razor`,
  `src/DiffusionNexus.Studio.Electron/Services/Library/LoraPicture.cs`,
  `tests/…Electron.Tests/Components/LoraViewer/LoraDetailPanelTests.cs`.
- Modify: `LoraViewerPage.razor` (`OnOpen` opens the panel; Esc / ✕ close it).

**Interfaces:**
- Consumes: `ILoraLibrary.GetDetailAsync`, `ViewerLink<TItem>` (see `GalleryPage.razor` for construction).
- Produces: `public sealed class LoraPicture : IViewerItem, IGenerationInfoItem`, built from
  `LoraPictureDetail`.
  - `Key` = the image ID as a string.
  - `Picture` = `new ViewerPicture($"library/images/{id}?size=full", null)`.
  - `Info` = prompt, negative prompt, model, no LoRAs, seed, width, height.

- [ ] **Step 1: Write the failing tests:**
  - `DoubleClick_OpensPanel_ForThatCard`;
  - `DoubleClickOther_SwitchesPanel`;
  - `Close_ByButtonAndEsc`;
  - `VersionSelector_InstalledFirst_Marked`;
  - `Files_ShowSizePathAndHashPrefix`;
  - `Description_RendersAsText` (a `<script>` shows as text);
  - `Pictures_SfwHidesNsfw_WithCount`;
  - `PictureDoubleClick_OpensViewer`;
  - `CopyTriggerWords_InPanel`.
- [ ] **Step 2: Run.** Expected: FAIL.
- [ ] **Step 3: Implement.**
  - The picture strip is its own `SelectableGrid<LoraPicture>` with its own `SelectionModel`.
  - The `ViewerLink<LoraPicture>` lives in the panel and is disposed with it.
  - The panel sits on the page's right; the grid narrows (CSS grid column).
- [ ] **Step 4: Run.** Expected: PASS.
- [ ] **Step 5: Commit** `feat: read-only LoRA detail panel, pictures open in the image viewer (#24)` and
  push.

### Task 11: The missing-files page

**Files:**
- Create: `src/DiffusionNexus.Studio.Electron/Components/Pages/LoraViewer/MissingFilesPage.razor` (route
  `/lora-viewer/missing`), `tests/…Electron.Tests/Components/LoraViewer/MissingFilesPageTests.cs`.

- [ ] **Step 1: Write the failing tests:**
  - `Open_RunsCheckFirst_ShowsProgress`;
  - `Dispose_CancelsCheck` (Review Focus 5);
  - `List_ShowsRows_SfwHidesNsfw_WithCount`;
  - `Remove_AsksInline_ThenRemovesOne`;
  - `RemoveAll_AsksInline_ActsOnVisibleOnly`;
  - `Cancel_ConfirmationLeavesList`;
  - `CameBack_IsReported`;
  - `NoMissing_SaysSo`.
  - The confirmation text is exactly the spec's quote, with N filled in.
- [ ] **Step 2: Run.** Expected: FAIL.
- [ ] **Step 3: Implement.**
  - The check is `VerifyFilesAsync` with progress, then `GetMissingFilesAsync`.
  - There is no selection model; it is a plain list with buttons.
  - A back link leads to the LoRA Viewer.
- [ ] **Step 4: Run.** Expected: PASS.
- [ ] **Step 5: Commit** `feat: missing-files list and cleanup, never brought back by an import (#24)` and
  push.

### Task 12: Settings section "Data from DiffusionNexus"

**Files:**
- Create: `src/DiffusionNexus.Studio.Electron/Components/Pages/Settings/LegacyImportSection.razor`,
  `tests/…Electron.Tests/Components/Settings/LegacyImportSectionTests.cs`.
- Modify: `Components/Mockups/SettingsPage.razor`. The section goes at the top; the rest keeps its
  placeholder. `MockPagesTests` changes if the Settings case asserts the old markup.

- [ ] **Step 1: Write the failing tests:**
  - `ShowsPath_DefaultOrSaved`;
  - `ChooseFile_SavesPath_AndProbesAgain`;
  - `UseDefault_ClearsPath`;
  - `ShowsProbeResult` (one test per outcome);
  - `ShowsLastImport`;
  - `ShowsSettingsBroughtOver_NeverKeyValues`;
  - `ImportAgain_StartsImport_SharesProgress`;
  - `Section_HasNoMockupLabel`.
- [ ] **Step 2: Run.** Expected: FAIL.
- [ ] **Step 3: Implement**, with the spec's "Settings" section content.
- [ ] **Step 4: Run all tests.** Expected: PASS.
- [ ] **Step 5: Commit** `feat: Settings section to import from DiffusionNexus again (#24)` and push.

### Task 13: Documentation, the real-library check, the PR

**Files:** Modify `CLAUDE.md` (project table + a "Library data" section, as the spec's Delivery says).

- [ ] **Step 1: Update `CLAUDE.md`.** Commit `docs: library data rules in CLAUDE.md (#24)`.
- [ ] **Step 2: Full gate.** `dotnet build` (0 warnings), `dotnet test`, the script tests, the licence check.
  All pass.
- [ ] **Step 3: On-screen check, with the owner's library** (spec, "On screen").
  - First ask the owner to close the installed Studio if it is open.
  - Move any existing `%LocalAppData%\DiffusionNexus.Studio\studio.db` aside.
  - Record the old file's SHA-256 before and after.
  - Expected:
    - 1,815 cards;
    - the old file unchanged;
    - tile clicks respond within about 150 ms. **If not, stop and report** (spec, "Speed");
    - "Import again" adds 0.
  - Remove all on the missing page **only after asking the owner**.
  - Screenshots: the window only, on the BenQ.
- [ ] **Step 4: Review rounds.** Up to 3 `/code-review` rounds by a fresh Opus subagent (diff + spec +
  plan). Verify and fix confirmed findings.
- [ ] **Step 5: Open the PR** into `main`.
  - Body: what the owner sees, the measurements, deviations (the single add-if-absent settings save), and
    "Closes #24".
  - **Do not merge** without the owner's explicit go.
