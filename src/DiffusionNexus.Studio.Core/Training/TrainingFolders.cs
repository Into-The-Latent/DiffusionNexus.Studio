using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Training;

/// <summary>What Studio looks at and takes away in AI-Toolkit's two folders (#147).</summary>
public static class TrainingFolders
{
    /// <summary>
    /// The names no new training may have: those of the jobs, and whatever lies in the two folders, because AI-Toolkit goes on from what it finds there, also when the job is gone.
    /// Throws <see cref="ToolkitException"/> when a folder cannot be read.
    /// </summary>
    public static IReadOnlyCollection<string> Taken(IEnumerable<ToolkitJob> jobs, ToolkitFolders folders)
    {
        ArgumentNullException.ThrowIfNull(folders);

        var taken = jobs.Select(j => j.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in new[] { folders.Output, folders.Datasets })
        {
            try
            {
                taken.UnionWith(Directory.EnumerateFileSystemEntries(folder).Select(p => Path.GetFileName(p)));
            }
            catch (DirectoryNotFoundException)
            {
                // AI-Toolkit makes it with its first job.
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                throw new ToolkitException(ToolkitProblem.Refused, $"AI-Toolkit's folder {folder} cannot be read right now.", ex);
            }
        }

        return taken;
    }

    /// <summary>Deletes the copies Studio made a moment ago for a training that did not start.</summary>
    /// <returns>Why they are still there; null: they are gone.</returns>
    public static Exception? TakeAway(string pictures)
    {
        try
        {
            if (Directory.Exists(pictures)) AtomicFile.Patiently(() => Directory.Delete(pictures, recursive: true));
            return null;
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return ex;
        }
    }
}
