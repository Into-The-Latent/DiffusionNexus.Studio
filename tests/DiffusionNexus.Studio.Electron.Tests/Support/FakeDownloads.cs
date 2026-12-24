using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.Waitlist;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>An in-memory queue: the test sets <see cref="Current"/> and raises the events; the calls are recorded.</summary>
internal sealed class FakeDownloads : IDownloads
{
    public DownloadsSnapshot Current { get; set; } = DownloadsSnapshot.Empty;

    public event Action? Changed;

    public event Action? Progressed;

    /// <summary>How many handlers listen to <see cref="Changed"/>.</summary>
    public int ChangedListeners => Changed?.GetInvocationList().Length ?? 0;

    public List<IReadOnlyList<DownloadRequest>> Added { get; } = [];

    public List<(string Call, Guid Id)> Calls { get; } = [];

    public int Starts { get; private set; }

    public void RaiseChanged() => Changed?.Invoke();

    public void RaiseProgressed() => Progressed?.Invoke();

    public Task StartAsync(CancellationToken ct = default)
    {
        Starts++;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<DownloadJob>> AddAsync(IReadOnlyList<DownloadRequest> requests, CancellationToken ct = default)
    {
        Added.Add(requests);
        if (Answer is { } answer) return Task.FromResult(answer(requests));

        IReadOnlyList<DownloadJob> jobs = [.. requests.Select(r => Job(r))];
        Current = Current with { Jobs = [.. Current.Jobs, .. jobs] };
        Changed?.Invoke();
        return Task.FromResult(jobs);
    }

    /// <summary>When set, a "Pause" throws it after it was recorded.</summary>
    public Exception? PauseError { get; set; }

    public void Pause(Guid id)
    {
        Calls.Add(("Pause", id));
        if (PauseError is { } error) throw error;
    }

    /// <summary>When set, an add answers with these jobs, which are listed already.</summary>
    public Func<IReadOnlyList<DownloadRequest>, IReadOnlyList<DownloadJob>>? Answer { get; set; }

    /// <summary>What a "Continue" does beyond being recorded.</summary>
    public Action<Guid>? OnResume { get; set; }

    public void Resume(Guid id)
    {
        Calls.Add(("Resume", id));
        OnResume?.Invoke(id);
    }

    public void PauseAll() => Calls.Add(("PauseAll", Guid.Empty));

    public void ResumeAll() => Calls.Add(("ResumeAll", Guid.Empty));

    public Task RemoveAsync(Guid id, CancellationToken ct = default)
    {
        Calls.Add(("Remove", id));
        return Task.CompletedTask;
    }

    public Task RetryArrivalAsync(Guid id, CancellationToken ct = default)
    {
        Calls.Add(("RetryArrival", id));
        return Task.CompletedTask;
    }

    public Task ClearFinishedAsync(CancellationToken ct = default)
    {
        Calls.Add(("ClearFinished", Guid.Empty));
        return Task.CompletedTask;
    }

    /// <summary>A job of the given state, for <see cref="Current"/>.</summary>
    public static DownloadJob Job(
        DownloadRequest request,
        DownloadState state = DownloadState.Queued,
        long done = 0,
        long? total = null,
        double speed = 0,
        DownloadFailureKind failure = DownloadFailureKind.None,
        string? message = null,
        string? finalPath = null,
        DateTimeOffset? finishedAt = null) =>
        new(Guid.NewGuid(), request, state, done, total ?? request.SizeBytes, speed, failure, message, finalPath,
            new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero), finishedAt);

    /// <summary>A plain request.</summary>
    public static DownloadRequest Request(
        string title = "Plastic Toy World",
        string key = "civitai:file:1",
        long? size = 228 * 1024 * 1024,
        bool nsfw = false,
        string folder = @"X:\Fixture\Loras\Krea 2",
        string? picture = "https://image.civitai.com/x/width=450/1.jpeg",
        DownloadAuth auth = DownloadAuth.Civitai) => new()
        {
            Key = key,
            Title = title,
            Detail = "v2.0 · Krea 2",
            Kind = DownloadKind.Lora,
            Url = "https://civitai.com/api/download/models/1",
            Auth = auth,
            FileName = "toy.safetensors",
            TargetDirectory = folder,
            SizeBytes = size,
            AskedBy = "a link",
            PictureUrl = picture,
            IsNsfw = nsfw,
        };
}

