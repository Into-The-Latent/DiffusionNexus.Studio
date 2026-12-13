using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;

namespace DiffusionNexus.Studio.Data.Library;

/// <summary>
/// The LoRA library as the pages see it: the cards of the LoRA Viewer, the detail of one card, where a picture comes
/// from, and the missing-files check and cleanup. A stateless singleton: every method makes its own database context
/// and disposes it before it returns.
/// </summary>
public interface ILoraLibrary
{
    /// <summary>
    /// Which cards there are may have changed: raised when a check or a cleanup ended, before its task completes, also
    /// when it was cancelled or failed (the batches written before stay). The shared card list reads again after it;
    /// whoever adds another way to change cards raises it too. Raised on any thread.
    /// </summary>
    event Action? CardsChanged;

    /// <summary>One card per Civitai page (or model without a page) and LoRA folder, from the installed LoRA files.</summary>
    Task<IReadOnlyList<LoraCard>> GetCardsAsync(CancellationToken ct = default);

    /// <summary>The detail of one card; null when none of its models exists any more.</summary>
    Task<LoraDetail?> GetDetailAsync(LoraCard card, CancellationToken ct = default);

    /// <summary>Where the picture with this ID can be read from; null for an unknown ID.</summary>
    Task<PictureSource?> GetPictureSourceAsync(int imageId, CancellationToken ct = default);

    /// <summary>
    /// Checks every LoRA file row with a path on disk and stores the answer. Reports <c>(Done, Total)</c> after each
    /// batch. A cancelled check keeps the batches already written and throws <see cref="OperationCanceledException"/>.
    /// </summary>
    Task VerifyFilesAsync(IProgress<(int Done, int Total)>? progress, CancellationToken ct = default);

    /// <summary>The LoRA files the last check found gone from disk.</summary>
    Task<IReadOnlyList<MissingFile>> GetMissingFilesAsync(CancellationToken ct = default);

    /// <summary>
    /// Removes the given file rows from the library, and the versions and models left empty. A file that exists on
    /// disk again is kept. Nothing on disk is deleted except the removed pictures' thumbnails in the cache folder.
    /// </summary>
    Task<RemoveResult> RemoveMissingFilesAsync(IReadOnlyCollection<int> fileIds, CancellationToken ct = default);
}

