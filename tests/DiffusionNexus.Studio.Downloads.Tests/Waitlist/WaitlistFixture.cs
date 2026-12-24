using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using DiffusionNexus.Studio.Downloads.Waitlist;
using Moq;

namespace DiffusionNexus.Studio.Downloads.Tests.Waitlist;

/// <summary>A clock the test moves, with timers that fire when it is moved past them.</summary>
internal sealed class ManualClock(DateTimeOffset now) : TimeProvider
{
    private readonly object _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate) return _now;
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        lock (_gate) _timers.Add(timer);
        return timer;
    }

    /// <summary>How many timers are running.</summary>
    public int Timers
    {
        get { lock (_gate) return _timers.Count(t => t.Due is not null); }
    }

    /// <summary>Moves the clock; each timer that came due fires once, on this thread.</summary>
    public void Advance(TimeSpan by)
    {
        List<ManualTimer> due;
        lock (_gate)
        {
            _now += by;
            due = [.. _timers.Where(t => t.Due is { } d && d <= _now)];
        }

        foreach (var timer in due)
            timer.Fire();
    }

    internal sealed class ManualTimer(ManualClock clock, TimerCallback callback, object? state) : ITimer
    {
        private TimeSpan _period;

        public DateTimeOffset? Due { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            _period = period;
            Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock.GetUtcNow() + dueTime;
            return true;
        }

        public void Fire()
        {
            Due = _period == Timeout.InfiniteTimeSpan || _period == TimeSpan.Zero ? null : clock.GetUtcNow() + _period;
            callback(state);
        }

        public void Dispose() => Due = null;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// The waitlist on a fake Civitai client, the real offers (on a fake library, queue and settings) and temp files. Nothing
/// here calls Civitai, and the old app's list is one the fixture writes itself.
/// </summary>
internal sealed class WaitlistFixture : IDisposable
{
    /// <summary>
    /// Today, 10:00 UTC: the offers judge early access by the real clock, so a version added "in early access" must be so
    /// by the real clock too. Added versions therefore end at least a day after it; the test clock moves past them.
    /// </summary>
    public static readonly DateTimeOffset Now = new(DateTime.UtcNow.Date.AddHours(10), TimeSpan.Zero);

    public const string Root = @"X:\Fixture\Loras";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"dn-studio-waitlist-{Guid.NewGuid():N}");
    private readonly List<CivitaiWaitlist> _lists = [];

    public WaitlistFixture()
    {
        Directory.CreateDirectory(_folder);
        Downloads.SetupGet(d => d.Current).Returns(DownloadsSnapshot.Empty);
        Downloads.Setup(d => d.AddAsync(It.IsAny<IReadOnlyList<DownloadRequest>>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<DownloadRequest>, CancellationToken>((requests, _) => { lock (Added) Added.Add(requests); })
            .ReturnsAsync((IReadOnlyList<DownloadRequest> requests, CancellationToken _) => [.. requests.Select(Job)]);
        Library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => Installed);
    }

    public ManualClock Clock { get; } = new(Now);

    public Mock<ICivitaiClient> Civitai { get; } = new();

    public Mock<ICivitaiApiCache> Cache { get; } = new();

    public Mock<ILoraLibrary> Library { get; } = new();

    public Mock<IDownloads> Downloads { get; } = new();

    public FakeKeys Keys { get; } = new();

    public DiffusionNexus.Studio.Tests.Support.TestLog Log { get; } = new();

    public InstalledLoras Installed { get; set; } = InstalledLoras.None;

    public StudioSettings Settings { get; set; } = new(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [new(Root, true)] });

    /// <summary>Every list of requests added to the queue, in order.</summary>
    public List<IReadOnlyList<DownloadRequest>> Added { get; } = [];

    /// <summary>Called right before each save of the list; an exception from it fails that save.</summary>
    public Action<string>? BeforeSave { get; set; }

    /// <summary>When set, where the old list is cannot be found out.</summary>
    public Exception? OldFileFailure { get; set; }

    public string File => Path.Combine(_folder, "waitlist.json");

    /// <summary>The old app's list, beside its database as the old app keeps it.</summary>
    public string OldFile => Path.Combine(_folder, "old", "civitai-waitlist.json");

    public CivitaiOffers Offers()
    {
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => new SettingsLoad(Settings, false));
        return new CivitaiOffers(Civitai.Object, Library.Object, Downloads.Object, settings.Object, Keys);
    }

    public CivitaiWaitlist Create()
    {
        var list = new CivitaiWaitlist(
            Civitai.Object,
            Cache.Object,
            Offers(),
            Downloads.Object,
            Keys,
            new WaitlistOptions(File)
            {
                Clock = Clock,
                OldAppFile = _ => OldFileFailure is { } failure ? throw failure : Task.FromResult<string?>(OldFile),
                BeforeSave = path => BeforeSave?.Invoke(path),
            },
            Log.For<CivitaiWaitlist>());
        _lists.Add(list);
        return list;
    }

    public async Task<CivitaiWaitlist> StartedAsync()
    {
        var list = Create();
        await list.StartAsync();
        return list;
    }

    public void Dispose()
    {
        foreach (var list in _lists)
            list.Dispose();

        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // ---- Civitai's answers ----

    /// <summary>A version as Civitai answers it; with a deadline (or <paramref name="permanent"/>) it is paid access.</summary>
    public static CivitaiModelVersion Version(
        int id, DateTimeOffset? deadline, bool? permanent = null, string? sha = null, string? fileName = null, int modelId = 77) => new()
        {
            Id = id,
            ModelId = modelId,
            Name = $"v{id}",
            BaseModel = "Krea 2",
            PublishedAt = Now.AddDays(-id % 50),
            DownloadUrl = $"https://civitai.example/api/download/models/{id}",
            EarlyAccessDeadline = deadline,
            PaidAccess = permanent is null && deadline is null ? null : new CivitaiPaidAccess { Permanent = permanent, EndsAt = deadline },
            Files =
            [
                new CivitaiModelFile
                {
                    Id = id * 10,
                    Name = fileName ?? $"f{id}.safetensors",
                    Primary = true,
                    SizeKB = 1024,
                    DownloadUrl = $"https://civitai.example/api/download/models/{id}?fileId={id * 10}",
                    Hashes = sha is null ? null : new CivitaiFileHashes { SHA256 = sha },
                },
            ],
            Images = [new CivitaiModelImage { Id = id, Url = $"https://image.civitai.com/x/{id}.jpeg", NsfwLevel = 1, Type = "image" }],
        };

    /// <summary>A free version: no early-access signal at all.</summary>
    public static CivitaiModelVersion Free(int id, string? sha = null, string? fileName = null, int modelId = 77) =>
        Version(id, deadline: null, sha: sha, fileName: fileName, modelId: modelId);

    public static CivitaiModel Model(int id, string name, params CivitaiModelVersion[] versions) => new()
    {
        Id = id,
        Name = name,
        Type = CivitaiModelType.LORA,
        Tags = ["style"],
        ModelVersions = versions,
    };

    /// <summary>What <c>model-versions/{id}</c> answers from now on.</summary>
    public void VersionIs(int id, CivitaiModelVersion? version) =>
        Civitai.Setup(c => c.GetModelVersionAsync(id, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(version);

    /// <summary>What <c>models/{id}</c> answers from now on.</summary>
    public void ModelIs(CivitaiModel model) =>
        Civitai.Setup(c => c.GetModelAsync(model.Id, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(model);

    /// <summary>What the hash lookup answers from now on.</summary>
    public void HashFinds(string sha, CivitaiModelVersion? version) =>
        Civitai.Setup(c => c.GetModelVersionByHashAsync(sha, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(version);

    /// <summary>Puts a version on the list as Browse would: from the offer made of the model (no call to Civitai).</summary>
    public async Task<WaitlistAdd> AddAsync(CivitaiWaitlist list, CivitaiModel model, int versionId, bool nsfw = false)
    {
        var offer = Offers().OfferFor(model with { Nsfw = nsfw }, InstalledLoras.None);
        return await list.AddAsync(offer, versionId);
    }

    /// <summary>Puts an early-access version on the list (model 77, "Test LoRA"), free in <paramref name="days"/> days.</summary>
    public Task<WaitlistAdd> AddEarlyAccessAsync(CivitaiWaitlist list, int versionId, double days = 2, string? sha = null, int modelId = 77) =>
        AddAsync(list, Model(modelId, "Test LoRA", Version(versionId, Now.AddDays(days), sha: sha, modelId: modelId)), versionId);

    private static DownloadJob Job(DownloadRequest request) =>
        new(Guid.NewGuid(), request, DownloadState.Queued, 0, request.SizeBytes, 0, DownloadFailureKind.None, null, null, Now, null);
}
