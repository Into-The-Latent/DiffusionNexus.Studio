using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>A tagger without a model (#82): it says of each picture what the test wants, when the test wants it.</summary>
internal sealed class FakePictureTagger : IPictureTagger
{
    private readonly Lock _gate = new();
    private readonly List<string> _asked = [];

    /// <summary>What it says; null: "general" with one tag.</summary>
    public Func<string, PictureTags>? Say { get; set; }

    /// <summary>When set, each picture waits for one release of it before it is answered.</summary>
    public SemaphoreSlim? Hold { get; set; }

    public Exception? LoadError { get; set; }

    /// <summary>The files and the threads of each load.</summary>
    public List<(string Model, string Words, int Threads)> Loads { get; } = [];

    public int Unloads { get; private set; }

    /// <summary>The paths, in the order they were asked for.</summary>
    public string[] Asked
    {
        get { lock (_gate) return [.. _asked]; }
    }

    public Task LoadAsync(string modelFile, string wordsFile, int threads, CancellationToken ct)
    {
        Loads.Add((modelFile, wordsFile, threads));
        return LoadError is { } error ? Task.FromException(error) : Task.CompletedTask;
    }

    public async Task<PictureTags> TagAsync(string path, CancellationToken ct)
    {
        lock (_gate) _asked.Add(path);
        if (Hold is { } hold) await hold.WaitAsync(ct);
        return Say?.Invoke(path) ?? new PictureTags("general", 0.9, [new GalleryTag("outdoor", 0.8)]);
    }

    public Task UnloadAsync()
    {
        Unloads++;
        return Task.CompletedTask;
    }
}

/// <summary>The tagger's files: there, or not.</summary>
internal sealed class FakeTaggerFiles : ITaggerFiles
{
    public long Bytes { get; set; }

    public int Calls { get; private set; }

    public Exception? Error { get; set; }

    /// <summary>When set, the files are fetched until it ends; the progress says 100 of 380 meanwhile.</summary>
    public Task? Gate { get; set; }

    public long BytesToFetch() => Bytes;

    public async Task<TaggerPaths> GetAsync(Action<long, long> progress, CancellationToken ct)
    {
        Calls++;
        if (Gate is { } gate)
        {
            progress(100, 380);
            await gate.WaitAsync(ct);
        }

        return Error is { } error ? throw error : new TaggerPaths(@"X:\Fixture\models\tagger.onnx", @"X:\Fixture\models\tags.csv");
    }
}

/// <summary>A run of "Check my pictures" the test drives.</summary>
internal sealed class FakePictureChecks : IPictureChecks
{
    private PictureCheckProgress _current = new(PictureCheckPhase.Idle);

    /// <summary>Runs after somebody read <see cref="Current"/>, before he has the answer: what happens in between, on the reader's thread.</summary>
    public Action? OnRead { get; set; }

    public PictureCheckProgress Current
    {
        get
        {
            var current = Volatile.Read(ref _current);
            OnRead?.Invoke();
            return current;
        }
        set
        {
            Volatile.Write(ref _current, value);
            Changed?.Invoke();
        }
    }

    public event Action? Changed;

    public int Listeners => Changed?.GetInvocationList().Length ?? 0;

    public PictureCheckPlan Plan { get; set; } = new(0, 0, 0);

    public Exception? PlanError { get; set; }

    /// <summary>When set, the plan waits for it.</summary>
    public Task? PlanGate { get; set; }

    /// <summary>Whether each start was one over all pictures.</summary>
    public List<bool> Starts { get; } = [];

    public int Stops { get; private set; }

    public async Task<PictureCheckPlan> PlanAsync(CancellationToken ct = default)
    {
        if (PlanGate is { } gate) await gate.WaitAsync(ct);
        return PlanError is { } error ? throw error : Plan;
    }

    public void Start(bool allAgain)
    {
        Starts.Add(allAgain);
        Current = new PictureCheckProgress(PictureCheckPhase.Preparing);
    }

    public void Stop() => Stops++;

    public void Forget() => Current = new PictureCheckProgress(PictureCheckPhase.Idle);
}

/// <summary>The look for still pictures (#101), which looks at nothing: it ends when the test says so.</summary>
internal sealed class FakeStillLook : IStillLook
{
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    /// <summary>What a look does before it ends; null: nothing, and it ends at once.</summary>
    public Func<Task>? Look { get; set; }

    public Task LookAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref _calls);
        return (Look?.Invoke() ?? Task.CompletedTask).WaitAsync(ct);
    }
}

/// <summary>A list of files that is what the test says.</summary>
internal sealed class FakeGalleryList(params GalleryFile[] files) : IGalleryList
{
    public GalleryListState Current { get; set; } = StateOf(files);

    public GalleryListState? AfterRefresh { get; set; }

    public bool IsReading => false;

    public event Action? Changed;

    /// <summary>The handlers subscribed now.</summary>
    public int Listeners => Changed?.GetInvocationList().Length ?? 0;

    public void RaiseChanged() => Changed?.Invoke();

    public static GalleryListState StateOf(params GalleryFile[] files) =>
        new(GalleryStatus.Ready, files, files.Count(f => !f.Media.IsVideo), files.Count(f => f.Media.IsVideo), [], 0, null);

    public Task<GalleryListState> RefreshAsync(CancellationToken ct = default)
    {
        Current = AfterRefresh ?? Current;
        Changed?.Invoke();
        return Task.FromResult(Current);
    }

    public Task SetFavoritesAsync(IReadOnlyCollection<string> paths, bool favorite, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<IReadOnlyList<string>> DeleteAsync(IReadOnlyList<string> paths, IProgress<int>? done = null, Action<string, bool>? toBin = null, CancellationToken ct = default) =>
        throw new NotSupportedException();
}
