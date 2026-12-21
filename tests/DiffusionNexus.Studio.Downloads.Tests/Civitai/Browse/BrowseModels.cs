using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;

namespace DiffusionNexus.Studio.Downloads.Tests.Civitai.Browse;

/// <summary>Made-up Civitai models and pages for the Browse tests. Version ids are the model id times ten.</summary>
internal static class BrowseModels
{
    public static readonly DateTimeOffset Future = DateTimeOffset.UtcNow.AddDays(7);

    public static CivitaiModel Model(
        int id,
        bool nsfw = false,
        int downloads = 0,
        int likes = 0,
        string published = "2026-01-01T00:00:00Z",
        bool earlyAccess = false,
        bool paid = false,
        CivitaiModelMode? mode = null,
        bool withoutVersions = false,
        string baseModel = "SDXL 1.0")
    {
        var version = new CivitaiModelVersion
        {
            Id = id * 10,
            ModelId = id,
            Name = "v1",
            BaseModel = baseModel,
            PublishedAt = DateTimeOffset.Parse(published, System.Globalization.CultureInfo.InvariantCulture),
            EarlyAccessDeadline = earlyAccess ? Future : null,
            PaidAccess = paid ? new CivitaiPaidAccess { Permanent = true } : earlyAccess ? new CivitaiPaidAccess { Permanent = false, EndsAt = Future } : null,
            Files =
            [
                new CivitaiModelFile
                {
                    Id = id * 100,
                    Name = $"model-{id}.safetensors",
                    SizeKB = 1024,
                    Primary = true,
                    DownloadUrl = $"https://civitai.com/api/download/models/{id * 10}",
                    Hashes = new CivitaiFileHashes { SHA256 = $"{id:D64}" },
                },
            ],
        };

        return new CivitaiModel
        {
            Id = id,
            Name = $"Model {id}",
            Type = CivitaiModelType.LORA,
            Nsfw = nsfw,
            Mode = mode,
            Creator = new CivitaiCreator { Username = "maker" },
            Stats = new CivitaiModelStats { DownloadCount = downloads, ThumbsUpCount = likes },
            ModelVersions = withoutVersions ? [] : [version],
        };
    }

    public static CivitaiModel[] ModelList(params int[] ids) => [.. ids.Select(id => Model(id))];

    public static CivitaiPagedResponse<CivitaiModel> Page(IEnumerable<CivitaiModel> models, string? next = null, int unreadable = 0) =>
        new()
        {
            Items = [.. models],
            Metadata = new CivitaiPaginationMetadata { NextCursor = next },
            Unreadable = unreadable,
        };
}