/// <inheritdoc />
/// <remarks>
/// The card rules live in <see cref="LoraCards"/>, the missing-files operations in <see cref="MissingLoraFiles"/>. Neither
/// keeps a context or data between calls.
/// </remarks>
internal sealed class LoraLibrary(
    IDbContextFactory<StudioDbContext> factory,
    StudioDataOptions options,
    IStudioSettingsStore settings,
    LibraryDisk? disk = null) : ILoraLibrary
{
    // disk: tests only; null is the real disk (MissingLoraFiles).
    private readonly MissingLoraFiles _missing = new(factory, options, disk);

    public event Action? CardsChanged;

    public async Task<IReadOnlyList<LoraCard>> GetCardsAsync(CancellationToken ct = default)
    {
        var folders = await FoldersAsync(ct);

        List<FileRow> rows;
        ILookup<int, PictureRow> pictures;
        ILookup<int, string> triggerWords;
        await using (var context = await factory.CreateDbContextAsync(ct))
        await using (await LoraCards.BeginReadAsync(context, ct))
        {
            var candidates = LoraCards.Candidates(context).AsNoTracking();
            var versionIds = candidates.Select(f => f.ModelVersionId);

            rows = await LoraCards.ReadRowsAsync(candidates, ct);
            pictures = await LoraCards.ReadPicturesAsync(context, versionIds, ct);
            triggerWords = await LoraCards.ReadTriggerWordsAsync(context, versionIds, ct);
        }

        return LoraCards.Build(rows, pictures, triggerWords, folders);
    }

    public async Task<LoraDetail?> GetDetailAsync(LoraCard card, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        var folders = await FoldersAsync(ct);
        int[] ids = [.. card.ModelIds];

        List<Model> models;
        await using (var context = await factory.CreateDbContextAsync(ct))
        await using (await LoraCards.BeginReadAsync(context, ct))
        {
            // Split queries are several statements: one snapshot, so a picture strip never misses what its version had.
            models = await context.Models
                .AsNoTracking()
                .Where(m => ids.Contains(m.Id))
                .Include(m => m.Creator)
                .Include(m => m.SyncState)
                .Include(m => m.Tags).ThenInclude(t => t.Tag)
                .Include(m => m.Versions).ThenInclude(v => v.Files)
                .Include(m => m.Versions).ThenInclude(v => v.Images)
                .Include(m => m.Versions).ThenInclude(v => v.TriggerWords)
                .AsSplitQuery()
                .OrderBy(m => m.Id)
                .ToListAsync(ct);
        }

        if (models.Count == 0)
            return null;

        // The card rule, on this card's rows: a version is installed when it has an installed file in the card's folder.
        var installed = LoraCards.Installed(models.SelectMany(InstalledCandidates), folders)
            .Where(f => string.Equals(f.Folder, card.FolderPath, StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Row)
            .ToList();
        var installedVersions = installed.Select(r => r.VersionId).ToHashSet();

        // The card's primary row owns the shown version; without one (its files went since), the oldest row.
        var primaryId = installed.Count > 0 ? LoraCards.ShownVersion(installed).ModelId : models[0].Id;
        var primary = models.Single(m => m.Id == primaryId);

        var versions = models
            .SelectMany(m => m.Versions.Select(v => (Model: m, Version: v)))
            .OrderByDescending(x => installedVersions.Contains(x.Version.Id))
            .ThenByDescending(x => x.Version.PublishedAt.HasValue)
            .ThenByDescending(x => x.Version.PublishedAt)
            .ThenByDescending(x => x.Version.CreatedAt)
            .ThenByDescending(x => x.Version.Id)
            .Select(x => VersionDetail(x.Model, x.Version, installedVersions.Contains(x.Version.Id)))
            .ToList();

        return new LoraDetail(
            primary.Name,
            primary.Creator?.Username,
            primary.Type.ToString(),
            LoraCards.BaseModels(installed.GroupBy(r => r.VersionId).Select(g => g.First().BaseModelRaw)),
            [.. models.SelectMany(m => m.Tags).Select(t => t.Tag!.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)],
            versions);
    }

    public async Task<PictureSource?> GetPictureSourceAsync(int imageId, CancellationToken ct = default)
    {
        await using var context = await factory.CreateDbContextAsync(ct);
        var row = await context.ModelImages
            .AsNoTracking()
            .Where(i => i.Id == imageId)
            .Select(i => new { i.ThumbnailFile, i.Url, i.MediaType })
            .FirstOrDefaultAsync(ct);

        if (row is null)
            return null;

        // Only paths built from the row itself: the endpoint never serves a path taken from the request.
        string? localFile = null;
        if (row.Url.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(row.Url, UriKind.Absolute, out var uri)
            && uri.IsFile)
        {
            localFile = uri.LocalPath;
        }

        return new PictureSource(
            MissingLoraFiles.ThumbnailPath(options.ThumbnailFolder, row.ThumbnailFile),
            localFile,
            LoraNsfwRules.IsWebImage(row.Url) ? row.Url : null,
            MediaKinds.IsVideoLike(row.MediaType, row.Url),
            LoraCards.PictureVersion(row.ThumbnailFile, row.Url));
    }

    public async Task VerifyFilesAsync(IProgress<(int Done, int Total)>? progress, CancellationToken ct = default)
    {
        try
        {
            await _missing.VerifyAsync(progress, ct);
        }
        finally
        {
            CardsChanged?.Invoke();
        }
    }

    public Task<IReadOnlyList<MissingFile>> GetMissingFilesAsync(CancellationToken ct = default) => _missing.ListAsync(ct);

    public async Task<RemoveResult> RemoveMissingFilesAsync(IReadOnlyCollection<int> fileIds, CancellationToken ct = default)
    {
        try
        {
            return await _missing.RemoveAsync(fileIds, ct);
        }
        finally
        {
            CardsChanged?.Invoke();
        }
    }

    private async Task<LoraFolderMatcher> FoldersAsync(CancellationToken ct) =>
        LoraFolderMatcher.From((await settings.LoadAsync(ct)).Settings.Imported.LoraFolders);

    /// <summary>A loaded model's files as card rows: the ones <see cref="LoraCards.Candidates"/> would read.</summary>
    private static IEnumerable<FileRow> InstalledCandidates(Model model) =>
        from version in model.Versions
        from file in version.Files
        where !string.IsNullOrEmpty(file.LocalPath) && (file.IsLocalFileValid || file.LocalFileVerifiedAt is null)
        select new FileRow(
            file.Id,
            file.LocalPath!,
            file.IsPrimary,
            file.LocalFileVerifiedAt,
            version.Id,
            version.CivitaiId,
            version.BaseModelRaw,
            version.PublishedAt,
            version.CreatedAt,
            model.Id,
            model.Name,
            model.CivitaiModelPageId,
            model.CreatedAt,
            model.UserNsfwRating,
            model.IsNsfw,
            model.SyncState?.ImagesCheckedAt is not null);

    private static LoraVersionDetail VersionDetail(Model model, ModelVersion version, bool isInstalled)
    {
        List<ModelImage> pictures = [.. version.Images.OrderBy(i => i.SortOrder).ThenBy(i => i.Id)];
        var hasCivitaiImages = pictures.Any(p => LoraNsfwRules.IsWebImage(p.Url));

        return new LoraVersionDetail(
            version.Id,
            version.Name,
            version.BaseModelRaw,
            isInstalled,
            [
                .. version.Files.OrderByDescending(f => f.IsPrimary).ThenBy(f => f.Id).Select(f => new LoraFileDetail(
                    f.FileName,
                    f.FileSizeBytes,
                    string.IsNullOrEmpty(f.LocalPath) ? null : f.LocalPath,
                    string.IsNullOrEmpty(f.HashSHA256) ? null : f.HashSHA256[..Math.Min(10, f.HashSHA256.Length)])),
            ],
            [.. version.TriggerWords.OrderBy(t => t.Order).ThenBy(t => t.Id).Select(t => t.Word)],
            // The description of the version's own model row, as the old detail view showed it; never as HTML.
            DescriptionText.ToPlainText(model.Description),
            [
                .. pictures.Select(p => new LoraPictureDetail(
                    p.Id,
                    LoraCards.AspectRatio(p.Width, p.Height),
                    LoraNsfwRules.IsNsfwImage(p.NsfwRating, p.Url, hasCivitaiImages),
                    MediaKinds.IsVideoLike(p.MediaType, p.Url),
                    p.Prompt,
                    p.NegativePrompt,
                    p.GenerationModel,
                    p.Seed,
                    p.Width > 0 ? p.Width : null,
                    p.Height > 0 ? p.Height : null,
                    LoraCards.PictureVersion(p.ThumbnailFile, p.Url))),
            ]);
    }
}
