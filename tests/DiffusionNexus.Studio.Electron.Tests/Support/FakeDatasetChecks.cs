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

    /// <summary>Whether each start was one with the tagger.</summary>
    public List<bool> WithTagger { get; } = [];

    /// <summary>What there is to download; 0: the tagger is there.</summary>
    public long Bytes { get; set; }

    public bool IsTaggerDeclined { get; set; }

    public long BytesToFetch() => Bytes;

    public int Stops { get; private set; }

    public bool Start(DatasetVersion version, LoraKind kind, bool withTagger)
    {
        if (_current is { End: CheckEnd.None }) return false;

        Started.Add((version.Folder, kind));
        WithTagger.Add(withTagger);
        Current = new CheckRun((_current?.Id ?? 0) + 1, version.Folder, CheckPhase.Looking, 0, version.Pictures, CheckEnd.None, null, null);
        return true;
    }

    public void Stop() => Stops++;

    /// <summary>The run ends, with this known.</summary>
    public void End(CheckRecord? result, CheckEnd end = CheckEnd.Done, string? problem = null, WordScores? scores = null, string? notCompared = null)
    {
        Keep(result, problem);
        Current = _current! with { End = end, Problem = problem, Result = result, Scores = scores ?? _current.Scores, NotCompared = notCompared };
    }

    /// <summary>The quick part is over, and the tagger works.</summary>
    public void Quick(CheckRecord result, CheckPhase phase = CheckPhase.Reading, WordScores? scores = null, string? problem = null)
    {
        Keep(result, problem);
        Current = _current! with { Phase = phase, Result = result, Scores = scores, Problem = problem };
    }

    // In the file before anybody hears of it, as the real one: the page reads the file again right after, and would find that nothing was ever checked.
    private void Keep(CheckRecord? result, string? problem)
    {
        if (result is not null && problem is null && Directory.Exists(_current!.Folder)) CheckFile.Change(_current.Folder, result.Into);
    }
}
