using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>Made-up library values for the LoRA Viewer tests: cards, details, versions, files, pictures and missing files.</summary>
internal static class LoraFixtures
{
    /// <summary>The picture version token every fixture picture carries (<see cref="LibraryImageUrls"/>).</summary>
    public const string FixtureVersion = "fx";

    /// <param name="primaryIsSafe">
    /// True (the default): the primary picture is safe, so it is the safe picture too, as Data makes it. False: the safe
    /// picture is <paramref name="safePictureId"/> (null: none) with <paramref name="safeRatio"/>.
    /// </param>
    public static LoraCard Card(
        int id,
        string name,
        bool nsfw = false,
        string[]? baseModels = null,
        string[]? triggerWords = null,
        int? pictureId = null,
        double ratio = 1.0,
        int? pageId = null,
        int? versionId = null,
        int versions = 1,
        DateTimeOffset? addedAt = null,
        bool primaryIsSafe = true,
        int? safePictureId = null,
        double safeRatio = 1.0)
    {
        var safeId = primaryIsSafe ? pictureId : safePictureId;
        return new()
        {
            Key = $"model:{id}|x:\\fixture\\loras",
            ModelIds = [id],
            Name = name,
            BaseModels = baseModels ?? ["SDXL 1.0"],
            PictureId = pictureId,
            // Data gives a picture a token exactly when it has a picture.
            PictureVersion = pictureId is null ? null : FixtureVersion,
            PictureAspectRatio = ratio,
            SafePictureId = safeId,
            SafePictureVersion = safeId is null ? null : FixtureVersion,
            SafePictureAspectRatio = primaryIsSafe ? ratio : safeId is null ? 1.0 : safeRatio,
            TriggerWords = triggerWords ?? [],
            FileName = name.Replace(' ', '_'),
            FilePath = $"X:\\Fixture\\Loras\\{name.Replace(' ', '_')}.safetensors",
            FolderPath = @"X:\Fixture\Loras",
            CivitaiPageId = pageId,
            CivitaiVersionId = versionId,
            AddedAt = addedAt ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            VersionCount = versions,
            Verdict = new NsfwVerdict(nsfw ? NsfwHideReason.RatedNsfwByYou : NsfwHideReason.None),
        };
    }

    public static LoraDetail Detail(
        string name,
        LoraVersionDetail[] versions,
        string? creator = "Fixture Artist",
        string type = "LORA",
        string[]? baseModels = null,
        string[]? tags = null) =>
        new(name, creator, type, baseModels ?? ["SDXL 1.0"], tags ?? [], versions);

    public static LoraVersionDetail Version(
        int id,
        string name,
        bool installed = true,
        LoraFileDetail[]? files = null,
        string[]? triggerWords = null,
        string description = "",
        LoraPictureDetail[]? pictures = null) =>
        new(id, name, "SDXL 1.0", installed, files ?? [], triggerWords ?? [], description, pictures ?? []);

    public static LoraPictureDetail Picture(
        int id,
        bool nsfw = false,
        bool video = false,
        double ratio = 1.0,
        string? prompt = null,
        string? negative = null,
        string? model = null,
        long? seed = null,
        int? width = null,
        int? height = null) =>
        new(id, ratio, nsfw, video, prompt, negative, model, seed, width, height, FixtureVersion);

    /// <summary>A row of the missing-files list; never checked unless the test says when.</summary>
    public static MissingFile Missing(
        int fileId,
        string loraName,
        bool nsfw = false,
        bool unreachable = false,
        DateTimeOffset? lastCheckedAt = null,
        string folder = @"X:\Fixture\Loras") =>
        new(fileId, loraName, $"{loraName.Replace(' ', '_')}.safetensors", folder, lastCheckedAt, nsfw, unreachable);

    /// <summary><paramref name="count"/> missing rows, SFW and on a connected drive: every one counts.</summary>
    public static MissingFile[] ManyMissing(int count) =>
        [.. Enumerable.Range(1, count).Select(i => Missing(i, $"Gone {i}"))];

    /// <summary>
    /// The same rows for both pages' "one number" tests: in NSFW mode 3 count (1, 2, 3), in SFW mode 2 (1, 2). The rows on
    /// a drive that is not connected (5, 6) never count, nor does the NSFW row (3) in SFW mode.
    /// </summary>
    public static MissingFile[] MixedMissing() =>
    [
        Missing(1, "Safe one"),
        Missing(2, "Safe two"),
        Missing(3, "Spicy", nsfw: true),
        Missing(5, "Offline safe", unreachable: true),
        Missing(6, "Offline spicy", nsfw: true, unreachable: true),
    ];
}
