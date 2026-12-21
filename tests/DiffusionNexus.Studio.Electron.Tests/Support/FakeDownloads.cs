using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Civitai;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>An in-memory queue: the test sets <see cref="Current"/> and raises the events; the calls are recorded.</summary>
internal sealed class FakeDownloads : IDownloads
{
    public DownloadsSnapshot Current { get; set; } = DownloadsSnapshot.Empty;

    public event Action? Changed;

    public event Action? Progressed;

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
        IReadOnlyList<DownloadJob> jobs = [.. requests.Select(r => Job(r))];
        Current = Current with { Jobs = [.. Current.Jobs, .. jobs] };
        Changed?.Invoke();
        return Task.FromResult(jobs);
    }

    public void Pause(Guid id) => Calls.Add(("Pause", id));

    public void Resume(Guid id) => Calls.Add(("Resume", id));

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

    public List<(ModelOffer Offer, IReadOnlyCollection<int> Versions, string? Folder, bool Sort, string AskedBy)> RequestCalls { get; } = [];

    /// <summary>The LoRA folder the settings would name; null for none.</summary>
    public string? Root { get; set; } = @"X:\Fixture\Loras";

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

    /// <summary>How often the plural form was called (one read of the library each).</summary>
    public int SeveralRequestCalls { get; private set; }

    public Task<OfferRequests> RequestsAsync(
        ModelOffer offer, IReadOnlyCollection<int> versionIds, string? folder, bool sort, string askedBy, CancellationToken ct = default) =>
        Task.FromResult(Make([new OfferPick(offer, versionIds)], folder, sort, askedBy));

    public Task<OfferRequests> RequestsAsync(IReadOnlyList<OfferPick> picks, string? folder, bool sort, string askedBy, CancellationToken ct = default)
    {
        SeveralRequestCalls++;
        return Task.FromResult(Make(picks, folder, sort, askedBy));
    }

    // As the real offers: never a request for a model that is not a LoRA, nor for a version the library has.
    private OfferRequests Make(IReadOnlyList<OfferPick> picks, string? folder, bool sort, string askedBy)
    {
        if (picks.FirstOrDefault(p => !p.Offer.IsLora) is { } notALora)
            throw new OfferRefusedException(OfferProblem.NotALora, CivitaiOffers.NotALoraText(notALora.Offer.Type));

        var asked = picks.Sum(p => p.Offer.Versions.Count(v => p.VersionIds.Contains(v.VersionId)));
        var requests = new List<DownloadRequest>();
        var installed = new List<InstalledVersion>();
        foreach (var (offer, versionIds) in picks)
        {
            RequestCalls.Add((offer, versionIds, folder, sort, askedBy));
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
                    folder: Target(offer, v, folder, sort) ?? folder ?? ""));
            }
        }

        return new OfferRequests(requests, installed);
    }

    public Task<string?> TargetDirectoryAsync(ModelOffer offer, VersionOffer version, string? folder, bool sort, CancellationToken ct = default) =>
        Task.FromResult(Target(offer, version, folder, sort));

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

    private string? Target(ModelOffer offer, VersionOffer version, string? folder, bool sort) =>
        (folder ?? Root) is not { } root ? null
        : sort ? Path.Combine(root, version.BaseModel ?? "Unknown", offer.Category ?? "") .TrimEnd('\\')
        : root;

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
        type is "LORA" or "LoCon" or "DoRA");
}
