using System.Globalization;
using System.IO.Compression;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>
/// Copies chosen pictures with their captions out of a version, for training. A folder or ZIP file export is there as a
/// whole or not at all. A failure is a <see cref="DatasetFileException"/> with a sentence for the page.
/// </summary>
public sealed class DatasetExport(IRecycleBin bin)
{
    private const string ToolkitSubfolder = "AI-Toolkit";
    private const string ToolkitDatasetsFolder = "datasets";
    private const string ToolkitScript = "run.py";

    public static string FolderName(string dataset, int version) => $"{dataset}_V{version}";

    public static string ZipName(string dataset, int version, DateOnly day) =>
        $"{FolderName(dataset, version)}-{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.zip";

    /// <summary>
    /// Where an AI-Toolkit keeps its datasets: in the folder itself or in its <c>AI-Toolkit</c> subfolder, as the two
    /// known installers make it. Null when the folder is no AI-Toolkit.
    /// </summary>
    public static string? ToolkitDatasets(string toolkitFolder)
    {
        var nested = Path.Combine(toolkitFolder, ToolkitSubfolder);
        return new[] { nested, toolkitFolder }
            .Where(f => Directory.Exists(Path.Combine(f, ToolkitDatasetsFolder)) || File.Exists(Path.Combine(f, ToolkitScript)))
            .OrderByDescending(f => Directory.Exists(Path.Combine(f, ToolkitDatasetsFolder)))
            .Select(f => Path.Combine(f, ToolkitDatasetsFolder))
            .FirstOrDefault();
    }

    /// <summary>How many files AI-Toolkit has under this name already; 0 for a name that cannot be used.</summary>
    public static int FilesIn(string datasetsFolder, string name)
    {
        try
        {
            var folder = new DirectoryInfo(Path.Combine(datasetsFolder, name));
            return DatasetNames.WhyNot(name, []) is null && folder.Exists ? folder.EnumerateFiles().Count() : 0;
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return 0;
        }
    }

    /// <summary>Into a new folder <paramref name="name"/> below <paramref name="parent"/>, "name (2)" when that is there. Returns its path.</summary>
    public Task<string> ToFolderAsync(
        IReadOnlyList<DatasetItem> items, string parent, string name, IProgress<FileProgress>? progress, CancellationToken ct = default) =>
        RunAsync(() =>
        {
            var folder = Path.Combine(parent, name);
            for (var i = 2; Directory.Exists(folder) || File.Exists(folder); i++) folder = Path.Combine(parent, $"{name} ({i})");

            Directory.CreateDirectory(folder);
            try
            {
                Copy(items, folder, progress, ct);
            }
            catch
            {
                // Made a moment ago, and it holds only copies.
                DatasetImport.TryDeleteFolder(folder);
                throw;
            }

            return folder;
        }, ct);

