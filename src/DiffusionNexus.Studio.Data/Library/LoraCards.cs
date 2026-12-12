using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DiffusionNexus.Studio.Data.Library;

/// <summary>
/// The card rules of the LoRA Viewer, copied from the old app's tile building (<c>ModelFileSyncService.LoadCachedFilesAsync</c>
/// and <c>LoraViewerViewModel.BuildPerLocationTiles</c>), which the owner settled there: which files count as installed,
/// how they group into cards, and which row a card's values come from. The queries read scalars only; the grouping is
/// done in memory.
/// </summary>
internal static class LoraCards
{
    /// <summary>
    /// The LoRA files: the old <c>IsLoraFamily</c> set. <see cref="ModelType.Unknown"/> is in it, so rows whose type was
    /// never set still show; VAEs, text encoders, ControlNets and upscalers are not.
    /// </summary>
    public static IQueryable<ModelFile> LoraFamilyFiles(StudioDbContext context) =>
        context.ModelFiles.Where(f =>
            f.ModelVersion!.Model!.Type == ModelType.LORA
            || f.ModelVersion!.Model!.Type == ModelType.LoCon
            || f.ModelVersion!.Model!.Type == ModelType.DoRA
            || f.ModelVersion!.Model!.Type == ModelType.Unknown);

    /// <summary>
    /// The LoRA files that may be installed: a path, and not verified missing (a file never checked counts). The folder
    /// rule and the shared-path rule follow in memory (<see cref="Installed"/>).
    /// </summary>
    public static IQueryable<ModelFile> Candidates(StudioDbContext context) =>
        LoraFamilyFiles(context).Where(f =>
            f.LocalPath != null && f.LocalPath != "" && (f.IsLocalFileValid || f.LocalFileVerifiedAt == null));

    /// <summary>
    /// Starts a read transaction, so every statement of a read sees one snapshot: without it a card's rows could be read
    /// before a check flips its file and its pictures after, and a card without pictures is judged shown. Deferred
    /// (<c>BEGIN</c>, not <c>BEGIN IMMEDIATE</c>), so it takes no write lock; in WAL mode, which startup sets, it never
    /// blocks a writer. Disposing it ends the read.
    /// </summary>
    public static async Task<DbTransaction> BeginReadAsync(StudioDbContext context, CancellationToken ct)
    {
        await context.Database.OpenConnectionAsync(ct);
        var transaction = ((SqliteConnection)context.Database.GetDbConnection()).BeginTransaction(deferred: true);
        await context.Database.UseTransactionAsync(transaction, ct);
        return transaction;
    }

    /// <summary>The one query of the card list: one row of scalars per candidate file.</summary>
    public static Task<List<FileRow>> ReadRowsAsync(IQueryable<ModelFile> files, CancellationToken ct) =>
        files.Select(f => new FileRow(
                f.Id,
                f.LocalPath!,
                f.IsPrimary,
                f.LocalFileVerifiedAt,
                f.ModelVersionId,
                f.ModelVersion!.CivitaiId,
                f.ModelVersion.BaseModelRaw,
                f.ModelVersion.PublishedAt,
                f.ModelVersion.CreatedAt,
                f.ModelVersion.ModelId,
                f.ModelVersion.Model!.Name,
                f.ModelVersion.Model.CivitaiModelPageId,
                f.ModelVersion.Model.CreatedAt,
                f.ModelVersion.Model.UserNsfwRating,
                f.ModelVersion.Model.IsNsfw,
                f.ModelVersion.Model.SyncState!.ImagesCheckedAt != null))
            .ToListAsync(ct);

    /// <summary>
    /// The pictures of the given versions as scalars, by version, each version's in the order
    /// <see cref="LoraNsfwRules.PrimaryPictureIndex"/> expects: by ID. The old <c>ModelVersion.PrimaryImage</c> walks
    /// them by ID, not by sort order, and fetched a thumbnail only for the picture it picked; the detail's strip shows
    /// them by sort order instead.
    /// </summary>
    public static async Task<ILookup<int, PictureRow>> ReadPicturesAsync(StudioDbContext context, IQueryable<int> versionIds, CancellationToken ct)
    {
        var rows = await context.ModelImages
            .Where(i => versionIds.Contains(i.ModelVersionId))
            .OrderBy(i => i.ModelVersionId).ThenBy(i => i.Id)
            .Select(i => new PictureRow(i.Id, i.ModelVersionId, i.NsfwRating, i.Url, i.MediaType, i.Width, i.Height, i.ThumbnailFile))
            .ToListAsync(ct);
        return rows.ToLookup(p => p.VersionId);
    }

