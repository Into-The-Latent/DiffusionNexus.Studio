using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

public enum CheckPhase
{
    /// <summary>At each picture by itself.</summary>
    Looking,

    /// <summary>Each with the others.</summary>
    Comparing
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
/// <param name="Result">What is known now, whether or not it could be saved. Null while it runs, and when it failed.</param>
public sealed record CheckRun(int Id, string Folder, CheckPhase Phase, int Done, int Total, CheckEnd End, string? Problem, CheckRecord? Result);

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
    /// <returns>False: another one runs.</returns>
    bool Start(DatasetVersion version, LoraKind kind);

    /// <summary>What was looked at stays known.</summary>
    void Stop();
}
