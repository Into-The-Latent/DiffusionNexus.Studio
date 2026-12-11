using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;

namespace DiffusionNexus.Studio.Data.Library;

/// <summary>
/// The missing-files list and its cleanup: LoRA files the check found gone from disk, a fresh check, and the removal of
/// their rows. Nothing on disk is ever deleted except the removed pictures' thumbnails in the cache folder, and the old
/// app's database is not touched: this class does not know it.
/// </summary>
internal sealed class MissingLoraFiles(IDbContextFactory<StudioDbContext> factory, StudioDataOptions options)
{
    /// <summary>File rows checked and written per short context.</summary>
    internal const int VerifyBatchSize = 200;

    public async Task<int> CountAsync(CancellationToken ct)
    {
        await using var context = await factory.CreateDbContextAsync(ct);
        return await Missing(context).CountAsync(ct);
    }

    public async Task<IReadOnlyList<MissingFile>> ListAsync(CancellationToken ct)
    {
        List<FileRow> rows;
        ILookup<int, PictureRow> pictures;
        await using (var context = await factory.CreateDbContextAsync(ct))
        {
            var missing = Missing(context).AsNoTracking();
            rows = await LoraCards.ReadRowsAsync(missing, ct);
            pictures = await LoraCards.ReadPicturesAsync(context, missing.Select(f => f.ModelVersionId), ct);
        }

        // A missing file is on no card, so it is judged on its own: its model's rating, its own version as the one shown.
        return rows
            .Select(r => new MissingFile(
                r.FileId,
                r.ModelName,
                Path.GetFileName(r.LocalPath),
                Path.GetDirectoryName(r.LocalPath) ?? string.Empty,
                r.VerifiedAt,
                LoraCards.Judge(r.UserRating, r, pictures[r.VersionId]).Verdict.IsHidden))
            .OrderBy(m => m.LoraName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.FileId)
            .ToList();
    }

    public async Task VerifyAsync(IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        List<(int Id, string Path)> files;
        await using (var context = await factory.CreateDbContextAsync(ct))
        {
            var rows = await LoraCards.LoraFamilyFiles(context)
                .Where(f => f.LocalPath != null && f.LocalPath != "")
                .OrderBy(f => f.Id)
                .Select(f => new { f.Id, f.LocalPath })
                .ToListAsync(ct);
            files = [.. rows.Select(r => (r.Id, r.LocalPath!))];
        }

        var done = 0;
        progress?.Report((done, files.Count));

        foreach (var batch in files.Chunk(VerifyBatchSize))
        {
            // Between batches only: a batch is written whole, and the batches written stay.
            ct.ThrowIfCancellationRequested();

            var (present, absent) = await CheckAsync(batch, ct);
            var now = DateTimeOffset.UtcNow;

            await using var context = await factory.CreateDbContextAsync(ct);
            await using var transaction = await context.Database.BeginTransactionAsync(ct);
            await SetFlagsAsync(context, present, valid: true, now, ct);
            await SetFlagsAsync(context, absent, valid: false, now, ct);
            await transaction.CommitAsync(CancellationToken.None);

            done += batch.Length;
            progress?.Report((done, files.Count));
        }
    }

    public async Task<RemoveResult> RemoveAsync(IReadOnlyCollection<int> fileIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(fileIds);
        int[] ids = [.. fileIds.Distinct()];
        if (ids.Length == 0)
            return new RemoveResult(0, 0);

        List<string> thumbnails = [];
        int removed, cameBack;

        await using (var context = await factory.CreateDbContextAsync(ct))
        {
            // Unknown IDs, other model types and rows without a path are left alone: none of them is on the list.
            var rows = await LoraCards.LoraFamilyFiles(context)
                .Where(f => EF.Parameter(ids).Contains(f.Id) && f.LocalPath != null && f.LocalPath != "")
                .Select(f => new { f.Id, f.LocalPath, f.ModelVersionId })
                .ToListAsync(ct);

            // Checked again now, file by file: a row whose file exists is never removed, whatever its flags say.
            var (present, absent) = await CheckAsync([.. rows.Select(r => (r.Id, r.LocalPath!))], ct);
            var absentSet = absent.ToHashSet();
            var gone = rows.Where(r => absentSet.Contains(r.Id)).ToList();

            await using var transaction = await context.Database.BeginTransactionAsync(ct);
            await SetFlagsAsync(context, present, valid: true, DateTimeOffset.UtcNow, ct);
            if (gone.Count > 0)
                thumbnails = await DeleteRowsAsync(context, [.. gone.Select(r => r.Id)], [.. gone.Select(r => r.ModelVersionId).Distinct()], ct);

            // Not cancellable: once it runs, the removal is saved whole or not at all.
            await transaction.CommitAsync(CancellationToken.None);
            (removed, cameBack) = (gone.Count, present.Length);
        }

        // Only after the commit: a rollback must never leave a picture row without its thumbnail.
        DeleteThumbnails(thumbnails);
        return new RemoveResult(removed, cameBack);
    }

