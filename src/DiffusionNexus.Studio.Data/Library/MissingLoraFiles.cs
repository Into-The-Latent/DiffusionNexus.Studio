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
/// <remarks>
/// A file whose drive or share cannot be reached right now (an unplugged disk, an offline network share) is unknown,
/// never missing: <see cref="File.Exists"/> says false for it too, and treating that as "gone" would let the cleanup
/// remove, and dismiss for good, LoRAs that are only offline. The same holds for a file under a junction or symbolic
/// link whose target is offline (model folders linked to another drive), and for a drive that drops out while a check
/// or a removal runs: the roots of the files found absent are asked once more before anything is written.
/// </remarks>
/// <param name="disk">What the check asks the disk; null is the real disk. Tests pass their own.</param>
internal sealed class MissingLoraFiles(
    IDbContextFactory<StudioDbContext> factory,
    StudioDataOptions options,
    LibraryDisk? disk = null)
{
    /// <summary>File rows checked and written per short context.</summary>
    internal const int VerifyBatchSize = 200;

    private readonly LibraryDisk _disk = disk ?? LibraryDisk.Real;

    public async Task<int> CountAsync(CancellationToken ct)
    {
        await using var context = await factory.CreateDbContextAsync(ct);
        return await Missing(context).CountAsync(ct);
    }

    public async Task<IReadOnlyList<MissingFile>> ListAsync(CancellationToken ct)
    {
        List<FileRow> rows;
        ILookup<int, PictureRow> pictures;
        Dictionary<int, bool> pageRatings;
        await using (var context = await factory.CreateDbContextAsync(ct))
        await using (await LoraCards.BeginReadAsync(context, ct))
        {
            var missing = Missing(context).AsNoTracking();
            rows = await LoraCards.ReadRowsAsync(missing, ct);
            pictures = await LoraCards.ReadPicturesAsync(context, missing.Select(f => f.ModelVersionId), ct);

            // The user's ratings on the rows' Civitai pages, the lowest model id first: a LoRA rated on its card stays
            // rated here, also when the rating sits on another row of the page.
            var pages = missing.Select(f => f.ModelVersion!.Model!.CivitaiModelPageId);
            var rated = await context.Models
                .AsNoTracking()
                .Where(m => m.CivitaiModelPageId != null && m.UserNsfwRating != null && pages.Contains(m.CivitaiModelPageId))
                .OrderBy(m => m.Id)
                .Select(m => new { Page = m.CivitaiModelPageId!.Value, Rating = m.UserNsfwRating!.Value })
                .ToListAsync(ct);
            pageRatings = rated.GroupBy(r => r.Page).ToDictionary(g => g.Key, g => g.First().Rating);
        }

        // Roots and folders only, no file is touched: the list still comes from the stored flags. A file under a link
        // whose target is offline is as unknown as one on an unplugged drive.
        var roots = new RootCheck(_disk.RootReachable);
        var reachable = await Task.Run(
            () => rows.ToDictionary(r => r.FileId, r => roots.IsReachable(r.LocalPath) && !UnderBrokenLink(r.LocalPath, _disk)), ct);

        // A missing file is on no card, so it is judged with its own version as the one shown.
        return rows
            .Select(r => new MissingFile(
                r.FileId,
                r.ModelName,
                Path.GetFileName(r.LocalPath),
                Path.GetDirectoryName(r.LocalPath) ?? string.Empty,
                r.VerifiedAt,
                LoraCards.Judge(UserRating(r, pageRatings), r, pictures[r.VersionId]).Verdict.IsHidden,
                !reachable[r.FileId]))
            .OrderBy(m => m.LoraName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.FileId)
            .ToList();
    }

    /// <summary>The row's own rating, else the first rating on its Civitai page; a model without a page has only its own.</summary>
    private static bool? UserRating(FileRow row, Dictionary<int, bool> pageRatings) =>
        row.UserRating ?? (row.PageId is { } page && pageRatings.TryGetValue(page, out var rating) ? rating : null);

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

        // Each root is asked once per check, not once per file.
        var roots = new RootCheck(_disk.RootReachable);

        foreach (var batch in files.Chunk(VerifyBatchSize))
        {
            // A cancel inside a batch writes nothing of it; the batches written stay.
            var check = await CheckAsync(batch, roots, _disk, ct);
            var now = DateTimeOffset.UtcNow;

            // Files on an unreachable root keep their flags: they are unknown, not valid and not missing.
            await using var context = await factory.CreateDbContextAsync(ct);
            await using var transaction = await context.Database.BeginTransactionAsync(ct);
            await SetFlagsAsync(context, check.Present, valid: true, now, ct);
            await SetFlagsAsync(context, check.Absent, valid: false, now, ct);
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
            return new RemoveResult(0, 0, 0);

        List<string> thumbnails = [];
        var removed = 0;
        FileCheck check;

        await using (var context = await factory.CreateDbContextAsync(ct))
        {
            // Unknown IDs, other model types and rows without a path are left alone: none of them is on the list.
            var rows = await LoraCards.LoraFamilyFiles(context)
                .Where(f => EF.Parameter(ids).Contains(f.Id) && f.LocalPath != null && f.LocalPath != "")
                .Select(f => new { f.Id, f.LocalPath, f.ModelVersionId })
                .ToListAsync(ct);

            // Checked again now, file by file: a row whose file exists is never removed, whatever its flags say, and a
            // row on an unreachable drive is never removed either: its file may well be there.
            check = await CheckAsync([.. rows.Select(r => (r.Id, r.LocalPath!))], new RootCheck(_disk.RootReachable), _disk, ct);
            var absent = check.Absent.ToHashSet();
            var gone = rows.Where(r => absent.Contains(r.Id)).ToList();

            await using var transaction = await context.Database.BeginTransactionAsync(ct);
            await SetFlagsAsync(context, check.Present, valid: true, DateTimeOffset.UtcNow, ct);
            if (gone.Count > 0)
                (removed, thumbnails) = await DeleteRowsAsync(context, [.. gone.Select(r => r.Id)], [.. gone.Select(r => r.ModelVersionId).Distinct()], ct);

            // Not cancellable: once it runs, the removal is saved whole or not at all.
            await transaction.CommitAsync(CancellationToken.None);
        }

        // Only after the commit: a rollback must never leave a picture row without its thumbnail.
        DeleteThumbnails(thumbnails);
        return new RemoveResult(removed, check.Present.Length, check.Unreachable.Length);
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

    /// <summary>
    /// Which of the files exist, which are gone and which cannot be reached (their root, or a broken link above them).
    /// Off the caller's thread: a check of many files on a slow drive takes a while. The token is checked before each
    /// file. The roots of the files found absent are asked once more at the end, uncached: a drive that dropped out
    /// during the check makes its files unreachable, never absent.
    /// </summary>
    private static Task<FileCheck> CheckAsync(IReadOnlyList<(int Id, string Path)> files, RootCheck roots, LibraryDisk disk, CancellationToken ct) =>
        Task.Run(() =>
        {
            var present = new List<int>();
            var absent = new List<(int Id, string Path)>();
            var unreachable = new List<int>();
            foreach (var (id, path) in files)
            {
                ct.ThrowIfCancellationRequested();

                if (!roots.IsReachable(path))
                    unreachable.Add(id);
                else if (disk.FileExists(path))
                    present.Add(id);
                else if (UnderBrokenLink(path, disk))
                    unreachable.Add(id);
                else
                    absent.Add((id, path));
            }

            // Each root once more, after every file was looked at and before anything is written.
            var askedAgain = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            var stillAbsent = new List<int>();
            foreach (var (id, path) in absent)
            {
                ct.ThrowIfCancellationRequested();

                var root = RootCheck.RootOf(path);
                if (!askedAgain.TryGetValue(root, out var reachable))
                    askedAgain[root] = reachable = roots.AskAgain(root);

                (reachable ? stillAbsent : unreachable).Add(id);
            }

            return new FileCheck([.. present], [.. stillAbsent], [.. unreachable]);
        }, ct);

    /// <summary>
    /// Whether the nearest folder above the file that still exists is a link whose target cannot be reached. Such a
    /// link exists while nothing under it does, so the file looks absent although it may only be offline.
    /// </summary>
    private static bool UnderBrokenLink(string path, LibraryDisk disk)
    {
        var folder = Path.GetDirectoryName(path);
        while (folder is not null && !disk.DirectoryExists(folder))
            folder = Path.GetDirectoryName(folder);

        return folder is not null && disk.IsBrokenLink(folder);
    }

    private sealed record FileCheck(int[] Present, int[] Absent, int[] Unreachable);

    /// <summary>
    /// Whether a path's root (<c>D:\</c>, <c>\\server\share\</c>) can be reached, each root asked once per instance
    /// unless it is asked again on purpose. A path without a root is not reachable: it cannot be checked.
    /// </summary>
    private sealed class RootCheck(Func<string, bool> reachable)
    {
        private readonly Dictionary<string, bool> _roots = new(StringComparer.OrdinalIgnoreCase);

        public static string RootOf(string path) => Path.GetPathRoot(path) ?? string.Empty;

        public bool IsReachable(string path)
        {
            var root = RootOf(path);
            if (!_roots.TryGetValue(root, out var ok))
                _roots[root] = ok = root.Length > 0 && reachable(root);

            return ok;
        }

        /// <summary>Asks the root again, past the cache, and keeps the new answer for the rest of the check.</summary>
        public bool AskAgain(string root) => _roots[root] = root.Length > 0 && reachable(root);
    }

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
    /// legacy ID is recorded as dismissed, so an import does not bring it back. Returns how many file rows it really
    /// deleted (another removal may have been first), and the thumbnail files of the deleted pictures, for the caller to
    /// delete once the transaction is committed.
    /// </summary>
    private static async Task<(int Files, List<string> Thumbnails)> DeleteRowsAsync(
        StudioDbContext context, int[] fileIds, int[] versionIds, CancellationToken ct)
    {
        var files = await context.ModelFiles.Where(f => EF.Parameter(fileIds).Contains(f.Id)).ExecuteDeleteAsync(ct);

        var emptyVersions = await context.ModelVersions
            .Where(v => EF.Parameter(versionIds).Contains(v.Id) && !v.Files.Any())
            .Select(v => new { v.Id, v.ModelId })
            .ToListAsync(ct);
        if (emptyVersions.Count == 0)
            return (files, []);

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

        return (files, thumbnails);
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
