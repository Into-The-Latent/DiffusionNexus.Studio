using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Training;

namespace DiffusionNexus.Studio.Electron.Services.Training;

/// <summary>AI-Toolkit's jobs and the user's datasets. AI-Toolkit knows nothing of NSFW, so a job is NSFW when Studio knows that it learned from an NSFW version.</summary>
internal static class TrainingJobs
{
    /// <summary>
    /// Those that were started from an NSFW version, learn from its folder, or have its name, or that of a training of it, or learn from a folder of such a name, as Studio proposes and exports it and as a clone in
    /// AI-Toolkit keeps it. Reads the versions' files.
    /// </summary>
    /// <returns>By id. Unsure: the trainings of one of these versions cannot be read, so every job is among them that is not known to be another version's.</returns>
    public static (IReadOnlySet<string> Ids, bool IsUnsure) OfNsfwVersions(IReadOnlyList<ToolkitJob> jobs, IReadOnlyList<Dataset> datasets)
    {
        var versions = datasets.SelectMany(d => d.Versions.Where(v => v.IsNsfw).Select(v => (d.Name, Version: v))).ToList();
        var kept = versions.Select(v => TrainingFile.Read(v.Version.Folder)).ToList();
        var isUnsure = kept.Exists(k => k.Problem is not null);
        var noted = kept.SelectMany(k => k.Trainings).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var safe = !isUnsure ? [] : datasets.SelectMany(d => d.Versions).Where(v => !v.IsNsfw).SelectMany(v => TrainingFile.Read(v.Folder).Trainings).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var names = versions.SelectMany(v => new[] { v.Name, DatasetExport.FolderName(v.Name, v.Version.Number), TrainingTemplate.FreeName(v.Name, v.Version.Number, []) })
            .Concat(kept.SelectMany(k => k.Trainings).Select(t => t.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (jobs.Where(j => IsOne(j) || (isUnsure && !safe.Contains(j.Id))).Select(j => j.Id).ToHashSet(StringComparer.Ordinal), isUnsure);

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
