using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Training;

namespace DiffusionNexus.Studio.Electron.Services.Training;

/// <summary>AI-Toolkit's jobs and the user's datasets. AI-Toolkit knows nothing of NSFW, so a job is NSFW when Studio knows that it learned from an NSFW version.</summary>
internal static class TrainingJobs
{
    /// <summary>Those that were started from an NSFW version, or have its name or learn from a folder of its name, as Studio proposes and exports it. By id. Reads the versions' files.</summary>
    public static IReadOnlySet<string> OfNsfwVersions(IReadOnlyList<ToolkitJob> jobs, IReadOnlyList<Dataset> datasets)
    {
        var versions = datasets.SelectMany(d => d.Versions.Where(v => v.IsNsfw).Select(v => (d.Name, Version: v))).ToList();
        var noted = versions.SelectMany(v => TrainingFile.Read(v.Version.Folder).Trainings).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var names = versions.SelectMany(v => new[] { v.Name, DatasetExport.FolderName(v.Name, v.Version.Number), TrainingTemplate.FreeName(v.Name, v.Version.Number, []) }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return jobs.Where(j => noted.Contains(j.Id) || NamesOf(j).Any(n => names.Contains(n) || names.Contains(Regex.Replace(n, @"_\d+$", "")))).Select(j => j.Id).ToHashSet(StringComparer.Ordinal);
    }

    private static IEnumerable<string> NamesOf(ToolkitJob job) =>
        TrainingTemplate.WhyNot(job.Config) is null ? [job.Name, .. TrainingTemplate.PicturesOf(job.Config!).Select(p => Path.GetFileName(Path.TrimEndingDirectorySeparator(p)))] : [job.Name];
}
