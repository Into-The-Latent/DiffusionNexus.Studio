using System.Text.Json;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Downloads.Models;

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

        // A model (#46) has no library entry: what is installed comes from the queue, and it never waits for the library.
        if (IsModelType(model.Type))
            return new OfferAnswer(Offer(model, linkedVersionId, InstalledLoras.None, Queued(), Finished()), OfferProblem.None, null);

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

        return new OfferAnswer(Offer(model, linkedVersionId, installed, Queued(), Finished()), OfferProblem.None, null);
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
        // the library, 200 reads before it showed for 200 selected models. Models (#46) need none.
        InstalledLoras installed = InstalledLoras.None;
        OfferAnswer? notReady = null;
        if (offers.Any(o => !o.IsModel))
        {
            try
            {
                installed = await library.GetInstalledAsync(ct).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                // As for a link: never "nothing installed", which would offer a LoRA the user has as Free.
                notReady = new OfferAnswer(null, OfferProblem.LibraryNotReady, ex.Message);
            }
        }

        var queued = Queued();
        var finished = Finished();
        return
        [
            .. offers.Select(offer =>
                !offer.IsModel && notReady is not null ? notReady
                : new OfferAnswer(
                    offer.Source is { } model ? Offer(model, offer.LinkedVersionId, installed, queued, finished) : offer, OfferProblem.None, null)),
        ];
    }

    /// <summary>"{name} {version} is already in your library.": a version asked for that the library has (review round 2 of #44).</summary>
    public static string AlreadyInstalledText(string name, string version) => $"{name} {version} is already in your library.";

    /// <summary>"The kind is not chosen": the dialog never lets it come to that (#46).</summary>
    public const string NoKindText = "Choose what kind of model this is.";

    /// <summary>
    /// "This is a textual inversion. Studio does not download these yet." with the type's own word (#46; it replaces #43's
    /// "Studio downloads LoRAs for now"): a page that is neither a LoRA nor a model Studio downloads.
    /// </summary>
    public static string NotDownloadedYetText(string type)
    {
        if (type is "Other" or "Unknown" || string.IsNullOrWhiteSpace(type))
            return "Studio does not download this type yet.";

        // "TextualInversion" is "textual inversion"; a word in capitals (VAE) stays as it is.
        var word = type.All(char.IsUpper)
            ? type
            : string.Concat(type.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
        var article = "aeiou".Contains(char.ToLowerInvariant(word[0])) ? "an" : "a";
        return $"This is {article} {word}. Studio does not download these yet.";
    }

    public ModelOffer OfferFor(CivitaiModel model, InstalledLoras installed, int? linkedVersionId = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(installed);
        return Offer(model, linkedVersionId, installed, Queued(), Finished());
    }

    /// <summary>The keys of the jobs that are queued, running or paused; a failed one can be asked for again (that queues it again).</summary>
    private HashSet<string> Queued() =>
        downloads.Current.Jobs
            .Where(j => j.State is DownloadState.Queued or DownloadState.Running or DownloadState.Paused)
            .Select(j => j.Request.Key)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>The keys of the finished jobs: what is installed of a model (#46), which has no library entry.</summary>
    private HashSet<string> Finished() => FinishedKeys(downloads.Current);

    /// <summary>The keys of the finished jobs of a list: what is installed of a model (#46). Browse Civitai judges its cards by it.</summary>
    public static HashSet<string> FinishedKeys(DownloadsSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return snapshot.Jobs.Where(j => j.State == DownloadState.Done).Select(j => j.Request.Key).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Civitai's types Studio downloads as a model (#46): Checkpoint and VAE.</summary>
    public static bool IsModelType(CivitaiModelType type) => type is CivitaiModelType.Checkpoint or CivitaiModelType.VAE;

    private static ModelOffer Offer(CivitaiModel model, int? linkedVersionId, InstalledLoras installed, HashSet<string> queued, HashSet<string> finished)
    {
        var isModel = IsModelType(model.Type);
        var newestFirst = NewestFirst(model).ToList();
        var versions = newestFirst
            .Select(v => isModel ? ModelVersionOffer(v, queued, finished) : VersionOffer(v, installed, queued))
            .ToList();

        var linked = linkedVersionId is { } id && versions.Any(v => v.VersionId == id) ? id : versions.FirstOrDefault()?.VersionId;
        var picture = CivitaiNsfw.SelectPreview(model, showNsfw: true);
        var safePicture = CivitaiNsfw.SelectPreview(model, showNsfw: false);

        // The proposal comes from the type and the newest version's primary file (a GGUF checkpoint is a diffusion model).
        var proposedFile = newestFirst.Select(DownloadableFile).FirstOrDefault(f => f is not null)?.Name;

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
            IsModel = isModel,
            ProposedKind = isModel ? ModelKindGuess.FromCivitai(model.Type, proposedFile) : null,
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
        return IsInstalled(version, installed) ? OfferState.Installed : StateOfFile(version, file, queued);
    }

    /// <summary>
    /// A model's version (#46), judged by its primary file: installed when the queue holds a finished download of it (the
    /// library is never asked), then as <see cref="StateOf"/>.
    /// </summary>
    internal static OfferState ModelStateOf(CivitaiModelVersion version, IReadOnlySet<string> queued, IReadOnlySet<string> finished)
    {
        var file = DownloadableFile(version);
        return file is not null && finished.Contains(RequestKey(version, file)) ? OfferState.Installed : StateOfFile(version, file, queued);
    }

    /// <summary>What is left of the rule once "installed" is ruled out: in the queue, paid, early access, no file, free.</summary>
    private static OfferState StateOfFile(CivitaiModelVersion version, CivitaiModelFile? file, IReadOnlySet<string> queued) =>
        queued.Contains(RequestKey(version, file)) ? OfferState.InQueue
        : version.IsPermanentlyPaid() ? OfferState.Paid
        : version.IsEarlyAccessActive() ? OfferState.EarlyAccess
        : file is null ? OfferState.NoFile
        : OfferState.Free;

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
            file?.Name ?? string.Empty)
        {
            // A LoRA has one file to download: its primary.
            Files = file is null ? [] : [new FileOffer(file.Id, file.Name, CivitaiLoraMapper.SizeBytes(file), Label(file), state, IsPrimary: true)],
        };
    }

    private static VersionOffer ModelVersionOffer(CivitaiModelVersion version, HashSet<string> queued, HashSet<string> finished)
    {
        var primary = DownloadableFile(version);
        var state = ModelStateOf(version, queued, finished);

        return new VersionOffer(
            version.Id,
            version.Name,
            string.IsNullOrWhiteSpace(version.BaseModel) ? null : version.BaseModel,
            CivitaiLoraMapper.SizeBytes(primary),
            state,
            state == OfferState.EarlyAccess ? version.EarlyAccessDeadline ?? version.PaidAccess?.EndsAt : null,
            primary?.Name ?? string.Empty)
        {
            Files = [.. ModelFiles(version).Select(file => new FileOffer(
                file.Id,
                file.Name,
                CivitaiLoraMapper.SizeBytes(file),
                Label(file),
                FileState(version, file, state, queued, finished),
                ReferenceEquals(file, primary)))],
        };
    }

    /// <summary>A model's file: installed when its download is finished in the queue, downloading while it is there, else its version's state.</summary>
    private static OfferState FileState(
        CivitaiModelVersion version, CivitaiModelFile file, OfferState versionState, HashSet<string> queued, HashSet<string> finished)
    {
        var key = RequestKey(version, file);
        return finished.Contains(key) ? OfferState.Installed
            : queued.Contains(key) ? OfferState.InQueue
            : versionState is OfferState.Installed or OfferState.InQueue ? OfferState.Free
            : versionState;
    }

    // The file types a model's file comes in (#46): what ComfyUI loads, never a training ZIP or a config.
    private static readonly string[] ModelFileEndings = [".safetensors", ".sft", ".gguf", ".ckpt", ".pt", ".pth", ".bin"];

    /// <summary>
    /// A model version's files to choose from (#46): every file with an address whose name is a model file, the primary
    /// first, then in Civitai's order.
    /// </summary>
    private static IEnumerable<CivitaiModelFile> ModelFiles(CivitaiModelVersion version)
    {
        var primary = DownloadableFile(version);
        var files = version.Files
            .Where(f => f is not null && ModelFileEndings.Any(e => f.Name.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
            .Where(f => ReferenceEquals(f, primary) || !string.IsNullOrWhiteSpace(f.DownloadUrl))
            .ToList();
        return primary is not null && files.Remove(primary) ? [primary, .. files] : files;
    }

    /// <summary>"fp16 · pruned · SafeTensor" from Civitai's file details; missing parts are left out, may be empty.</summary>
    private static string Label(CivitaiModelFile file)
    {
        string?[] parts = [file.Metadata?.Fp?.ToString(), file.Metadata?.Size?.ToString(), file.Metadata?.Format?.ToString()];
        return string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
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

        // The root guards (review round 1 of #44), here at the one way in, so no page can get around them: a page that is
        // neither a LoRA nor a model Studio downloads (#46) is never downloaded, a model never becomes a LoRA download (a
        // checkpoint into the LoRA folder and the LoRA library), and no LoRA is asked for while what is installed is not
        // known (a LoRA the user has would be downloaded again). A model never waits for the library.
        if (picks.FirstOrDefault(p => !p.Offer.IsLora && !p.Offer.IsModel) is { } neither)
            throw new OfferRefusedException(OfferProblem.NotALora, NotDownloadedYetText(neither.Offer.Type));

        var anyLora = picks.Any(p => p.Offer.IsLora);
        var kinds = new Dictionary<OfferPick, DownloadKind>(ReferenceEqualityComparer.Instance);
        foreach (var pick in picks.Where(p => !p.Offer.IsLora))
        {
            if ((pick.Kind ?? pick.Offer.ProposedKind) is not { } kind || !ModelKinds.IsModel(kind))
                throw new OfferRefusedException(OfferProblem.NotALora, NoKindText);
            kinds[pick] = kind;
        }

        // What is installed is judged with this read, never with the snapshot the caller's offer was made from (review round
        // 2 of #44): a page that came back showed its old cards while a new read still ran, and a LoRA installed meanwhile was
        // queued a second time. One read serves all the picks; models are judged by the queue's finished jobs instead.
        var installed = InstalledLoras.None;
        if (anyLora)
        {
            try
            {
                installed = await library.GetInstalledAsync(ct).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                throw new OfferRefusedException(OfferProblem.LibraryNotReady, ex.Message);
            }
        }

        var finished = Finished();
        var current = (await settings.LoadAsync(ct).ConfigureAwait(false)).Settings;
        var loraRoot = anyLora
            ? folder ?? DownloadFolders.ForLoras(current) ?? throw new InvalidOperationException("No LoRA folder is set.")
            : null;

        // One file asked for in all is refused with its sentence; of several, the installed ones are left out and named.
        var chosen = picks.Select(p => (Pick: p, Versions: p.Offer.Versions.Where(v => p.VersionIds.Contains(v.VersionId)).ToList())).ToList();
        var asked = chosen.Sum(c => c.Pick.Offer.IsLora || c.Pick.FileIds is null
            ? c.Versions.Count
            : c.Versions.Sum(v => v.Files.Count(f => c.Pick.FileIds.Contains(f.FileId))));
        var requests = new List<DownloadRequest>();
        var alreadyInstalled = new List<InstalledVersion>();
        foreach (var (pick, versionOffers) in chosen)
        {
            var offer = pick.Offer;
            var model = offer.Source ?? await civitai.GetModelAsync(offer.ModelId, await keys.GetAsync(ApiKeyKind.Civitai, ct).ConfigureAwait(false), ct).ConfigureAwait(false)
                ?? throw new InvalidOperationException(NotFoundText);

            var modelTarget = offer.IsLora
                ? null
                : ModelKinds.TargetDirectory(current, kinds[pick], folder) ?? throw new InvalidOperationException("No model folder is set.");

            foreach (var versionOffer in versionOffers)
            {
                var version = model.ModelVersions.FirstOrDefault(v => v.Id == versionOffer.VersionId);
                if (version is null)
                    continue;

                if (offer.IsLora)
                {
                    // The file a pick names by its hash (#47: a waitlisted file followed to a new version), else the primary.
                    var file = LoraFile(version, pick.Sha256);
                    if (IsInstalled(version, installed) || IsInstalledFile(file, installed))
                    {
                        if (Refuse(offer, version, asked, alreadyInstalled))
                            continue;
                    }

                    if (file is not null)
                        requests.Add(Request(offer, version, file, Target(loraRoot!, version.BaseModel, offer.Category, sort, current), askedBy)
                            with { Payload = JsonSerializer.Serialize(CivitaiLoraMapper.ToLora(model, version, file)) });
                    continue;
                }

                // A model's files: the ones chosen, else the primary. A file whose download is finished counts as installed.
                var files = pick.FileIds is { } fileIds
                    ? ModelFiles(version).Where(f => fileIds.Contains(f.Id)).ToList()
                    : DownloadableFile(version) is { } primary ? [primary] : [];
                foreach (var file in files)
                {
                    if (finished.Contains(RequestKey(version, file)) && Refuse(offer, version, asked, alreadyInstalled))
                        continue;

                    var label = Label(file);
                    var request = Request(offer, version, file, modelTarget!, askedBy);
                    requests.Add(request with
                    {
                        Kind = kinds[pick],
                        Detail = label.Length == 0 ? request.Detail : $"{request.Detail} · {label}",
                    });
                }
            }
        }

        return new OfferRequests(requests, alreadyInstalled);
    }

    /// <summary>
    /// A version (or a model's file) that is installed: the only one asked for throws with its sentence; of several it is
    /// named and left out (true).
    /// </summary>
    private static bool Refuse(ModelOffer offer, CivitaiModelVersion version, int asked, List<InstalledVersion> alreadyInstalled)
    {
        var text = AlreadyInstalledText(offer.Name, version.Name);
        if (asked == 1)
            throw new OfferRefusedException(OfferProblem.AlreadyInstalled, text);

        alreadyInstalled.Add(new InstalledVersion(offer.ModelId, version.Id, text));
        return true;
    }

    /// <summary>A LoRA's request without its payload, or a model's before its kind and label are set.</summary>
    private static DownloadRequest Request(ModelOffer offer, CivitaiModelVersion version, CivitaiModelFile file, string target, string askedBy) =>
        new()
        {
            Key = RequestKey(version, file),
            Title = offer.Name,
            Detail = string.IsNullOrWhiteSpace(version.BaseModel) ? version.Name : $"{version.Name} · {version.BaseModel}",
            Kind = DownloadKind.Lora,
            Url = file.DownloadUrl ?? version.DownloadUrl!,
            Auth = DownloadAuth.Civitai,
            FileName = file.Name,
            TargetDirectory = target,
            SizeBytes = CivitaiLoraMapper.SizeBytes(file),
            Sha256 = string.IsNullOrWhiteSpace(file.Hashes?.SHA256) ? null : file.Hashes!.SHA256,
            CollisionSuffix = version.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            AskedBy = askedBy,
            // The panel shows the job's picture only where the mode allows: an NSFW job's in NSFW mode, else a safe one.
            PictureUrl = offer.IsNsfw ? offer.PictureUrl : offer.SafePictureUrl,
            IsNsfw = offer.IsNsfw,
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

    /// <summary>
    /// A LoRA's file to download: <see cref="CivitaiVersionFiles.PickBySha256OrPrimary"/>, the one whose SHA-256 is
    /// <paramref name="sha256"/> when the version has it with an address of its own (#617 of the old app: a republished file
    /// need not be the primary one), else the primary (<see cref="DownloadableFile"/>). A file without its own address is
    /// never taken by its hash: the version's address downloads the primary's bytes.
    /// </summary>
    private static CivitaiModelFile? LoraFile(CivitaiModelVersion version, string? sha256) =>
        CivitaiVersionFiles.FindBySha256(version, sha256) is { } byHash && !string.IsNullOrWhiteSpace(byHash.DownloadUrl)
            ? byHash
            : DownloadableFile(version);

    /// <summary>The library has this file, by its SHA-256 (a file picked by its hash need not be the primary).</summary>
    private static bool IsInstalledFile(CivitaiModelFile? file, InstalledLoras installed) =>
        file?.Hashes?.SHA256 is { Length: > 0 } sha256 && installed.Sha256.Contains(sha256.ToLowerInvariant());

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
