using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

public enum CheckPhase
{
    /// <summary>At each picture by itself.</summary>
    Looking,

    /// <summary>Each with the others.</summary>
    Comparing,

    /// <summary>The tagger is downloaded, once: <see cref="CheckRun.Done"/> and <see cref="CheckRun.Total"/> are bytes.</summary>
    Fetching,

    /// <summary>The tagger's files are looked at, and it is loaded.</summary>
    Loading,

    /// <summary>The tagger looks at each picture (#141).</summary>
    Reading
}

public enum CheckEnd
{
    /// <summary>It still runs.</summary>
    None,
    Done,
    Stopped,
    Failed
}

/// <summary>A check that runs, or the last one that did.</summary>
/// <param name="Id">Another number for each run.</param>
/// <param name="Folder">The version's.</param>
/// <param name="Done">Pictures, in this phase.</param>
/// <param name="Problem">Why it failed, or why its result could not be saved.</param>
/// <param name="Result">What is known now, whether or not it could be saved. There from <see cref="CheckPhase.Fetching"/> on, while the tagger still works. Null when it failed.</param>
/// <param name="Scores">What the tagger saw in the pictures, as far as it is known. There as soon as <paramref name="Result"/> is.</param>
/// <param name="NotCompared">Why the captions were not compared with the pictures though they should have been, as a sentence.</param>
public sealed record CheckRun(
    int Id, string Folder, CheckPhase Phase, int Done, int Total, CheckEnd End, string? Problem, CheckRecord? Result, WordScores? Scores = null, string? NotCompared = null)
{
    /// <summary>The quick part is over, and the tagger is fetched, loaded or at work, or was when the run ended.</summary>
    public bool IsWithTagger => Phase is CheckPhase.Fetching or CheckPhase.Loading or CheckPhase.Reading;
}

/// <summary>
/// Looks at the pictures of a dataset's version before a training (#139): one run in the whole app, which nobody but the user starts. It never throws: whatever goes
/// wrong is its end. It only measures. What the numbers mean is worked out by whoever shows them (<see cref="CheckRules"/>).
/// </summary>
public interface IDatasetChecks
{
    /// <summary>Null: none since Studio was started.</summary>
    CheckRun? Current { get; }

    /// <summary>After each change of <see cref="Current"/>, on any thread, many times a second.</summary>
    event Action? Changed;

    /// <param name="version">Whose pictures. Its captions must be saved.</param>
    /// <param name="kind">What the LoRA learns, when the user has not said it: for the line in the history.</param>
    /// <param name="withTagger">
    /// Whether the tagger may be used and, when it is not there, downloaded. The user has said so, or it is there. What it saw before counts all the same.
    /// </param>
    /// <returns>False: another one runs.</returns>
    bool Start(DatasetVersion version, LoraKind kind, bool withTagger);

    /// <summary>What the tagger's download would be; 0 when it is there. Asks the disk.</summary>
    long BytesToFetch();

    /// <summary>The user does not want the download now. Holds until Studio ends, or he asks for it.</summary>
    bool IsTaggerDeclined { get; set; }

    /// <summary>What was looked at stays known.</summary>
    void Stop();
}
