using System.Globalization;
using System.IO.Compression;
using DiffusionNexus.Studio.Core.Files;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>
/// Copies chosen pictures with their captions out of a version, for training. A folder or ZIP file export is there as a
/// whole or not at all. A failure is a <see cref="DatasetFileException"/> with a sentence for the page.
/// <para>
/// What arrives is what a trainer can read (#142): captions as UTF-8, and a PNG in place of a BMP or GIF. The dataset stays as it is.
/// </para>
/// </summary>
public sealed class DatasetExport(IRecycleBin bin, IPngMaker pngs)
{
    private const string ToolkitSubfolder = "AI-Toolkit";
    private const string ToolkitDatasetsFolder = "datasets";
    private const string ToolkitScript = "run.py";
    private const string ItselfText = "That is the folder of the dataset itself. Choose another name.";

    // AI-Toolkit loads .jpg, .jpeg, .png and .webp, and leaves out any other picture without a word.
    private static readonly string[] NotForTrainers = [".bmp", ".gif"];

    public static bool BecomesPng(string path) => NotForTrainers.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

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

    /// <summary>How many files AI-Toolkit has under this name already, also in subfolders; 0 for a name that cannot be used.</summary>
    public static int FilesIn(string datasetsFolder, string name)
    {
        try
        {
            var folder = new DirectoryInfo(Path.Combine(datasetsFolder, name));
            return DatasetNames.WhyNot(name, []) is null && folder.Exists
                ? folder.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.None }).Count()
                : 0;
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return 0;
        }
    }

    /// <summary>Into a new folder <paramref name="name"/> below <paramref name="parent"/>, "name (2)" when that is there. Returns its path.</summary>
    public Task<string> ToFolderAsync(
        IReadOnlyList<DatasetItem> items, string parent, string name, IProgress<FileProgress>? progress, CancellationToken ct = default, bool isNsfw = false) =>
        RunAsync(async () =>
        {
            // Studio ends with its window: what is not whole must not have the name of what is.
            var pictures = Handover(items);
            var temp = TempIn(parent);
            try
            {
                Directory.CreateDirectory(temp);
                Copy(pictures, temp, progress, ct);
                var mark = isNsfw && IsAmongDatasets(items, parent);
                if (mark) Mark(temp);

                try
                {
                    return TakeName(temp, parent, name);
                }
                catch (Exception ex) when (AtomicFile.IsIo(ex))
                {
                    // One of the copies is open: Windows does not rename their folder then. File by file it may go.
                }

                var folder = TakeName(Directory.CreateDirectory(TempIn(parent)).FullName, parent, name);
                var placed = new List<string>();
                try
                {
                    if (mark) Mark(folder);
                    await MoveInAsync(pictures, temp, folder, replaced: null, placed);
                    return folder;
                }
                catch (Exception ex)
                {
                    if (TakeBack(folder, placed, mark)) throw;

                    throw new DatasetFileException($"{ex.Message.Replace(NothingExported, "")} Some of the files could not be taken back: look into {folder}.", ex);
                }
            }
            finally
            {
                DatasetImport.TryDeleteFolder(temp);
            }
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
                    Each(Handover(items), progress, ct,
                        picture =>
                        {
                            if (!picture.BecomesPng)
                            {
                                archive.CreateEntryFromFile(picture.Path, picture.Name, CompressionLevel.NoCompression);
                                return;
                            }

                            using var entry = archive.CreateEntry(picture.Name, CompressionLevel.NoCompression).Open();
                            MakePng(picture, entry);
                        },
                        (caption, name) =>
                        {
                            using var entry = archive.CreateEntry(name).Open();
                            entry.Write(caption);
                        });
                }

                File.Move(temp, zipPath, overwrite: true);
            }
            finally
            {
                AtomicFile.TryDelete(temp);
            }

            return zipPath;
        }, ct);

    /// <summary>
    /// Into AI-Toolkit's datasets, under a name. Returns the folder. What is there is touched only when every copy is
    /// complete, so a cancelled export leaves it as it was.
    /// </summary>
    /// <param name="emptyFirst">
    /// Move what is there under that name to the Recycle Bin first. Otherwise it stays, and only pictures of the same
    /// name are replaced.
    /// </param>
    /// <param name="isNsfw">The version is. Its copy is too, when it goes among Studio's own datasets.</param>
    public Task<string> ToToolkitAsync(
        IReadOnlyList<DatasetItem> items, string datasetsFolder, string name, bool emptyFirst, IProgress<FileProgress>? progress,
        CancellationToken ct = default, bool isNsfw = false) =>
        RunAsync(async () =>
        {
            // Before the name becomes part of a path that may be emptied.
            if (WhyNotTo(items, datasetsFolder, name) is { } reason) throw new DatasetFileException(reason);

            var pictures = Handover(items);
            var folder = Path.Combine(datasetsFolder, name);
            var temp = TempIn(datasetsFolder);
            var replaced = Path.Combine(temp, name + ", replaced");
            try
            {
                Directory.CreateDirectory(temp);
                Copy(pictures, temp, progress, ct);

                // Once more, right before anything there is touched: the name may lead to the dataset by now.
                if (WhyNotTo(items, datasetsFolder, name) is { } meanwhile) throw new DatasetFileException(meanwhile);

                var emptied = emptyFirst && Directory.Exists(folder);
                if (emptied && !await bin.MoveAsync(folder, CancellationToken.None))
                {
                    throw new DatasetFileException(
                        $"{folder} could not be moved to the Recycle Bin, so nothing was exported. A file in it may be in use.");
                }

                try
                {
                    await PutInPlaceAsync(pictures, temp, folder, replaced, isNsfw && IsAmongDatasets(items, datasetsFolder));
                }
                catch (DatasetFileException ex) when (emptied)
                {
                    throw new DatasetFileException($"{ex.Message} What was there before is in the Recycle Bin.", ex);
                }
                finally
                {
                    // The user said "replace", but nobody can know whose pictures those were. A drive without a bin takes nothing: they go then, as was said.
                    if (HasOther(replaced, folder)) await bin.MoveAsync(replaced, CancellationToken.None);
                }
            }
            finally
            {
                DatasetImport.TryDeleteFolder(temp);
            }

            return folder;
        }, ct);

    /// <summary>The same into a folder that is not there yet, for a training: AI-Toolkit learns from everything in it, so it is never mixed with something else.</summary>
    public Task<string> ToNewToolkitFolderAsync(
        IReadOnlyList<DatasetItem> items, string datasetsFolder, string name, IProgress<FileProgress>? progress, CancellationToken ct = default, bool isNsfw = false) =>
        RunAsync(() =>
        {
            if (WhyNotTo(items, datasetsFolder, name) is { } reason) throw new DatasetFileException(reason);

            var pictures = Handover(items);
            var folder = Path.Combine(datasetsFolder, name);
            var temp = TempIn(datasetsFolder);
            try
            {
                Directory.CreateDirectory(temp);
                Copy(pictures, temp, progress, ct);
                if (isNsfw && IsAmongDatasets(items, datasetsFolder)) Mark(temp);

                // Windows gives a folder no name that is taken: so whatever came meanwhile stays, and stays alone.
                AtomicFile.Patiently(() =>
                {
                    if (Directory.Exists(folder) || File.Exists(folder)) throw new DatasetFileException($"{folder} is there already. Choose another name.");
                    Directory.Move(temp, folder);
                });
                return folder;
            }
            finally
            {
                DatasetImport.TryDeleteFolder(temp);
            }
        }, ct);

    // Gives a folder of Studio's its name, or "name (2)", …: only now, because while the copies were made somebody else may have taken it. Windows gives no name twice, so whatever
    // has the name is somebody else's, whenever it came.
    private static string TakeName(string from, string parent, string name)
    {
        var folder = Path.Combine(parent, name);
        var i = 2;
        while (true)
        {
            while (Directory.Exists(folder) || File.Exists(folder)) folder = Path.Combine(parent, $"{name} ({i++})");

            try
            {
                AtomicFile.Patiently(() => Directory.Move(from, folder));
                return folder;
            }
            catch (IOException) when (Directory.Exists(folder) || File.Exists(folder))
            {
                // It came in this very moment.
            }
        }
    }

    /// <summary>
    /// Studio made the folder a moment ago, but it has had its name since then, and what somebody else has put into it is his. So only what Studio has placed goes, and the folder when nothing is left in it.
    /// </summary>
    /// <returns>False: something of Studio's is still there, or nobody can tell.</returns>
    private static bool TakeBack(string folder, IReadOnlyList<string> placed, bool isMarked)
    {
        // Patience for one file, not for each: a drive that is gone would take a quarter of an hour.
        var isLeft = false;
        foreach (var name in placed)
        {
            // Renamed, or its drive is away: what was placed is there, wherever that is now, and so has the mark to be.
            if (!Directory.Exists(folder)) return false;

            try { AtomicFile.Patiently(() => File.Delete(Path.Combine(folder, name)), isLeft ? 1 : 5); }
            catch (Exception ex) when (AtomicFile.IsIo(ex)) { isLeft = true; }
        }

        // The picture that is still there is NSFW as before.
        if (isLeft) return false;

        var settings = DatasetSettingsFile.PathIn(folder);
        if (isMarked) AtomicFile.TryDelete(settings);
        foreach (var empty in isMarked ? new[] { Path.GetDirectoryName(settings)!, folder } : [folder])
        {
            try { Directory.Delete(empty); }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                // Something of somebody else's is in it.
            }
        }

        return true;
    }

    // Whether one of the files that were taken out of the folder is another one than what has its place now.
    private static bool HasOther(string replaced, string folder)
    {
        try
        {
            if (!Directory.Exists(replaced)) return false;
            foreach (var old in Directory.GetFiles(replaced))
            {
                if (IsSame(old, Path.Combine(folder, Path.GetFileName(old)))) File.Delete(old);
            }

            return Directory.EnumerateFiles(replaced).Any();
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return true;
        }

        static bool IsSame(string old, string now)
        {
            if (new FileInfo(now) is not { Exists: true } file || file.Length != new FileInfo(old).Length) return false;

            using var one = AtomicFile.OpenRead(old);
            using var other = AtomicFile.OpenRead(now);
            Span<byte> a = new byte[64 * 1024], b = new byte[64 * 1024];
            while (one.ReadAtLeast(a, a.Length, throwOnEndOfStream: false) is > 0 and var read)
            {
                if (other.ReadAtLeast(b, b.Length, throwOnEndOfStream: false) != read || !a[..read].SequenceEqual(b[..read])) return false;
            }

            return true;
        }
    }

    private static string TempIn(string folder) => Path.Combine(folder, ".export-" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Why the pictures cannot go into AI-Toolkit under this name; null when they can. The dataset folder may be
    /// AI-Toolkit's own: the name of the dataset then means the dataset itself, and emptying that would take it away.
    /// </summary>
    public static string? WhyNotTo(IReadOnlyList<DatasetItem> items, string datasetsFolder, string name)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (DatasetNames.WhyNot(name, []) is { } reason) return reason;

        var target = Inside(Path.Combine(datasetsFolder, name));
        var isThere = Directory.Exists(target);
        foreach (var source in items.Select(i => Inside(Path.GetDirectoryName(i.Media.Path)!)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (source.StartsWith(target, StringComparison.OrdinalIgnoreCase) || target.StartsWith(source, StringComparison.OrdinalIgnoreCase)) return ItselfText;

            // The path says nothing about which folder it is: it may lead through a link, a drive made with subst, or a share.
            var isInSource = FileIdentity.HoldsFolder(source, isThere ? target : datasetsFolder);
            var holdsSource = isThere ? FileIdentity.HoldsFolder(target, source) : false;
            if (isInSource == true || holdsSource == true) return ItselfText;

            // Another version of it is not a copy either: often that is the original.
            var dataset = Path.TrimEndingDirectorySeparator(source);
            if (DatasetReader.VersionNumber(Path.GetFileName(dataset)) is not null && FileIdentity.HoldsFolder(Path.GetDirectoryName(dataset)!, isThere ? target : datasetsFolder) == true)
                return ItselfText;
            if (isThere && holdsSource is null && Directory.Exists(source)) return "Windows does not say whether that is the folder of the dataset itself. Choose another name.";
        }

        return isThere ? AnotherDataset() : null;

        // Another dataset, when both use one folder, or when a link leads there: what would be replaced is somebody's original.
        string? AnotherDataset()
        {
            try
            {
                if (DatasetReader.HasVersionFolders(target)) return "That is another dataset, with versions of its own. Choose another name.";

                var real = FileIdentity.RealFolder(target) ?? Path.TrimEndingDirectorySeparator(target);
                for (var on = real; on is not null; on = Path.GetDirectoryName(on))
                {
                    if (Directory.Exists(Path.Combine(on, ".dataset"))) return "That is another dataset. Choose another name.";
                }

                // Without a link a "V2" in AI-Toolkit's folder is only a name.
                return DatasetReader.VersionNumber(Path.GetFileName(real)) is not null
                       && !string.Equals(Path.GetDirectoryName(real), FileIdentity.RealFolder(datasetsFolder) ?? Path.TrimEndingDirectorySeparator(Path.GetFullPath(datasetsFolder)), StringComparison.OrdinalIgnoreCase)
                    ? "That is a version of another dataset. Choose another name." : null;
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                return $"That folder cannot be read: {ex.Message}";
            }
        }

        static string Inside(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
    }

    // A new folder comes as a whole. While one of the copies is open, Windows does not rename it: then file by file.
    private async Task PutInPlaceAsync(IReadOnlyList<Handed> pictures, string from, string folder, string replaced, bool mark)
    {
        if (!Directory.Exists(folder))
        {
            if (mark) Mark(from);
            try
            {
                AtomicFile.Patiently(() => Directory.Move(from, folder));
                return;
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                Directory.CreateDirectory(folder);
            }
        }

        // Before the first picture: SFW mode would show it.
        if (mark) Mark(folder);
        await MoveInAsync(pictures, from, folder, replaced);
    }

    // Whether what is put into the folder is one of Studio's datasets from then on: both apps may use one folder.
    private static bool IsAmongDatasets(IReadOnlyList<DatasetItem> items, string folder) =>
        items.Select(i => Path.GetDirectoryName(i.Media.Path)!).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(version => DatasetReader.VersionNumber(Path.GetFileName(version)) is null ? version : Path.GetDirectoryName(version))
            .Any(dataset => Path.GetDirectoryName(dataset) is { } root && FileIdentity.HoldsFolder(root, folder) == true);

    // What is made from NSFW pictures is NSFW. Without folders for versions it is version 1.
    private static void Mark(string folder) => DatasetSettingsFile.Update(folder, c => c.SetNsfw(1, true));

    // One picture after the other with its caption, so that each is whole when one of them cannot be replaced.
    /// <param name="replaced">Where the files go whose place is taken. Null: the folder is Studio's own, so what is there came from somebody else, and the export gives up.</param>
    /// <param name="placed">Gets the name of every file that has its place.</param>
    private async Task MoveInAsync(IReadOnlyList<Handed> pictures, string from, string folder, string? replaced, List<string>? placed = null)
    {
        // The words of a picture that stays are not to be removed.
        // A BMP an older Studio brought there itself is no such picture: its PNG has come in its place.
        var exported = pictures.SelectMany(p => new[] { p.Name, Path.GetFileName(p.Path) }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var staying = Directory.EnumerateFiles(folder).Select(p => Path.GetFileName(p))
            .Where(n => DatasetFiles.IsMedia(n) && !exported.Contains(n))
            .Select(DatasetFiles.BaseName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < pictures.Count; i++)
        {
            var name = pictures[i].Name;
            var caption = DatasetFiles.CaptionPath(name);
            var old = Path.Combine(folder, caption);
            try
            {
                // Both or none: a new picture with the words of the old one would be trained like that.
                var names = File.Exists(Path.Combine(from, caption)) ? new[] { caption, name } : [name];
                MoveTogether(names, from, folder, replaced, placed);

                var hasOld = names.Length == 1 && !pictures[i].HasCaption && !staying.Contains(DatasetFiles.BaseName(name)) && File.Exists(old);
                if (hasOld && replaced is null) throw new IOException($"{caption} is there already.");

                if (hasOld && !await bin.MoveAsync(old, CancellationToken.None))
                {
                    // It replaced a picture that had words: trained with them it would learn something wrong.
                    throw new IOException($"its old caption {caption} is still there and could not be removed");
                }
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                throw new DatasetFileException(
                    replaced is null ? $"{name} could not be put into its place: {ex.Message}{NothingExported}" : $"{i} of {pictures.Count} exported into {folder}, then it stopped at {name}: {ex.Message}", ex);
            }
        }
    }

    private const string NothingExported = " Nothing was exported.";

    private static void MoveTogether(IReadOnlyList<string> names, string from, string folder, string? replaced, List<string>? placed)
    {
        var aside = new List<string>();
        var moved = new List<string>();
        try
        {
            foreach (var name in names.Where(n => File.Exists(Path.Combine(folder, n))))
            {
                if (replaced is null) throw new IOException($"{name} is there already.");

                Directory.CreateDirectory(replaced);
                AtomicFile.Patiently(() => File.Move(Path.Combine(folder, name), Path.Combine(replaced, name), overwrite: true));
                aside.Add(name);
            }

            foreach (var name in names)
            {
                try { AtomicFile.Patiently(() => File.Move(Path.Combine(from, name), Path.Combine(folder, name))); }
                catch (IOException) when (replaced is null && File.Exists(Path.Combine(folder, name))) { throw new IOException($"{name} is there already."); }

                moved.Add(name);
                placed?.Add(name);
            }
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            foreach (var name in moved)
            {
                AtomicFile.TryDelete(Path.Combine(folder, name));

                // What comes under this name from now on is somebody else's.
                if (Directory.Exists(folder) && !File.Exists(Path.Combine(folder, name))) placed?.Remove(name);
            }
            foreach (var name in aside) AtomicFile.Patiently(() => File.Move(Path.Combine(replaced!, name), Path.Combine(folder, name), overwrite: true));
            throw;
        }
    }

    // A picture as it arrives.
    private static List<Handed> Handover(IReadOnlyList<DatasetItem> items)
    {
        var names = items.Select(i => Path.GetDirectoryName(i.Media.Path)!).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(folder => folder, PngNames, StringComparer.OrdinalIgnoreCase);
        List<Handed> pictures =
        [
            .. items.Select(i => new Handed(
                i.Media.Path, names[Path.GetDirectoryName(i.Media.Path)!].GetValueOrDefault(i.Media.Name) ?? i.Media.Name,
                DatasetCaptions.HasText(new FileInfo(DatasetFiles.CaptionPath(i.Media.Path)))))
        ];

        // A folder of WSL or of a network drive can hold both. Where they go the second would replace the first.
        var same = pictures.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        return same is null ? pictures
            : throw new DatasetFileException($"{string.Join(" and ", same.Select(p => Path.GetFileName(p.Path)))} are one name to Windows. Rename one of them, then export again. Nothing was exported.");
    }

    // What each BMP and GIF of a folder is called as a PNG: its own name, or another one beside a picture of that name. All of the folder count, not the chosen ones alone:
    // with other ratings chosen the next time, the BMP would else take the name of the PNG it had stood beside, and replace it at the trainer.
    private static Dictionary<string, string> PngNames(string folder)
    {
        string[] pictures = [.. Directory.EnumerateFiles(folder).Select(p => Path.GetFileName(p)).Where(DatasetFiles.IsMedia).Order(StringComparer.OrdinalIgnoreCase)];

        // Without their endings: the caption goes by that.
        var taken = pictures.Where(n => !BecomesPng(n)).Select(DatasetFiles.BaseName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return pictures.Where(BecomesPng).ToDictionary(n => n, n => Free(n) + ".png", StringComparer.Ordinal);

        string Free(string name)
        {
            var plain = DatasetFiles.BaseName(name);
            var free = plain;
            for (var n = 1; !taken.Add(free); n++) free = $"{plain}_{Path.GetExtension(name)[1..].ToLowerInvariant()}{(n == 1 ? "" : $"_{n}")}";
            return free;
        }
    }

    private void Copy(IReadOnlyList<Handed> pictures, string folder, IProgress<FileProgress>? progress, CancellationToken ct) =>
        Each(pictures, progress, ct,
            picture =>
            {
                var target = Path.Combine(folder, picture.Name);
                if (!picture.BecomesPng)
                {
                    AtomicFile.Copy(picture.Path, target, overwrite: true);
                    return;
                }

                using var png = File.Create(target);
                MakePng(picture, png);
            },
            (caption, name) => File.WriteAllBytes(Path.Combine(folder, name), caption));

    private void MakePng(Handed picture, Stream png)
    {
        try
        {
            pngs.Make(picture.Path, png);
        }
        catch (InvalidDataException ex)
        {
            throw new DatasetFileException($"{Path.GetFileName(picture.Path)} cannot be made into a PNG file, which trainers need: {ex.Message} Nothing was exported.", ex);
        }
    }

    // Each picture, and its caption when it has one.
    private static void Each(
        IReadOnlyList<Handed> pictures, IProgress<FileProgress>? progress, CancellationToken ct,
        Action<Handed> media, Action<byte[], string> caption)
    {
        var captions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < pictures.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var picture = pictures[i];
            media(picture);

            // Two pictures of one base name share a caption.
            var name = DatasetFiles.CaptionPath(picture.Name);
            if (picture.HasCaption && captions.Add(name))
            {
                try
                {
                    caption(DatasetCaptions.ReadAsUtf8(picture.Path), name);
                }
                catch (InvalidDataException ex)
                {
                    throw new DatasetFileException($"{Path.GetFileName(DatasetFiles.CaptionPath(picture.Path))} cannot be read as text: {ex.Message} Nothing was exported.", ex);
                }
            }

            progress?.Report(new FileProgress(i + 1, pictures.Count));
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
        catch (Exception ex) when (ex is not (DatasetFileException or OperationCanceledException))
        {
            // Pictures come from anywhere, and what reads them may throw anything. The window has to outlive it.
            throw new DatasetFileException($"The export failed: {ex.Message}", ex);
        }
    }

    /// <param name="Name">What it is called where it arrives.</param>
    private sealed record Handed(string Path, string Name, bool HasCaption)
    {
        public bool BecomesPng => DatasetExport.BecomesPng(Path);
    }
}
