using System.Text.Json;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;

namespace DiffusionNexus.Studio.Downloads.Civitai;

/// <summary>
/// A Civitai link turned into what the download dialog shows, and the dialog's choice turned into download requests. Every
/// call to Civitai goes through the gateway (<see cref="ICivitaiClient"/>), with the user's key when there is one.
/// </summary>
public sealed class CivitaiOffers(
    ICivitaiClient civitai,
    ILoraLibrary library,
    IDownloads downloads,
    IStudioSettingsStore settings,
    IApiKeys keys) : ICivitaiOffers
{
    public const string NotAModelText = "This is not a link to a Civitai model.";
    public const string NotFoundText = "Civitai has no model under this link.";
    public const string TryLaterText = "Civitai asks to wait a moment.";
    public const string FailedText = "Civitai could not be reached.";

    private static readonly CivitaiModelType[] LoraTypes = [CivitaiModelType.LORA, CivitaiModelType.LoCon, CivitaiModelType.DoRA];

    public bool IsModelLink(string text) => IsModelLinkText(text);

    /// <summary><see cref="IsModelLink"/> without an instance: the search box's narrowing asks it on every key.</summary>
    public static bool IsModelLinkText(string? text) => Parse(text) is not null;

    /// <summary>A link that names a model or a version; null for anything else (an image, a bare number, a name).</summary>
    private static CivitaiLinkQuery? Parse(string? text) =>
        CivitaiLinkQuery.TryParse(text, out var query)
        && query is { IsBareId: false, IsImageLink: false }
        && (query.ModelId is not null || query.VersionId is not null)
            ? query
            : null;

    public Task<OfferAnswer> FindAsync(string link, CancellationToken ct = default) =>
        Parse(link) is { } query
            ? FindAsync(query.ModelId, query.VersionId, ct)
            : Task.FromResult(new OfferAnswer(null, OfferProblem.NotAModel, NotAModelText));

    public Task<OfferAnswer> FindAsync(int modelId, CancellationToken ct = default) =>
        modelId > 0
            ? FindAsync(modelId, linkedVersionId: null, ct)
            : Task.FromResult(new OfferAnswer(null, OfferProblem.NotFound, NotFoundText));

    /// <summary>
    /// The offer for a model, by its id or by a version of it (a link with only a version), with the same catch blocks and
    /// the same library rule for a link and an id (#45).
    /// </summary>
    private async Task<OfferAnswer> FindAsync(int? modelId, int? linkedVersionId, CancellationToken ct)
    {
        CivitaiModel? model;
        try
        {
            var key = await keys.GetAsync(ApiKeyKind.Civitai, ct).ConfigureAwait(false);
            if (modelId is null && linkedVersionId is { } versionId)
            {
                // A link with only a version (a download link): the version names its model.
                var version = await civitai.GetModelVersionAsync(versionId, key, ct).ConfigureAwait(false);
                modelId = version is { ModelId: > 0 } ? version.ModelId : null;
            }

            model = modelId is { } id ? await civitai.GetModelAsync(id, key, ct).ConfigureAwait(false) : null;
        }
        catch (CivitaiRateLimitedException ex)
        {
            return new OfferAnswer(null, OfferProblem.TryLater, TryLaterText, ex.RetryAfter);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            return new OfferAnswer(null, OfferProblem.Failed, FailedText);
        }

        if (model is null)
            return new OfferAnswer(null, OfferProblem.NotFound, NotFoundText);

        InstalledLoras installed;
        try
        {
            installed = await library.GetInstalledAsync(ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            // Never "nothing installed": that would offer a LoRA the user has as Free.
            return new OfferAnswer(null, OfferProblem.LibraryNotReady, ex.Message);
        }

        return new OfferAnswer(Offer(model, linkedVersionId, installed, Queued()), OfferProblem.None, null);
    }

    public async Task<OfferAnswer> RefreshAsync(ModelOffer offer, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(offer);
        return (await RefreshAsync([offer], ct).ConfigureAwait(false))[0];
    }

    public async Task<IReadOnlyList<OfferAnswer>> RefreshAsync(IReadOnlyList<ModelOffer> offers, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(offers);

        // One read for all of them (review round 2 of #44): the dialog of several judged each model with a full read of
        // the library, 200 reads before it showed for 200 selected models.
        InstalledLoras installed;
        try
        {
            installed = await library.GetInstalledAsync(ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            // As for a link: never "nothing installed", which would offer a LoRA the user has as Free.
            var notReady = new OfferAnswer(null, OfferProblem.LibraryNotReady, ex.Message);
            return [.. offers.Select(_ => notReady)];
        }

        var queued = Queued();
        return
        [
            .. offers.Select(offer => new OfferAnswer(
                offer.Source is { } model ? Offer(model, offer.LinkedVersionId, installed, queued) : offer, OfferProblem.None, null)),
        ];
    }

    /// <summary>"{name} {version} is already in your library.": a version asked for that the library has (review round 2 of #44).</summary>
    public static string AlreadyInstalledText(string name, string version) => $"{name} {version} is already in your library.";

    /// <summary>"This is a checkpoint. Studio downloads LoRAs for now." with the type's own word (#43's dialog sentence).</summary>
    public static string NotALoraText(string type)
    {
        if (type is "Other" or "Unknown" || string.IsNullOrWhiteSpace(type))
            return "This is not a LoRA. Studio downloads LoRAs for now.";

        // "TextualInversion" is "textual inversion"; a word in capitals (VAE) stays as it is.
        var word = type.All(char.IsUpper)
            ? type
            : string.Concat(type.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
        var article = "aeiou".Contains(char.ToLowerInvariant(word[0])) ? "an" : "a";
        return $"This is {article} {word}. Studio downloads LoRAs for now.";
    }

    public ModelOffer OfferFor(CivitaiModel model, InstalledLoras installed, int? linkedVersionId = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(installed);
        return Offer(model, linkedVersionId, installed, Queued());
    }

    /// <summary>The keys of the jobs that are queued, running or paused; a failed one can be asked for again (that queues it again).</summary>
    private HashSet<string> Queued() =>
        downloads.Current.Jobs
            .Where(j => j.State is DownloadState.Queued or DownloadState.Running or DownloadState.Paused)
            .Select(j => j.Request.Key)
            .ToHashSet(StringComparer.Ordinal);

    private static ModelOffer Offer(CivitaiModel model, int? linkedVersionId, InstalledLoras installed, HashSet<string> queued)
    {
        var versions = NewestFirst(model)
            .Select(v => VersionOffer(v, installed, queued))
            .ToList();

        var linked = linkedVersionId is { } id && versions.Any(v => v.VersionId == id) ? id : versions.FirstOrDefault()?.VersionId;
        var picture = CivitaiNsfw.SelectPreview(model, showNsfw: true);
        var safePicture = CivitaiNsfw.SelectPreview(model, showNsfw: false);

        return new ModelOffer(
            model.Id,
            model.Name,
            model.Creator?.Username ?? string.Empty,
            model.Type.ToString(),
            CivitaiCategories.InferFolderName(model.Tags),
            CivitaiNsfw.IsCardNsfw(model),
            Small(picture),
            Small(safePicture),
            versions,
            linked,
            LoraTypes.Contains(model.Type))
        {
            Source = model,
            DownloadCount = model.Stats?.DownloadCount ?? 0,
            ThumbsUpCount = model.Stats?.ThumbsUpCount ?? 0,
            PictureRatio = Ratio(picture),
            SafePictureRatio = Ratio(safePicture),
            // SelectPreview prefers a still: a video is chosen only when the page has nothing else.
            IsVideoOnly = CivitaiNsfw.IsVideoAsset(picture),
        };
    }

    /// <summary>A page's versions, newest first: the order the dialog lists them and the one "newest" means everywhere.</summary>
    internal static IEnumerable<CivitaiModelVersion> NewestFirst(CivitaiModel model) =>
        model.ModelVersions
            .OrderByDescending(v => v.PublishedAt ?? v.CreatedAt)
            .ThenByDescending(v => v.Id);

    /// <summary>
    /// Its state, in this order: installed (by version id or by the file's bytes), in the queue, paid for good, early
    /// access, no file to download, free. Browse Civitai judges its cards by the same rule.
    /// </summary>
    internal static OfferState StateOf(CivitaiModelVersion version, InstalledLoras installed, IReadOnlySet<string> queued)
    {
        var file = DownloadableFile(version);

        return
            IsInstalled(version, installed) ? OfferState.Installed
            : queued.Contains(RequestKey(version, file)) ? OfferState.InQueue
            : version.IsPermanentlyPaid() ? OfferState.Paid
            : version.IsEarlyAccessActive() ? OfferState.EarlyAccess
            : file is null ? OfferState.NoFile
            : OfferState.Free;
    }

    /// <summary>The library has the version: by its id, or by its file's SHA-256 (the same file under another page).</summary>
    internal static bool IsInstalled(CivitaiModelVersion version, InstalledLoras installed)
    {
        var sha256 = DownloadableFile(version)?.Hashes?.SHA256?.ToLowerInvariant();
        return installed.CivitaiVersionIds.Contains(version.Id) || (sha256 is not null && installed.Sha256.Contains(sha256));
    }

    private static VersionOffer VersionOffer(CivitaiModelVersion version, InstalledLoras installed, HashSet<string> queued)
    {
        var file = DownloadableFile(version);
        var state = StateOf(version, installed, queued);

        return new VersionOffer(
            version.Id,
            version.Name,
            string.IsNullOrWhiteSpace(version.BaseModel) ? null : version.BaseModel,
            CivitaiLoraMapper.SizeBytes(file),
            state,
            state == OfferState.EarlyAccess ? version.EarlyAccessDeadline ?? version.PaidAccess?.EndsAt : null,
            file?.Name ?? string.Empty);
    }

    public Task<OfferRequests> RequestsAsync(
        ModelOffer offer, IReadOnlyCollection<int> versionIds, string? folder, bool sort, string askedBy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(offer);
        ArgumentNullException.ThrowIfNull(versionIds);
        return RequestsAsync([new OfferPick(offer, versionIds)], folder, sort, askedBy, ct);
    }

    public async Task<OfferRequests> RequestsAsync(IReadOnlyList<OfferPick> picks, string? folder, bool sort, string askedBy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(picks);
        foreach (var pick in picks)
        {
            ArgumentNullException.ThrowIfNull(pick);
            ArgumentNullException.ThrowIfNull(pick.Offer);
            ArgumentNullException.ThrowIfNull(pick.VersionIds);
        }

        // The root guards (review round 1 of #44), here at the one way in, so no page can get around them: a model that is
        // not a LoRA never becomes a LoRA download (a checkpoint into the LoRA folder and the LoRA library), and nothing is
        // asked for while what is installed is not known (a LoRA the user has would be downloaded again).
        if (picks.FirstOrDefault(p => !p.Offer.IsLora) is { } notALora)
            throw new OfferRefusedException(OfferProblem.NotALora, NotALoraText(notALora.Offer.Type));

        // What is installed is judged with this read, never with the snapshot the caller's offer was made from (review round
        // 2 of #44): a page that came back showed its old cards while a new read still ran, and a LoRA installed meanwhile was
        // queued a second time. One read serves all the picks.
        InstalledLoras installed;
        try
        {
            installed = await library.GetInstalledAsync(ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            throw new OfferRefusedException(OfferProblem.LibraryNotReady, ex.Message);
        }

        var current = (await settings.LoadAsync(ct).ConfigureAwait(false)).Settings;
        var root = folder ?? DownloadFolders.ForLoras(current) ?? throw new InvalidOperationException("No LoRA folder is set.");

        // One version asked for in all is refused with its sentence; of several, the installed ones are left out and named.
        var asked = picks.Sum(p => p.Offer.Versions.Count(v => p.VersionIds.Contains(v.VersionId)));
        var requests = new List<DownloadRequest>();
        var alreadyInstalled = new List<InstalledVersion>();
        foreach (var (offer, versionIds) in picks)
        {
            var model = offer.Source ?? await civitai.GetModelAsync(offer.ModelId, await keys.GetAsync(ApiKeyKind.Civitai, ct).ConfigureAwait(false), ct).ConfigureAwait(false)
                ?? throw new InvalidOperationException(NotFoundText);

            foreach (var versionOffer in offer.Versions.Where(v => versionIds.Contains(v.VersionId)))
            {
                var version = model.ModelVersions.FirstOrDefault(v => v.Id == versionOffer.VersionId);
                if (version is null)
                    continue;

                if (IsInstalled(version, installed))
                {
                    var text = AlreadyInstalledText(offer.Name, version.Name);
                    if (asked == 1)
                        throw new OfferRefusedException(OfferProblem.AlreadyInstalled, text);

                    alreadyInstalled.Add(new InstalledVersion(offer.ModelId, version.Id, text));
                    continue;
                }

                if (DownloadableFile(version) is { } file)
                    requests.Add(Request(offer, model, version, file, root, sort, current, askedBy));
            }
        }

        return new OfferRequests(requests, alreadyInstalled);
    }

    private static DownloadRequest Request(
        ModelOffer offer, CivitaiModel model, CivitaiModelVersion version, CivitaiModelFile file, string root, bool sort, StudioSettings current, string askedBy) =>
        new()
        {
            Key = RequestKey(version, file),
            Title = offer.Name,
            Detail = string.IsNullOrWhiteSpace(version.BaseModel) ? version.Name : $"{version.Name} · {version.BaseModel}",
            Kind = DownloadKind.Lora,
            Url = file.DownloadUrl ?? version.DownloadUrl!,
            Auth = DownloadAuth.Civitai,
            FileName = file.Name,
            TargetDirectory = Target(root, version.BaseModel, offer.Category, sort, current),
            SizeBytes = CivitaiLoraMapper.SizeBytes(file),
            Sha256 = string.IsNullOrWhiteSpace(file.Hashes?.SHA256) ? null : file.Hashes!.SHA256,
            CollisionSuffix = version.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            AskedBy = askedBy,
            // The panel shows the job's picture only where the mode allows: an NSFW job's in NSFW mode, else a safe one.
            PictureUrl = offer.IsNsfw ? offer.PictureUrl : offer.SafePictureUrl,
            IsNsfw = offer.IsNsfw,
            Payload = JsonSerializer.Serialize(CivitaiLoraMapper.ToLora(model, version)),
            CivitaiModelId = offer.ModelId,
        };

    public async Task<string?> TargetDirectoryAsync(ModelOffer offer, VersionOffer version, string? folder, bool sort, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(offer);
        ArgumentNullException.ThrowIfNull(version);

        var current = (await settings.LoadAsync(ct).ConfigureAwait(false)).Settings;
        var root = folder ?? DownloadFolders.ForLoras(current);
        return root is null ? null : Target(root, version.BaseModel, offer.Category, sort, current);
    }

    private static string Target(string root, string? baseModel, string? category, bool sort, StudioSettings current) =>
        sort ? LoraFolderRule.TargetDirectory(root, baseModel, category, current.LoraSortByBaseModel, current.LoraSortByCategory) : root;

    /// <summary>The same file is the same download, whoever asks: by Civitai's file id, else by the version.</summary>
    private static string RequestKey(CivitaiModelVersion version, CivitaiModelFile? file) =>
        file is { Id: > 0 } ? $"civitai:file:{file.Id}" : $"civitai:version:{version.Id}";

    /// <summary>The version's primary file, when it has an address to download it from.</summary>
    private static CivitaiModelFile? DownloadableFile(CivitaiModelVersion version) =>
        CivitaiVersionFiles.PickPrimary(version) is { } file && !string.IsNullOrWhiteSpace(file.DownloadUrl ?? version.DownloadUrl) ? file : null;

    private static double Ratio(CivitaiModelImage? image) =>
        image is { Width: > 0, Height: > 0 } ? (double)image.Width.Value / image.Height.Value : 1;

    /// <summary>The small picture Civitai's CDN makes; a video's still frame.</summary>
    private static string? Small(CivitaiModelImage? image) =>
        image is null
            ? null
            : CivitaiImageUrls.WithTransform(image.Url, CivitaiNsfw.IsVideoAsset(image) ? CivitaiImageUrls.VideoPosterTransform : CivitaiImageUrls.ThumbnailTransform);
}
