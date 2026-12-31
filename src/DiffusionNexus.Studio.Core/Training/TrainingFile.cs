using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Training;

/// <summary>A training Studio has started. How it goes is asked of AI-Toolkit, never kept here.</summary>
/// <param name="Id">AI-Toolkit's own word for the job.</param>
/// <param name="Template">The name of the job it was made from.</param>
/// <param name="Folder">Where AI-Toolkit puts what it saves.</param>
public sealed record StartedTraining(string Id, string Name, DateTime StartedUtc, string Template, string Folder)
{
    /// <summary>What of it is in a LoRA folder by now, the oldest first.</summary>
    public IReadOnlyList<AddedLora> Added { get; init; } = [];

    /// <summary>The user knows how it ended, so nobody has to say it again.</summary>
    public bool EndWasSeen { get; init; }
}

/// <param name="Step">Null: the last one.</param>
/// <param name="File">Where it was put; of two files the first.</param>
public sealed record AddedLora(int? Step, string File);

/// <param name="Trainings">The oldest first.</param>
/// <param name="Problem">Why the file cannot be used, as a sentence.</param>
/// <param name="IsUnread">Something is kept, and what it is cannot be told. That is not the same as nothing.</param>
public sealed record TrainingRead(IReadOnlyList<StartedTraining> Trainings, string? Problem, bool IsUnread = false);

/// <summary>
/// The trainings of a version (#147): <c>.studio-trainings.json</c> in its folder. Studio's own file, by the same rules as the check's: the old app leaves it alone, no export takes
/// it along, and a new version does not get it, because that one was not trained.
/// </summary>
public static class TrainingFile
{
    public const string FileName = ".studio-trainings.json";

    private const int Format = 1;

    private const string DamagedText = "What was kept of this version's trainings is damaged. They are still in AI-Toolkit.";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly ConcurrentDictionary<string, object> Gates = new(StringComparer.OrdinalIgnoreCase);

    private enum FileState
    {
        Missing,
        Valid,
        Damaged,

        /// <summary>Not to be replaced: in use, or made by a newer Studio.</summary>
        Untouchable
    }

    public static TrainingRead Read(string versionFolder)
    {
        var (state, trainings, problem) = Load(Path.Combine(versionFolder, FileName));
        return new TrainingRead(trainings, problem, state == FileState.Untouchable);
    }

    /// <summary>Throws <see cref="DatasetFileException"/> and changes nothing when it cannot. A damaged file is set aside.</summary>
    /// <returns>All of them, as they are kept now.</returns>
    public static IReadOnlyList<StartedTraining> Add(string versionFolder, StartedTraining training)
    {
        ArgumentNullException.ThrowIfNull(training);
        return Change(versionFolder, all => [.. all, training]);
    }

    /// <summary>Forgets one. The job and its files stay as they are.</summary>
    /// <inheritdoc cref="Add"/>
    public static IReadOnlyList<StartedTraining> Remove(string versionFolder, string id) =>
        Change(versionFolder, all => all.Any(t => t.Id == id) ? [.. all.Where(t => t.Id != id)] : all);

