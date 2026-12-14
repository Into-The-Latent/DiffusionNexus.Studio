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
                        (caption, name) => archive.CreateEntryFromFile(caption, name),
                        _ => { });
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
            if (DatasetNames.WhyNot(name, []) is { } reason) throw new DatasetFileException(reason);

            var folder = Path.Combine(datasetsFolder, name);
            if (emptyFirst && Directory.Exists(folder) && !await bin.MoveAsync(folder, ct))
            {
                throw new DatasetFileException(
                    $"{folder} could not be moved to the Recycle Bin, so nothing was exported. A file in it may be in use.");
            }

            Directory.CreateDirectory(folder);
            Copy(items, folder, progress, ct);
            return folder;
        }, ct);

    private static void Copy(IReadOnlyList<DatasetItem> items, string folder, IProgress<FileProgress>? progress, CancellationToken ct) =>
        Each(items, progress, ct,
            media => File.Copy(media, Path.Combine(folder, Path.GetFileName(media)), overwrite: true),
            (caption, name) => File.Copy(caption, Path.Combine(folder, name), overwrite: true),
            // A caption of the picture that was replaced would be trained with the new one.
            name => File.Delete(Path.Combine(folder, name)));

    // Each picture and its caption. "noCaption" gets the name the caption would have, for a picture without one.
    private static void Each(
        IReadOnlyList<DatasetItem> items, IProgress<FileProgress>? progress, CancellationToken ct,
        Action<string> media, Action<string, string> caption, Action<string> noCaption)
    {
        var captions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var path = items[i].Media.Path;
            media(path);

            // Two pictures of one base name share a caption.
            var name = DatasetFiles.CaptionPath(items[i].Media.Name);
            if (captions.Add(name))
            {
                var file = new FileInfo(DatasetFiles.CaptionPath(path));
                if (file.Exists && file.Length > 0) caption(file.FullName, name);
                else noCaption(name);
            }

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