    /// <summary>The trigger words of the given versions, by version, each version's in its order.</summary>
    public static async Task<ILookup<int, string>> ReadTriggerWordsAsync(StudioDbContext context, IQueryable<int> versionIds, CancellationToken ct)
    {
        var rows = await context.TriggerWords
            .Where(t => versionIds.Contains(t.ModelVersionId))
            .OrderBy(t => t.ModelVersionId).ThenBy(t => t.Order).ThenBy(t => t.Id)
            .Select(t => new { t.ModelVersionId, t.Word })
            .ToListAsync(ct);
        return rows.ToLookup(t => t.ModelVersionId, t => t.Word);
    }

    /// <summary>Builds the cards from the rows of <see cref="ReadRowsAsync"/>, ordered by name.</summary>
    public static IReadOnlyList<LoraCard> Build(
        IReadOnlyList<FileRow> rows,
        ILookup<int, PictureRow> pictures,
        ILookup<int, string> triggerWords,
        LoraFolderMatcher folders)
    {
        return Installed(rows, folders)
            .GroupBy(f => CardKey(f.Row, f.Folder), StringComparer.Ordinal)
            .Select(g => BuildCard(g.Key, [.. g], pictures, triggerWords))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Key, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The installed files with the LoRA folder that claims each: only files some folder claims, and of rows sharing a
    /// path only the most recently verified one. That row's model owns the bytes on disk: the old app's contested-path
    /// check stamps it last.
    /// </summary>
    public static List<InstalledFile> Installed(IEnumerable<FileRow> rows, LoraFolderMatcher folders) =>
        rows.Select(r => (Row: r, Folder: folders.Match(r.LocalPath)))
            .Where(f => f.Folder is not null)
            .Select(f => new InstalledFile(f.Row, f.Folder!))
            .GroupBy(f => f.Row.LocalPath, StringComparer.OrdinalIgnoreCase)
            .Select(g => g
                .OrderByDescending(f => f.Row.VerifiedAt ?? DateTimeOffset.MinValue)
                .ThenBy(f => f.Row.FileId)
                .First())
            .ToList();

    /// <summary>
    /// The version a card shows: the newest installed one by publish date (unpublished ones last), then by creation
    /// date. The version ID breaks a last tie, so the choice never depends on the row order.
    /// </summary>
    public static FileRow ShownVersion(IEnumerable<FileRow> rows) => NewestFirst(rows).First();

    /// <summary>The rows newest version first, in the order <see cref="ShownVersion"/> picks by.</summary>
    private static IOrderedEnumerable<FileRow> NewestFirst(IEnumerable<FileRow> rows) =>
        rows.OrderByDescending(r => r.PublishedAt.HasValue)
            .ThenByDescending(r => r.PublishedAt)
            .ThenByDescending(r => r.VersionCreatedAt)
            .ThenByDescending(r => r.VersionId);

    /// <summary>The distinct base models, in ordinal order; no name, blanks and <c>???</c> are "Unknown".</summary>
    public static IReadOnlyList<string> BaseModels(IEnumerable<string?> raw) =>
        [.. raw.Select(BaseModelName).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// The verdict of a LoRA shown with one version, and the picture it shows (the primary one, or null). The creator's
    /// flag and the images step belong to the shown version's own model row (<see cref="LoraNsfwRules.Judge"/>).
    /// </summary>
    public static (NsfwVerdict Verdict, PictureRow? Picture) Judge(
        bool? userRating, FileRow shown, IEnumerable<PictureRow> versionPictures)
    {
        List<PictureRow> pictures = [.. versionPictures];
        var facts = Facts(pictures);

        var verdict = LoraNsfwRules.Judge(userRating, shown.CreatorFlag, facts, shown.VersionCivitaiId is not null, shown.ImagesChecked);
        var index = LoraNsfwRules.PrimaryPictureIndex(facts);
        return (verdict, index is { } i ? pictures[i] : null);
    }

    /// <summary>
    /// The picture SFW mode shows on a card (<see cref="LoraCard.SafePictureId"/>): the shown version's safe picture, else
    /// the next installed version's, newest first; null when none has one. Each version's pictures are judged in that
    /// version's own context, as the detail's strip judges them. Only the pictures already read: no query.
    /// </summary>
    /// <param name="versions">One row per installed version of the card.</param>
    public static PictureRow? SafePicture(IEnumerable<FileRow> versions, ILookup<int, PictureRow> pictures)
    {
        foreach (var version in NewestFirst(versions))
        {
            List<PictureRow> rows = [.. pictures[version.VersionId]];
            if (LoraNsfwRules.SafePictureIndex(Facts(rows)) is { } index)
                return rows[index];
        }

        return null;
    }

    private static List<PictureFacts> Facts(IEnumerable<PictureRow> pictures) =>
        [.. pictures.Select(p => new PictureFacts(p.Rating, p.Url, MediaKinds.IsVideoLike(p.MediaType, p.Url)))];

    /// <summary>Width / height; 1 when a dimension is missing.</summary>
    public static double AspectRatio(int width, int height) => width > 0 && height > 0 ? (double)width / height : 1.0;

    /// <summary>
    /// A picture's version token for its URL (<see cref="LibraryImageUrls"/>): the stored thumbnail's file name without
    /// its extension (a new GUID for every thumbnail the import writes), else the first 16 hex characters of the SHA-256
    /// of the picture's URL. Another picture behind the same row id after the library was started over gets another
    /// token, so a URL the browser cached for good never shows it. Never empty.
    /// </summary>
    public static string PictureVersion(string? thumbnailFile, string url)
    {
        ArgumentNullException.ThrowIfNull(url);

        var name = string.IsNullOrWhiteSpace(thumbnailFile) ? null : Path.GetFileNameWithoutExtension(thumbnailFile);
        if (!string.IsNullOrEmpty(name))
            return name;

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16];
    }

    private static LoraCard BuildCard(string key, List<InstalledFile> files, ILookup<int, PictureRow> pictures, ILookup<int, string> triggerWords)
    {
        var rows = files.Select(f => f.Row).ToList();
        var shown = ShownVersion(rows);

        // The shown version's file in this folder: the one marked primary, else the oldest row.
        var file = rows.Where(r => r.VersionId == shown.VersionId).OrderByDescending(r => r.IsPrimary).ThenBy(r => r.FileId).First();

        var models = rows.GroupBy(r => r.ModelId).Select(g => g.First()).OrderBy(r => r.ModelId).ToList();

        // The user's rating: the shown row's, or another grouped row's when that one has none (the old RatedRow): a row
        // that joined the group later carries no rating and must not undo the one the user gave the LoRA.
        var userRating = shown.UserRating ?? models.Where(m => m.ModelId != shown.ModelId).Select(m => m.UserRating).FirstOrDefault(r => r is not null);

        var (verdict, picture) = Judge(userRating, shown, pictures[shown.VersionId]);
        var versions = rows.GroupBy(r => r.VersionId).Select(g => g.First()).ToList();

        // What SFW mode shows: the shown version comes first in the newest-first walk, so a safe primary is its own answer.
        var safe = SafePicture(versions, pictures);

        return new LoraCard
        {
            Key = key,
            ModelIds = [.. models.Select(m => m.ModelId)],
            Name = shown.ModelName,
            BaseModels = BaseModels(versions.Select(v => v.BaseModelRaw)),
            PictureId = picture?.Id,
            PictureVersion = picture is null ? null : PictureVersion(picture.ThumbnailFile, picture.Url),
            PictureAspectRatio = picture is null ? 1.0 : AspectRatio(picture.Width, picture.Height),
            SafePictureId = safe?.Id,
            SafePictureVersion = safe is null ? null : PictureVersion(safe.ThumbnailFile, safe.Url),
            SafePictureAspectRatio = safe is null ? 1.0 : AspectRatio(safe.Width, safe.Height),
            TriggerWords = [.. triggerWords[shown.VersionId]],
            FileName = Path.GetFileNameWithoutExtension(file.LocalPath),
            FilePath = file.LocalPath,
            FolderPath = files[0].Folder,
            CivitaiPageId = shown.PageId,
            CivitaiVersionId = shown.VersionCivitaiId,
            AddedAt = models.Min(m => m.ModelCreatedAt),
            PublishedAt = shown.PublishedAt,
            VersionCount = versions.Count,
            Verdict = verdict,
        };
    }

    /// <summary>One card per Civitai page and LoRA folder; a model without a page is a card of its own (old #380).</summary>
    private static string CardKey(FileRow row, string folder)
    {
        var folderKey = folder.ToLowerInvariant();
        return row.PageId is { } page ? $"page:{page}|{folderKey}" : $"model:{row.ModelId}|{folderKey}";
    }

    private static string BaseModelName(string? raw)
    {
        var name = raw?.Trim();
        return string.IsNullOrEmpty(name) || name == "???" ? LoraCardFilter.UnknownBaseModel : name;
    }
}

/// <summary>One candidate file with its version's and model's scalars: a row of the card query.</summary>
internal sealed record FileRow(
    int FileId,
    string LocalPath,
    bool IsPrimary,
    DateTimeOffset? VerifiedAt,
    int VersionId,
    int? VersionCivitaiId,
    string? BaseModelRaw,
    DateTimeOffset? PublishedAt,
    DateTimeOffset VersionCreatedAt,
    int ModelId,
    string ModelName,
    int? PageId,
    DateTimeOffset ModelCreatedAt,
    bool? UserRating,
    bool CreatorFlag,
    bool ImagesChecked);

/// <summary>A picture's scalars: what the NSFW rule and the card need, never the generation data.</summary>
internal sealed record PictureRow(int Id, int VersionId, NsfwLevel Rating, string Url, string? MediaType, int Width, int Height, string? ThumbnailFile);

/// <summary>An installed file and the LoRA folder that claims it, as configured; empty when no folders are configured.</summary>
internal sealed record InstalledFile(FileRow Row, string Folder);

/// <summary>
/// Which LoRA folder claims a file. Case is ignored, both slash kinds count as one, a trailing separator does not
/// matter, and a folder claims only whole path segments: <c>D:\Models</c> claims <c>D:\Models\a</c>, never
/// <c>D:\ModelsOld\a</c>. The longest enabled folder wins; disabled folders and blank entries claim nothing.
/// </summary>
internal sealed class LoraFolderMatcher
{
    // Longest first, so the first match is the longest. Configured is what the card shows.
    private readonly (string Prefix, string Configured)[] _enabled;
    private readonly bool _claimsAll;

