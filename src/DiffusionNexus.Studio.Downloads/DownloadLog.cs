using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Logging;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Downloads;

/// <summary>
/// The queue's lines in the log (#99): what a job did, in fixed words and numbers; its name, address and folder are details. Never called
/// under the queue's lock.
/// </summary>
internal sealed class DownloadLog(ILogger logger, TimeProvider clock)
{
    private readonly FirstOfARow _unsaved = new();

    public void Read(int jobs, string? notice)
    {
        logger.Info($"The list of downloads holds {LogText.Count(jobs, "download", "downloads")}");
        if (notice is not null)
            logger.Warning("The list of downloads could not be used as it was.", notice);
    }

    public void Added(IReadOnlyList<DownloadJob> jobs)
    {
        if (jobs.Count > 0)
            logger.Info($"{LogText.Count(jobs.Count, "download was", "downloads were")} added", LogText.List(jobs.Select(About)));
    }

    /// <summary>A transfer begins. The step ends with <see cref="Arrived"/>, <see cref="Failed"/> or <see cref="LogStep.Stopped"/>.</summary>
    public LogStep Started(DownloadJob job) => logger.Step("A download", About(job), clock, LogLevel.Information);

    public void Paused(DownloadJob job) => logger.Info("A download was paused", About(job));

    public void Resumed(DownloadJob job) => logger.Info("A download goes on", About(job));

    public void AllPaused() => logger.Info("All downloads were paused");

    public void AllResumed() => logger.Info("All downloads go on");

    /// <summary>Its file is complete.</summary>
    /// <param name="step">The transfer; null when there was none: the file was there already.</param>
    public void Arrived(LogStep? step, DownloadJob job)
    {
        if (step is not null) step.Done(SizeText.Of(job.FileSize), About(job));
        else logger.Info($"A download's file is there already ({SizeText.Of(job.FileSize)})", About(job));
    }

    /// <summary>What the file's handler answered: null when the file is where it belongs.</summary>
    public void HandedOver(DownloadJob job, string? message)
    {
        if (message is null) logger.Debug("A downloaded file was handed over", About(job));
        else logger.Warning("A downloaded file is saved, but something is left to do.", $"{message}\n{About(job)}");
    }

    /// <summary>
    /// Files that arrived earlier and cannot be reached right now: their drive is away, or another program holds them. One line for all that are
    /// found so at once.
    /// </summary>
    public void Away(IReadOnlyList<(DownloadJob Job, string Sentence)> files)
    {
        if (files.Count > 0)
            logger.Warning($"{LogText.Count(files.Count, "downloaded file", "downloaded files")} cannot be reached right now. Studio tries again.",
                LogText.List(files.Select(f => $"{f.Sentence} · {About(f.Job)}")));
    }

    public void Failed(LogStep? step, DownloadJob job, DownloadFailureKind kind, string sentence, Exception? exception)
    {
        var detail = $"{sentence}\n{About(job)}";
        if (step is not null) step.Failed(exception, detail, WordsOf(kind));
        else logger.Error($"A download failed ({WordsOf(kind)})", exception, detail);
    }

    /// <summary>"Clear finished": the rows go, the files stay.</summary>
    public void Cleared(IReadOnlyList<DownloadJob> jobs) =>
        logger.Info($"{LogText.Count(jobs.Count, "finished download was", "finished downloads were")} taken off the list", LogText.List(jobs.Select(About)));

    public void Removed(DownloadJob job) => logger.Info("A download was removed", About(job));

    public void NotRemoved(DownloadJob job, string? sentence, Exception? exception = null) =>
        logger.Warning("A download could not be removed.", $"{sentence}\n{About(job)}", exception);

    /// <summary>The list is saved every few seconds while something is downloaded: a file that is held is said once, until a save works again.</summary>
    public void Saved(string? problem)
    {
        if (problem is null) _unsaved.Worked();
        else if (_unsaved.Failed()) logger.Warning("The list of downloads could not be saved.", problem);
    }

    /// <summary>The retry of a refused save ended in a way nobody expected. The next refused save begins a new one.</summary>
    public void NotSavedAgain(Exception exception) =>
        logger.Warning("Saving the list of downloads again ended unexpectedly.", exception: exception);

    /// <summary>Why, without a name: the sentence for the user holds the drive, the folder or the site's answer.</summary>
    internal static string WordsOf(DownloadFailureKind kind) => kind switch
    {
        DownloadFailureKind.NeedsKey => "a key is needed",
        DownloadFailureKind.Refused => "the key was refused",
        DownloadFailureKind.Gone => "the file is gone from the site",
        DownloadFailureKind.NoSpace => "not enough space",
        DownloadFailureKind.FolderUnusable => "the folder cannot be used",
        DownloadFailureKind.Connection => "the connection broke off",
        DownloadFailureKind.Damaged => "the file arrived damaged",
        _ => "another reason",
    };

    private static string About(DownloadJob job) =>
        $"{job.Request.Title} · {job.Request.Kind} · from {WithoutQuery(job.Request.Url)} · to {job.FinalPath ?? job.Request.TargetDirectory}";

    /// <summary>An address without what follows its path: a query may hold a key, or a signature that is as good as one. No user part either.</summary>
    internal static string WithoutQuery(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return $"{uri.Scheme}://{uri.Authority}{uri.AbsolutePath}";

        var end = url.AsSpan().IndexOfAny('?', '#');
        return end < 0 ? url : url[..end];
    }
}
