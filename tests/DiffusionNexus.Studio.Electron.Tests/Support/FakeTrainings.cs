using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Services.Training;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>The door to AI-Toolkit, for whoever only looks (#151).</summary>
internal sealed class FakeTrainings : ITrainings
{
    /// <summary>What AI-Toolkit has, by id. One that is not in here is not there any more.</summary>
    public Dictionary<string, ToolkitJob> Jobs { get; } = [];

    /// <summary>AI-Toolkit does not answer.</summary>
    public bool IsSilent { get; set; }

    /// <summary>The ids of each look.</summary>
    public List<string[]> Looks { get; } = [];

    /// <summary>Before each answer.</summary>
    public Func<Task>? Before { get; set; }

    public event Action<string, StartedTraining>? Started;

    public string? WhyNotNow => null;

    public void Start(string versionFolder, StartedTraining training) => Started?.Invoke(versionFolder, training);

    public void Job(string id, ToolkitStatus status, int step = 0) => Jobs[id] = FakeAiToolkit.Job(id, "secret " + id, status, step: step, config: FakeAiToolkit.Config(steps: 3000));

    public async Task<TrainingLook> LookAsync(IReadOnlyList<StartedTraining> trainings, CancellationToken ct = default)
    {
        Looks.Add([.. trainings.Select(t => t.Id)]);
        if (Before is { } before) await before();
        return IsSilent
            ? new TrainingLook(new Dictionary<string, ToolkitJob?>(), "AI-Toolkit is not running.")
            : new TrainingLook(trainings.ToDictionary(t => t.Id, t => Jobs.GetValueOrDefault(t.Id)), null);
    }

    public Task<TrainingOffer> OfferAsync(CancellationToken ct = default) => throw new NotSupportedException();

    public Task<TrainingOutcome> StartAsync(TrainingOrder order, IProgress<FileProgress>? progress, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<string?> StopAsync(string id, CancellationToken ct = default) => throw new NotSupportedException();
}

/// <summary>What the footer and the pages see of the trainings, set by a test.</summary>
internal sealed class FakeTrainingWatch : ITrainingWatch
{
    public WatchState Current { get; private set; } = WatchState.Empty;

    /// <summary>What was asked of it: "tell id status", "seen folder", "again".</summary>
    public List<string> Calls { get; } = [];

    public Func<string, (Dataset, DatasetVersion)?> Finds { get; set; } = _ => null;

    public event Action? Changed;

    public int Listeners => Changed?.GetInvocationList().Length ?? 0;

    public void Set(WatchState state)
    {
        Current = state;
        Changed?.Invoke();
    }

    public void Tell(string versionFolder, StartedTraining training, ToolkitJob? job) => Calls.Add($"tell {training.Id} {job?.Status.ToString() ?? "gone"}");

    public void LookAgain() => Calls.Add("again");

    public void Seen(string versionFolder)
    {
        Calls.Add("seen " + versionFolder);
        Set(Current with { Ended = [.. Current.Ended.Where(e => e.VersionFolder != versionFolder)] });
    }

    public (Dataset Dataset, DatasetVersion Version)? Find(string versionFolder) => Finds(versionFolder);
}