    /// <summary>Into a ZIP file, which replaces one of that name only when it is complete. Returns its path.</summary>
    public Task<string> ToZipAsync(
        IReadOnlyList<DatasetItem> items, string zipPath, IProgress<FileProgress>? progress, CancellationToken ct = default) =>
        RunAsync(() =>
        {
            var temp = $"{zipPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
                {
                    // Pictures are compressed already: packing them again costs time and gains nothing.
                    Each(items, progress, ct,
                        media => archive.CreateEntryFromFile(media, Path.GetFileName(media), CompressionLevel.NoCompression),
                        (caption, name) => archive.CreateEntryFromFile(caption, name));
                }

                File.Move(temp, zipPath, overwrite: true);
            }
            finally
            {
                AtomicFile.TryDelete(temp);
            }

            return zipPath;
        }, ct);

    /// <summary>Into AI-Toolkit's datasets, under a name. Returns the folder.</summary>
    /// <param name="emptyFirst">
    /// Move what is there under that name to the Recycle Bin first. Otherwise it stays, and only pictures of the same
    /// name are replaced.
    /// </param>
    public Task<string> ToToolkitAsync(
        IReadOnlyList<DatasetItem> items, string datasetsFolder, string name, bool emptyFirst, IProgress<FileProgress>? progress,
        CancellationToken ct = default) =>
        RunAsync(async () =>
        {
            // Before the name becomes part of a path that may be emptied.
            if (WhyNotTo(items, datasetsFolder, name) is { } reason) throw new DatasetFileException(reason);

            var folder = Path.Combine(datasetsFolder, name);
            if (emptyFirst && Directory.Exists(folder) && !await bin.MoveAsync(folder, ct))
            {
                throw new DatasetFileException(
                    $"{folder} could not be moved to the Recycle Bin, so nothing was exported. A file in it may be in use.");
            }

            Directory.CreateDirectory(folder);
            Copy(items, folder, progress, ct);
            await DropOldCaptionsAsync(items, folder);
            return folder;
        }, ct);

    /// <summary>
    /// Why the pictures cannot go into AI-Toolkit under this name; null when they can. The dataset folder may be
    /// AI-Toolkit's own: the name of the dataset then means the dataset itself, and emptying that would take it away.
    /// </summary>
    public static string? WhyNotTo(IReadOnlyList<DatasetItem> items, string datasetsFolder, string name)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (DatasetNames.WhyNot(name, []) is { } reason) return reason;

        var target = Inside(Path.Combine(datasetsFolder, name));
        return items.Select(i => Inside(Path.GetDirectoryName(i.Media.Path)!)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Any(source => source.StartsWith(target, StringComparison.OrdinalIgnoreCase) || target.StartsWith(source, StringComparison.OrdinalIgnoreCase))
            ? "That is the folder of the dataset itself. Choose another name."
            : null;

        static string Inside(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
    }

    // A picture without a caption replaced one that had one: trained with the old words it would learn something wrong.
    // Not when the words also belong to a picture that stays.
    private async Task DropOldCaptionsAsync(IReadOnlyList<DatasetItem> items, string folder)
    {
        var exported = items.Select(i => i.Media.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var staying = Directory.EnumerateFiles(folder).Select(p => Path.GetFileName(p))
            .Where(n => DatasetFiles.IsMedia(n) && !exported.Contains(n))
            .Select(DatasetFiles.BaseName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in items.Where(i => !HasCaption(i)).Select(i => DatasetFiles.BaseName(i.Media.Name)).Where(n => !staying.Contains(n))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var caption = Path.Combine(folder, name + DatasetFiles.CaptionExtension);
            if (File.Exists(caption) && !await bin.MoveAsync(caption, CancellationToken.None))
            {
                throw new DatasetFileException(
                    $"The pictures were exported, but the old caption {Path.GetFileName(caption)} could not be removed there. It belongs to a picture that was replaced.");
            }
        }
    }

    private static bool HasCaption(DatasetItem item) => DatasetCaptions.HasText(new FileInfo(DatasetFiles.CaptionPath(item.Media.Path)));

    private static void Copy(IReadOnlyList<DatasetItem> items, string folder, IProgress<FileProgress>? progress, CancellationToken ct) =>
        Each(items, progress, ct,
            media => File.Copy(media, Path.Combine(folder, Path.GetFileName(media)), overwrite: true),
            (caption, name) => File.Copy(caption, Path.Combine(folder, name), overwrite: true));

    // Each picture, and its caption when it has one.
    private static void Each(
        IReadOnlyList<DatasetItem> items, IProgress<FileProgress>? progress, CancellationToken ct,
        Action<string> media, Action<string, string> caption)
    {
        var captions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var path = items[i].Media.Path;
            media(path);

            // Two pictures of one base name share a caption.
            var name = DatasetFiles.CaptionPath(items[i].Media.Name);
            if (HasCaption(items[i]) && captions.Add(name)) caption(DatasetFiles.CaptionPath(path), name);

            progress?.Report(new FileProgress(i + 1, items.Count));
        }

        ct.ThrowIfCancellationRequested();
    }

    private static Task<string> RunAsync(Func<string> export, CancellationToken ct) => RunAsync(() => Task.FromResult(export()), ct);

    private static async Task<string> RunAsync(Func<Task<string>> export, CancellationToken ct)
    {
        try
        {
            return await Task.Run(export, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            throw new DatasetFileException($"The export failed: {ex.Message}", ex);
        }
    }
}
