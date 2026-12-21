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

    // A masked row's messages (#65 review round 2): fixed sentences without a variable, by the job's state and kind.
    public const string MaskedNeedsKey = "A key is needed for this download. Add one in Settings.";
    public const string MaskedRefused = "The site refused this download. Switch to NSFW mode to read why.";
    public const string MaskedGone = "This file is no longer there.";
    public const string MaskedDamaged = "The file arrived damaged and was removed. \"Try again\" downloads it again.";
    public const string MaskedNoSpace = "Not enough room on the drive. Switch to NSFW mode to read how much is needed.";
    public const string MaskedFolderUnusable = "The folder cannot be written to. Switch to NSFW mode to read which.";
    public const string MaskedConnection = "The connection broke off. What is there is kept; \"Try again\" goes on from it.";
    // Not "the download failed" (review round 3): a removal or a stop that did not finish has this kind too, and its
    // one way on is "Remove", not "Try again".
    public const string MaskedFailed = "Something went wrong with this download. Switch to NSFW mode to read what.";
    public const string MaskedHandOver = "The file is saved, but something is left to do. Switch to NSFW mode to read what.";
    public const string MaskedOther = "Switch to NSFW mode to read this message.";

    /// <summary>
    /// A masked row's message (#65 review round 2): never the job's own text, which may quote the model in any spelling (a
    /// path, a reason from the transport, the file system or the library), but Studio's fixed sentence for the job's state
    /// and kind of failure; where the real sentence holds numbers or a reason, the fixed one says to switch to NSFW mode to
    /// read it. A finished job with an open hand-over is saved but not where it belongs yet; any other finished job's message
    /// (a file gone since, a removal that could not be saved) gets the neutral sentence. Null without a message.
    /// </summary>
    public static string? MaskedMessage(DownloadJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (job.Message is null)
            return null;

        return job.State switch
        {
            DownloadState.Failed => job.Failure switch
            {
                DownloadFailureKind.NeedsKey => MaskedNeedsKey,
                DownloadFailureKind.Refused => MaskedRefused,
                DownloadFailureKind.Gone => MaskedGone,
                DownloadFailureKind.Damaged => MaskedDamaged,
                DownloadFailureKind.NoSpace => MaskedNoSpace,
                DownloadFailureKind.FolderUnusable => MaskedFolderUnusable,
                DownloadFailureKind.Connection => MaskedConnection,
                _ => MaskedFailed,
            },
            DownloadState.Done when job.HandOverOpen => MaskedHandOver,
            _ => MaskedOther,
        };
    }
}
