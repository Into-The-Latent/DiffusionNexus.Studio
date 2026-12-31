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

    /// <summary>
    /// Stores a LoRA file that has arrived, with its version and its Civitai page, in one transaction, and raises
    /// <see cref="CardsChanged"/> after the commit. A page or a version the library has already is reused, never added a
    /// second time; the user's own rating and edits are kept. Throws <see cref="InvalidOperationException"/> with a
    /// sentence for the page while the library is not open ("Studio's library is still opening." or why it could not
    /// be opened), and writes nothing then.
    /// </summary>
    Task AddDownloadedAsync(LoraToAdd lora, CancellationToken ct = default);

    /// <summary>
    /// Stores a LoRA the user has made himself, whose files are in place, and raises <see cref="CardsChanged"/> after the commit. Made again under the same
    /// name and path it is the same version, as it is now; a file the library has already as another LoRA, byte for byte, stays that one. Throws like <see cref="AddDownloadedAsync"/> while the library is not open.
    /// </summary>
    Task AddOwnAsync(OwnLora lora, CancellationToken ct = default);

    /// <summary>
    /// The Civitai version ids and SHA-256 of the LoRA files the LoRA Viewer counts as installed: a row that is not
    /// verified missing, in an enabled LoRA folder. Throws like <see cref="AddDownloadedAsync"/> while the library is not open.
    /// </summary>
    Task<InstalledLoras> GetInstalledAsync(CancellationToken ct = default);

    /// <summary>
    /// The pictures the cards show (each card's <see cref="LoraCard.PictureId"/> and <see cref="LoraCard.SafePictureId"/>)
    /// that have no copy on this PC and a web address, newest row first (#51). One whose copy failed is left out for as long
    /// as <see cref="PictureCopyFailure.RetryAfter"/> says, and comes after all the others then, the oldest try first.
    /// Throws like <see cref="AddDownloadedAsync"/> while the library is not open.
    /// </summary>
    Task<IReadOnlyList<PictureWithoutCopy>> GetCardPicturesWithoutCopyAsync(CancellationToken ct = default);

    /// <summary>
    /// Writes the bytes into the thumbnail folder and names the file on the picture's row. False, and no file left, when
    /// the row is gone, has another address by now, or has a copy already. It raises no <see cref="CardsChanged"/>: the
    /// address a page has for the picture serves the copy as well. Throws like <see cref="AddDownloadedAsync"/> while the
    /// library is not open.
    /// </summary>
    Task<bool> SavePictureCopyAsync(PictureWithoutCopy picture, ReadOnlyMemory<byte> bytes, PreviewPictureType type, CancellationToken ct = default);

    /// <summary>
    /// Notes that the copy failed (a word of <see cref="PictureCopyFailure"/>), on the same conditions as
    /// <see cref="SavePictureCopyAsync"/>, and as silently.
    /// </summary>
    Task NotePictureCopyFailedAsync(PictureWithoutCopy picture, string failure, CancellationToken ct = default);
}

/// <inheritdoc />
/// <remarks>
/// The card rules live in <see cref="LoraCards"/>, the missing-files operations in <see cref="MissingLoraFiles"/>, the copies
/// of the cards' pictures in <see cref="PictureCopies"/>. None keeps a context or data between calls.
/// </remarks>
internal sealed class LoraLibrary(
    IDbContextFactory<StudioDbContext> factory,
    StudioDataOptions options,
    IStudioSettingsStore settings,
    IStudioDatabase database,
    LibraryDisk? disk = null,
    UserWrites? userWrites = null) : ILoraLibrary
{
    // disk: tests only; null is the real disk (MissingLoraFiles). userWrites: null in a test without an import.
    private readonly MissingLoraFiles _missing = new(factory, options, disk);

    public event Action? CardsChanged;

    public async Task AddDownloadedAsync(LoraToAdd lora, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lora);
        if (string.IsNullOrWhiteSpace(lora.File.LocalPath))
            throw new ArgumentException("A downloaded LoRA needs the path of its file.", nameof(lora));

        LibraryNotOpenException.ThrowUnlessReady(database);

        await LoraLibraryWriter.AddAsync(factory, lora, ct);
        CardsChanged?.Invoke();
    }

    public async Task AddOwnAsync(OwnLora lora, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lora);
        if (lora.Files.Count == 0)
            throw new ArgumentException("A LoRA needs a file.", nameof(lora));

        LibraryNotOpenException.ThrowUnlessReady(database);

        using (userWrites?.Begin()) await OwnLoraWriter.AddAsync(factory, lora, ct);
        CardsChanged?.Invoke();
    }

    public async Task<InstalledLoras> GetInstalledAsync(CancellationToken ct = default)
    {
        LibraryNotOpenException.ThrowUnlessReady(database);
        var folders = await FoldersAsync(ct);

        List<FileRow> rows;
        Dictionary<int, string?> hashes;
        await using (var context = await factory.CreateDbContextAsync(ct))
        await using (await LoraCards.BeginReadAsync(context, ct))
        {
            var candidates = LoraCards.Candidates(context).AsNoTracking();
            rows = await LoraCards.ReadRowsAsync(candidates, ct);
            hashes = await candidates.Select(f => new { f.Id, f.HashSHA256 }).ToDictionaryAsync(f => f.Id, f => f.HashSHA256, ct);
        }

        // The card rule: only files an enabled folder claims, and of rows sharing a path only the one that owns it.
        var installed = LoraCards.Installed(rows, folders).Select(f => f.Row).ToList();
        return new InstalledLoras(
            installed.Where(r => r.VersionCivitaiId is not null).Select(r => r.VersionCivitaiId!.Value).ToHashSet(),
            installed
                .Select(r => hashes.GetValueOrDefault(r.FileId))
                .Where(h => !string.IsNullOrEmpty(h))
                .Select(h => h!.ToLowerInvariant())
                .ToHashSet(StringComparer.Ordinal));
    }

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

    public async Task<IReadOnlyList<PictureWithoutCopy>> GetCardPicturesWithoutCopyAsync(CancellationToken ct = default)
    {
        LibraryNotOpenException.ThrowUnlessReady(database);

        // Asked of the cards themselves, so what a card shows is decided in one place.
        var cards = await GetCardsAsync(ct);
        return await PictureCopies.ListAsync(factory, cards.SelectMany(c => new[] { c.PictureId, c.SafePictureId }).OfType<int>(), ct);
    }

    public async Task<bool> SavePictureCopyAsync(
        PictureWithoutCopy picture, ReadOnlyMemory<byte> bytes, PreviewPictureType type, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(type);
        LibraryNotOpenException.ThrowUnlessReady(database);

        return await PictureCopies.SaveAsync(factory, options.ThumbnailFolder, picture, bytes, type, ct);
    }

    public async Task NotePictureCopyFailedAsync(PictureWithoutCopy picture, string failure, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(failure);
        LibraryNotOpenException.ThrowUnlessReady(database);

        await PictureCopies.NoteFailedAsync(factory, picture, failure, ct);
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
