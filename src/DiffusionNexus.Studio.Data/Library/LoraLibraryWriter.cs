using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;

namespace DiffusionNexus.Studio.Data.Library;

/// <summary>
/// Stores a downloaded LoRA: the write side of <see cref="ILoraLibrary.AddDownloadedAsync"/>. It follows the old app's
/// <c>LoraDownloadService.PersistDownloadedModelAsync</c>, whose rules came from the "not recognised as installed" bug:
/// a page or a version the library has already is reused, never added twice; a local file the old app never matched is
/// adopted by its hash; what the user set stays. Field conventions are <see cref="LegacyMapper"/>'s.
/// </summary>
internal static class LoraLibraryWriter
{
    /// <summary>Stores the LoRA in one transaction. The caller has checked that <see cref="LoraFileInfo.LocalPath"/> is set.</summary>
    public static async Task AddAsync(IDbContextFactory<StudioDbContext> factory, LoraToAdd lora, CancellationToken ct)
    {
        var path = lora.File.LocalPath!;
        var sha256 = string.IsNullOrWhiteSpace(lora.File.Sha256) ? null : lora.File.Sha256.Trim().ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;

        await using var context = await factory.CreateDbContextAsync(ct);

        // SQLite's default here is BEGIN IMMEDIATE: the write lock is taken before the lookups, so two downloads that
        // finish at the same moment cannot both find "no such page" and add it twice. The second waits for the first.
        await using var transaction = await context.Database.BeginTransactionAsync(ct);

        var model = await FindModelAsync(context, lora, sha256, ct);
        if (model is null)
        {
            model = NewModel(lora.Model, now);
            context.Models.Add(model);
        }
        else
        {
            await UpdateModelAsync(context, model, lora.Model, now, ct);
        }

        await AttachCreatorAsync(context, model, lora.Model.Creator, ct);
        await AttachTagsAsync(context, model, lora.Model.Tags, ct);

        var version = FindVersion(model, lora.Version.CivitaiVersionId, sha256);
        if (version is null)
        {
            version = NewVersion(lora.Version);
            model.Versions.Add(version);
        }
        else
        {
            UpdateVersion(version, lora.Version);
        }

        AttachFile(version, lora.File, path, sha256, now);

        await context.SaveChangesAsync(ct);

        // Not cancellable: once it runs, the LoRA is stored whole or not at all.
        await transaction.CommitAsync(CancellationToken.None);
    }

    /// <summary>
    /// The model row the download belongs to, loaded with everything the write touches; null for a page the library does
    /// not have. In this order: the row that holds the version (never a second row for one Civitai version id), the row
    /// with the page's Civitai id, the oldest row of the page, and a row without any Civitai id that holds a file with
    /// the same bytes (a local file the old app never matched).
    /// </summary>
    private static async Task<Model?> FindModelAsync(StudioDbContext context, LoraToAdd lora, string? sha256, CancellationToken ct)
    {
        var pageId = lora.Model.CivitaiModelId;
        var versionId = lora.Version.CivitaiVersionId;

        var modelId = await context.ModelVersions
            .Where(v => v.CivitaiId == versionId)
            .Select(v => (int?)v.ModelId)
            .FirstOrDefaultAsync(ct);

        modelId ??= await context.Models
            .Where(m => m.CivitaiId == pageId)
            .Select(m => (int?)m.Id)
            .FirstOrDefaultAsync(ct);

        modelId ??= await context.Models
            .Where(m => m.CivitaiModelPageId == pageId)
            .OrderBy(m => m.Id)
            .Select(m => (int?)m.Id)
            .FirstOrDefaultAsync(ct);

        // Only a row without Civitai ids is adopted by its bytes: a row of another page with the same file would put this
        // page's version on that page's card.
        if (modelId is null && sha256 is not null)
        {
            modelId = await context.ModelFiles
                .Where(f => f.HashSHA256 == sha256
                    && f.ModelVersion!.Model!.CivitaiId == null
                    && f.ModelVersion.Model.CivitaiModelPageId == null)
                .OrderBy(f => f.Id)
                .Select(f => (int?)f.ModelVersion!.ModelId)
                .FirstOrDefaultAsync(ct);
        }

        if (modelId is null)
            return null;

        return await context.Models
            .Where(m => m.Id == modelId)
            .Include(m => m.Creator)
            .Include(m => m.Tags).ThenInclude(t => t.Tag)
            .Include(m => m.Versions).ThenInclude(v => v.Files)
            .Include(m => m.Versions).ThenInclude(v => v.Images)
            .Include(m => m.Versions).ThenInclude(v => v.TriggerWords)
            .AsSplitQuery()
            .SingleAsync(ct);
    }

    private static Model NewModel(LoraModelInfo info, DateTimeOffset now) => new()
    {
        CivitaiId = info.CivitaiModelId,
        CivitaiModelPageId = info.CivitaiModelId,
        Name = info.Name,
        Description = info.DescriptionHtml,
        Type = ParseType(info.Type),
        IsNsfw = info.IsNsfw,
        IsPoi = info.IsPoi,
        Source = DataSource.CivitaiApi,
        LastSyncedAt = now,
        AllowNoCredit = info.AllowNoCredit,
        AllowDerivatives = info.AllowDerivatives,
        AllowDifferentLicense = info.AllowDifferentLicense,
    };

