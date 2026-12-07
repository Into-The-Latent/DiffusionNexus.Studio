using System.Text.Json;
using System.Text.Json.Nodes;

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

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    // One writer at a time: UpdateAsync is a read-change-write, and the store is a singleton shared by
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

        // The fields are read independently: a broken channel does not cost the sidebar state, and
        // a missing or odd sidebar value is just "open", never a reset (slice 1 files have none).
        var channel = ReadChannel(document);
        var settings = new StudioSettings(channel ?? UpdateChannel.Stable, ReadSidebarCollapsed(document));
        return new SettingsLoad(settings, WasReset: channel is null);
    }

    public async Task UpdateAsync(Func<StudioSettings, StudioSettings> change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var settings = change((await LoadAsync(ct).ConfigureAwait(false)).Settings);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

            var document = await ReadExistingObjectAsync(ct).ConfigureAwait(false);
            document[ChannelKey] = settings.Channel.ToString();
            document[SidebarCollapsedKey] = settings.SidebarCollapsed;

            var temp = path + ".tmp";
            await File.WriteAllTextAsync(temp, document.ToJsonString(Indented), ct).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static UpdateChannel? ReadChannel(JsonNode? document)
    {
        if (document is not JsonObject o || o[ChannelKey] is not JsonValue value || !value.TryGetValue<string>(out var text))
        {
            return null;
        }

        return Enum.TryParse<UpdateChannel>(text, ignoreCase: false, out var parsed) && Enum.IsDefined(parsed) ? parsed : null;
    }

    private static bool ReadSidebarCollapsed(JsonNode? document) =>
        document is JsonObject o && o[SidebarCollapsedKey] is JsonValue value && value.TryGetValue<bool>(out var collapsed) && collapsed;

    private static StudioSettings Defaults => new(UpdateChannel.Stable);

    // The current file's keys, or a fresh object when there is no usable file to keep them from.
    private async Task<JsonObject> ReadExistingObjectAsync(CancellationToken ct)
    {
        try
        {
            if (File.Exists(path) && JsonNode.Parse(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false)) is JsonObject existing)
            {
                // JsonObject builds its key table on first use, and only then throws for a duplicate key.
                // Touch it here, inside the try, rather than in the caller.
                _ = existing.Count;
                return existing;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // A corrupt file has nothing worth keeping. ArgumentException: a duplicate key. A file
            // that cannot be read at all still throws, and the save reports it.
        }

        return new JsonObject();
    }
}
