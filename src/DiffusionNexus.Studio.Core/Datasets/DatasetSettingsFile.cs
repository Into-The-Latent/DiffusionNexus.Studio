using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>What a dataset's settings file says. <paramref name="Error"/>: it is there and cannot be used.</summary>
internal sealed record DatasetSettings(
    int? Category, DatasetType? Type, IReadOnlyDictionary<int, string> Descriptions, IReadOnlyDictionary<int, int> MadeFrom,
    IReadOnlySet<int> NsfwVersions, string? Error)
{
    public static DatasetSettings None { get; } =
        new(null, null, new Dictionary<int, string>(), new Dictionary<int, int>(), new HashSet<int>(), null);

    /// <summary>A version is also NSFW when the file cannot be used: its mark may be in there.</summary>
    public bool IsNsfw(int version) => Error is not null || NsfwVersions.Contains(version);
}

/// <summary>
/// <c>&lt;dataset&gt;\.dataset\config.json</c>, shared with the old app, which rewrites it from a fixed class and drops
/// every key it does not know. So Studio <b>never adds a key of its own</b>, and keeps what it does not know.
/// </summary>
public static class DatasetSettingsFile
{
    private const string CategoryKey = "CategoryOrder";
    private const string OldCategoryKey = "CategoryId";
    private const string TypeKey = "Type";
    private const string OldDescriptionKey = "Description";
    private const string DescriptionsKey = "VersionDescriptions";
    private const string MadeFromKey = "VersionBranchedFrom";
    private const string NsfwKey = "VersionNsfwFlags";
    private const string CurrentVersionKey = "CurrentVersion";
    private const string TrainingRunsKey = "TrainingRuns";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    internal static string PathIn(string datasetFolder) => Path.Combine(datasetFolder, ".dataset", "config.json");

    /// <summary>Where the file was before there were versions. Read when the new one is missing.</summary>
    internal static string OldPathIn(string datasetFolder) => Path.Combine(datasetFolder, ".dataset.json");

