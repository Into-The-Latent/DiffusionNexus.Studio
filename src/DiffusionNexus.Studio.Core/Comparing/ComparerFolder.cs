using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Comparing;

/// <summary>What was found for one side of the comparer.</summary>
/// <param name="Pictures">By name, those of one name by path.</param>
/// <param name="Videos">How many videos were left out.</param>
public sealed record ComparerRead(IReadOnlyList<DatasetMedia> Pictures, int Videos)
{
    /// <summary>The files and folders among the asked ones that are gone or cannot be read.</summary>
    public IReadOnlyList<string> NotRead { get; init; } = [];
}

/// <summary>Finds the pictures the comparer shows (#113). What a picture is says <see cref="DatasetFiles"/>. Reading changes nothing.</summary>
public static class ComparerFolder
{
    /// <summary>The pictures directly in a folder. Throws the folder's own error when it is gone or cannot be read.</summary>
    public static ComparerRead Read(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return Sort(FilesIn(folder));
    }

    /// <summary>
    /// The pictures among these files, and those directly in these folders, each once. A path that is gone, or a folder that cannot be read, takes
    /// nothing from the others: it is in <see cref="ComparerRead.NotRead"/>.
    /// </summary>
    public static ComparerRead ReadPaths(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var files = new List<FileInfo>();
        var notRead = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                if (Directory.Exists(path)) files.AddRange(FilesIn(path));
                else if (new FileInfo(path) is { Exists: true } file) files.Add(file);
                else notRead.Add(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                notRead.Add(path);
            }
        }

        return Sort(files.DistinctBy(f => f.FullName, StringComparer.OrdinalIgnoreCase)) with { NotRead = [.. notRead.Distinct(StringComparer.OrdinalIgnoreCase)] };
    }

    private static List<FileInfo> FilesIn(string folder) => [.. new DirectoryInfo(folder).EnumerateFiles()];

    private static ComparerRead Sort(IEnumerable<FileInfo> files)
    {
        var media = files.Where(f => DatasetFiles.IsMedia(f.Name) && !DatasetFiles.IsMacExtra(f.Name)).ToList();
        return new ComparerRead(
            [
                .. media.Where(f => DatasetFiles.IsImage(f.Name))
                    .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.FullName, StringComparer.OrdinalIgnoreCase)
                    .Select(f => new DatasetMedia(f.Name, f.FullName, false, f.Length, f.LastWriteTimeUtc, null))
            ],
            media.Count(f => DatasetFiles.IsVideo(f.Name)));
    }
}
