using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using DiffusionNexus.Studio.Electron.Services.Training;

namespace DiffusionNexus.Studio.Electron.Components.Pages.Datasets;

/// <summary>The footer's cell for the trainings (#151).</summary>
/// <param name="Of">The one it is about.</param>
/// <param name="IsOver">It says how that one ended.</param>
internal sealed record TrainCell(string Lamp, string Text, string Title, Watched Of, bool IsOver);

/// <summary>What the Train step says about a training and the job it is made from (#147).</summary>
internal static class TrainWords
{
    public const string NotKnown = "Not known right now";

    /// <param name="job">Null: AI-Toolkit does not have it any more.</param>
    public static string State(ToolkitJob? job) => job?.Status switch
    {
        null => "Not in AI-Toolkit any more",
        ToolkitStatus.Queued => "Waits in AI-Toolkit's queue",
        ToolkitStatus.Running => job.Step > 0 ? $"Training · {Steps(job)}" : "Getting ready",
        ToolkitStatus.Stopping => "Stopping",
        ToolkitStatus.Stopped => job.Step > 0 ? $"Stopped at {Steps(job)}" : "Not started",
        ToolkitStatus.Completed => job.Step > 0 ? $"Finished · {LibraryText.Number(job.Step)} steps" : "Finished",
        ToolkitStatus.Error => job.Info.Length > 0 ? $"Failed: {job.Info}" : "Failed",
        _ => "In a state this Studio does not know"
    };

    /// <summary>What the footer says; it names none. Null: nothing. An end comes first, because it waits for the user; of several the failed one.</summary>
    public static TrainCell? Cell(WatchState state)
    {
        if ((state.Ended.FirstOrDefault(e => e.Job?.Status == ToolkitStatus.Error) ?? state.Ended.FirstOrDefault()) is { } over)
            return over.Job?.Status == ToolkitStatus.Error ? new("bad", "Training failed", ShowIt, over, true) : new("on", "Training finished", ShowIt, over, true);

        // One that AI-Toolkit was never asked for successfully: nobody knows how it is.
        List<Watched> open = [.. state.Open.Where(o => o.Job is not null)];
        if (open.Count == 0) return null;

        var first = open.OrderByDescending(o => Order(o.Job!)).ThenByDescending(o => Share(o.Job!)).First();
        var (lamp, text) = Now(first.Job!, open.Count);
        return state.IsSilent
            ? new("off", text, "AI-Toolkit does not answer. This is how it was when Studio last asked.", first, false)
            : new(lamp, text, ShowIt, first, false);
    }

    /// <summary>What to know before the engine takes the graphics card. Null: nothing.</summary>
    public static string? Runs(WatchState state) => !state.Open.Any(o => o.Job is { IsOnCard: true }) ? null
        : (state.IsSilent ? "A training ran on this PC when AI-Toolkit last answered." : "A training runs on this PC.") + " Captions need the graphics card too, and may end it.";

    private const string ShowIt = "Show the training";

    private static (string Lamp, string Text) Now(ToolkitJob job, int count)
    {
        var several = count > 1 ? $"{count} trainings" : null;
        return job.Status switch
        {
            ToolkitStatus.Queued => ("wait", several is null ? "Training waits" : $"{several} wait"),
            ToolkitStatus.Running => ("on", $"{several ?? "Training"}: {(job.Step > 0 ? $"step {Steps(job)}" : "getting ready")}"),
            ToolkitStatus.Stopping => ("wait", several is null ? "Training stops…" : $"{several}: one stops…"),
            _ => ("off", several ?? "Training")
        };
    }

    private static int Order(ToolkitJob job) => job.Status switch { ToolkitStatus.Running => 3, ToolkitStatus.Stopping => 2, ToolkitStatus.Queued => 1, _ => 0 };

    // How far it is, of 1.
    private static double Share(ToolkitJob job) =>
        TrainingTemplate.WhyNot(job.Config) is null && TrainingTemplate.FactsOf(job.Config!).Steps is > 0 and var steps ? (double)job.Step / steps : 0;

    /// <summary>"flux_v2 · flux · 3,000 steps · 2026-11-12".</summary>
    public static string Template(ToolkitJob job, string? whyNot)
    {
        if (whyNot is not null) return $"{job.Name}: {whyNot}";

        var facts = TrainingTemplate.FactsOf(job.Config!);
        var day = job.Created is { } at ? LibraryText.Moment(at)[..10] : null;
        return string.Join(" · ", new[] { job.Name, facts.Model, $"{LibraryText.Number(facts.Steps)} steps", day }.Where(p => !string.IsNullOrEmpty(p)));
    }

    /// <summary>What the copy does otherwise than its template, and what it takes along though nobody would think of it.</summary>
    public static IEnumerable<string> OfTemplate(TemplateFacts facts, bool hasVideo, bool hasPicture)
    {
        if (facts.IsForVideos) yield return $"This is a job for videos: AI-Toolkit then leaves pictures out{(hasVideo ? "" : ", and a training without a video fails")}.";
        if (facts.IsForBoth && !(hasVideo && hasPicture)) yield return $"The job learns from pictures and from videos, and AI-Toolkit stops when one kind is missing. There is no {(hasVideo ? "picture" : "video")} here.";
        if (facts.Folders > 1) yield return $"The job learns from {facts.Folders} folders of pictures. This one learns from the pictures here alone.";
        if (facts.StartsFromALora) yield return "The job does not begin anew, it goes on from another LoRA. So does this one.";
        if (facts.MergesALora) yield return "The job's model has another LoRA merged into it. So has this one's.";
        if (facts.HasStartPictures) yield return "The job's test pictures are made from pictures of its own. So are this one's: change them in AI-Toolkit if they do not fit.";
        if (facts.Uploads) yield return "The job puts its LoRA on Hugging Face at the end. This one does not.";
        if (facts.Reports) yield return "The job reports to Weights & Biases, with its test pictures. This one does not.";
    }

    private static string Steps(ToolkitJob job) =>
        LibraryText.Number(job.Step) + (TrainingTemplate.WhyNot(job.Config) is null ? $" of {LibraryText.Number(TrainingTemplate.FactsOf(job.Config!).Steps)}" : "");
}
