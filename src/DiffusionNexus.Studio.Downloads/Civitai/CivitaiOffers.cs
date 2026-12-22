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

    /// <summary>
    /// A library read that failed while the library is open (a locked file, a busy disk; review round 2 of #46): a LoRA is
    /// refused with it, never downloaded on a guess.
    /// </summary>
    public const string LibraryUnreadableText = "Your library could not be read right now. Try again in a moment.";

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

        // A model (#46) is installed by the queue's finished jobs and, when the library can be read right now, by what it
        // holds (review round 1); it never waits for the library and is never refused because of it.
        if (IsModelType(model.Type))
            return new OfferAnswer(Offer(model, linkedVersionId, await HeldNowAsync(ct).ConfigureAwait(false), Queued(), Finished()), OfferProblem.None, null);

        // Never "nothing installed" for a LoRA: that would offer a LoRA the user has as Free.
        var (installed, problem) = await ReadLibraryAsync(ct).ConfigureAwait(false);
        return problem is not null
            ? new OfferAnswer(null, OfferProblem.LibraryNotReady, problem)
            : new OfferAnswer(Offer(model, linkedVersionId, installed, Queued(), Finished()), OfferProblem.None, null);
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
        // the library, 200 reads before it showed for 200 selected models. A model (#46) takes what the library holds when
        // it can be read, and nothing when not; a LoRA is LibraryNotReady then.
        // As for a link: never "nothing installed" for a LoRA, which would offer a LoRA the user has as Free.
        var (installed, problem) = await ReadLibraryAsync(ct).ConfigureAwait(false);
        var notReady = problem is null ? null : new OfferAnswer(null, OfferProblem.LibraryNotReady, problem);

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

    /// <summary>"{name} {version} is already downloaded.": a model's file asked for again (review round 1 of #46); models have no library.</summary>
    public static string AlreadyDownloadedText(string name, string version) => $"{name} {version} is already downloaded.";

    /// <summary>
    /// "{name} {version} · {file name} is already downloaded." when the version has more than one model file, so several
    /// refused files of one version read apart (review round 2 of #46); without a file name the short sentence.
    /// </summary>
    public static string AlreadyDownloadedText(string name, string version, string? fileName) =>
        fileName is null ? AlreadyDownloadedText(name, version) : $"{name} {version} · {fileName} is already downloaded.";

    /// <summary>"The kind is not chosen": the dialog never lets it come to that (#46).</summary>
    public const string NoKindText = "Choose what kind of model this is.";

    /// <summary>
    /// "This is a textual inversion. Studio does not download these yet." with the type's own word (#46; it replaces #43's
    /// "Studio downloads LoRAs for now"): a page that is neither a LoRA nor a model Studio downloads.
    /// </summary>
    public static string NotDownloadedYetText(string type)
    {
        // Only the types whose word reads as one thing (review round 1 of #46: "This is a poses." did not).
        if (type is not ("TextualInversion" or "Hypernetwork" or "AestheticGradient" or "Controlnet" or "Upscaler" or "MotionModule"))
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

    /// <summary>
    /// What the library holds right now, for a model (review round 1 of #46): nothing while it cannot be read. Never a wait
    /// and never a refusal: a model is downloaded whatever the library's state.
    /// </summary>
    private async Task<InstalledLoras> HeldNowAsync(CancellationToken ct) => (await ReadLibraryAsync(ct).ConfigureAwait(false)).Installed;

    /// <summary>
    /// One read of the library. A problem is a sentence: the library's own when it is not open
    /// (<see cref="LibraryNotOpenException"/>, review round 3), <see cref="LibraryUnreadableText"/> for any other failure
    /// (review round 2 of #46: a locked file, a busy disk, a disposed context); then <c>Installed</c> is <see cref="InstalledLoras.None"/>, which is "nothing known"
    /// for a model and never used for a LoRA. Only the caller's cancel goes on as an exception.
    /// </summary>
    private async Task<(InstalledLoras Installed, string? Problem)> ReadLibraryAsync(CancellationToken ct)
    {
        try
        {
            return (await library.GetInstalledAsync(ct).ConfigureAwait(false), null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (LibraryNotOpenException ex)
        {
            // Only "not open" has a sentence of the library's own (review round 3): any other text (a disposed context's) is
            // never shown as one.
            return (InstalledLoras.None, ex.Message);
        }
        catch (Exception)
        {
            return (InstalledLoras.None, LibraryUnreadableText);
        }
    }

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
            .Select(v => isModel ? ModelVersionOffer(model, v, installed, queued, finished) : VersionOffer(v, installed, queued))
            .ToList();

        var linked = linkedVersionId is { } id && versions.Any(v => v.VersionId == id) ? id : versions.FirstOrDefault()?.VersionId;
        var picture = CivitaiNsfw.SelectPreview(model, showNsfw: true);
        var safePicture = CivitaiNsfw.SelectPreview(model, showNsfw: false);

        // The page's proposal is the newest version's own file's (a GGUF checkpoint is a diffusion model): the cards, the one
        // click and the dialog of several use the newest version. Every version and file has its own (#54).
        var proposedVersion = newestFirst.FirstOrDefault(v => ModelFile(model.Type, v) is not null);
        var proposedFile = proposedVersion is null ? null : ModelFile(model.Type, proposedVersion);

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
            ProposedKind = isModel ? ProposalOf(model, proposedVersion, proposedFile) : null,
        };
    }

    /// <summary>
    /// The kind proposed for a model's file (#54): by the page's type, the file's own Civitai type, the file itself and the
    /// base model of the version it belongs to (<see cref="ModelKindGuess.FromCivitai"/>). A page can hold versions of two families, and a version files
    /// of two kinds (a GGUF beside a checkpoint), so each version and each file is judged on its own.
    /// </summary>
    private static DownloadKind? ProposalOf(CivitaiModel model, CivitaiModelVersion? version, CivitaiModelFile? file) =>
        ModelKindGuess.FromCivitai(model.Type, file?.Type, file?.Name, CivitaiLoraMapper.SizeBytes(file), version?.BaseModel);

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
    /// A model's version (#46), judged by its own file (<see cref="ModelFile"/>): installed when the queue holds a finished
    /// download of it or the library holds it (<paramref name="installed"/>: what could be read, review round 1), then as
    /// <see cref="StateOf"/>. Without a model file it is <see cref="OfferState.NoFile"/>. <paramref name="type"/> is the
    /// page's: which files are the model's own depends on it (#54).
    /// </summary>
    internal static OfferState ModelStateOf(
        CivitaiModelType type, CivitaiModelVersion version, InstalledLoras installed, IReadOnlySet<string> queued, IReadOnlySet<string> finished)
    {
        var file = ModelFile(type, version);
        return file is not null && IsDownloaded(type, version, file, installed, finished) ? OfferState.Installed : StateOfFile(version, file, queued);
    }

    /// <summary>
    /// A model's file is there: its download is finished in the queue, or the library holds its version or its bytes (a
    /// checkpoint in a LoRA folder, matched to its page; review round 1 of #46).
    /// </summary>
    private static bool IsDownloaded(
        CivitaiModelType type, CivitaiModelVersion version, CivitaiModelFile file, InstalledLoras installed, IReadOnlySet<string> finished)
    {
        // The library's version id names the version's own file only (review round 2), and only when none of the version's
        // model files is held by its hash (review round 3): then the id is all that is known. When one is, the hashes say
        // which file the library has.
        return finished.Contains(RequestKey(version, file))
            || IsHeldByHash(file, installed)
            || (installed.CivitaiVersionIds.Contains(version.Id)
                && ReferenceEquals(file, ModelFile(type, version))
                && !ModelFiles(type, version).Any(f => IsHeldByHash(f, installed)));
    }

    private static bool IsHeldByHash(CivitaiModelFile file, InstalledLoras installed)
    {
        var sha256 = file.Hashes?.SHA256?.ToLowerInvariant();
        return sha256 is not null && installed.Sha256.Contains(sha256);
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

    private static VersionOffer ModelVersionOffer(
        CivitaiModel model, CivitaiModelVersion version, InstalledLoras installed, HashSet<string> queued, HashSet<string> finished)
    {
        var primary = ModelFile(model.Type, version);
        var state = ModelStateOf(model.Type, version, installed, queued, finished);

        return new VersionOffer(
            version.Id,
            version.Name,
            string.IsNullOrWhiteSpace(version.BaseModel) ? null : version.BaseModel,
            CivitaiLoraMapper.SizeBytes(primary),
            state,
            state == OfferState.EarlyAccess ? version.EarlyAccessDeadline ?? version.PaidAccess?.EndsAt : null,
            primary?.Name ?? string.Empty)
        {
            Files = [.. ModelFiles(model.Type, version).Select(file => new FileOffer(
                file.Id,
                file.Name,
                CivitaiLoraMapper.SizeBytes(file),
                Label(file),
                FileState(model.Type, version, file, installed, queued, finished),
                ReferenceEquals(file, primary))
            {
                ProposedKind = ProposalOf(model, version, file),
            })],
            // #54: the version's own file, judged with the version's own base model, never the newest version's.
            ProposedKind = ProposalOf(model, version, primary),
        };
    }

    /// <summary>A model's file: installed when it is downloaded (<see cref="IsDownloaded"/>), downloading while it is queued, else what the version's access gives it.</summary>
    private static OfferState FileState(
        CivitaiModelType type, CivitaiModelVersion version, CivitaiModelFile file, InstalledLoras installed, HashSet<string> queued, HashSet<string> finished)
    {
        // The version's access holds for every file (review round 2): an early-access or paid version's other files are never
        // free because its own file is installed or queued.
        return IsDownloaded(type, version, file, installed, finished) ? OfferState.Installed
            : queued.Contains(RequestKey(version, file)) ? OfferState.InQueue
            : version.IsPermanentlyPaid() ? OfferState.Paid
            : version.IsEarlyAccessActive() ? OfferState.EarlyAccess
            : OfferState.Free;
    }

    /// <summary>
    /// A model version's files to choose from (#46): every file with an address whose name is a model file, the primary
    /// first, then in Civitai's order. The first is the model's own file (<see cref="ModelFile"/>). A file whose Civitai type
    /// is no model of the four kinds (<see cref="ModelKindGuess.NotAModelFileTypes"/>) is left out on every page, and on a
    /// Checkpoint page a VAE too (#54, review round 1 of #54); case and surrounding blanks ignored.
    /// </summary>
    private static IEnumerable<CivitaiModelFile> ModelFiles(CivitaiModelType type, CivitaiModelVersion version)
    {
        var primary = DownloadableFile(version);
        var files = version.Files
            .Where(f => f is not null && ModelKinds.IsModelFile(f.Name))
            .Where(f => !ModelKindGuess.IsFileType(f.Type, ModelKindGuess.NotAModelFileTypes))
            .Where(f => type != CivitaiModelType.Checkpoint || !ModelKindGuess.IsFileType(f.Type, [ModelKindGuess.VaeFileType]))
            .Where(f => ReferenceEquals(f, primary) || !string.IsNullOrWhiteSpace(f.DownloadUrl))
            .ToList();
        return primary is not null && files.Remove(primary) ? [primary, .. files] : files;
    }

    /// <summary>
    /// A model version's own file (review round 1 of #46): the first of <see cref="ModelFiles"/>, the primary when it is a
    /// model file. A primary that is a ZIP is never downloaded as the model; a version without a model file has none.
    /// </summary>
    private static CivitaiModelFile? ModelFile(CivitaiModelType type, CivitaiModelVersion version) => ModelFiles(type, version).FirstOrDefault();

    /// <summary>
    /// "fp16 · pruned · SafeTensor" from Civitai's file details; missing parts are left out, may be empty. A word Studio does
    /// not know (nf4) is left out too (review round 1 of #46): the enum would read it as its first value.
    /// </summary>
    private static string Label(CivitaiModelFile file)
    {
        var metadata = file.Metadata;
        string?[] parts =
        [
            metadata is { FpIsKnown: true } ? metadata.Fp?.ToString() : null,
            metadata is { SizeIsKnown: true } ? metadata.Size?.ToString() : null,
            metadata is { FormatIsKnown: true } ? metadata.Format?.ToString() : null,
        ];
        return string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    public Task<OfferRequests> RequestsAsync(
        ModelOffer offer, IReadOnlyCollection<int> versionIds, TargetChoice target, string askedBy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(offer);
        ArgumentNullException.ThrowIfNull(versionIds);
        return RequestsAsync([new OfferPick(offer, versionIds)], target, askedBy, ct);
    }

    public async Task<OfferRequests> RequestsAsync(IReadOnlyList<OfferPick> picks, TargetChoice target, string askedBy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(picks);
        ArgumentNullException.ThrowIfNull(target);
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

        // A model's file goes as the kind the user chose, else as its own proposal (#54): each version is judged by its own
        // file and base model, and a GGUF beside a checkpoint is a diffusion model. One file asked for without either
        // refuses the call, before anything is read: a model is never downloaded on a guess.
        var anyLora = picks.Any(p => p.Offer.IsLora);
        foreach (var pick in picks.Where(p => !p.Offer.IsLora))
        {
            if (pick.Kind is { } picked
                    ? !ModelKinds.IsModel(picked)
                    : AskedFiles(pick).Any(f => f.ProposedKind is not { } proposed || !ModelKinds.IsModel(proposed)))
            {
                throw new OfferRefusedException(OfferProblem.NotALora, NoKindText);
            }
        }

        // What is installed is judged with this read, never with the snapshot the caller's offer was made from (review round
        // 2 of #44): a page that came back showed its old cards while a new read still ran, and a LoRA installed meanwhile was
        // queued a second time. One read serves all the picks. A model takes it when it can be read and nothing when not
        // (review round 1 of #46): it is never refused or held back because of the library.
        // Only models: a failed read is "nothing known", so the queue alone says what is downloaded (review round 2).
        var (installed, problem) = await ReadLibraryAsync(ct).ConfigureAwait(false);
        if (problem is not null && anyLora)
            throw new OfferRefusedException(OfferProblem.LibraryNotReady, problem);

        var finished = Finished();
        var current = (await settings.LoadAsync(ct).ConfigureAwait(false)).Settings;
        var loraRoot = anyLora
            ? LoraRoot(target, current) ?? throw new InvalidOperationException("No LoRA folder is set.")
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
                        if (Refuse(offer, version, AlreadyInstalledText(offer.Name, version.Name), asked, alreadyInstalled))
                            continue;
                    }

                    if (file is not null)
                        requests.Add(Request(offer, version, file, LoraTarget(loraRoot!, version.BaseModel, offer.Category, target, current), askedBy)
                            with { Payload = JsonSerializer.Serialize(CivitaiLoraMapper.ToLora(model, version, file)) });
                    continue;
                }

                // A model's files: the ones chosen, else its own file (never a primary ZIP, review round 1). A file that is
                // downloaded (finished in the queue, or held by the library) is refused as "already downloaded".
                var files = pick.FileIds is { } fileIds
                    ? ModelFiles(model.Type, version).Where(f => fileIds.Contains(f.Id)).ToList()
                    : ModelFile(model.Type, version) is { } own ? [own] : [];
                foreach (var file in files)
                {
                    var kind = pick.Kind
                        ?? versionOffer.Files.FirstOrDefault(f => f.FileId == file.Id)?.ProposedKind
                        ?? throw new OfferRefusedException(OfferProblem.NotALora, NoKindText);
                    var directory = ModelKinds.TargetDirectory(current, kind, target) ?? throw new InvalidOperationException("No model folder is set.");

                    if (IsDownloaded(model.Type, version, file, installed, finished))
                    {
                        // Several refused files of one version read apart (review round 2): the file is named when its
                        // version has more than one model file.
                        var named = ModelFiles(model.Type, version).Skip(1).Any() ? file.Name : null;
                        Refuse(offer, version, AlreadyDownloadedText(offer.Name, version.Name, named), asked, alreadyInstalled, file.Id);
                        continue;
                    }

                    var label = Label(file);
                    var request = Request(offer, version, file, directory, askedBy);
                    requests.Add(request with
                    {
                        Kind = kind,
                        Detail = label.Length == 0 ? request.Detail : $"{request.Detail} · {label}",
                    });
                }
            }
        }

        return new OfferRequests(requests, alreadyInstalled);
    }

    /// <summary>
    /// The files a model's pick asks for, as its offer lists them (#54): the chosen ones, else each version's own file (the
    /// first of its files, <see cref="ModelFile"/>).
    /// </summary>
    private static IEnumerable<FileOffer> AskedFiles(OfferPick pick) =>
        pick.Offer.Versions
            .Where(v => pick.VersionIds.Contains(v.VersionId))
            .SelectMany(v => pick.FileIds is { } ids ? v.Files.Where(f => ids.Contains(f.FileId)) : v.Files.Take(1));

    /// <summary>
    /// A version (or a model's file) that is installed: the only one asked for throws with its sentence; of several it is
    /// named and left out (true).
    /// </summary>
    private static bool Refuse(
        ModelOffer offer, CivitaiModelVersion version, string text, int asked, List<InstalledVersion> alreadyInstalled, int? fileId = null)
    {
        if (asked == 1)
            throw new OfferRefusedException(OfferProblem.AlreadyInstalled, text);

        alreadyInstalled.Add(new InstalledVersion(offer.ModelId, version.Id, text) { FileId = fileId });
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

    public async Task<string?> TargetDirectoryAsync(ModelOffer offer, VersionOffer version, TargetChoice target, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(offer);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(target);

        var current = (await settings.LoadAsync(ct).ConfigureAwait(false)).Settings;
        return LoraRoot(target, current) is { } root ? LoraTarget(root, version.BaseModel, offer.Category, target, current) : null;
    }

    /// <summary>The folder a LoRA goes into or below: the choice's own, else the settings'; null when there is none.</summary>
    private static string? LoraRoot(TargetChoice target, StudioSettings current) => target.Folder ?? DownloadFolders.ForLoras(current);

    /// <summary>What a choice means for a LoRA (#71): the settings' two ticks, the folder itself, or the choice's own two ticks.</summary>
    private static string LoraTarget(string root, string? baseModel, string? category, TargetChoice target, StudioSettings current) => target.Rule switch
    {
        TargetRule.AsSet => LoraFolderRule.TargetDirectory(root, baseModel, category, current.LoraSortByBaseModel, current.LoraSortByCategory),
        TargetRule.Below => LoraFolderRule.TargetDirectory(root, baseModel, category, target.ByBaseModel, target.ByCategory),
        _ => root,
    };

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

    /// <summary>
    /// A version's picture by the rule of a download's picture (<see cref="DownloadRequest.PictureUrl"/>): for an NSFW entry
    /// its first picture, else its first safe one, small as the offers make it; null when it has none that may show. The
    /// waitlist fills an entry's missing picture with it after a check (review round 1 of #47).
    /// </summary>
    internal static string? PictureOf(CivitaiModelVersion version, bool isNsfw) =>
        Small(CivitaiNsfw.SelectPreview(new CivitaiModel { ModelVersions = [version] }, showNsfw: isNsfw));

    /// <summary>The small picture Civitai's CDN makes; a video's still frame.</summary>
    private static string? Small(CivitaiModelImage? image) =>
        image is null
            ? null
            : CivitaiImageUrls.WithTransform(image.Url, CivitaiNsfw.IsVideoAsset(image) ? CivitaiImageUrls.VideoPosterTransform : CivitaiImageUrls.ThumbnailTransform);
}
