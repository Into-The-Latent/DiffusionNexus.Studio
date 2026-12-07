using System.Text.Json;
using System.Text.Json.Nodes;

namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>
/// The settings file. Read and written as a JSON object rather than a fixed type, so keys a later
/// build adds survive being saved by an older one (a user who goes back to Stable keeps them).
/// Written to a temp file and moved into place, so a crash mid-write leaves the old file whole.
/// </summary>
public sealed class JsonStudioSettingsStore(string path) : IStudioSettingsStore
{
    private const string ChannelKey = "channel";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public async Task<SettingsLoad> LoadAsync(CancellationToken ct = default)
    {
        if (!File.Exists(path)) return new SettingsLoad(Defaults, WasReset: false);

        try
        {
            var text = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
            var channel = JsonNode.Parse(text)?[ChannelKey]?.GetValue<string>();
            return Enum.TryParse<UpdateChannel>(channel, ignoreCase: false, out var parsed) && Enum.IsDefined(parsed)
                ? new SettingsLoad(new StudioSettings(parsed), WasReset: false)
                : new SettingsLoad(Defaults, WasReset: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Unreadable, locked, half-written or not the shape we wrote: start on Stable and say so.
            // Any exception, not a list: JsonNode throws ArgumentException for a duplicate key, and the
            // page must open whatever is in this file.
            return new SettingsLoad(Defaults, WasReset: true);
        }
    }

    public async Task SaveAsync(StudioSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

        var document = await ReadExistingObjectAsync(ct).ConfigureAwait(false);
        document[ChannelKey] = settings.Channel.ToString();

        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, document.ToJsonString(Indented), ct).ConfigureAwait(false);
        File.Move(temp, path, overwrite: true);
    }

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