/// <summary>Offers the test sets per link; requests and targets as simple as the real ones.</summary>
internal sealed class FakeCivitaiOffers : ICivitaiOffers
{
    public Dictionary<string, OfferAnswer> Answers { get; } = new(StringComparer.Ordinal);

    /// <summary>When set, a lookup waits for it.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public List<string> Lookups { get; } = [];

    public List<(ModelOffer Offer, IReadOnlyCollection<int> Versions, TargetChoice Target, string AskedBy)> RequestCalls { get; } = [];

    /// <summary>The LoRA folder the settings would name; null for none.</summary>
    public string? Root { get; set; } = @"X:\Fixture\Loras";

    /// <summary>The settings' two subfolder ticks, for <see cref="TargetChoice.AsSet"/>.</summary>
    public (bool ByBaseModel, bool ByCategory) Ticks { get; set; } = (true, true);

    public bool IsModelLink(string text) => CivitaiOffers.IsModelLinkText(text);

    public async Task<OfferAnswer> FindAsync(string link, CancellationToken ct = default)
    {
        Lookups.Add(link);
        if (Gate is { } gate)
            await gate.Task.WaitAsync(ct);

        return Answers.TryGetValue(link.Trim(), out var answer)
            ? answer
            : new OfferAnswer(null, OfferProblem.NotFound, CivitaiOffers.NotFoundText);
    }

    /// <summary>The answers by model id (the LoRA Viewer, #45); a missing id is not found.</summary>
    public Dictionary<int, OfferAnswer> ById { get; } = [];

    /// <summary>The model ids asked for, in order.</summary>
    public List<int> IdLookups { get; } = [];

    /// <summary>The token of each lookup by id, in order.</summary>
    public List<CancellationToken> IdTokens { get; } = [];

    /// <summary>
    /// A gate per lookup by id, by its number (0 for the first lookup, 1 for the second, …): that lookup waits for it, so a
    /// test can let one answer arrive after a later one (review round 1 of #45). The answer is read once the gate opens.
    /// </summary>
    public Dictionary<int, TaskCompletionSource> IdGates { get; } = [];

    /// <summary>
    /// A lookup by id held by <see cref="Gate"/> or its entry in <see cref="IdGates"/> ignores its token on purpose: a test
    /// can let a lookup the page gave up on answer late, and check that the answer is dropped.
    /// </summary>
    public async Task<OfferAnswer> FindAsync(int modelId, CancellationToken ct = default)
    {
        var number = IdLookups.Count;
        IdLookups.Add(modelId);
        IdTokens.Add(ct);
        if (IdGates.TryGetValue(number, out var own))
            await own.Task;

        if (Gate is { } gate)
            await gate.Task;

        return ById.TryGetValue(modelId, out var answer)
            ? answer
            : new OfferAnswer(null, OfferProblem.NotFound, CivitaiOffers.NotFoundText);
    }

    /// <summary>Version ids the library has "now": the requests leave them out (or refuse the one asked for), and a refresh marks them Installed.</summary>
    public HashSet<int> InstalledNow { get; } = [];

    /// <summary>Model files already downloaded "now" (review round 2 of #46): refused by file, as the real offers do.</summary>
    public HashSet<int> RefusedFileIds { get; } = [];

    /// <summary>When set, a request call throws it (an error nobody expected).</summary>
    public Exception? RequestError { get; set; }

    /// <summary>How often the plural form was called (one read of the library each).</summary>
    public int SeveralRequestCalls { get; private set; }

    public Task<OfferRequests> RequestsAsync(
        ModelOffer offer, IReadOnlyCollection<int> versionIds, TargetChoice target, string askedBy, CancellationToken ct = default) =>
        Task.FromResult(Make([new OfferPick(offer, versionIds)], target, askedBy));

