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

    public Task<IReadOnlyList<DownloadRequest>> RequestsAsync(
        ModelOffer offer, IReadOnlyCollection<int> versionIds, string? folder, bool sort, string askedBy, CancellationToken ct = default)
    {
        // As the real offers: never a request for a model that is not a LoRA.
        if (!offer.IsLora)
            throw new OfferRefusedException(OfferProblem.NotALora, CivitaiOffers.NotALoraText(offer.Type));

        RequestCalls.Add((offer, versionIds, folder, sort, askedBy));
        IReadOnlyList<DownloadRequest> requests =
        [
            .. offer.Versions.Where(v => versionIds.Contains(v.VersionId)).Select(v => FakeDownloads.Request(
                title: offer.Name, key: $"civitai:file:{v.VersionId}", size: v.SizeBytes, nsfw: offer.IsNsfw,
                folder: Target(offer, v, folder, sort) ?? folder ?? "")),
        ];
        return Task.FromResult(requests);
    }

    public Task<string?> TargetDirectoryAsync(ModelOffer offer, VersionOffer version, string? folder, bool sort, CancellationToken ct = default) =>
        Task.FromResult(Target(offer, version, folder, sort));

    /// <summary>What <see cref="RefreshAsync"/> answers; null: the offer as it was handed in.</summary>
    public OfferAnswer? RefreshAnswer { get; set; }

    public Task<OfferAnswer> RefreshAsync(ModelOffer offer, CancellationToken ct = default) =>
        Task.FromResult(RefreshAnswer ?? new OfferAnswer(offer, OfferProblem.None, null));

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
