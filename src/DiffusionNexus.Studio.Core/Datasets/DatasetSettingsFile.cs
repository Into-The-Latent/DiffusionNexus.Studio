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

    internal static string PathIn(string datasetFolder) => Path.Combine(datasetFolder, ".dataset", "config.json");

    /// <summary>Where the file was before there were versions. Read when the new one is missing.</summary>
    internal static string OldPathIn(string datasetFolder) => Path.Combine(datasetFolder, ".dataset.json");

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

    // The file as it is; null when there is none. Throws when it cannot be read or used.
    private static JsonObject? ReadDocument(string datasetFolder)
    {
        foreach (var path in new[] { PathIn(datasetFolder), OldPathIn(datasetFolder) })
        {
            if (!File.Exists(path)) continue;

            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject document)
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