    public Task<OfferRequests> RequestsAsync(IReadOnlyList<OfferPick> picks, TargetChoice target, string askedBy, CancellationToken ct = default)
    {
        SeveralRequestCalls++;
        return Task.FromResult(Make(picks, target, askedBy));
    }

    /// <summary>The model folder the settings would name (#46); null for none.</summary>
    public string? ModelRoot { get; set; } = @"X:\Fixture\Models";

    /// <summary>Every pick asked for, with its files and kind (#46), in order.</summary>
    public List<OfferPick> Picks { get; } = [];

    // As the real offers: never a request for a page that is neither a LoRA nor a model, nor for a version the library has.
    private OfferRequests Make(IReadOnlyList<OfferPick> picks, TargetChoice target, string askedBy)
    {
        if (RequestError is { } error)
            throw error;

        if (picks.FirstOrDefault(p => !p.Offer.IsLora && !p.Offer.IsModel) is { } neither)
            throw new OfferRefusedException(OfferProblem.NotALora, CivitaiOffers.NotDownloadedYetText(neither.Offer.Type));

        var asked = picks.Sum(p => p.Offer.IsLora || p.FileIds is null
            ? p.Offer.Versions.Count(v => p.VersionIds.Contains(v.VersionId))
            : p.Offer.Versions.Where(v => p.VersionIds.Contains(v.VersionId)).Sum(v => v.Files.Count(f => p.FileIds.Contains(f.FileId))));
        var requests = new List<DownloadRequest>();
        var installed = new List<InstalledVersion>();
        foreach (var pick in picks)
        {
            Picks.Add(pick);
            var (offer, versionIds) = pick;
            RequestCalls.Add((offer, versionIds, target, askedBy));
            if (!offer.IsLora)
            {
                requests.AddRange(ModelRequests(pick, target, asked, installed));
                continue;
            }

            foreach (var v in offer.Versions.Where(v => versionIds.Contains(v.VersionId)))
            {
                if (InstalledNow.Contains(v.VersionId))
                {
                    var text = CivitaiOffers.AlreadyInstalledText(offer.Name, v.Name);
                    if (asked == 1)
                        throw new OfferRefusedException(OfferProblem.AlreadyInstalled, text);

                    installed.Add(new InstalledVersion(offer.ModelId, v.VersionId, text));
                    continue;
                }

                requests.Add(FakeDownloads.Request(
                    title: offer.Name, key: $"civitai:file:{v.VersionId}", size: v.SizeBytes, nsfw: offer.IsNsfw,
                    folder: Target(offer, v, target) ?? ""));
            }
        }

        return new OfferRequests(requests, installed);
    }

    // A model's pick as the real offers make it: the files chosen, else each version's primary; each file as the chosen kind,
    // else its own proposal (#54), into that kind's subfolder of the model folder or of the folder the choice is below, or
    // exactly into the choice's folder. A file without either refuses the call. A file in RefusedFileIds is refused by file, with the file named when its version has more
    // than one.
    private List<DownloadRequest> ModelRequests(OfferPick pick, TargetChoice target, int asked, List<InstalledVersion> installed)
    {
        var made = new List<DownloadRequest>();
        var chosen = pick.Offer.Versions.Where(v => pick.VersionIds.Contains(v.VersionId))
            .Select(v => (Version: v, Files: pick.FileIds is { } ids ? v.Files.Where(f => ids.Contains(f.FileId)).ToList() : [.. v.Files.Where(f => f.IsPrimary)]))
            .ToList();
        if (chosen.SelectMany(c => c.Files).Any(f => (pick.Kind ?? f.ProposedKind) is null))
            throw new OfferRefusedException(OfferProblem.NotALora, CivitaiOffers.NoKindText);

        foreach (var (v, files) in chosen)
        {
            foreach (var file in files)
            {
                var kind = (pick.Kind ?? file.ProposedKind)!.Value;
                var directory = ModelTarget(ModelRoot, kind, target);
                if (RefusedFileIds.Contains(file.FileId))
                {
                    var text = CivitaiOffers.AlreadyDownloadedText(pick.Offer.Name, v.Name, v.Files.Count > 1 ? file.Name : null);
                    if (asked == 1)
                        throw new OfferRefusedException(OfferProblem.AlreadyInstalled, text);

                    installed.Add(new InstalledVersion(pick.Offer.ModelId, v.VersionId, text) { FileId = file.FileId });
                    continue;
                }

                made.Add(FakeDownloads.Request(title: pick.Offer.Name, key: $"civitai:file:{file.FileId}", size: file.SizeBytes, nsfw: pick.Offer.IsNsfw, folder: directory)
                    with { Kind = kind, FileName = file.Name });
            }
        }

        return made;
    }