    /// <summary>
    /// A row the library had: the Civitai link is filled in where it is missing (not user text), the page's text only
    /// when the user never edited the model. <see cref="Model.UserNsfwRating"/> is never written here.
    /// </summary>
    private static async Task UpdateModelAsync(StudioDbContext context, Model model, LoraModelInfo info, DateTimeOffset now, CancellationToken ct)
    {
        var pageId = info.CivitaiModelId;

        // CivitaiId is unique: another row of the page may own it already (the old app's duplicates).
        if (model.CivitaiId is null && !await context.Models.AnyAsync(m => m.CivitaiId == pageId && m.Id != model.Id, ct))
            model.CivitaiId = pageId;

        model.CivitaiModelPageId ??= pageId;
        model.Source = DataSource.CivitaiApi;
        model.LastSyncedAt = now;

        if (model.Type == ModelType.Unknown)
            model.Type = ParseType(info.Type);

        if (model.IsUserEdited)
            return;

        model.Name = info.Name;
        model.Description ??= info.DescriptionHtml;
        model.IsNsfw = info.IsNsfw;
        model.IsPoi = info.IsPoi;
        model.AllowNoCredit = info.AllowNoCredit;
        model.AllowDerivatives = info.AllowDerivatives;
        model.AllowDifferentLicense = info.AllowDifferentLicense;
    }

    /// <summary>
    /// Gives a model without a creator the page's creator, reusing one the library has by username, ignoring case as the
    /// import does (Studio's own index on usernames is case-sensitive, so the oldest of two spellings wins).
    /// </summary>
    private static async Task AttachCreatorAsync(StudioDbContext context, Model model, LoraCreatorInfo? info, CancellationToken ct)
    {
        if (info is null || string.IsNullOrWhiteSpace(info.Username) || model.Creator is not null || model.CreatorId is not null || model.IsUserEdited)
            return;

        var creators = await context.Creators.OrderBy(c => c.Id).Select(c => new { c.Id, c.Username }).ToListAsync(ct);
        var existing = creators.FirstOrDefault(c => string.Equals(c.Username, info.Username, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            model.CreatorId = existing.Id;
            return;
        }

        model.Creator = new Creator { Username = info.Username, AvatarUrl = info.AvatarUrl };
    }

    /// <summary>
    /// Adds the page's tags the model does not carry yet, reusing tags the library has by normalized name. Nothing is
    /// taken away, and a model the user edited keeps its tags as they are.
    /// </summary>
    private static async Task AttachTagsAsync(StudioDbContext context, Model model, IReadOnlyList<string> tags, CancellationToken ct)
    {
        if (model.IsUserEdited || tags.Count == 0)
            return;

        // The old app's normalized name: trimmed, lower case.
        var wanted = tags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => (Name: t.Trim(), Normalized: t.Trim().ToLowerInvariant()))
            .DistinctBy(t => t.Normalized, StringComparer.Ordinal)
            .ToList();

        var carried = model.Tags.Where(t => t.Tag is not null).Select(t => t.Tag!.NormalizedName).ToHashSet(StringComparer.Ordinal);
        wanted.RemoveAll(t => carried.Contains(t.Normalized));
        if (wanted.Count == 0)
            return;

        string[] names = [.. wanted.Select(t => t.Normalized)];
        var known = await context.Tags.Where(t => names.Contains(t.NormalizedName)).ToDictionaryAsync(t => t.NormalizedName, StringComparer.Ordinal, ct);

        foreach (var (name, normalized) in wanted)
        {
            model.Tags.Add(known.TryGetValue(normalized, out var tag)
                ? new ModelTag { TagId = tag.Id }
                : new ModelTag { Tag = new Tag { Name = name, NormalizedName = normalized } });
        }
    }

    /// <summary>
    /// The version of the model the file belongs to: the one with its Civitai version id, else one without a Civitai id
    /// that holds a file with the same bytes (the version of a local file the old app never matched); null for a new one.
    /// </summary>
    private static ModelVersion? FindVersion(Model model, int civitaiVersionId, string? sha256) =>
        model.Versions.FirstOrDefault(v => v.CivitaiId == civitaiVersionId)
        ?? (sha256 is null
            ? null
            : model.Versions
                .Where(v => v.CivitaiId is null)
                .OrderBy(v => v.Id)
                .FirstOrDefault(v => v.Files.Any(f => string.Equals(f.HashSHA256, sha256, StringComparison.OrdinalIgnoreCase))));

    private static ModelVersion NewVersion(LoraVersionInfo info)
    {
        var version = new ModelVersion
        {
            CivitaiId = info.CivitaiVersionId,
            Name = info.Name,
            Description = info.DescriptionHtml,
            BaseModelRaw = BlankToNull(info.BaseModel),
            PublishedAt = info.PublishedAt,
            DownloadUrl = info.DownloadUrl,
            EarlyAccessDays = info.EarlyAccessDays,
        };

        AddTriggerWords(version, info.TriggerWords);
        AddPictures(version, info.Pictures);
        return version;
    }

