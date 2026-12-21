using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Downloads.Civitai;

/// <summary>Civitai's answer for one version, as the library's plain data (<see cref="LoraToAdd"/>), without the path.</summary>
public static class CivitaiLoraMapper
{
    /// <summary>
    /// The version's primary file (<see cref="CivitaiVersionFiles.PickPrimary(CivitaiModelVersion?)"/>) is the file, unless
    /// <paramref name="file"/> names another of the version's files (one a waitlist entry followed by its hash, #47).
    /// </summary>
    public static LoraToAdd ToLora(CivitaiModel model, CivitaiModelVersion version, CivitaiModelFile? file = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(version);
        file ??= CivitaiVersionFiles.PickPrimary(version);

        return new LoraToAdd(
            new LoraModelInfo
            {
                CivitaiModelId = model.Id,
                Name = model.Name,
                Type = model.Type.ToString(),
                // The creator's flag, or nothing safe to show on the whole page: SFW mode then hides the card.
                IsNsfw = CivitaiNsfw.IsCardNsfw(model),
                IsPoi = model.Poi,
                DescriptionHtml = model.Description,
                Creator = model.Creator is { Username.Length: > 0 } creator ? new LoraCreatorInfo(creator.Username, creator.Image) : null,
                Tags = model.Tags,
                AllowNoCredit = model.AllowNoCredit,
                AllowDerivatives = model.AllowDerivatives,
                AllowDifferentLicense = model.AllowDifferentLicense,
            },
            new LoraVersionInfo
            {
                CivitaiVersionId = version.Id,
                Name = version.Name,
                BaseModel = string.IsNullOrWhiteSpace(version.BaseModel) ? null : version.BaseModel,
                PublishedAt = version.PublishedAt,
                DescriptionHtml = version.Description,
                DownloadUrl = file?.DownloadUrl ?? version.DownloadUrl,
                EarlyAccessDays = version.EarlyAccessTimeFrame,
                TriggerWords = version.TrainedWords,
                Pictures = [.. version.Images.Where(i => !string.IsNullOrWhiteSpace(i.Url)).Select(Picture)],
            },
            new LoraFileInfo
            {
                CivitaiFileId = file is { Id: > 0 } ? file.Id : null,
                Name = file?.Name ?? string.Empty,
                SizeBytes = SizeBytes(file),
                Sha256 = file?.Hashes?.SHA256,
                AutoV2 = file?.Hashes?.AutoV2,
                Crc32 = file?.Hashes?.CRC32,
                Blake3 = file?.Hashes?.BLAKE3,
                DownloadUrl = file?.DownloadUrl ?? version.DownloadUrl,
            });
    }

    /// <summary>Civitai sends kilobytes with a fraction; the library keeps bytes. Null when the size is not known.</summary>
    public static long? SizeBytes(CivitaiModelFile? file) =>
        file is { SizeKB: > 0 } ? (long)Math.Round(file.SizeKB * 1024, MidpointRounding.AwayFromZero) : null;

    private static LoraPictureInfo Picture(CivitaiModelImage image) => new()
    {
        Url = image.Url,
        Width = image.Width ?? 0,
        Height = image.Height ?? 0,
        NsfwLevel = (NsfwLevel)(image.NsfwLevel ?? 0),
        IsVideo = CivitaiNsfw.IsVideoAsset(image),
        CivitaiImageId = image.Id,
        BlurHash = image.Hash,
        CreatedAt = image.CreatedAt,
        PostId = image.PostId,
        Username = image.Username,
        Prompt = image.Meta?.Prompt,
        NegativePrompt = image.Meta?.NegativePrompt,
        Seed = image.Meta?.Seed,
        Steps = image.Meta?.Steps,
        Sampler = image.Meta?.Sampler,
        CfgScale = image.Meta?.CfgScale,
    };
}
