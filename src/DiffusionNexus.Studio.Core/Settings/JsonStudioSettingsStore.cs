using System.Text.Json;
using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Content;

namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>
/// The settings file. Read and written as a JSON object rather than a fixed type, so keys a later
/// build adds survive being saved by an older one (a user who goes back to Stable keeps them).
/// Written to a temp file and moved into place, so a crash mid-write leaves the old file whole.
/// Register one instance per file: the write lock lives in it.
/// </summary>
public sealed class JsonStudioSettingsStore(string path) : IStudioSettingsStore
{
    private const string ChannelKey = "channel";
    private const string SidebarCollapsedKey = "sidebarCollapsed";
    private const string ContentModeKey = "contentMode";
    private const string StartModeKey = "startMode";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    // One writer at a time: a save is a read-change-write, and the store is a singleton shared by
    // every service that keeps a field in this file.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<SettingsLoad> LoadAsync(CancellationToken ct = default)
    {
        if (!File.Exists(path)) return new SettingsLoad(Defaults, WasReset: false);

        JsonNode? document;
        try
        {
            document = JsonNode.Parse(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false));
            // JsonObject builds its key table on first use, and only then throws for a duplicate key.
            if (document is JsonObject o) _ = o.Count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Unreadable, locked, half-written or not the shape we wrote: start on Stable and say so.
            // Any exception, not a list: JsonNode throws ArgumentException for a duplicate key, and the
            // page must open whatever is in this file.
            return new SettingsLoad(Defaults, WasReset: true);
        }

        // Not an object at all is not the shape we wrote: start on Stable and say so.
        if (document is not JsonObject settingsObject) return new SettingsLoad(Defaults, WasReset: true);

        // The fields are read independently: a broken channel does not cost the sidebar state, and
        // a missing or odd sidebar value is just "open", never a reset (slice 1 files have none).
        // A missing channel is Stable without a reset too: each save writes only its own field, so a
        // fresh install whose first save is the sidebar has no channel yet. Only a channel value
        // that is there and unusable counts as a reset.
        var hasChannel = settingsObject.ContainsKey(ChannelKey);
        var channel = ReadChannel(settingsObject);
        // The modes, like the sidebar, never count as a reset: unusable means the safe default.
        var settings = new StudioSettings(
            channel ?? UpdateChannel.Stable,
            ReadSidebarCollapsed(settingsObject),
            ReadEnum(settingsObject, ContentModeKey, missing: ContentMode.Sfw, unusable: ContentMode.Sfw),
            // Missing (older files): as it was left. There but unusable (a newer build's value, a
            // damaged file): SFW, so an unreadable start setting never starts in NSFW by surprise.
            ReadEnum(settingsObject, StartModeKey, missing: StartMode.AsLeft, unusable: StartMode.Sfw));
        return new SettingsLoad(settings, WasReset: hasChannel && channel is null);
    }

    // The channel is the user's explicit choice and settles a reset, so it may replace an unusable
    // file. The sidebar state may not: overwriting a broken file with only the sidebar key would erase
    // the evidence, and the next start would run on Stable without the "settings were reset" notice.
    public Task SaveChannelAsync(UpdateChannel channel, CancellationToken ct = default) =>
        SaveKeyAsync(ChannelKey, channel.ToString(), replaceUnusableFile: true, ct);

    public Task SaveSidebarCollapsedAsync(bool collapsed, CancellationToken ct = default) =>
        SaveKeyAsync(SidebarCollapsedKey, collapsed, replaceUnusableFile: false, ct);

    public Task SaveContentModeAsync(ContentMode mode, CancellationToken ct = default) =>
        SaveKeyAsync(ContentModeKey, mode.ToString(), replaceUnusableFile: false, ct);

    public Task SaveStartModeAsync(StartMode start, CancellationToken ct = default) =>
        SaveKeyAsync(StartModeKey, start.ToString(), replaceUnusableFile: false, ct);

    // Writes one key and keeps every other key as it is in the file, whatever its value: a channel
    // this build cannot read survives a sidebar save. The file is read once, inside the lock, and a
    // file that cannot be read fails the save instead of being written over from defaults.
    private async Task SaveKeyAsync(string key, JsonNode value, bool replaceUnusableFile, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

            var document = await ReadExistingObjectAsync(ct).ConfigureAwait(false);
            if (document is null)
            {
                if (!replaceUnusableFile)
                {
                    throw new InvalidDataException($"The settings file '{path}' cannot be used; only a channel switch may replace it.");
                }

                document = new JsonObject();
            }

            document[key] = value;

            var temp = path + ".tmp";
            await File.WriteAllTextAsync(temp, document.ToJsonString(Indented), ct).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static UpdateChannel? ReadChannel(JsonObject document)
    {
        if (document[ChannelKey] is not JsonValue value || !value.TryGetValue<string>(out var text))
        {
            return null;
        }

        return Enum.TryParse<UpdateChannel>(text, ignoreCase: false, out var parsed) && Enum.IsDefined(parsed) ? parsed : null;
    }

    // Exact names only: Enum.TryParse would also take "1" or "Sfw, Nsfw" and turn them into a mode.
    private static T ReadEnum<T>(JsonObject document, string key, T missing, T unusable) where T : struct, Enum
    {
        if (!document.ContainsKey(key)) return missing;

        return document[key] is JsonValue value && value.TryGetValue<string>(out var text)
            && Enum.GetNames<T>().Contains(text, StringComparer.Ordinal)
            ? Enum.Parse<T>(text)
            : unusable;
    }

    private static bool ReadSidebarCollapsed(JsonObject document) =>
        document[SidebarCollapsedKey] is JsonValue value && value.TryGetValue<bool>(out var collapsed) && collapsed;

    private static StudioSettings Defaults => new(UpdateChannel.Stable);

    // The current file's keys; a fresh object when there is no file; null when there is a file but it
    // is not a usable settings object (corrupt, a duplicate key, not an object).
    private async Task<JsonObject?> ReadExistingObjectAsync(CancellationToken ct)
    {
        if (!File.Exists(path)) return new JsonObject();

        try
        {
            if (JsonNode.Parse(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false)) is JsonObject existing)
            {
                // JsonObject builds its key table on first use, and only then throws for a duplicate key.
                // Touch it here, inside the try, rather than in the caller.
                _ = existing.Count;
                return existing;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // Corrupt. ArgumentException: a duplicate key. A file that cannot be read at all still
            // throws, and the save reports it.
        }

        return null;
    }
}
