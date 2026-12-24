using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Data.Legacy;

/// <summary>
/// One import run from the old app: copy its database, bring over the settings, then every old model Studio does not
/// have yet, a batch at a time, then what the old app knows about the gallery's pictures (#75), and log the run in
/// <c>LegacyImports</c>. Add-only: nothing Studio has is changed.
/// </summary>
/// <remarks>
/// The old app's file is touched by the copy only (<see cref="LegacySnapshot"/>, read-only); everything else reads the
/// copy, which is deleted at the end. Each batch is one fresh context and one transaction, so memory stays flat and a
/// failed batch leaves nothing behind, its thumbnail files included. The settings come first: during a first import the
/// LoRA folders are not set yet, and the cards that fill in meanwhile must already follow the imported ones.
/// </remarks>
internal sealed class LegacyImporter(
    IDbContextFactory<StudioDbContext> factory,
    StudioDataOptions options,
    IStudioSettingsStore settings,
    int batchSize = 100)
{
    /// <summary>The name of a run's folder in the temp folder starts with this, and nothing else's does.</summary>
    internal const string SnapshotFolderPrefix = "dn-studio-import-";

    private readonly int _batchSize = batchSize > 0
        ? batchSize
        : throw new ArgumentOutOfRangeException(nameof(batchSize), batchSize, "A batch holds at least one model.");

    /// <summary>Where the run's copy of the old database goes, in a folder of its own. Tests pass a temp folder they watch.</summary>
    internal string TempRoot { get; init; } = Path.GetTempPath();

    /// <summary>How many gallery pictures one batch holds. Tests make it small.</summary>
    internal int GalleryBatchSize { get; init; } = 1000;

    /// <summary>The user's own writes, which go before the next batch.</summary>
    internal UserWrites UserWrites { get; init; } = new();

    /// <summary>Where the run says what it does: each phase with its counts and its time, and the end (#99).</summary>
    internal ILogger Log { get; init; } = NullLogger.Instance;

    /// <summary>
    /// Runs the import and returns what it did, also when it failed or was cancelled: the batches saved by then stay,
    /// and the counts are what was saved. Throws only when the run's own <c>LegacyImports</c> row cannot be written.
    /// </summary>
    /// <param name="batchCommitted">Called after each batch of models that saved something.</param>
    /// <param name="galleryChanged">Called after each batch of gallery ratings or marks that saved something, and when that step ended.</param>
    public async Task<ImportRunSummary> RunAsync(
        string sourcePath, IProgress<ImportProgress> progress, Action batchCommitted, Action galleryChanged, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(batchCommitted);
        ArgumentNullException.ThrowIfNull(galleryChanged);

        var startedAt = DateTimeOffset.UtcNow;
        var run = new RunCounts();
        IReadOnlyList<string> settingsWritten = [];
        string outcome;
        string? error = null;
        var snapshotFolder = Path.Combine(TempRoot, $"{SnapshotFolderPrefix}{Guid.NewGuid():N}");

        // A run that was killed left its copy (about 185 MB) behind: there is only one run at a time, so any such
        // folder is stale.
        SweepStaleSnapshots();

        // The phase it is in, for the line at its end: one failure is one error in the log.
        var import = Log.Step("The import from the old app", sourcePath, startLevel: LogLevel.Information);
        var during = "copying the old database";
        Exception? cause = null;

        try
        {
            var phase = Log.Step("Copying the old database");
            progress.Report(new ImportProgress(ImportPhase.CopyingDatabase, 0, 0, null));
            var snapshot = await CopyAsync(sourcePath, snapshotFolder, ct);

            await using var legacy = new LegacyDbContext(LegacyDbContext.SnapshotConnectionString(snapshot));

            // In a stable order, so a batch is always the same models. Read before the settings, so every state the
            // run reports knows how many models there are.
            var ids = await legacy.Models.OrderBy(m => m.Id).Select(m => m.Id).ToListAsync(ct);
            run.Total = ids.Count;
            phase.Done(LogText.Count(run.Total, "model in it", "models in it"));

            // A failing settings step fails the run here, before any model is brought over; a retry starts again.
            progress.Report(new ImportProgress(ImportPhase.ImportingSettings, run.Done, run.Total, null));
            during = "bringing over the settings";
            phase = Log.Step("Bringing over the settings");
            settingsWritten = await ImportSettingsAsync(legacy, ct);
            phase.Done($"{settingsWritten.Count} new", LogText.List(settingsWritten));

            during = "bringing over the models";
            phase = Log.Step("Bringing over the models");
            await ImportModelsAsync(legacy, ids, run, progress, batchCommitted, ct);
            phase.Done(ModelCounts(run));

            during = "bringing over the gallery's ratings and marks";
            phase = Log.Step("Bringing over the gallery's ratings and marks");
            await ImportGalleryAsync(snapshot, run, progress, galleryChanged, ct);
            phase.Done(LogText.Count(run.GalleryRatings, "rating", "ratings"));
            outcome = ImportOutcomes.Completed;
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // Whatever broke after the user cancelled is part of the cancel, not an error of its own.
            outcome = ImportOutcomes.Cancelled;
        }
        catch (Exception ex)
        {
            outcome = ImportOutcomes.Failed;
            error = StudioDatabase.Describe(ex);
            cause = ex;
        }
        finally
        {
            DeleteFolder(snapshotFolder);
        }

        var counts = $"{ModelCounts(run)}, {LogText.Count(run.GalleryRatings, "rating", "ratings")}";
        switch (outcome)
        {
            case ImportOutcomes.Completed: import.Done(counts); break;
            case ImportOutcomes.Cancelled: import.Stopped($"while {during}; {counts}"); break;
            default: import.Failed(cause, sourcePath, $"while {during}; {counts}"); break;
        }

        var summary = new ImportRunSummary(
            startedAt, DateTimeOffset.UtcNow, sourcePath, run.Added, run.Skipped, run.Pictures, run.Thumbnails, outcome, error, settingsWritten,
            run.GalleryRatings);
        await WriteRunAsync(factory, summary);
        return summary;
    }

    private static string ModelCounts(RunCounts run) => string.Join(", ",
        LogText.Count(run.Added, "model added", "models added"), LogText.Count(run.Skipped, "skipped", "skipped"),
        LogText.Count(run.Pictures, "picture", "pictures"), LogText.Count(run.Thumbnails, "preview", "previews"));

    /// <summary>Copies the old database and checks the copy has every column the import reads. Returns the copy.</summary>
    private static async Task<string> CopyAsync(string sourcePath, string snapshotFolder, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            throw new FileNotFoundException($"There is no database of DiffusionNexus at {sourcePath}.");

        // The backup itself cannot be cancelled (SQLite's backup call is synchronous); the run is on a background
        // thread already, so the token is checked before and after it.
        var snapshot = await LegacySnapshot.CopyAsync(sourcePath, snapshotFolder, ct);
        ct.ThrowIfCancellationRequested();

        // Probed on the copy, never the source: a missing column fails here with a clear message, not mid-import.
        var probe = await LegacyProber.ProbeAsync(snapshot, ct);
        return probe.Outcome switch
        {
            LegacyProbeOutcome.Found => snapshot,
            LegacyProbeOutcome.TooOld => throw new InvalidDataException(
                $"The database of DiffusionNexus is too old to import. Open DiffusionNexus once so it updates its database, then import. {probe.Message}"),
            _ => throw new InvalidDataException(probe.Message ?? "The database of DiffusionNexus could not be read."),
        };
    }

    private async Task ImportModelsAsync(
        LegacyDbContext legacy, List<int> ids, RunCounts run, IProgress<ImportProgress> progress, Action batchCommitted, CancellationToken ct)
    {
        // Once, before the first batch: every old model is compared with what Studio held before the run, never
        // with what this run added, so the old database's own duplicates all come over whatever the batch size.
        var studio = await StudioState.ReadAsync(factory, ct);

        progress.Report(new ImportProgress(ImportPhase.ImportingLoras, 0, run.Total, null));

        foreach (var batch in ids.Chunk(_batchSize))
        {
            ct.ThrowIfCancellationRequested();
            await UserWrites.LetThemGoFirstAsync(ct);

            if (await ImportBatchAsync(legacy, batch, studio, run, ct))
                batchCommitted();

            progress.Report(new ImportProgress(ImportPhase.ImportingLoras, run.Done, run.Total, null));
        }
    }

    /// <summary>One batch of old models. Returns whether it saved anything (a batch of skipped models saves nothing).</summary>
    private async Task<bool> ImportBatchAsync(LegacyDbContext legacy, int[] ids, StudioState studio, RunCounts run, CancellationToken ct)
    {
        var keep = await ModelsToAddAsync(legacy, ids, studio, ct);
        var skipped = ids.Length - keep.Length;

        if (keep.Length == 0)
        {
            run.Skipped += skipped;
            run.Done += ids.Length;
            return false;
        }

        var graphs = await legacy.Models
            .Where(m => keep.Contains(m.Id))
            .Include(m => m.Creator)
            .Include(m => m.Tags).ThenInclude(t => t.Tag)
            .Include(m => m.SyncState)
            .Include(m => m.Versions).ThenInclude(v => v.Files)
            .Include(m => m.Versions).ThenInclude(v => v.Images)
            .Include(m => m.Versions).ThenInclude(v => v.TriggerWords)
            .AsSplitQuery()
            .OrderBy(m => m.Id)
            .ToListAsync(ct);

        var written = new List<string>();
        var committed = false;
        var newCreators = new Dictionary<string, Creator>(StringComparer.OrdinalIgnoreCase);
        var newTags = new Dictionary<string, Tag>(StringComparer.Ordinal);
        int pictures;

        try
        {
            // Written before the save, so a saved picture always has its file; tracked, so a failed batch deletes
            // exactly its own files.
            var thumbnailFiles = await WriteThumbnailsAsync(legacy, graphs, written, ct);

            var models = new List<Model>(graphs.Count);
            foreach (var old in graphs)
            {
                var model = LegacyMapper.ToModel(old, thumbnailFiles);
                AttachCreator(model, old.Creator, studio, newCreators);
                AttachTags(model, old.Tags, studio, newTags);
                models.Add(model);
            }

            pictures = models.Sum(m => m.Versions.Sum(v => v.Images.Count));

            await using var context = await factory.CreateDbContextAsync(ct);
            await using var transaction = await context.Database.BeginTransactionAsync(ct);
            context.Models.AddRange(models);
            await context.SaveChangesAsync(ct);

            // Not cancellable: once it runs, the batch is saved whole or not at all, and its files follow that.
            await transaction.CommitAsync(CancellationToken.None);
            committed = true;
        }
        catch
        {
            if (!committed)
                DeleteFiles(written);

            throw;
        }

        // Saved: later batches reuse these rows instead of adding a second creator or tag of the same name.
        foreach (var (username, creator) in newCreators)
            studio.CreatorIds.TryAdd(username, creator.Id);

        foreach (var (name, tag) in newTags)
            studio.TagIds.TryAdd(name, tag.Id);

        run.Added += keep.Length;
        run.Skipped += skipped;
        run.Done += ids.Length;
        run.Pictures += pictures;
        run.Thumbnails += written.Count;
        return true;
    }

    /// <summary>
    /// The add-only rule: the batch's models Studio does not hold yet. Reads only the keys it compares, so a skipped
    /// model is not read further.
    /// </summary>
    private static async Task<int[]> ModelsToAddAsync(LegacyDbContext legacy, int[] ids, StudioState studio, CancellationToken ct)
    {
        var models = await legacy.Models
            .Where(m => ids.Contains(m.Id))
            .Select(m => new { m.Id, m.CivitaiId })
            .ToListAsync(ct);

        var versions = await legacy.ModelVersions
            .Where(v => ids.Contains(v.ModelId))
            .Select(v => new { v.Id, v.ModelId, v.CivitaiId })
            .ToListAsync(ct);

        var versionIds = versions.Select(v => v.Id).ToArray();
        var paths = await legacy.ModelFiles
            .Where(f => versionIds.Contains(f.ModelVersionId) && f.LocalPath != null)
            .Select(f => new { f.ModelVersionId, f.LocalPath })
            .ToListAsync(ct);

        var modelOfVersion = versions.ToDictionary(v => v.Id, v => v.ModelId);
        var held = new HashSet<int>();

        foreach (var model in models)
        {
            if (studio.LegacyIds.Contains(model.Id) || (model.CivitaiId is { } civitaiId && studio.ModelCivitaiIds.Contains(civitaiId)))
                held.Add(model.Id);
        }

        foreach (var version in versions)
        {
            if (version.CivitaiId is { } civitaiId && studio.VersionCivitaiIds.Contains(civitaiId))
                held.Add(version.ModelId);
        }

        foreach (var file in paths)
        {
            if (studio.Paths.Contains(file.LocalPath!))
                held.Add(modelOfVersion[file.ModelVersionId]);
        }

        return [.. models.Select(m => m.Id).Where(id => !held.Contains(id)).Order()];
    }

    /// <summary>
    /// Writes the batch's non-empty thumbnail BLOBs as files and returns their names by old picture id. Every path is
    /// added to <paramref name="written"/> before its file is written, so a half-written file is deleted too.
    /// </summary>
    private async Task<IReadOnlyDictionary<int, string>> WriteThumbnailsAsync(
        LegacyDbContext legacy, List<LegacyModel> graphs, List<string> written, CancellationToken ct)
    {
        var images = graphs.SelectMany(m => m.Versions).SelectMany(v => v.Images).ToDictionary(i => i.Id);
        var imageIds = images.Keys.ToArray();
        var names = new Dictionary<int, string>();
        if (imageIds.Length == 0)
            return names;

        // The bytes only from here (the table-split set), only for this batch's kept models.
        var thumbnails = await legacy.ImageThumbnails
            .Where(t => imageIds.Contains(t.Id) && t.ThumbnailData != null)
            .ToListAsync(ct);

        foreach (var thumbnail in thumbnails.OrderBy(t => t.Id))
        {
            if (thumbnail.ThumbnailData is not { Length: > 0 } bytes)
                continue;

            Directory.CreateDirectory(options.ThumbnailFolder);
            var name = $"{Guid.NewGuid():N}.{LegacyMapper.ThumbnailExtension(images[thumbnail.Id].ThumbnailMimeType)}";
            var path = Path.Combine(options.ThumbnailFolder, name);

            written.Add(path);
            await File.WriteAllBytesAsync(path, bytes, ct);
            names[thumbnail.Id] = name;
        }

        return names;
    }

    /// <summary>Reuses a creator by username, ignoring case: one Studio has, or one this batch already adds.</summary>
    private static void AttachCreator(Model model, LegacyCreator? old, StudioState studio, Dictionary<string, Creator> newCreators)
    {
        if (old is null)
            return;

        if (studio.CreatorIds.TryGetValue(old.Username, out var id))
        {
            model.CreatorId = id;
            return;
        }

        if (!newCreators.TryGetValue(old.Username, out var creator))
            newCreators[old.Username] = creator = LegacyMapper.ToCreator(old);

        model.Creator = creator;
    }

    /// <summary>Reuses a tag by normalized name. Each tag once per model, so two old tags of one name never collide.</summary>
    private static void AttachTags(Model model, List<LegacyModelTag> links, StudioState studio, Dictionary<string, Tag> newTags)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var link in links.OrderBy(l => l.TagId))
        {
            if (link.Tag is not { } old || !seen.Add(old.NormalizedName))
                continue;

            if (studio.TagIds.TryGetValue(old.NormalizedName, out var id))
            {
                model.Tags.Add(new ModelTag { TagId = id });
                continue;
            }

            if (!newTags.TryGetValue(old.NormalizedName, out var tag))
                newTags[old.NormalizedName] = tag = LegacyMapper.ToTag(old);

            model.Tags.Add(new ModelTag { Tag = tag });
        }
    }

    /// <summary>
    /// The old tagger's ratings with their tags, then the old app's marks (#75), each only for a file Studio has none for. An
    /// old database without those tables, or with nothing in them, has nothing to bring over: no error, and no phase of its own.
    /// </summary>
    private async Task ImportGalleryAsync(
        string snapshot, RunCounts run, IProgress<ImportProgress> progress, Action galleryChanged, CancellationToken ct)
    {
        await using var old = await LegacyGalleryReader.OpenAsync(snapshot, ct);
        var total = old.HasRatings ? await old.CountRatingsAsync(ct) : 0;
        var marks = old.HasMarks ? await old.ReadMarksAsync(ct) : [];
        if (total == 0 && marks.Count == 0) return;

        try
        {
            if (total > 0) await ImportRatingsAsync(old, total, run, progress, galleryChanged, ct);

            foreach (var batch in marks.Chunk(GalleryBatchSize))
            {
                ct.ThrowIfCancellationRequested();
                await UserWrites.LetThemGoFirstAsync(ct);
                if (await ImportMarksAsync(batch, ct)) galleryChanged();
            }
        }
        finally
        {
            // Also when it stopped half-way: the batches saved by then stay.
            galleryChanged();
        }
    }

    private async Task ImportRatingsAsync(
        LegacyGalleryReader old, int total, RunCounts run, IProgress<ImportProgress> progress, Action galleryChanged, CancellationToken ct)
    {
        progress.Report(new ImportProgress(ImportPhase.ImportingGalleryRatings, 0, total, null));

        Dictionary<string, int> tagIds;
        await using (var context = await factory.CreateDbContextAsync(ct))
            tagIds = await context.GalleryTags.ToDictionaryAsync(t => t.Name, t => t.Id, StringComparer.Ordinal, ct);

        var done = 0;
        var lastId = int.MinValue;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            await UserWrites.LetThemGoFirstAsync(ct);
            var batch = await old.ReadRatingsAsync(lastId, GalleryBatchSize, ct);
            if (batch.Count == 0) return;

            var tags = (await old.ReadTagsAsync(batch[0].Id, batch[^1].Id, ct)).ToLookup(t => t.RatingId);
            var added = await ImportRatingBatchAsync(batch, tags, tagIds, ct);
            run.GalleryRatings += added;
            done += batch.Count;
            lastId = batch[^1].Id;

            if (added > 0) galleryChanged();
            progress.Report(new ImportProgress(ImportPhase.ImportingGalleryRatings, done, total, null));
        }
    }

    /// <summary>One batch of old ratings, saved whole or not at all. Returns how many Studio did not have yet.</summary>
    private async Task<int> ImportRatingBatchAsync(
        List<LegacyGalleryRating> batch, ILookup<int, LegacyGalleryTag> tags, Dictionary<string, int> tagIds, CancellationToken ct)
    {
        var newTags = new Dictionary<string, GalleryTagName>(StringComparer.Ordinal);
        var checks = new List<GalleryFileCheck>();

        await using var context = await factory.CreateDbContextAsync(ct);
        await using var transaction = await context.Database.BeginTransactionAsync(ct);

        // The files Studio has a rating for, and then those of this batch too: the old app told two spellings of an umlaut apart.
        string[] keys = [.. batch.Select(r => GalleryPathKey.Of(r.FilePath)).Distinct()];
        var held = (await context.GalleryChecks.Where(c => keys.Contains(c.PathKey)).Select(c => c.PathKey).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        // Words that came in since the import began: Studio's own tagger may be running (#82).
        string[] unknown = [.. batch.SelectMany(r => tags[r.Id]).Select(t => t.Name).Where(n => !tagIds.ContainsKey(n)).Distinct(StringComparer.Ordinal)];
        foreach (var names in unknown.Chunk(500))
        {
            foreach (var word in await context.GalleryTags.AsNoTracking().Where(t => names.Contains(t.Name)).ToListAsync(ct))
                tagIds[word.Name] = word.Id;
        }

        foreach (var rating in batch)
        {
            // Without the file's time nobody could ever tell whether the rating is still the file's.
            if (rating.FileLastWriteUtc is not { } written || !held.Add(GalleryPathKey.Of(rating.FilePath))) continue;

            // Nothing about whether the picture is still (IsStill): the old app never asked, and its rating is of the first frame alone (#101).
            var check = new GalleryFileCheck
            {
                PathKey = GalleryPathKey.Of(rating.FilePath),
                FilePath = rating.FilePath,
                FileSize = rating.FileSize,
                FileLastWriteUtcTicks = written.UtcTicks,
                RatingLabel = rating.RatingLabel,
                RatingScore = rating.RatingScore,
                CheckedAt = rating.IndexedAt ?? DateTimeOffset.UtcNow,
                Source = GalleryFileCheck.FromTheOldApp,
            };
            foreach (var tag in tags[rating.Id])
            {
                if (tagIds.TryGetValue(tag.Name, out var id))
                {
                    check.Tags.Add(new GalleryFileCheckTag { TagId = id, Confidence = tag.Confidence });
                    continue;
                }

                if (!newTags.TryGetValue(tag.Name, out var name)) newTags[tag.Name] = name = new GalleryTagName { Name = tag.Name };
                check.Tags.Add(new GalleryFileCheckTag { Tag = name, Confidence = tag.Confidence });
            }

            checks.Add(check);
        }

        if (checks.Count == 0) return 0;

        context.GalleryChecks.AddRange(checks);
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(CancellationToken.None);

        // Saved: later batches use these words instead of adding them again.
        foreach (var (name, tag) in newTags) tagIds.TryAdd(name, tag.Id);
        return checks.Count;
    }

    /// <summary>
    /// The old app's marks, only for files Studio has no mark for: a mark in Studio is the user's, and newer. Which those are
    /// is asked in the transaction that writes, so one he sets while the import runs is not lost either.
    /// </summary>
    private async Task<bool> ImportMarksAsync(LegacyGalleryMark[] batch, CancellationToken ct)
    {
        await using var context = await factory.CreateDbContextAsync(ct);
        await using var transaction = await context.Database.BeginTransactionAsync(ct);

        string[] keys = [.. batch.Select(m => GalleryPathKey.Of(m.FilePath)).Distinct()];
        var held = (await context.GalleryMarks.Where(m => keys.Contains(m.PathKey)).Select(m => m.PathKey).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        var now = DateTimeOffset.UtcNow;
        foreach (var mark in batch)
        {
            var key = GalleryPathKey.Of(mark.FilePath);
            if (held.Add(key)) context.GalleryMarks.Add(new GalleryFileMark { PathKey = key, FilePath = mark.FilePath, IsNsfw = mark.IsNsfw, MarkedAt = now });
        }

        if (await context.SaveChangesAsync(ct) == 0) return false;

        await transaction.CommitAsync(CancellationToken.None);
        return true;
    }

    /// <summary>The old settings, into the keys that are still absent; returns the keys written.</summary>
    private async Task<IReadOnlyList<string>> ImportSettingsAsync(LegacyDbContext legacy, CancellationToken ct)
    {
        var app = await legacy.AppSettings.OrderBy(s => s.Id).FirstOrDefaultAsync(ct);

        // The old Order can repeat; the id breaks the tie, so the list keeps the order the old app showed.
        var loraFolders = await legacy.LoraSources.OrderBy(s => s.Order).ThenBy(s => s.Id).ToListAsync(ct);
        var galleryFolders = await legacy.ImageGalleries.OrderBy(g => g.Order).ThenBy(g => g.Id).ToListAsync(ct);
        var baseModelFolders = await legacy.BaseModelFolders.OrderBy(f => f.Order).ThenBy(f => f.Id).ToListAsync(ct);
        var categories = await legacy.DatasetCategories.OrderBy(c => c.Order).ThenBy(c => c.Id).ToListAsync(ct);

        // The protected keys are passed on as opaque text: never trimmed, never shown, never logged.
        var imported = new ImportedSettings(
            ListOrNull(loraFolders.Select(s => new FolderSetting(s.FolderPath, s.IsEnabled))),
            ListOrNull(galleryFolders.Select(g => new FolderSetting(g.FolderPath, g.IsEnabled))),
            ListOrNull(baseModelFolders.Select(f => new BaseModelFolderSetting(f.FolderPath, f.IsEnabled, f.IsDefault))),
            TextOrNull(app?.DatasetStoragePath),
            ListOrNull(categories.Select(c => new DatasetCategorySetting(c.Name, c.Description, c.IsDefault))),
            TextOrNull(app?.EncryptedCivitaiApiKey),
            TextOrNull(app?.EncryptedHuggingfaceApiKey));

        return await settings.SaveImportedIfAbsentAsync(imported, ct);
    }

    /// <summary>An empty old list has nothing to bring over, so its key stays absent (null), not an empty list.</summary>
    private static IReadOnlyList<T>? ListOrNull<T>(IEnumerable<T> items)
    {
        List<T> list = [.. items];
        return list.Count == 0 ? null : list;
    }

    private static string? TextOrNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    /// <summary>
    /// The run's <c>LegacyImports</c> row. Written whatever the outcome and never cancelled: a cancelled run is logged
    /// too. The service writes one through here for a run that ended before the importer started.
    /// </summary>
    internal static async Task WriteRunAsync(IDbContextFactory<StudioDbContext> factory, ImportRunSummary summary)
    {
        await using var context = await factory.CreateDbContextAsync(CancellationToken.None);
        context.LegacyImports.Add(new LegacyImport
        {
            StartedAt = summary.StartedAt,
            FinishedAt = summary.FinishedAt,
            SourcePath = summary.SourcePath,
            Added = summary.Added,
            Skipped = summary.Skipped,
            Pictures = summary.Pictures,
            Thumbnails = summary.Thumbnails,
            GalleryChecks = summary.GalleryRatings,
            Outcome = summary.Outcome,
            Error = summary.Error,
            SettingsWritten = summary.SettingsWritten.Count > 0 ? string.Join(",", summary.SettingsWritten) : null,
        });
        await context.SaveChangesAsync(CancellationToken.None);
    }

    private static void DeleteFiles(List<string> paths)
    {
        foreach (var path in paths)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The batch's own error is the one worth passing on; an orphan file costs only disk space.
            }
        }
    }

    /// <summary>
    /// Deletes the folders directly under <see cref="TempRoot"/> whose name starts with this importer's prefix. Nothing
    /// else is touched, and a folder that cannot be deleted (a file still open) is left for the next run.
    /// </summary>
    private void SweepStaleSnapshots()
    {
        string[] folders;
        try
        {
            folders = Directory.GetDirectories(TempRoot, SnapshotFolderPrefix + "*", SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var folder in folders)
        {
            // The search pattern ignores case and also matches 8.3 short names: the real name must start with exactly the prefix.
            if (Path.GetFileName(folder).StartsWith(SnapshotFolderPrefix, StringComparison.Ordinal))
                DeleteFolder(folder);
        }
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A copy left in the temp folder is not worth failing the run for; the system cleans the temp folder.
        }
    }

    /// <summary>What the run has saved so far, and how far it got.</summary>
    private sealed class RunCounts
    {
        public int Total { get; set; }

        public int Done { get; set; }

        public int Added { get; set; }

        public int Skipped { get; set; }

        public int Pictures { get; set; }

        public int Thumbnails { get; set; }

        public int GalleryRatings { get; set; }
    }

    /// <summary>What Studio held before the run: the add-only rule's keys, and the creators and tags to reuse.</summary>
    private sealed class StudioState
    {
        /// <summary>Old model ids Studio has (a model's <c>LegacyId</c>) or the cleanup dismissed.</summary>
        public required HashSet<int> LegacyIds { get; init; }

        /// <summary>
        /// File paths, compared in memory ignoring case: SQLite's NOCASE folds only ASCII, and a path with an umlaut
        /// must match in another case too.
        /// </summary>
        public required HashSet<string> Paths { get; init; }

        public required HashSet<int> ModelCivitaiIds { get; init; }

        public required HashSet<int> VersionCivitaiIds { get; init; }

        /// <summary>Creator ids by username, ignoring case; grows with each saved batch.</summary>
        public required Dictionary<string, int> CreatorIds { get; init; }

        /// <summary>Tag ids by normalized name; grows with each saved batch.</summary>
        public required Dictionary<string, int> TagIds { get; init; }

        public static async Task<StudioState> ReadAsync(IDbContextFactory<StudioDbContext> factory, CancellationToken ct)
        {
            // Seven statements, one snapshot: a removal that runs beside them can never be half seen.
            await using var context = await factory.CreateDbContextAsync(ct);
            await using var read = await LoraCards.BeginReadAsync(context, ct);

            var legacyIds = await context.Models.Where(m => m.LegacyId != null).Select(m => m.LegacyId!.Value).ToListAsync(ct);
            var dismissed = await context.DismissedLegacyModels.Select(d => d.LegacyId).ToListAsync(ct);
            var paths = await context.ModelFiles.Where(f => f.LocalPath != null).Select(f => f.LocalPath!).ToListAsync(ct);
            var modelCivitaiIds = await context.Models.Where(m => m.CivitaiId != null).Select(m => m.CivitaiId!.Value).ToListAsync(ct);
            var versionCivitaiIds = await context.ModelVersions.Where(v => v.CivitaiId != null).Select(v => v.CivitaiId!.Value).ToListAsync(ct);
            var creators = await context.Creators.OrderBy(c => c.Id).Select(c => new { c.Id, c.Username }).ToListAsync(ct);
            var tags = await context.Tags.OrderBy(t => t.Id).Select(t => new { t.Id, t.NormalizedName }).ToListAsync(ct);

            var state = new StudioState
            {
                LegacyIds = [.. legacyIds, .. dismissed],
                Paths = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase),
                ModelCivitaiIds = [.. modelCivitaiIds],
                VersionCivitaiIds = [.. versionCivitaiIds],
                CreatorIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
                TagIds = new Dictionary<string, int>(StringComparer.Ordinal),
            };

            // Studio's own index on usernames is case-sensitive, so two may differ only in case: the oldest wins.
            foreach (var creator in creators)
                state.CreatorIds.TryAdd(creator.Username, creator.Id);

            foreach (var tag in tags)
                state.TagIds.TryAdd(tag.NormalizedName, tag.Id);

            return state;
        }
    }
}
