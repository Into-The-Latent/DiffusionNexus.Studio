using System.Globalization;
using DiffusionNexus.Studio.Core.Selection;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>
/// Reads the dataset folders: the folders are the data, there is no copy of them anywhere. Reading never changes a file
/// and never makes a folder (the old app does both when a dataset is opened).
/// </summary>
public sealed class DatasetReader
{
    private const string TrainingRunsFolder = "TrainingRuns";

    /// <summary>
    /// Every dataset below the folder, by name. A dataset that cannot be read is in the list and says why. Throws
    /// <see cref="DirectoryNotFoundException"/>, or another I/O error, when the folder itself cannot be read.
    /// </summary>
    public IReadOnlyList<Dataset> ReadAll(string root, CancellationToken ct = default)
    {
        var datasets = new List<Dataset>();
        foreach (var folder in DatasetFolders(root))
        {
            ct.ThrowIfCancellationRequested();
            if (ReadDataset(folder) is { } dataset)
                datasets.Add(dataset);
        }

        return datasets;
    }

    /// <summary>One dataset by its name, in any case; null when there is none.</summary>
    public Dataset? Read(string root, string name)
    {
        // Compared with what is there rather than put into a path: the name comes out of an address.
        var folder = Directory.Exists(root)
            ? DatasetFolders(root).FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))
            : null;
        return folder is null ? null : ReadDataset(folder);
    }

    /// <summary>
    /// The pictures and videos of a version with their captions and ratings. Throws
    /// <see cref="DirectoryNotFoundException"/> when the version is gone.
    /// </summary>
    public DatasetContent ReadContent(DatasetVersion version, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        // The old app gave an old dataset its "V1": the pictures are not gone, they are in another place now.
        if (version.IsDatasetRoot && HasVersionFolders(version.Folder))
            throw new DirectoryNotFoundException($"The pictures of {version.Folder} are in version folders now.");

        var media = MediaIn(Files(version.Folder));
        var ratings = DatasetRatings.Load(version.Folder);

        // Two pictures of one base name share a caption: each file is read once.
        var captions = new Dictionary<string, (string Text, string? Error)>(StringComparer.OrdinalIgnoreCase);
        var items = new List<DatasetItem>(media.Count);
        foreach (var file in media)
        {
            ct.ThrowIfCancellationRequested();

            var baseName = DatasetFiles.BaseName(file.Name);
            if (!captions.TryGetValue(baseName, out var caption))
                captions[baseName] = caption = ReadCaption(file.FullName);

            var rating = ratings.Ratings.TryGetValue(file.Name, out var rated) ? rated
                : ratings.State == DatasetRatings.FileState.Missing ? DatasetRatings.ReadOld(file.FullName)
                : ImageRating.None;
            items.Add(new DatasetItem(ToMedia(file), caption.Text, rating, caption.Error));
        }

        return new DatasetContent(items, ratings.Error);
    }

    private static IEnumerable<DirectoryInfo> DatasetFolders(string root) =>
        new DirectoryInfo(root).EnumerateDirectories()
            .Where(d => !d.Name.StartsWith('.'))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase);

    // Null when the folder went away while the others were read.
    private static Dataset? ReadDataset(DirectoryInfo folder)
    {
        var settings = DatasetSettingsFile.Read(folder.FullName);
        try
        {
            var versions = folder.EnumerateDirectories()
                .Select(d => (Number: VersionNumber(d.Name), Folder: d))
                .Where(v => v.Number is not null)
                .OrderBy(v => v.Number)
                .Select(v => ReadVersion(v.Number!.Value, v.Folder, isRoot: false, settings))
                .ToList();
            if (versions.Count == 0)
                versions.Add(ReadVersion(1, folder, isRoot: true, settings));

            return new Dataset(folder.Name, folder.FullName, settings.Category, settings.Type, settings.Error, versions);
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Dataset(folder.Name, folder.FullName, settings.Category, settings.Type,
                $"This dataset cannot be read: {ex.Message}", []) { HasNsfwMark = settings.Error is not null || settings.NsfwVersions.Count > 0 };
        }
    }

    /// <summary>Whether a folder is a dataset with versions, or anything else that has "V1", "V2" in it.</summary>
    internal static bool HasVersionFolders(string folder) =>
        Directory.Exists(folder) && new DirectoryInfo(folder).EnumerateDirectories().Any(d => VersionNumber(d.Name) is not null);

    // "V2" in any case. Not "V02": the old app would look for it as "V2" and not find it.
    internal static int? VersionNumber(string folderName) =>
        folderName.Length > 1 && folderName[0] is 'V' or 'v'
        && int.TryParse(folderName.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
        && number.ToString(CultureInfo.InvariantCulture).Length == folderName.Length - 1
            ? number
            : null;

    private static DatasetVersion ReadVersion(int number, DirectoryInfo folder, bool isRoot, DatasetSettings settings)
    {
        var files = Files(folder.FullName);
        var media = MediaIn(files);
        var captioned = files.Where(f => DatasetFiles.IsCaption(f.Name) && DatasetCaptions.HasText(f))
            .Select(f => DatasetFiles.BaseName(f.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cover = media.FirstOrDefault(f => DatasetFiles.IsImage(f.Name)) ?? media.FirstOrDefault();
        var runs = new DirectoryInfo(Path.Combine(folder.FullName, TrainingRunsFolder));

        return new DatasetVersion(
            number, folder.FullName, isRoot,
            settings.Descriptions.GetValueOrDefault(number, ""),
            settings.IsNsfw(number),
            settings.MadeFrom.TryGetValue(number, out var from) ? from : null,
            media.Count(f => DatasetFiles.IsImage(f.Name)),
            media.Count(f => DatasetFiles.IsVideo(f.Name)),
            media.Count(f => captioned.Contains(DatasetFiles.BaseName(f.Name))),
            runs.Exists ? runs.EnumerateDirectories().Count() : 0,
            cover is null ? null : ToMedia(cover));
    }

    private static List<FileInfo> Files(string folder) => [.. new DirectoryInfo(folder).EnumerateFiles()];

    private static List<FileInfo> MediaIn(IEnumerable<FileInfo> files) =>
        [.. files.Where(f => DatasetFiles.IsMedia(f.Name)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)];

    internal static DatasetMedia ToMedia(FileInfo file)
    {
        var isVideo = DatasetFiles.IsVideo(file.Name);
        return new DatasetMedia(file.Name, file.FullName, isVideo, file.Length, file.LastWriteTimeUtc,
            isVideo ? DatasetFiles.VideoPreview(file.FullName) : null);
    }

    private static (string Text, string? Error) ReadCaption(string mediaPath)
    {
        try
        {
            return (DatasetCaptions.Read(mediaPath), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ("", $"The caption cannot be read: {ex.Message}");
        }
    }
}