    /// <summary>A model's folder by the choice (#71), as <c>ModelKinds.TargetDirectory</c> makes it.</summary>
    public static string ModelTarget(string? modelRoot, DownloadKind kind, TargetChoice target) =>
        target.Rule == TargetRule.Exactly ? target.Folder!
        : (target.Folder ?? modelRoot) is { } root ? Path.Combine(root, DiffusionNexus.Studio.Downloads.Models.ModelKinds.Subfolder(kind))
        : throw new InvalidOperationException("No model folder is set.");

    public Task<string?> TargetDirectoryAsync(ModelOffer offer, VersionOffer version, TargetChoice target, CancellationToken ct = default) =>
        Task.FromResult(Target(offer, version, target));

    /// <summary>What <see cref="RefreshAsync"/> answers; null: the offer as it was handed in.</summary>
    public OfferAnswer? RefreshAnswer { get; set; }

    /// <summary>When set, a refresh waits for it.</summary>
    public TaskCompletionSource? RefreshGate { get; set; }

    /// <summary>How often a refresh was asked for (one read of the library each), single or plural.</summary>
    public int RefreshCalls { get; private set; }

    public async Task<OfferAnswer> RefreshAsync(ModelOffer offer, CancellationToken ct = default) =>
        (await RefreshAsync([offer], ct))[0];

    public async Task<IReadOnlyList<OfferAnswer>> RefreshAsync(IReadOnlyList<ModelOffer> offers, CancellationToken ct = default)
    {
        RefreshCalls++;
        if (RefreshGate is { } gate)
            await gate.Task.WaitAsync(ct);

        return [.. offers.Select(o => RefreshAnswer ?? new OfferAnswer(Judged(o), OfferProblem.None, null))];
    }

    private ModelOffer Judged(ModelOffer offer) =>
        offer with { Versions = [.. offer.Versions.Select(v => InstalledNow.Contains(v.VersionId) ? v with { State = OfferState.Installed } : v)] };

    /// <summary>The offer for a model a search has; the tests that need it use the real offers.</summary>
    public ModelOffer OfferFor(DiffusionNexus.Studio.Civitai.Models.CivitaiModel model, DiffusionNexus.Studio.Core.Library.InstalledLoras installed, int? linkedVersionId = null) =>
        throw new NotSupportedException("The Browse page's tests use the real offers.");

    private string? Target(ModelOffer offer, VersionOffer version, TargetChoice target)
    {
        if ((target.Folder ?? Root) is not { } root)
            return null;

        var (byBaseModel, byCategory) = target.Rule == TargetRule.AsSet ? Ticks : (target.ByBaseModel, target.ByCategory);
        if (byBaseModel)
            root = Path.Combine(root, version.BaseModel ?? "Unknown");

        return byCategory && offer.Category is { Length: > 0 } category ? Path.Combine(root, category) : root;
    }

