using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Running;

namespace DiffusionNexus.Studio.Engine;

public enum EngineStage
{
    /// <summary>Studio has just started and has not looked yet.</summary>
    NotLooked,
    None,
    Installing,

    /// <summary>An installation ended before its end: by the user, by a failure, or because Studio was closed.</summary>
    Stopped,
    Ready,

    /// <summary>There is one, and its folder cannot be found: a drive that is off. Not the same as none.</summary>
    FolderGone
}

/// <summary>The engine as every page shows it (#117). Never changed, always replaced.</summary>
/// <param name="Card">Null: Studio has not looked yet.</param>
/// <param name="Install">While it is being installed, and after an installation that stopped: how far it is.</param>
/// <param name="Problem">In a sentence: why the installation stopped, or why the engine did not start.</param>
/// <param name="Folder">Where it is, or is being installed. Null: nowhere.</param>
public sealed record EngineState(
    EngineStage Stage, EnginePower Power, CardVerdict? Card, InstallState? Install, EngineInstalled? Installed, string? Problem, string? Folder)
{
    /// <summary>Its folder is being deleted, whichever page asked for it.</summary>
    public bool IsRemoving { get; init; }

    /// <summary>In a sentence: why the last removal did not work, or what Windows kept. Until something else begins.</summary>
    public string? RemovalProblem { get; init; }

    /// <summary>Another model is being tried out for the engine, or the last change has ended; null: neither. The engine stays <see cref="EngineStage.Ready"/> meanwhile.</summary>
    public ModelChange? ModelChange { get; init; }

    public bool IsChangingModel => ModelChange is { IsOver: false };
}

/// <summary>How far a change of the engine's model is (#144).</summary>
/// <param name="Name">Of the new one.</param>
/// <param name="IsFetching">Its files are being downloaded. Else it is being tried out, or it is over.</param>
public sealed record ModelChange(string Name, bool IsFetching, long BytesDone, long BytesOfAll)
{
    public bool IsStopping { get; init; }

    public bool IsOver { get; init; }

    /// <summary>In a sentence: why the engine has kept the model it had. Null when it is over: the new one is the engine's.</summary>
    public string? Problem { get; init; }

    /// <summary>What the new one has written about the test picture. Only a person can tell whether it has really seen it.</summary>
    public string? Caption { get; init; }
}

/// <summary>How far an installation is.</summary>
/// <param name="Step">The one under way, from 1 to <see cref="Steps"/>.</param>
/// <param name="Took">What each step took; null: it is not done, or it was done before Studio was started.</param>
/// <param name="BytesDone">Of the caption model, in step 6.</param>
public sealed record InstallState(int Step, IReadOnlyList<TimeSpan?> Took, DateTimeOffset StepSince, long BytesDone, long BytesOfAll, bool IsStopping)
{
    public const int Steps = 7;

    /// <summary>Another installation is under way, of this name, and this one has not begun (#190).</summary>
    public string? WaitsFor { get; init; }

    /// <summary>In step 7: other programs hold the memory the caption model needs, so the test caption can take minutes.</summary>
    public bool CardIsFull { get; init; }
}

/// <summary>The engine that is there.</summary>
/// <param name="Bytes">Its folder, measured when it was installed.</param>
/// <param name="ComfyVersion">Null: ComfyUI does not say.</param>
/// <param name="ModelIsThere">Whether both of its files were there when Studio looked last.</param>
public sealed record EngineInstalled(string Folder, long Bytes, string? ComfyVersion, ModelFiles Model, string ModelName, bool ModelIsThere)
{
    /// <summary>The user has chosen its files: Studio neither fetches nor deletes them.</summary>
    public bool IsOwnModel { get; init; }
}

/// <summary>The model Studio brings along for this PC's card.</summary>
/// <param name="BytesToFetch">0: it is there.</param>
/// <param name="IsAt">The folder it is in already; null: it has to be fetched.</param>
/// <param name="Problem">Why it cannot be had, in a sentence.</param>
public sealed record ModelOffer(string Name, long BytesToFetch, string? IsAt, string? Problem)
{
    /// <summary>The engine writes with it already.</summary>
    public bool IsInUse { get; init; }
}

/// <summary>What Studio has fetched and does not use any more.</summary>
/// <param name="Name">Of each model, when there are several.</param>
public sealed record UnusedModel(string Name, long Bytes);

/// <summary>What setting the engine up would mean on this PC. Asking changes nothing.</summary>
/// <param name="Folder">Where it would go: the chosen folder, or a new one inside it when that holds something.</param>
/// <param name="FreeBytes">On that drive; null: Windows does not say.</param>
/// <param name="ModelBytes">What would be downloaded of the caption model; 0: it is there.</param>
/// <param name="ModelIsAt">The folder it is in already; null: nowhere.</param>
/// <param name="Problem">Why it cannot be installed, in a sentence; null: it can.</param>
public sealed record EngineOffer(
    CardVerdict Card, string Folder, long? FreeBytes, long EngineBytes, string ModelName, long ModelBytes, string? ModelIsAt, bool NeedsGit,
    bool NeedsVcRuntime, string? Problem);

/// <summary>What would be deleted with the engine.</summary>
/// <param name="OtherFiles">Files in its folder that are not from Studio: the user put them there.</param>
public sealed record EngineContents(string Folder, IReadOnlyList<(string Part, long Bytes)> Parts, int OtherFiles, long OtherBytes);
