using System.IO.Compression;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>Unpacks the pictures, videos and captions of a ZIP file into a folder of Studio's own.</summary>
internal static class DatasetZip
{
    /// <summary>What was unpacked.</summary>
    /// <param name="Files">Each file with the name it had in the archive.</param>
    /// <param name="Unreadable">Entries that could not be unpacked.</param>
    internal sealed record Content(IReadOnlyList<(string Path, string EntryName)> Files, int Other, int Unreadable);

    /// <summary>
    /// Throws an I/O error or <see cref="InvalidDataException"/> when the archive cannot be opened. Each folder of the
    /// archive gets a folder of its own, so two pictures of one name keep their own captions.
    /// </summary>
    internal static Content Extract(string zipPath, string targetFolder, CancellationToken ct)
    {
        Directory.CreateDirectory(targetFolder);
        var inside = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetFolder)) + Path.DirectorySeparatorChar;

        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<(string, string)>();
        int other = 0, unreadable = 0;
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();

            var (folder, name) = Split(entry.FullName);
            if (name.Length == 0 || DatasetFiles.IsMacExtra(entry.FullName)) continue; // a folder
            if (!DatasetFiles.IsMedia(name) && !DatasetFiles.IsCaption(name))
            {
                other++;
                continue;
            }

            if (!folders.TryGetValue(folder, out var target))
                folders[folder] = target = Directory.CreateDirectory(Path.Combine(targetFolder, folders.Count.ToString())).FullName;

            try
            {
                // The name is only the last part of the entry's, so it cannot lead out of the folder. Checked all the
                // same: an archive is somebody else's work.
                var path = Path.GetFullPath(Path.Combine(target, name));
                if (!path.StartsWith(inside, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(entry.FullName);

                entry.ExtractToFile(path);
                files.Add((path, entry.FullName));
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex) || ex is InvalidDataException or ArgumentException or NotSupportedException)
            {
                // One broken entry must not cost the rest of the archive.
                unreadable++;
            }
        }

        return new Content(files, other, unreadable);
    }

    // Both slashes: an archive made on another system may carry either, and Windows takes both. "C:evil.png" is a name
    // with a drive in front.
    private static (string Folder, string Name) Split(string entryName)
    {
        var normalized = entryName.Replace('\\', '/');
        var slash = normalized.LastIndexOf('/');
        var name = normalized[(slash + 1)..];
        return (slash > 0 ? normalized[..slash] : "", name[(name.LastIndexOf(':') + 1)..].Trim());
    }
}