    /// <summary>A LoRA page with one version of each state, newest first.</summary>
    public static ModelOffer Sample(bool nsfw = false, string type = "LORA", int? linked = 101) => new(
        2833924, "Mihaila Krea", "kestinek", type, "Character", nsfw,
        "https://image.civitai.com/x/width=450/nsfw.jpeg", nsfw ? null : "https://image.civitai.com/x/width=450/safe.jpeg",
        [
            new VersionOffer(106, "V6", "Krea 2", null, OfferState.NoFile, null, ""),
            new VersionOffer(105, "V5", "Krea 2", 100 * 1024 * 1024, OfferState.Paid, null, "v5.safetensors"),
            new VersionOffer(104, "V4", "Krea 2", 100 * 1024 * 1024, OfferState.EarlyAccess, new DateTimeOffset(2126, 1, 1, 0, 0, 0, TimeSpan.Zero), "v4.safetensors"),
            new VersionOffer(103, "V3", "Krea 2", 100 * 1024 * 1024, OfferState.InQueue, null, "v3.safetensors"),
            new VersionOffer(102, "V2", "Krea 2", 100 * 1024 * 1024, OfferState.Installed, null, "v2.safetensors"),
            new VersionOffer(101, "V1", "Flux.1 D", 218 * 1024 * 1024, OfferState.Free, null, "v1.safetensors"),
            new VersionOffer(100, "V0", "Krea 2", 50 * 1024 * 1024, OfferState.Free, null, "v0.safetensors"),
        ],
        linked,
        type is "LORA" or "LoCon" or "DoRA")
    {
        IsModel = type is "Checkpoint" or "VAE",
        ProposedKind = type switch { "Checkpoint" => DownloadKind.Checkpoint, "VAE" => DownloadKind.Vae, _ => null },
    };

    /// <summary>
    /// A checkpoint page (#46): a newest version with three files (the primary fp16 first, fp8, GGUF), an older one with one,
    /// and a paid one. Every version and safetensors file proposes <paramref name="proposed"/>; the GGUF a diffusion model (#54).
    /// </summary>
    public static ModelOffer ModelSample(DownloadKind? proposed = DownloadKind.Checkpoint, string type = "Checkpoint", int id = 500, string name = "ZImage Turbo") => new(
        id, name, "maker", type, null, false,
        "https://image.civitai.com/x/width=450/ck.jpeg", "https://image.civitai.com/x/width=450/ck.jpeg",
        [
            new VersionOffer(5003, "v3", "ZImageTurbo", 9L * 1024 * 1024 * 1024, OfferState.Paid, null, "v3.safetensors")
            {
                Files = [new FileOffer(50031, "v3.safetensors", 9L * 1024 * 1024 * 1024, "", OfferState.Paid, true) { ProposedKind = proposed }],
                ProposedKind = proposed,
            },
            new VersionOffer(5002, "v2", "ZImageTurbo", 12L * 1024 * 1024 * 1024, OfferState.Free, null, "ZImage fp16.safetensors")
            {
                Files =
                [
                    new FileOffer(50021, "ZImage fp16.safetensors", 12L * 1024 * 1024 * 1024, "fp16 · pruned · SafeTensor", OfferState.Free, true) { ProposedKind = proposed },
                    new FileOffer(50022, "ZImage fp8.safetensors", 6L * 1024 * 1024 * 1024, "fp8 · SafeTensor", OfferState.Free, false) { ProposedKind = proposed },
                    new FileOffer(50023, "ZImage-Q4_K_M.gguf", 4L * 1024 * 1024 * 1024, "GGUF", OfferState.Installed, false) { ProposedKind = DownloadKind.DiffusionModel },
                ],
                ProposedKind = proposed,
            },
            new VersionOffer(5001, "v1", "ZImageTurbo", 12L * 1024 * 1024 * 1024, OfferState.Free, null, "ZImage v1.safetensors")
            {
                Files = [new FileOffer(50011, "ZImage v1.safetensors", 12L * 1024 * 1024 * 1024, "", OfferState.Free, true) { ProposedKind = proposed }],
                ProposedKind = proposed,
            },
        ],
        5002,
        false)
    {
        IsModel = true,
        ProposedKind = proposed,
    };
}

