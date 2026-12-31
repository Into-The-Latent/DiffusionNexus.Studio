using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;

namespace DiffusionNexus.Studio.Electron.Components.Pages.Datasets;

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

    /// <summary>"flux_v2 · flux · 3,000 steps · 2026-11-12".</summary>
    public static string Template(ToolkitJob job, string? whyNot)
    {
        if (whyNot is not null) return $"{job.Name}: {whyNot}";

        var facts = TrainingTemplate.FactsOf(job.Config!);
        var day = job.Created is { } at ? LibraryText.Moment(at)[..10] : null;
        return string.Join(" · ", new[] { job.Name, facts.Model, $"{LibraryText.Number(facts.Steps)} steps", day }.Where(p => !string.IsNullOrEmpty(p)));
    }

    /// <summary>What the copy does otherwise than its template, and what it takes along though nobody would think of it.</summary>
    public static IEnumerable<string> OfTemplate(TemplateFacts facts, bool hasVideo)
    {
        if (facts.IsForVideos) yield return $"This is a job for videos: AI-Toolkit then leaves pictures out{(hasVideo ? "" : ", and a training without a video fails")}.";
        if (facts.Folders > 1) yield return $"The job learns from {facts.Folders} folders of pictures. This one learns from the pictures here alone.";
        if (facts.StartsFromALora) yield return "The job does not begin anew, it goes on from another LoRA. So does this one.";
        if (facts.Uploads) yield return "The job puts its LoRA on Hugging Face at the end. This one does not.";
    }

    private static string Steps(ToolkitJob job) =>
        LibraryText.Number(job.Step) + (TrainingTemplate.WhyNot(job.Config) is null ? $" of {LibraryText.Number(TrainingTemplate.FactsOf(job.Config!).Steps)}" : "");
}