    /// <summary>Whether the version in this folder is marked NSFW right now. Settings that cannot be used count as a mark, as everywhere.</summary>
    public static bool IsMarkedNsfw(string versionFolder)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(versionFolder));

        // A dataset without version folders is its own first version.
        return Read(folder).IsNsfw(1)
            || DatasetReader.VersionNumber(Path.GetFileName(folder)) is { } number && Path.GetDirectoryName(folder) is { } dataset && Read(dataset).IsNsfw(number);
    }

    internal static DatasetSettings Read(string datasetFolder)
    {
        JsonObject? document;
        try
        {
            document = ReadDocument(datasetFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DatasetSettings.None with { Error = $"The settings file of this dataset cannot be read: {ex.Message}" };
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidDataException)
        {
            return DatasetSettings.None with { Error = "The settings file of this dataset is damaged." };
        }

        if (document is null) return DatasetSettings.None;

        var descriptions = PerVersion(document, DescriptionsKey, Text);

        // Before there were versions, a dataset had one description: it belongs to the first version.
        if (descriptions.Count == 0 && Text(document[OldDescriptionKey]) is { Length: > 0 } single)
            descriptions[1] = single;

        return new DatasetSettings(
            Number(document[CategoryKey]) ?? Number(document[OldCategoryKey]),
            Number(document[TypeKey]) is { } type && Enum.IsDefined((DatasetType)type) ? (DatasetType)type : null,
            descriptions,
            PerVersion(document, MadeFromKey, Number).ToDictionary(p => p.Key, p => p.Value!.Value),
            PerVersion(document, NsfwKey, Flag).Where(p => p.Value is true).Select(p => p.Key).ToHashSet(),
            null);
    }

    /// <summary>
    /// Reads the file again, makes the change and writes it back, so a change the old app made meanwhile stays. Throws
    /// <see cref="DatasetFileException"/> and changes nothing when the file cannot be used or written.
    /// </summary>
    public static void Update(string datasetFolder, Action<DatasetSettingsChange> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        JsonObject document;
        try
        {
            document = ReadDocument(datasetFolder) ?? new JsonObject();
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex) || ex is JsonException or ArgumentException or InvalidDataException)
        {
            throw new DatasetFileException("The settings file of this dataset cannot be used, so it was not changed.", ex);
        }

        TakeOverOlderKeys(document);
        change(new DatasetSettingsChange(document));

        var path = PathIn(datasetFolder);
        try
        {
            // Not for a dataset that is gone: that would bring back an empty folder with its name.
            if (!Directory.Exists(datasetFolder)) throw new DirectoryNotFoundException("The dataset's folder is gone.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllText(path, document.ToJsonString(Indented));
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            throw new DatasetFileException($"The settings of this dataset could not be saved: {ex.Message}", ex);
        }

        AtomicFile.TryDelete(OldPathIn(datasetFolder));
    }

    // The old app reads these two only when the newer keys are missing. Left in place they would bring back a category or
    // a description the user cleared.
    private static void TakeOverOlderKeys(JsonObject document)
    {
        if (document.ContainsKey(OldCategoryKey))
        {
            if (Number(document[CategoryKey]) is null && Number(document[OldCategoryKey]) is { } category)
                document[CategoryKey] = category;
            document.Remove(OldCategoryKey);
        }

        if (Text(document[OldDescriptionKey]) is { } description)
        {
            if (description.Length > 0 && PerVersion(document, DescriptionsKey, Text).Count == 0)
                PerVersionObject(document, DescriptionsKey)["1"] = description;
            document[OldDescriptionKey] = null;
        }
    }

    // The object of a per-version key, to write into. A value of another kind is replaced: nobody can read it.
    private static JsonObject PerVersionObject(JsonObject document, string key)
    {
        if (document[key] is JsonObject versions) return versions;

        var fresh = new JsonObject();
        document[key] = fresh;
        return fresh;
    }

    private static string Key(int version) => version.ToString(CultureInfo.InvariantCulture);

    internal static void SetCategory(JsonObject document, int? index) => document[CategoryKey] = index;

    internal static void SetType(JsonObject document, DatasetType? type) => document[TypeKey] = (int?)type;

    internal static void SetDescription(JsonObject document, int version, string text)
    {
        if (text.Length > 0) PerVersionObject(document, DescriptionsKey)[Key(version)] = text;
        else (document[DescriptionsKey] as JsonObject)?.Remove(Key(version));
    }

    internal static void SetNsfw(JsonObject document, int version, bool nsfw) =>
        PerVersionObject(document, NsfwKey)[Key(version)] = nsfw;

    internal static void SetMadeFrom(JsonObject document, int version, int madeFrom) =>
        PerVersionObject(document, MadeFromKey)[Key(version)] = madeFrom;

    internal static void SetCurrent(JsonObject document, int version) => document[CurrentVersionKey] = version;

    // The old app opens the newest version marked as safe without looking whether it is there. "NSFW" stays: the version
    // may come back from the Recycle Bin, and must not show in SFW mode then.
    internal static void ForgetSafeMark(JsonObject document, int version)
    {
        if (document[NsfwKey] is JsonObject marks && Flag(marks[Key(version)]) is false) marks.Remove(Key(version));
    }

    internal static void Forget(JsonObject document, int version)
    {
        foreach (var key in new[] { DescriptionsKey, MadeFromKey, NsfwKey, TrainingRunsKey })
            (document[key] as JsonObject)?.Remove(Key(version));
    }

    // The file as it is; null when there is none. Throws when it cannot be read or used.
    private static JsonObject? ReadDocument(string datasetFolder)
    {
        foreach (var path in new[] { PathIn(datasetFolder), OldPathIn(datasetFolder) })
        {
            if (!File.Exists(path)) continue;

            if (AtomicFile.Parse(path, text => JsonNode.Parse(text)) is not JsonObject document)
                throw new InvalidDataException("Not a settings object.");

            // JsonObject builds its key table on first use, and only then throws for a duplicate key.
            _ = document.Count;
            return document;
        }

        return null;
    }

    // A value that is not what it should be costs only itself.
    private static Dictionary<int, T> PerVersion<T>(JsonObject document, string key, Func<JsonNode?, T?> read)
    {
        var values = new Dictionary<int, T>();
        if (document[key] is not JsonObject versions) return values;

        foreach (var (name, node) in versions)
        {
            if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var version) && read(node) is { } value)
                values[version] = value;
        }

        return values;
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static int? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    private static bool? Flag(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;
}

/// <summary>The changes a dataset's settings file can be given. Everything not named here stays as it is in the file.</summary>
public sealed class DatasetSettingsChange
{
    private readonly JsonObject _document;

    internal DatasetSettingsChange(JsonObject document) => _document = document;

    /// <summary>The category's place in the list of categories; null: none.</summary>
    public void SetCategory(int? index) => DatasetSettingsFile.SetCategory(_document, index);

    public void SetType(DatasetType? type) => DatasetSettingsFile.SetType(_document, type);

    public void SetDescription(int version, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        DatasetSettingsFile.SetDescription(_document, version, text.Trim());
    }

    public void SetNsfw(int version, bool nsfw) => DatasetSettingsFile.SetNsfw(_document, version, nsfw);

    /// <summary>A new version, which is then the current one.</summary>
    public void AddVersion(int version, int? madeFrom, bool nsfw)
    {
        // The number may have belonged to a version that was deleted in Explorer: none of its values is the new one's.
        DatasetSettingsFile.Forget(_document, version);
        if (madeFrom is { } from) DatasetSettingsFile.SetMadeFrom(_document, version, from);
        DatasetSettingsFile.SetNsfw(_document, version, nsfw);
        DatasetSettingsFile.SetCurrent(_document, version);
    }

    /// <param name="current">The version the old app opens from now on.</param>
    /// <param name="forGood">
    /// False: it is in the Recycle Bin and can come back, so its description, its marks and its training runs stay written
    /// down. They are forgotten when its number is used again.
    /// </param>
    public void RemoveVersion(int version, int current, bool forGood)
    {
        if (forGood) DatasetSettingsFile.Forget(_document, version);
        else DatasetSettingsFile.ForgetSafeMark(_document, version);
        DatasetSettingsFile.SetCurrent(_document, current);
    }
}
