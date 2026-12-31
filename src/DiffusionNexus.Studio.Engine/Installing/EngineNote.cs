using System.Text.Json;
using System.Text.Json.Serialization;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Engine.Catalog;

namespace DiffusionNexus.Studio.Engine.Installing;

internal enum NoteEnd
{
    Running,
    Stopped,
    Failed,
    Done
}

/// <summary>
/// What Studio knows of its engine, in the engine's own folder: what is installed, and the step under way. A folder without it is not Studio's and is never
/// deleted.
/// </summary>
internal sealed record EngineNote
{
    public const string FileName = "studio-engine.json";

    private const string Mine = "DiffusionNexus.Studio";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Another program's file of the same name has none, or another.</summary>
    public string? App { get; init; }

    /// <summary>The step under way, or the one it ended in. 1 to 7.</summary>
    public int Step { get; init; } = 1;

    public NoteEnd End { get; init; }

    /// <summary>Why it ended, in a sentence.</summary>
    public string? Reason { get; init; }

    /// <summary>ComfyUI's folder is complete. Before that it must not be built on: an interrupted clone looks like a finished one.</summary>
    public bool HasComfy { get; init; }

    /// <summary>In a row.</summary>
    public int FailedTests { get; init; }

    /// <summary>What it was installed from. Only an engine that was complete has it; a new installation of its parts takes it away.</summary>
    public string? Catalog { get; init; }

    public string? Model { get; init; }

    public string? Projector { get; init; }

    public string? ModelName { get; init; }

    /// <summary>How the engine talks to the model; null: as to Studio's own, a Qwen3-VL.</summary>
    public string? Handler { get; init; }

    /// <summary>The user has chosen the model's files (#144): they are not Studio's, wherever they lie.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsOwnModel { get; init; }

    /// <summary>The names of the files Studio has fetched for the engine and does not use any more: a later catalog may not know them.</summary>
    public IReadOnlyList<string>? Fetched { get; init; }

    /// <summary>The names of the user's own files in the folder Studio fetches into, also after another model was chosen: a name of the catalog makes none of them Studio's.</summary>
    public IReadOnlyList<string>? UsersFiles { get; init; }

    public string? ComfyVersion { get; init; }

    public long Bytes { get; init; }

    [JsonIgnore]
    public ModelFiles? ModelFiles => Model is not null && Projector is not null ? new ModelFiles(Model, Projector) { Handler = Handler ?? ModelKind.Qwen3 } : null;

    /// <returns>Null: there is none, or it is not Studio's.</returns>
    public static EngineNote? Read(string folder)
    {
        try
        {
            var path = Path.Combine(folder, FileName);
            if (!File.Exists(path)) return null;

            var note = JsonSerializer.Deserialize<EngineNote>(AtomicFile.ReadAllText(path), Json);
            return note is { App: Mine, Step: >= 1 and <= InstallState.Steps } ? note : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Write(string folder) =>
        AtomicFile.WriteAllText(Path.Combine(folder, FileName), JsonSerializer.Serialize(this with { App = Mine }, Json), durable: true);
}

/// <summary>What "Try again" does: the SDK takes a folder that is there for a finished one, so what may be half finished is removed first.</summary>
internal sealed record RetryPlan(int FromStep, bool RemoveEnvironmentAndNodes, bool RemoveComfy)
{
    public static readonly RetryPlan Anew = new(1, false, false);

    public static RetryPlan Of(EngineNote note)
    {
        ArgumentNullException.ThrowIfNull(note);

        return note switch
        {
            { Step: 1 } => Anew,
            { Step: 6 } => new RetryPlan(6, false, false),
            { Step: 7, FailedTests: < 2 } => new RetryPlan(7, false, false),
            _ => new RetryPlan(2, true, !note.HasComfy),
        };
    }
}