    /// <summary>
    /// The thumbnail file of a picture row: only a plain file name inside the cache folder, never a path that could
    /// point elsewhere. Null for anything else.
    /// </summary>
    internal static string? ThumbnailPath(string folder, string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)
            || fileName is "." or ".."
            || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || fileName.IndexOfAny(['\\', '/', ':']) >= 0
            || !string.Equals(fileName, Path.GetFileName(fileName), StringComparison.Ordinal))
        {
            return null;
        }

        return Path.Combine(folder, fileName);
    }

    /// <summary>LoRA files the last check found gone: the rule of the count and of the list.</summary>
    private static IQueryable<ModelFile> Missing(StudioDbContext context) =>
        LoraCards.LoraFamilyFiles(context).Where(f =>
            f.LocalPath != null && f.LocalPath != "" && !f.IsLocalFileValid && f.LocalFileVerifiedAt != null);

    /// <summary>Which of the files exist, off the caller's thread: a check of many files on a slow drive takes a while.</summary>
    private static Task<(int[] Present, int[] Absent)> CheckAsync(IReadOnlyList<(int Id, string Path)> files, CancellationToken ct) =>
        Task.Run(() =>
        {
            var present = new List<int>();
            var absent = new List<int>();
            foreach (var (id, path) in files)
                (File.Exists(path) ? present : absent).Add(id);

            return (present.ToArray(), absent.ToArray());
        }, ct);

    private static async Task SetFlagsAsync(StudioDbContext context, int[] ids, bool valid, DateTimeOffset now, CancellationToken ct)
    {
        if (ids.Length == 0)
            return;

        await context.ModelFiles
            .Where(f => EF.Parameter(ids).Contains(f.Id))
            .ExecuteUpdateAsync(s => s
                .SetProperty(f => f.IsLocalFileValid, valid)
                .SetProperty(f => f.LocalFileVerifiedAt, (DateTimeOffset?)now), ct);
    }

    /// <summary>
    /// Deletes the file rows, then the versions they leave without a file (with their pictures and trigger words), then
    /// the models left without a version (with their sync state and tag links; creators and tags stay). A model with a
    /// legacy ID is recorded as dismissed, so an import does not bring it back. Returns the thumbnail files of the
    /// deleted pictures, for the caller to delete once the transaction is committed.
    /// </summary>
    private static async Task<List<string>> DeleteRowsAsync(StudioDbContext context, int[] fileIds, int[] versionIds, CancellationToken ct)
    {
        await context.ModelFiles.Where(f => EF.Parameter(fileIds).Contains(f.Id)).ExecuteDeleteAsync(ct);

        var emptyVersions = await context.ModelVersions
            .Where(v => EF.Parameter(versionIds).Contains(v.Id) && !v.Files.Any())
            .Select(v => new { v.Id, v.ModelId })
            .ToListAsync(ct);
        if (emptyVersions.Count == 0)
            return [];

        int[] versions = [.. emptyVersions.Select(v => v.Id)];
        int[] models = [.. emptyVersions.Select(v => v.ModelId).Distinct()];

        var thumbnails = await context.ModelImages
            .Where(i => EF.Parameter(versions).Contains(i.ModelVersionId) && i.ThumbnailFile != null)
            .Select(i => i.ThumbnailFile!)
            .ToListAsync(ct);

        await context.ModelImages.Where(i => EF.Parameter(versions).Contains(i.ModelVersionId)).ExecuteDeleteAsync(ct);
        await context.TriggerWords.Where(t => EF.Parameter(versions).Contains(t.ModelVersionId)).ExecuteDeleteAsync(ct);
        await context.ModelVersions.Where(v => EF.Parameter(versions).Contains(v.Id)).ExecuteDeleteAsync(ct);

        var emptyModels = await context.Models
            .Where(m => EF.Parameter(models).Contains(m.Id) && !m.Versions.Any())
            .Select(m => new { m.Id, m.LegacyId })
            .ToListAsync(ct);

        if (emptyModels.Count > 0)
        {
            int[] modelIds = [.. emptyModels.Select(m => m.Id)];
            await context.ModelSyncStates.Where(s => EF.Parameter(modelIds).Contains(s.ModelId)).ExecuteDeleteAsync(ct);
            await context.ModelTags.Where(t => EF.Parameter(modelIds).Contains(t.ModelId)).ExecuteDeleteAsync(ct);
            await context.Models.Where(m => EF.Parameter(modelIds).Contains(m.Id)).ExecuteDeleteAsync(ct);

            int[] legacyIds = [.. emptyModels.Where(m => m.LegacyId is not null).Select(m => m.LegacyId!.Value).Distinct()];
            var dismissed = await context.DismissedLegacyModels
                .Where(d => EF.Parameter(legacyIds).Contains(d.LegacyId))
                .Select(d => d.LegacyId)
                .ToListAsync(ct);

            var now = DateTimeOffset.UtcNow;
            context.DismissedLegacyModels.AddRange(legacyIds.Except(dismissed).Select(id => new DismissedLegacyModel { LegacyId = id, DismissedAt = now }));
            await context.SaveChangesAsync(ct);
        }

        return thumbnails;
    }

    private void DeleteThumbnails(List<string> fileNames)
    {
        foreach (var name in fileNames)
        {
            if (ThumbnailPath(options.ThumbnailFolder, name) is not { } path)
                continue;

            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The rows are gone; an orphan thumbnail costs only disk space.
            }
        }
    }
}