    /// <summary>
    /// A version the library had. One adopted by its bytes gets the Civitai version id; its text is filled in only where it
    /// is empty, and not at all when the user edited it. Trigger words and pictures come only when it has none.
    /// </summary>
    private static void UpdateVersion(ModelVersion version, LoraVersionInfo info)
    {
        // Safe from the unique index: the lookup found no version with this id anywhere, or this is that version.
        var adopted = version.CivitaiId is null;
        version.CivitaiId ??= info.CivitaiVersionId;

        if (!version.IsUserEdited)
        {
            if (adopted)
                version.Name = info.Name;

            version.Description ??= info.DescriptionHtml;
            // A blank base model from Civitai never erases one the old app found in the file's header.
            version.BaseModelRaw = BlankToNull(version.BaseModelRaw) ?? BlankToNull(info.BaseModel);
            version.PublishedAt ??= info.PublishedAt;
            version.DownloadUrl ??= info.DownloadUrl;

            if (version.TriggerWords.Count == 0)
                AddTriggerWords(version, info.TriggerWords);
        }

        if (version.Images.Count == 0)
            AddPictures(version, info.Pictures);
    }

    private static void AddTriggerWords(ModelVersion version, IReadOnlyList<string> words)
    {
        var order = 0;
        foreach (var word in words.Where(w => !string.IsNullOrWhiteSpace(w)))
            version.TriggerWords.Add(new TriggerWord { Word = word, Order = order++ });
    }

    /// <summary>The gallery in Civitai's order, as the old app's image merger stores it. Thumbnails are made later.</summary>
    private static void AddPictures(ModelVersion version, IReadOnlyList<LoraPictureInfo> pictures)
    {
        var order = 0;
        foreach (var picture in pictures.Where(p => !string.IsNullOrWhiteSpace(p.Url)))
        {
            version.Images.Add(new ModelImage
            {
                CivitaiId = picture.CivitaiImageId,
                Url = picture.Url,
                MediaType = picture.IsVideo ? "video" : "image",
                NsfwRating = picture.NsfwLevel,
                Width = picture.Width,
                Height = picture.Height,
                BlurHash = picture.BlurHash,
                SortOrder = order++,
                CreatedAt = picture.CreatedAt,
                PostId = picture.PostId,
                Username = picture.Username,
                Prompt = picture.Prompt,
                NegativePrompt = picture.NegativePrompt,
                Seed = picture.Seed,
                Steps = picture.Steps,
                Sampler = picture.Sampler,
                CfgScale = picture.CfgScale,
            });
        }
    }

    /// <summary>
    /// The file row: the version's row with the same path (case ignored, compared here and not in SQL: NOCASE folds
    /// ASCII only) is brought up to date, else a row is added. Either way it is valid and verified now.
    /// </summary>
    private static void AttachFile(ModelVersion version, LoraFileInfo info, string path, string? sha256, DateTimeOffset now)
    {
        var file = version.Files.FirstOrDefault(f => string.Equals(f.LocalPath, path, StringComparison.OrdinalIgnoreCase));
        if (file is null)
        {
            file = new ModelFile
            {
                LocalPath = path,
                // The old rule: primary unless the version has a valid primary file already.
                IsPrimary = !version.Files.Any(f => f.IsPrimary && f.IsLocalFileValid),
            };
            version.Files.Add(file);
        }

        file.CivitaiId = info.CivitaiFileId ?? file.CivitaiId;
        // The name on disk, which the queue may have changed to keep another file: what the old download stored too.
        file.FileName = Path.GetFileName(path);
        file.FileSizeBytes = info.SizeBytes ?? file.FileSizeBytes;
        file.Format = FileFormatOf(path);
        file.DownloadUrl = info.DownloadUrl ?? file.DownloadUrl;
        file.HashSHA256 = sha256 ?? file.HashSHA256;
        file.HashAutoV2 = info.AutoV2 ?? file.HashAutoV2;
        file.HashCRC32 = info.Crc32 ?? file.HashCRC32;
        file.HashBLAKE3 = info.Blake3 ?? file.HashBLAKE3;
        file.IsLocalFileValid = true;
        file.LocalFileVerifiedAt = now;
    }

    /// <summary>Civitai's word for the type; one Studio does not know is a LoRA, since only LoRAs are downloaded here.</summary>
    private static ModelType ParseType(string type) => LegacyMapper.Parse(type, ModelType.LORA);

    /// <summary>The old app's <c>FileFormatMapper.FromExtension</c>.</summary>
    internal static FileFormat FileFormatOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".safetensors" => FileFormat.SafeTensor,
        ".pt" => FileFormat.PickleTensor,
        ".ckpt" => FileFormat.Other,
        ".pth" => FileFormat.PickleTensor,
        _ => FileFormat.Unknown,
    };

    private static string? BlankToNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
