using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Downloads;

/// <summary>
/// The queue's file, <c>downloads.json</c> beside the settings: a format number, "Pause all", and the jobs. Written whole
/// or not at all (<see cref="AtomicFile"/>). It never holds a key: a request carries only which key it may use. A file
/// that cannot be read, or one of a newer format, is set aside under a name of its own and never overwritten.
/// </summary>
internal sealed class DownloadsFile(string path)
{
    public const int Format = 1;

    public const string SetAsideNotice = "The list of downloads could not be read and was set aside.";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        RespectNullableAnnotations = true,
    };

    public string Path { get; } = path;

    /// <summary>A job as the file keeps it: the job, whether its handler still has to run, whether its file had arrived, and
    /// whether its removal had begun (an older file without the fields reads as neither).</summary>
    /// <param name="Removing">
    /// Saved before the removal stops or deletes anything: a job loaded with it is never started or shown as a download; the
    /// start finishes its removal.
    /// </param>
    public sealed record StoredJob(DownloadJob Job, bool ArrivalPending, bool Arrived = false, bool Removing = false);

    /// <summary>What the file holds.</summary>
    public sealed record Stored(int Format, bool AllPaused, IReadOnlyList<StoredJob> Jobs);

    /// <summary>What a read found.</summary>
    /// <param name="Writable">False when an unreadable file could not be set aside: it must not be written over.</param>
    public sealed record ReadResult(Stored List, string? Notice, bool Writable);

    public ReadResult Read()
    {
        var empty = new Stored(Format, false, []);
        if (!File.Exists(Path))
            return new ReadResult(empty, null, true);

        try
        {
            var text = AtomicFile.ReadAllText(Path);
            if (Parse(text) is { } stored)
                return new ReadResult(stored, null, true);
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            // Locked or unreadable: set aside below, as a damaged one is.
        }

        return new ReadResult(empty, SetAsideNotice, SetAside());
    }

    /// <summary>Writes the list; throws the I/O error when it cannot, and the old file is then as it was.</summary>
    public void Write(Stored list)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!);
        // Durable: flushed to the disk before it takes the list's name, so a power cut never leaves a list of zeros.
        AtomicFile.WriteAllText(Path, JsonSerializer.Serialize(list, Options), durable: true);
    }

    /// <summary>Null for anything this build cannot read whole: not JSON, another format, a job without its request.</summary>
    private static Stored? Parse(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject root
                || root["format"] is not JsonValue format
                || !format.TryGetValue<int>(out var number)
                || number != Format)
            {
                return null;
            }

            var stored = root.Deserialize<Stored>(Options);
            if (stored?.Jobs is null || stored.Jobs.Any(j => j?.Job?.Request is null))
                return null;

            return stored;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Moves the file to <c>.unreadable</c>, or <c>.unreadable.2</c>, … when that is taken. False when it could not.</summary>
    private bool SetAside()
    {
        for (var n = 1; n < 100; n++)
        {
            var target = n == 1 ? Path + ".unreadable" : $"{Path}.unreadable.{n}";
            if (File.Exists(target))
                continue;

            try
            {
                File.Move(Path, target);
                return true;
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                return false;
            }
        }

        return false;
    }
}