    private LoraFolderMatcher(IReadOnlyList<FolderSetting>? folders)
    {
        // Only no setting at all, or an empty list, means "every installed file". A list with entries is the user's
        // choice, even when every entry is blank or disabled: then nothing is claimed.
        _claimsAll = folders is null || folders.Count == 0;
        _enabled =
        [
            .. (folders ?? [])
                .Where(f => f.Enabled && !string.IsNullOrWhiteSpace(f.Path))
                .Select(f => (Prefix: Normalize(f.Path) + '\\', Configured: Shown(f.Path)))
                .OrderByDescending(f => f.Prefix.Length),
        ];
    }

    public static LoraFolderMatcher From(IReadOnlyList<FolderSetting>? folders) => new(folders);

    /// <summary>The folder that claims the file, as configured without a trailing separator (a drive root keeps it);
    /// "" when no folders are configured; null when no enabled folder claims it.</summary>
    public string? Match(string path)
    {
        if (_claimsAll)
            return "";

        var normalized = Normalize(path);
        foreach (var (prefix, configured) in _enabled)
        {
            if (normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return configured;
        }

        return null;
    }

    private static string Normalize(string path) => path.Replace('/', '\\').TrimEnd('\\');

    /// <summary>
    /// The folder as the card shows it: without a trailing separator, except a drive root (<c>D:\</c>), because
    /// <c>D:</c> alone means the drive's current folder.
    /// </summary>
    private static string Shown(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        return trimmed.Length == 2 && trimmed[1] == ':' && char.IsAsciiLetter(trimmed[0]) ? trimmed + '\\' : trimmed;
    }
}