/// <summary>Hugging Face answers the test sets per link (#46); requests as simple as the real ones. Asks nobody.</summary>
internal sealed class FakeHuggingFaceOffers : DiffusionNexus.Studio.Downloads.HuggingFace.IHuggingFaceOffers
{
    public Dictionary<string, DiffusionNexus.Studio.Downloads.HuggingFace.HuggingFaceAnswer> Answers { get; } = new(StringComparer.Ordinal);

    /// <summary>The links looked up, in order: typing must never add one.</summary>
    public List<string> Lookups { get; } = [];

    /// <summary>When set, a lookup waits for it.</summary>
    public TaskCompletionSource? Gate { get; set; }

    /// <summary>The model folder the settings would name; null for none.</summary>
    public string? ModelRoot { get; set; } = @"X:\Fixture\Models";

    public List<(DiffusionNexus.Studio.Downloads.HuggingFace.HuggingFaceOffer Offer, DownloadKind Kind, TargetChoice Target, string AskedBy)> RequestCalls { get; } = [];

    public bool IsLink(string text) =>
        DiffusionNexus.Studio.Downloads.HuggingFace.HuggingFaceLink.KindOf(text) != DiffusionNexus.Studio.Downloads.HuggingFace.HuggingFaceLinkKind.None;

    public string KeyOf(DiffusionNexus.Studio.Downloads.HuggingFace.HuggingFaceFile file) => $"hf:{file.Repository.ToLowerInvariant()}@{file.Revision}:{file.Path}";

    public async Task<DiffusionNexus.Studio.Downloads.HuggingFace.HuggingFaceAnswer> FindAsync(string link, CancellationToken ct = default)
    {
        Lookups.Add(link);
        if (Gate is { } gate)
            await gate.Task.WaitAsync(ct);

        return Answers.TryGetValue(link.Trim(), out var answer)
            ? answer
            : new(null, DiffusionNexus.Studio.Downloads.HuggingFace.HuggingFaceProblem.NotFound, DiffusionNexus.Studio.Downloads.HuggingFace.HuggingFaceOffers.NotFoundText);
    }

    public Task<DownloadRequest> RequestAsync(
        DiffusionNexus.Studio.Downloads.HuggingFace.HuggingFaceOffer offer, DownloadKind kind, TargetChoice target, string askedBy, CancellationToken ct = default)
    {
        RequestCalls.Add((offer, kind, target, askedBy));
        var directory = FakeCivitaiOffers.ModelTarget(ModelRoot, kind, target);
        return Task.FromResult(new DownloadRequest
        {
            Key = KeyOf(offer.File),
            Title = offer.File.FileName,
            Detail = $"{offer.File.Repository} · Hugging Face",
            Kind = kind,
            Url = offer.File.ResolveUrl + "?download=true",
            Auth = DownloadAuth.HuggingFace,
            FileName = offer.File.FileName,
            TargetDirectory = directory,
            SizeBytes = offer.SizeBytes,
            Sha256 = offer.Sha256,
            AskedBy = askedBy,
        });
    }
}

/// <summary>
/// An in-memory waitlist (#47): the test sets <see cref="Current"/> and raises <see cref="Changed"/>; the calls are recorded.
/// An add that is answered <see cref="WaitlistAdd.Added"/> puts the entry on the list, a removal takes it off, as the real one.
/// </summary>
internal sealed class FakeWaitlist : IWaitlist
{
    public static readonly DateTimeOffset Now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    public WaitlistSnapshot Current { get; set; } = WaitlistSnapshot.Empty;

    public event Action? Changed;

    public void RaiseChanged() => Changed?.Invoke();

    public event Action? Ticked;

    /// <summary>The one-minute clock's tick, as the real waitlist raises it.</summary>
    public void RaiseTicked() => Ticked?.Invoke();

    /// <summary>How many handlers listen: a component that was disposed must have let go.</summary>
    public int Listeners => Changed?.GetInvocationList().Length ?? 0;

    /// <summary>How many handlers listen to the tick.</summary>
    public int TickListeners => Ticked?.GetInvocationList().Length ?? 0;

