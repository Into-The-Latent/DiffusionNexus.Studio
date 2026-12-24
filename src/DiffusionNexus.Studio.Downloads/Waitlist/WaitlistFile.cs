using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Downloads.Waitlist;

/// <summary>What the waitlist's file holds: the entries, and whether the old app's list was brought over already.</summary>
/// <param name="OldAppRead">True once the old app's list was read (whether or not one was found): it is read only once.</param>
internal sealed record WaitlistDocument(IReadOnlyList<WaitlistEntry> Entries, bool OldAppRead);

/// <summary>
/// The waitlist's file (#47), <c>waitlist.json</c> beside the settings (<see cref="Core.Settings.StudioPaths.WaitlistFile"/>):
/// camelCase JSON, <c>{ "version": 1, "oldAppRead": …, "entries": [...] }</c>, written whole or not at all through
/// <see cref="AtomicFile"/> (the old app wrote its list in place, so a kill during a write could cut it). It holds no key
/// and no download address. And the old app's list (<c>civitai-waitlist.json</c>), which is only ever read.
/// </summary>
internal static class WaitlistFile
{
    public const int Version = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        // A state this build does not know makes the file unreadable, never a half-read list: no numbers, no new names.
        Converters = { new JsonStringEnumConverter<WaitState>(namingPolicy: null, allowIntegerValues: false) },
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>The file's shape: the version first, so a newer file is told apart before its entries are read.</summary>
    private sealed record Stored(int Version, bool OldAppRead, IReadOnlyList<WaitlistEntry> Entries);

    /// <summary>
    /// The list; null when there is no file. Throws <see cref="InvalidDataException"/> when it cannot be read (not JSON, of
    /// another version, an entry this build cannot read, or the disk refused it): the caller must then not write over it.
    /// </summary>
    public static async Task<WaitlistDocument?> ReadAsync(string path, CancellationToken ct)
    {
        string text;
        try
        {
            // Shared like every read of a small file here: another Studio may be replacing it this moment.
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);
            using var reader = new StreamReader(stream);
            text = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            throw new InvalidDataException($"The waitlist's file could not be opened: {ex.Message}", ex);
        }

        return Parse(text) ?? throw new InvalidDataException("The waitlist's file is damaged or of a newer version of Studio.");
    }

    /// <summary>Null for anything this build cannot read whole.</summary>
    private static WaitlistDocument? Parse(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject root
                || root["version"] is not JsonValue version
                || !version.TryGetValue<int>(out var number)
                || number != Version)
            {
                return null;
            }

            var stored = root.Deserialize<Stored>(Options);
            if (stored?.Entries is null || stored.Entries.Any(e => e is null))
                return null;

            return new WaitlistDocument(stored.Entries, stored.OldAppRead);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or NotSupportedException or FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Writes the list to a temp file beside it, then moves it into place, flushed to the disk first (a power cut never
    /// leaves a list of zeros). Throws the I/O error when it cannot; the old file is then as it was.
    /// </summary>
    public static Task WriteAsync(string path, WaitlistDocument document, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        var text = JsonSerializer.Serialize(new Stored(Version, document.OldAppRead, document.Entries), Options);
        return Task.Run(
            () =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                AtomicFile.WriteAllText(path, text, durable: true);
            },
            ct);
    }

    /// <summary>
    /// The old app's list, mapped to the new entries. Opened for reading, shared for reading and writing (the old app may
    /// be running), and nothing else is done to it: it is never written, moved or deleted. A missing or unreadable file
    /// gives an empty list; an entry without a version id is left out.
    /// </summary>
    /// <param name="unreadable">Told why, when there is a list that cannot be read.</param>
    public static async Task<IReadOnlyList<WaitlistEntry>> ReadOldAppAsync(string path, CancellationToken ct, Action<Exception>? unreadable = null)
    {
        List<OldEntry?>? old;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, useAsync: true);
            old = await JsonSerializer.DeserializeAsync<List<OldEntry?>>(stream, OldOptions, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException || AtomicFile.IsIo(ex))
        {
            if (ex is not (FileNotFoundException or DirectoryNotFoundException)) unreadable?.Invoke(ex);
            return [];
        }

        return old is null ? [] : [.. old.Where(e => e is { VersionId: > 0 }).Select(e => Map(e!))];
    }

    private static readonly JsonSerializerOptions OldOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// The old app's <c>PersistedEntry</c>: System.Text.Json's defaults, PascalCase names, the status as its name.
    /// <c>DownloadUrl</c> and <c>SizeDisplay</c> are not taken: a download is asked of the offers when it is clicked.
    /// </summary>
    private sealed class OldEntry
    {
        public int ModelId { get; set; }
        public int VersionId { get; set; }
        public string? ModelName { get; set; }
        public string? VersionName { get; set; }
        public string? BaseModel { get; set; }
        public string? Category { get; set; }
        public string? FileName { get; set; }
        public long SizeBytes { get; set; }
        public string? ExpectedSha256 { get; set; }
        public string? PreviewImageUrl { get; set; }
        public bool IsNsfw { get; set; }
        public DateTimeOffset AddedAt { get; set; }
        public DateTimeOffset? EarlyAccessDeadline { get; set; }
        public DateTimeOffset? LastCheckedAt { get; set; }
        public string? Status { get; set; }
        public string? StatusDetail { get; set; }
        public string? MovedNote { get; set; }
    }

    private static WaitlistEntry Map(OldEntry old) => new(
        old.ModelId,
        old.VersionId,
        old.ModelName ?? string.Empty,
        old.VersionName ?? string.Empty,
        Blank(old.BaseModel),
        Blank(old.Category),
        old.FileName ?? string.Empty,
        old.SizeBytes > 0 ? old.SizeBytes : null,
        Blank(old.ExpectedSha256),
        // Review round 1: the old app stored the version's first picture whatever its rating, and marked an entry NSFW only
        // for a page without any safe picture. So its picture is kept only for an entry it marks NSFW (which SFW mode hides
        // whole); any other shows its icon until a check with Civitai finds a safe picture.
        old.IsNsfw ? Blank(old.PreviewImageUrl) : null,
        old.IsNsfw,
        old.AddedAt,
        old.EarlyAccessDeadline,
        old.LastCheckedAt,
        old.Status switch
        {
            "Available" => WaitState.Free,
            "PermanentlyPaid" => WaitState.Paid,
            "Unavailable" => WaitState.Gone,
            "CheckFailed" => WaitState.CheckFailed,
            // "Waiting", and a word this build does not know: the clock and the next check judge it.
            _ => WaitState.Waiting,
        },
        Blank(old.MovedNote) ?? Blank(old.StatusDetail));

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
