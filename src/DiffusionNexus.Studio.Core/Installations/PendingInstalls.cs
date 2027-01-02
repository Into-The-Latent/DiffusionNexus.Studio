using System.Text.Json;
using System.Text.Json.Serialization;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Files;
using DiffusionNexus.Studio.Core.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Core.Installations;

public enum PendingEnd
{
    /// <summary>It is under way, or Studio was closed meanwhile.</summary>
    None,
    Stopped,
    Failed,

    /// <summary>It is installed, and not in the user's list yet. Nothing of it is ever deleted from here on.</summary>
    Done
}

/// <summary>An installation Studio has begun and that is not in the user's list yet (#190): what was asked for, and how it ended.</summary>
/// <param name="Id">The id the installation gets in the list, too.</param>
/// <param name="ProgramId">The catalog's entry.</param>
/// <param name="Folder">The installation's own folder.</param>
public sealed record PendingInstall(string Id, string Name, InstallationKind Kind, Guid ProgramId, string Folder, bool IsForProcessor, bool IsForTraining)
{
    /// <summary>What Windows knows the folder by that Studio has made. Null: none was made, or Windows does not say. Without it nothing is ever deleted.</summary>
    public FileIdentity? Made { get; init; }

    public PendingEnd End { get; init; }

    /// <summary>When it was begun the first time: its place in the list. The file's own time is a new one after each change.</summary>
    public DateTimeOffset Begun { get; init; }

    /// <summary>What could not be installed beside it, when it is finished.</summary>
    public IReadOnlyList<string>? Missing { get; init; }

    /// <summary>The AI-Toolkit that trained when this one was to take its place; null: there was none.</summary>
    public string? InsteadOf { get; init; }

    /// <summary>Why it failed.</summary>
    public string? Reason { get; init; }

    /// <summary>What it was at last, in fixed words.</summary>
    public string? Step { get; init; }

    /// <summary>That was its last one: when nobody has noted an end, it may have worked.</summary>
    public bool IsLastStep { get; init; }

    /// <summary>When it ended. As long as it has no end: when a Studio worked on it last, which is the file's own time until the note is written again.</summary>
    public DateTimeOffset At { get; init; }

    /// <summary>The user wants it gone. A Studio that was closed meanwhile goes on with that.</summary>
    public bool IsToGo { get; init; }
}

/// <summary>One file for each of them, in Studio's data folder: not in the settings, whose list is of what is there. Making it reads nothing and makes no folder.</summary>
public sealed class PendingInstalls(string folder, ILogger<PendingInstalls>? logger = null)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, Converters = { new JsonStringEnumConverter(allowIntegerValues: false) } };

    private readonly ILogger _log = logger ?? NullLogger<PendingInstalls>.Instance;

    // A file nobody can read is found at every look.
    private readonly HashSet<string> _unread = [];

    /// <summary>All of them, in the order they were begun. One that cannot be read is left out and stays where it is.</summary>
    public IReadOnlyList<PendingInstall> Read()
    {
        if (!Directory.Exists(folder)) return [];

        List<PendingInstall> all = [];
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.json"))
        {
            try
            {
                var install = JsonSerializer.Deserialize<PendingInstall>(AtomicFile.ReadAllText(file.FullName), Json);

                // The id is the name of files and of a job, and the folder may be deleted: nothing of it is taken on trust.
                if (install is not { Name.Length: > 0 } || !Guid.TryParseExact(install.Id, "N", out _) || !file.Name.Equals($"{install.Id}.json", StringComparison.OrdinalIgnoreCase) || !Path.IsPathFullyQualified(install.Folder ?? ""))
                    throw new JsonException("it is not one of Studio's");

                if (install.Begun == default) install = install with { Begun = new DateTimeOffset(file.CreationTimeUtc) };
                all.Add(install.End == PendingEnd.None && install.At == default ? install with { At = new DateTimeOffset(file.LastWriteTimeUtc) } : install);
                lock (_unread) _unread.Remove(file.Name);
            }
            catch (FileNotFoundException)
            {
                // It has come to its end in this moment.
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                bool isNew;
                lock (_unread) isNew = _unread.Add(file.Name);
                if (isNew) _log.Warning("What is known of an unfinished installation could not be read.", file.FullName, ex);
            }
        }

        return [.. all.OrderBy(i => i.Begun)];
    }

    /// <summary>Throws the original I/O error when it cannot; what was there before is still there then.</summary>
    public void Write(PendingInstall install)
    {
        ArgumentNullException.ThrowIfNull(install);
        Directory.CreateDirectory(folder);
        AtomicFile.WriteAllText(FileOf(install.Id), JsonSerializer.Serialize(install, Json), durable: true);
    }

    /// <summary>Notes that it is still worked on: nobody else can tell when a Studio that was killed has stopped. Said again and again, and that it did not work once is nothing.</summary>
    public void StillAtWork(string id)
    {
        try { File.SetLastWriteTimeUtc(FileOf(id), DateTime.UtcNow); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>It is in the list now, or given up. Throws the original I/O error when it cannot.</summary>
    public void Forget(string id)
    {
        // Without the folder Windows calls it an error.
        if (File.Exists(FileOf(id))) AtomicFile.Patiently(() => File.Delete(FileOf(id)));
    }

    /// <summary>Takes it for this Studio: whoever has it works on it. Windows gives it back also when Studio is killed. Null: another Studio has it.</summary>
    public IDisposable? Hold(string id)
    {
        Directory.CreateDirectory(folder);
        try
        {
            return new FileStream(LockOf(id), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A Studio works on it. That may be this one.</summary>
    public bool IsHeld(string id)
    {
        if (!File.Exists(LockOf(id))) return false;

        using var mine = Hold(id);
        return mine is null;
    }

    private string FileOf(string id) => Path.Combine(folder, $"{id}.json");

    private string LockOf(string id) => Path.Combine(folder, $"{id}.lock");
}