    public int Starts { get; private set; }

    public List<(ModelOffer Offer, int VersionId)> Adds { get; } = [];

    /// <summary>What an add answers.</summary>
    public WaitlistAdd AddAnswer { get; set; } = WaitlistAdd.Added;

    public List<int> Removed { get; } = [];

    public int Checks { get; private set; }

    /// <summary>When set, "Check dates" waits for it.</summary>
    public TaskCompletionSource? CheckGate { get; set; }

    public List<int> Downloads { get; } = [];

    public int DownloadAlls { get; private set; }

    /// <summary>When set, a download waits for it.</summary>
    public TaskCompletionSource? DownloadGate { get; set; }

    /// <summary>What a download answers; by default it is queued and leaves the list.</summary>
    public Func<int, WaitlistDownload>? DownloadAnswer { get; set; }

    public Task StartAsync(CancellationToken ct = default)
    {
        Starts++;
        return Task.CompletedTask;
    }

    public Task<WaitlistAdd> AddAsync(ModelOffer offer, int versionId, CancellationToken ct = default)
    {
        Adds.Add((offer, versionId));
        if (AddAnswer == WaitlistAdd.Added)
        {
            var version = offer.Versions.Single(v => v.VersionId == versionId);
            Current = Current with
            {
                Entries =
                [
                    .. Current.Entries,
                    Entry(versionId, offer.Name, version.Name, version.FreeAt, modelId: offer.ModelId, nsfw: offer.IsNsfw,
                        picture: offer.IsNsfw ? offer.PictureUrl : offer.SafePictureUrl),
                ],
            };
            Changed?.Invoke();
        }

        return Task.FromResult(AddAnswer);
    }

    public Task RemoveAsync(int versionId, CancellationToken ct = default)
    {
        Removed.Add(versionId);
        Current = Current with { Entries = [.. Current.Entries.Where(e => e.VersionId != versionId)] };
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public async Task CheckDatesAsync(CancellationToken ct = default)
    {
        Checks++;
        Current = Current with { Checking = true };
        Changed?.Invoke();
        if (CheckGate is { } gate)
            await gate.Task.WaitAsync(ct);

        Current = Current with { Checking = false };
        Changed?.Invoke();
    }

    public async Task<WaitlistDownload> DownloadAsync(int versionId, CancellationToken ct = default)
    {
        Downloads.Add(versionId);
        if (DownloadGate is { } gate)
            await gate.Task.WaitAsync(ct);

        var answer = DownloadAnswer?.Invoke(versionId) ?? new WaitlistDownload(WaitlistDownloadResult.Queued, "It is downloading.", versionId);
        if (answer.Result is WaitlistDownloadResult.Queued or WaitlistDownloadResult.AlreadyInLibrary)
            Current = Current with { Entries = [.. Current.Entries.Where(e => e.VersionId != versionId)] };

        Changed?.Invoke();
        return answer;
    }

    public async Task<IReadOnlyList<WaitlistDownload>> DownloadAllFreeAsync(CancellationToken ct = default)
    {
        DownloadAlls++;
        var results = new List<WaitlistDownload>();
        foreach (var entry in Current.Entries.Where(e => e.IsFree).ToList())
            results.Add(await DownloadAsync(entry.VersionId, ct));

        return results;
    }

    /// <summary>An entry, waiting until <paramref name="freeAt"/> unless another state is given.</summary>
    public static WaitlistEntry Entry(
        int versionId = 104,
        string name = "Mihaila Krea",
        string version = "V4",
        DateTimeOffset? freeAt = null,
        WaitState state = WaitState.Waiting,
        string? note = null,
        long? size = 100 * 1024 * 1024,
        int modelId = 2833924,
        bool nsfw = false,
        string? picture = "https://image.civitai.com/x/width=450/safe.jpeg") =>
        new(modelId, versionId, name, version, "Krea 2", "Character", "v4.safetensors", size, null, picture, nsfw,
            Now.AddDays(-1), freeAt, null, state, note);
}
