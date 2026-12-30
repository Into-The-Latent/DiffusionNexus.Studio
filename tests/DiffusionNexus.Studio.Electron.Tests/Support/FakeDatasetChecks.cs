using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>A check that shows the run the test sets.</summary>
internal sealed class FakeDatasetChecks : IDatasetChecks
{
    private CheckRun? _current;

    public CheckRun? Current
    {
        get => _current;
        set
        {
            _current = value;
            Changed?.Invoke();
        }
    }

    public event Action? Changed;

    /// <summary>What was started: the version's folder, and what the LoRA was said to learn.</summary>
    public List<(string Folder, LoraKind Kind)> Started { get; } = [];

    public int Stops { get; private set; }

    public bool Start(DatasetVersion version, LoraKind kind)
    {
        if (_current is { End: CheckEnd.None }) return false;

        Started.Add((version.Folder, kind));
        Current = new CheckRun((_current?.Id ?? 0) + 1, version.Folder, CheckPhase.Looking, 0, version.Pictures, CheckEnd.None, null, null);
        return true;
    }

    public void Stop() => Stops++;

    /// <summary>The run ends, with this known.</summary>
    public void End(CheckRecord? result, CheckEnd end = CheckEnd.Done, string? problem = null) => Current = _current! with { End = end, Problem = problem, Result = result };
}
