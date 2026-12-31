using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Engine.Captions;

namespace DiffusionNexus.Studio.Electron.Services.Engine;

/// <summary>What the pages say about a run that writes captions (#117).</summary>
internal static class CaptionWords
{
    /// <summary>What the two fields are, wherever somebody says how captions are to be written.</summary>
    public const string TriggerTip = "A made-up word that stands for what the LoRA learns. Studio puts it before every caption it writes; in a prompt it calls the LoRA up.";

    public const string MostTip = "How long a caption may be. The caption model is asked to keep to it and may go a little over. Empty: no limit.";

    /// <summary>"Writing 3 of 14 · about 44 s left".</summary>
    /// <param name="isStarting">The engine was off and is not ready yet.</param>
    public static string Progress(CaptionRun run, bool isStarting)
    {
        if (isStarting) return "The engine starts, about 20 seconds";
        if (EngineWords.At(run) is not { } at || at.Of == 1) return "Writing one caption";

        var left = run.Left is { } time && time > TimeSpan.Zero ? $" · about {EngineWords.Since(TimeSpan.FromSeconds(Math.Ceiling(time.TotalSeconds)))} left" : null;
        return $"Writing {at.Number} of {at.Of}{left}";
    }

    /// <summary>"Stopped. 1 caption written in 56 s".</summary>
    public static string Summary(CaptionRun run)
    {
        var written = Count(run, CaptionStep.Written);
        return (run.End == CaptionRunEnd.Stopped ? "Stopped. " : null)
               + (written == 0 ? "No caption was written" : $"{LibraryText.Count(written, "caption", "captions")} written in {DurationText.Of(run.Took)}");
    }

    public static int Count(CaptionRun run, CaptionStep step) => run.Entries.Count(e => e.Step == step);

    /// <summary>Whether a caption of the run can still be taken back.</summary>
    public static bool CanTakeBack(CaptionRun run) => run.Entries.Any(e => e is { Step: CaptionStep.Written, IsTakenBack: false });

    /// <summary>"12 captions taken back. 1 was changed since and stays."</summary>
    public static string TakenBack(TakenBack done) =>
        $"{LibraryText.Count(done.Back, "caption", "captions")} taken back."
        + (done.Kept == 0 ? null : done.Kept == 1 ? " 1 was changed since and stays." : $" {LibraryText.Number(done.Kept)} were changed since and stay.")
        + (done.Failed == 0 ? null : $" {LibraryText.Number(done.Failed)} could not be taken back. The Console says why.");

    /// <summary>What a picture's box says about its place in a run; null: nothing.</summary>
    /// <param name="text">What the box holds now. Once the user has another text there, the run's is history.</param>
    public static CaptionMark? Mark(CaptionRun run, CaptionEntry entry, string text) => entry.Step switch
    {
        CaptionStep.Writing => new CaptionMark(CaptionMarkKind.Writing, entry.Why is { } why ? $"Writing… {why}" : "Writing…"),
        CaptionStep.Waiting when run.End == CaptionRunEnd.None && text == entry.Target.Text => new CaptionMark(CaptionMarkKind.Waiting, "Waits its turn"),
        CaptionStep.Written when !entry.IsTakenBack && text == entry.Text => new CaptionMark(CaptionMarkKind.New, "New · saved"),
        CaptionStep.Skipped => new CaptionMark(CaptionMarkKind.Skipped, entry.Why ?? ""),
        CaptionStep.Failed when text == entry.Target.Text => new CaptionMark(CaptionMarkKind.Failed, entry.Why ?? ""),
        _ => null,
    };
}
