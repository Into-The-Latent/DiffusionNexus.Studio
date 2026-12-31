using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Training;

namespace DiffusionNexus.Studio.Electron.Services.Training;

/// <summary>AI-Toolkit's jobs and the user's datasets. AI-Toolkit knows nothing of NSFW, so a job is NSFW when Studio knows that it learned from an NSFW version.</summary>
internal static class TrainingJobs
{
    /// <summary>Those that were started from an NSFW version, learn from its folder, or have its name or learn from a folder of its name, as Studio proposes and exports it. By id. Reads the versions' files.</summary>
    public static IReadOnlySet<string> OfNsfwVersions(IReadOnlyList<ToolkitJob> jobs, IReadOnlyList<Dataset> datasets)
    {
        var versions = datasets.SelectMany(d => d.Versions.Where(v => v.IsNsfw).Select(v => (d.Name, Version: v))).ToList();
        var noted = versions.SelectMany(v => TrainingFile.Read(v.Version.Folder).Trainings).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var names = versions.SelectMany(v => new[] { v.Name, DatasetExport.FolderName(v.Name, v.Version.Number), TrainingTemplate.FreeName(v.Name, v.Version.Number, []) }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return jobs.Where(IsOne).Select(j => j.Id).ToHashSet(StringComparer.Ordinal);

        bool IsOne(ToolkitJob job)
        {
            // Of one that is no template too: it is in the list with its name.
            var pictures = TrainingTemplate.PicturesOf(job.Config);
            return noted.Contains(job.Id)
                || pictures.Any(p => versions.Exists(v => FolderPaths.Same(p, v.Version.Folder) || FolderPaths.IsInside(p, v.Version.Folder)))
                || pictures.Select(p => Path.GetFileName(Path.TrimEndingDirectorySeparator(p))).Append(job.Name).Any(n => names.Contains(n) || names.Contains(Regex.Replace(n, @"_\d+$", "")));
        }
    }
}