    /// <summary>Remembers what was put into a LoRA folder. The same file again changes nothing.</summary>
    /// <inheritdoc cref="Add"/>
    public static IReadOnlyList<StartedTraining> NoteAdded(string versionFolder, string id, AddedLora lora)
    {
        ArgumentNullException.ThrowIfNull(lora);
        return Change(versionFolder, all => all.Any(IsNew) ? [.. all.Select(t => IsNew(t) ? t with { Added = [.. t.Added, lora] } : t)] : all);

        bool IsNew(StartedTraining t) => t.Id == id && !t.Added.Any(a => string.Equals(a.File, lora.File, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Remembers whether the user has seen how it ended.</summary>
    /// <inheritdoc cref="Add"/>
    public static IReadOnlyList<StartedTraining> NoteSeen(string versionFolder, string id, bool isSeen = true) =>
        Change(versionFolder, all => all.Any(t => t.Id == id && t.EndWasSeen != isSeen) ? [.. all.Select(t => t.Id == id ? t with { EndWasSeen = isSeen } : t)] : all);

    // The file is read again first, one change after the other, so nothing another change wrote is lost.
    private static IReadOnlyList<StartedTraining> Change(string versionFolder, Func<IReadOnlyList<StartedTraining>, IReadOnlyList<StartedTraining>> change)
    {
        lock (Gates.GetOrAdd(Path.TrimEndingDirectorySeparator(Path.GetFullPath(versionFolder)), _ => new object()))
        {
            var path = Path.Combine(versionFolder, FileName);
            var (state, before, problem) = Load(path);
            if (state == FileState.Untouchable) throw new DatasetFileException(problem!);

            var after = change(before);
            if (ReferenceEquals(before, after)) return after;

            try
            {
                if (state == FileState.Damaged) File.Move(path, path + ".bad", overwrite: true);
                AtomicFile.WriteAllText(path, Write(after).ToJsonString(Indented));
                return after;
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                throw new DatasetFileException($"The training could not be noted in the dataset: {ex.Message}", ex);
            }
        }
    }

    private static JsonObject Write(IReadOnlyList<StartedTraining> trainings) => new()
    {
        ["version"] = Format,
        ["trainings"] = new JsonArray([.. trainings.Select(t => new JsonObject
        {
            ["id"] = t.Id, ["name"] = t.Name, ["started"] = t.StartedUtc, ["template"] = t.Template, ["folder"] = t.Folder, ["seen"] = t.EndWasSeen,
            ["added"] = new JsonArray([.. t.Added.Select(a => new JsonObject { ["step"] = a.Step, ["file"] = a.File })])
        })])
    };

    private static (FileState State, IReadOnlyList<StartedTraining> Trainings, string? Problem) Load(string path)
    {
        try
        {
            JsonNode? json = null;
            var isThere = true;
            AtomicFile.Patiently(() =>
            {
                try
                {
                    json = AtomicFile.Parse(path, text => JsonNode.Parse(text));
                }
                catch (FileNotFoundException)
                {
                    // This alone is "no file". A folder that is not there may be one whose drive dropped out.
                    isThere = false;
                }
            });
            if (!isThere) return (FileState.Missing, [], null);
            if (json is not JsonObject root) return (FileState.Damaged, [], DamagedText);
            if (root["version"] is JsonValue version && version.TryGetValue<int>(out var format) && format > Format)
                return (FileState.Untouchable, [], "The trainings of this version were noted by a newer Studio, so this one can neither show nor add to them.");

            return (FileState.Valid, [.. (root["trainings"] as JsonArray ?? []).Select(TrainingOf).OfType<StartedTraining>()], null);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            // A name twice, or half a character.
            return (FileState.Damaged, [], DamagedText);
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return (FileState.Untouchable, [], $"What was kept of this version's trainings cannot be read: {ex.Message}");
        }
    }

    private static StartedTraining? TrainingOf(JsonNode? node) =>
        node is JsonObject json && Text(json["id"]) is { Length: > 0 } id && Text(json["name"]) is { Length: > 0 } name
        && DateTime.TryParse(Text(json["started"]), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var started)
            ? new StartedTraining(id, name, started, Text(json["template"]) ?? "", Text(json["folder"]) ?? "") { Added = AddedOf(json["added"]), EndWasSeen = json["seen"] is JsonValue seen && seen.TryGetValue<bool>(out var was) && was }
            : null;

    private static IReadOnlyList<AddedLora> AddedOf(JsonNode? node) =>
        node is JsonArray { Count: > 0 } all
            ? [.. all.OfType<JsonObject>().Where(a => Text(a["file"]) is { Length: > 0 }).Select(a => new AddedLora(a["step"] is JsonValue step && step.TryGetValue<int>(out var number) ? number : null, Text(a["file"])!))]
            : [];

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
