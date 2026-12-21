using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Downloads;

namespace DiffusionNexus.Studio.Electron.Services.Downloads;

/// <summary>The words and numbers of the footer cell and the panel, in one place so both say the same.</summary>
public static class DownloadText
{
    /// <summary>
    /// Queued, running or paused: what the footer counts and the queue's line sums. A job being handed over is not a transfer
    /// (its file has arrived): it is not running, and nothing of it is left to come.
    /// </summary>
    public static bool IsActive(DownloadJob job) =>
        (job.State is DownloadState.Queued or DownloadState.Running or DownloadState.Paused) && !job.HandingOver;

    /// <summary>"1 being added to your library", after the rest of the queue's line; empty when none is.</summary>
    public static string BeingAdded(int count) => count > 0 ? $"{count} being added to your library" : "";

    /// <summary>A job whose file goes to the library now; one whose file is only being checked at the start is not counted.</summary>
    public static bool IsBeingAdded(DownloadJob job) => job.HandingOver && !job.Checking;

    /// <summary>What is still to come of a job; 0 when its size is not known.</summary>
    public static long Left(DownloadJob job) => job.BytesTotal is { } total ? Math.Max(0, total - job.BytesDone) : 0;

    public static string Speed(double bytesPerSecond) => $"{SizeText.Of((long)bytesPerSecond)}/s";

    /// <summary>"40 s", "3 min", "1 h 20 min".</summary>
    public static string Duration(double seconds)
    {
        if (seconds < 60)
            return $"{Math.Max(1, (int)Math.Round(seconds))} s";

        var minutes = (int)Math.Round(seconds / 60);
        return minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h {minutes % 60} min";
    }

    /// <summary>The line under a job in the queue.</summary>
    public static string Line(DownloadJob job) => job.State switch
    {
        DownloadState.Running when job.BytesPerSecond > 0 && job.BytesTotal is not null =>
            $"{SizeText.Of(job.BytesDone)} of {SizeText.Of(job.BytesTotal)} · {Speed(job.BytesPerSecond)} · {Duration(Left(job) / job.BytesPerSecond)} left",
        DownloadState.Running => $"{SizeText.Of(job.BytesDone)} of {SizeText.Of(job.BytesTotal)}",
        DownloadState.Queued => $"Waiting · {SizeText.Of(job.BytesTotal)}",
        DownloadState.Paused => $"Paused at {SizeText.Of(job.BytesDone)} of {SizeText.Of(job.BytesTotal)}",
        _ => job.Message ?? "",
    };

    /// <summary>The share of the bar, 0 to 100.</summary>
    public static double Percent(long done, long? total) => total is > 0 ? Math.Clamp(done * 100.0 / total.Value, 0, 100) : 0;

    /// <summary>
    /// The folder a row and the panel's question name: the one the file is in, else the one it goes to. A masked row
    /// (#65) never falls back to the path itself, which holds the file's name.
    /// </summary>
    public static string Folder(DownloadJob job, bool masked = false) =>
        job.FinalPath is { } path
            ? Path.GetDirectoryName(path) ?? (masked ? job.Request.TargetDirectory : path)
            : job.Request.TargetDirectory;

    /// <summary>
    /// A masked row's message (#65): the job's own sentence, with its file's path, the file's names, the model's name, its
    /// line ("v2.0 · Krea 2") and its address masked. A path keeps its folder ("X:\Loras\Mi…"): the row shows the folder
    /// anyway. The sentences of a failure or a hand-over can quote any of these (a path in "in use by another program", a
    /// reason from the file system or the library), so every message goes through here, not only the ones known to.
    /// </summary>
    public static string? MaskedMessage(DownloadJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (job.Message is not { } message)
            return null;

        var request = job.Request;
        var masked = NsfwMask.Name(request.Title);
        if (!string.IsNullOrEmpty(job.FinalPath))
            message = message.Replace(job.FinalPath, Path.Combine(Folder(job, masked: true), masked), StringComparison.OrdinalIgnoreCase);

        var onDisk = Path.GetFileName(job.FinalPath);
        var safe = string.IsNullOrWhiteSpace(request.FileName) ? null : DownloadNames.Safe(request.FileName);
        return NsfwMask.Scrub(message, request.Title,
            onDisk, Path.GetFileNameWithoutExtension(onDisk),
            request.FileName, Path.GetFileNameWithoutExtension(request.FileName),
            safe, Path.GetFileNameWithoutExtension(safe),
            request.Title, request.Detail, request.Url, Uri.UnescapeDataString(request.Url));
    }
}
