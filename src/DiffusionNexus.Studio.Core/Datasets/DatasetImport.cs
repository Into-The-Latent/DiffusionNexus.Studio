using DiffusionNexus.Studio.Core.Files;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Selection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>What to do with a picture whose name is taken.</summary>
public enum NameClash
{
    /// <summary>It takes the place of the one that is there, which goes to the Recycle Bin.</summary>
    Override,

    /// <summary>Both stay: the new one gets another name. For a caption on its own: the old one stays.</summary>
    Rename,

    /// <summary>The new one is not added.</summary>
    Ignore
}

/// <summary>One picture or video to add, with its caption.</summary>
/// <param name="MediaPath">Null for a caption on its own, meant for a picture the version has already.</param>
/// <param name="Origin">What the user knows it as: its path, or "pictures.zip » folder/cat.png".</param>
public sealed record ImportFile(string? MediaPath, string? CaptionPath, string Origin)
{
    /// <summary>Pictures of one source and base name belong together and keep one name between them.</summary>
    internal string Pair { get; init; } = "";

    /// <summary>There are words in its caption file. An empty one is none, as everywhere.</summary>
    public bool HasCaption { get; init; }

    internal string BaseName => DatasetFiles.BaseName(MediaPath ?? CaptionPath!);
}

/// <summary>A picture whose name the version has already.</summary>
public sealed class ImportClash(ImportFile file, DatasetMedia existing)
{
    public ImportFile File { get; } = file;

    public DatasetMedia Existing { get; } = existing;

    /// <summary>The user's choice. Until they make one: the one that loses nothing.</summary>
    public NameClash Choice { get; set; } = NameClash.Rename;
}

/// <summary>What an import will do. Disposing it deletes the unpacked ZIP files.</summary>
public sealed class ImportPlan : IDisposable
{
    internal string? TempFolder { get; init; }

    public required IReadOnlyList<ImportFile> New { get; init; }

    public required IReadOnlyList<ImportClash> Clashes { get; init; }

    /// <summary>Captions for pictures the version has and that have none yet.</summary>
    public required IReadOnlyList<ImportFile> CaptionsOnly { get; init; }

    /// <summary>Caption files that belong to no picture here: left out.</summary>
    public required int OrphanCaptions { get; init; }

    /// <summary>Files that are neither picture, video nor caption: left out.</summary>
    public required int OtherFiles { get; init; }

    /// <summary>Files, folders or ZIP files that could not be read.</summary>
    public required int Unreadable { get; init; }

    /// <summary>Folders inside the given ones: nobody looks into them.</summary>
    public int SubFolders { get; init; }

    /// <summary>The pictures and videos of <see cref="New"/> as they are on the disk now, to be shown. Reads the disk. One that cannot be read is left out.</summary>
    public IReadOnlyList<DatasetMedia> ReadNew()
    {
        List<DatasetMedia> media = [];
        foreach (var path in New.Select(f => f.MediaPath!))
        {
            try
            {
                media.Add(DatasetReader.ToMedia(new FileInfo(path)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The import says so when it comes to it.
            }
        }

        return media;
    }

    public void Dispose()
    {
        if (TempFolder is not null) DatasetImport.TryDeleteFolder(TempFolder);
    }
}

/// <param name="Added">Pictures and captions that are new in the version.</param>
/// <param name="Replaced">Pictures and captions that took the place of another.</param>
/// <param name="Failed">What could not be added, each with its reason.</param>
/// <param name="Cancelled">The user stopped it. What is counted has arrived and stays.</param>
public sealed record ImportResult(int Added, int Replaced, int Ignored, IReadOnlyList<string> Failed, bool Cancelled)
{
    /// <summary>
    /// The source paths of the pictures and videos that are in the version now, under whatever name: added, or in the place of another.
    /// Whoever moves files takes away these and no others (#80). Not what was ignored, failed or not reached, and no caption.
    /// </summary>
    public IReadOnlyList<string> Arrived { get; init; } = [];
}

/// <summary>Adds pictures to a version in two steps: look what would clash, then do it. The originals are only read.</summary>
/// <param name="tempRoot">Studio's own folder ZIP files are unpacked in.</param>
/// <param name="logger">Null: nothing is written.</param>
public sealed class DatasetImport(DatasetEditor editor, string tempRoot, ILogger<DatasetImport>? logger = null)
{
    private readonly ILogger _log = logger ?? NullLogger<DatasetImport>.Instance;

    private static readonly TimeSpan LeftoverAge = TimeSpan.FromDays(2);

    private sealed record Source(string Path, string Origin)
    {
        public string Folder => System.IO.Path.GetDirectoryName(Path)!;

        public string BaseName => DatasetFiles.BaseName(Path);
    }

    /// <summary>
    /// Finds the pictures in the given files, folders (without their subfolders) and ZIP files, and compares their names
    /// with the version's. Nothing is added yet.
    /// </summary>
    /// <param name="version">Null: one that is still to be made, and has nothing in it.</param>
    public Task<ImportPlan> PlanAsync(DatasetVersion? version, IReadOnlyList<string> paths, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var place = version?.Folder ?? "for a new dataset";

        return Task.Run(() =>
        {
            var step = _log.Step("Looking at files for a dataset", place);
            DeleteLeftovers();
            var temp = Path.Combine(tempRoot, Guid.NewGuid().ToString("N"));
            try
            {
                var problems = new List<string>();
                var plan = Plan(version, paths, temp, problems, ct);
                step.Done(
                    $"{plan.New.Count} new, {plan.Clashes.Count} with a name that is taken, {plan.CaptionsOnly.Count} captions alone, {plan.OrphanCaptions + plan.OtherFiles} left out, {plan.Unreadable} not readable",
                    LogText.List([place, .. problems]), plan.Unreadable > 0 ? LogLevel.Warning : LogLevel.Information);
                return plan;
            }
            catch (Exception ex)
            {
                if (ex is OperationCanceledException) step.Stopped();
                else step.Failed(ex, place);
                TryDeleteFolder(temp);
                if (AtomicFile.IsIo(ex)) throw new DatasetFileException($"The files could not be added: {ex.Message}", ex);
                throw;
            }
        }, ct);
    }

    /// <summary>Adds the files as planned and chosen. One that fails is named in the result, and the others still arrive.</summary>
    public Task<ImportResult> RunAsync(
        DatasetVersion version, ImportPlan plan, IProgress<FileProgress>? progress, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(plan);

        // Not cancelled through the lock's token: what has arrived must be reported.
        return LoggedAsync(version, () => editor.LockedAsync(DatasetEditor.DatasetFolder(version), () =>
        {
            DatasetEditor.ThrowIfMoved(version);
            return new Run(editor, version.Folder, plan, progress).RunAsync(ct);
        }, "The files could not be added", CancellationToken.None));
    }

    private async Task<ImportResult> LoggedAsync(DatasetVersion version, Func<Task<ImportResult>> run)
    {
        var step = _log.Step("Adding files to a dataset", version.Folder);
        try
        {
            var result = await run().ConfigureAwait(false);
            var counts = $"{result.Added} added, {result.Replaced} replaced, {result.Ignored} ignored, {result.Failed.Count} failed";
            var detail = LogText.List([version.Folder, .. result.Failed]);
            if (result.Cancelled) step.Stopped(counts, detail);
            else step.Done(counts, detail, result.Failed.Count > 0 ? LogLevel.Warning : LogLevel.Information);
            return result;
        }
        catch (Exception ex)
        {
            step.Failed(ex, version.Folder);
            throw;
        }
    }

    private static ImportPlan Plan(DatasetVersion? version, IReadOnlyList<string> paths, string temp, List<string> problems, CancellationToken ct)
    {
        var existing = (version is null ? [] : new DirectoryInfo(version.Folder).EnumerateFiles())
            .Where(f => DatasetFiles.IsMedia(f.Name))
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToLookup(f => DatasetFiles.BaseName(f.Name), StringComparer.OrdinalIgnoreCase);

        var (sources, other, unreadable, folders) = Collect(paths, temp, problems, ct);
        var media = sources.Where(s => DatasetFiles.IsMedia(s.Path)).ToList();
        var captions = sources.Where(s => DatasetFiles.IsCaption(s.Path)).ToList();

        // A caption belongs to the picture beside it; one without, to the only picture of its name anywhere in the batch.
        var captionOf = new Dictionary<string, Source>(StringComparer.OrdinalIgnoreCase);
        var alone = new List<Source>();
        foreach (var caption in captions)
        {
            var beside = media.Where(m => SameName(m, caption) && SameFolder(m, caption)).ToList();
            foreach (var m in beside) captionOf[m.Path] = caption;
            if (beside.Count == 0) alone.Add(caption);
        }

        foreach (var caption in alone.ToList())
        {
            if (media.Where(m => SameName(m, caption)).ToList() is not [var only] || !captionOf.TryAdd(only.Path, caption)) continue;
            alone.Remove(caption);
        }

        var added = new List<ImportFile>();
        var clashes = new List<ImportClash>();
        foreach (var source in media)
        {
            var file = new ImportFile(source.Path, captionOf.GetValueOrDefault(source.Path)?.Path, source.Origin)
            {
                Pair = source.Folder + "|" + source.BaseName.ToUpperInvariant(),
                HasCaption = captionOf.TryGetValue(source.Path, out var words) && DatasetCaptions.HasText(new FileInfo(words.Path))
            };
            var taken = existing[source.BaseName].ToList();
            if (taken.Count == 0)
            {
                added.Add(file);
                continue;
            }

            var same = taken.FirstOrDefault(t => string.Equals(t.Extension, Path.GetExtension(source.Path), StringComparison.OrdinalIgnoreCase));
            clashes.Add(new ImportClash(file, ToMedia(same ?? taken[0])));
        }

        var captionsOnly = new List<ImportFile>();
        var orphans = 0;
        foreach (var caption in alone)
        {
            if (existing[caption.BaseName].FirstOrDefault() is not { } picture)
            {
                orphans++;
                continue;
            }

            var file = new ImportFile(null, caption.Path, caption.Origin);
            var inVersion = DatasetCaptions.Read(picture.FullName);
            if (inVersion.Length == 0) captionsOnly.Add(file);
            else if (inVersion != ReadCaption(caption.Path)) clashes.Add(new ImportClash(file, ToMedia(picture)));
        }

        return new ImportPlan
        {
            TempFolder = temp, New = added, Clashes = clashes, CaptionsOnly = captionsOnly,
            OrphanCaptions = orphans, OtherFiles = other, Unreadable = unreadable, SubFolders = folders
        };
    }

    // Every file that could be added, with the folders and ZIP files opened. Problems: what could not be read, and why, for the log.
    private static (List<Source> Sources, int Other, int Unreadable, int SubFolders) Collect(
        IReadOnlyList<string> paths, string temp, List<string> problems, CancellationToken ct)
    {
        var sources = new List<Source>();
        int other = 0, unreadable = 0, archives = 0, folders = 0;
        foreach (var path in paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            if (Directory.Exists(path))
            {
                try
                {
                    foreach (var file in Directory.EnumerateFiles(path).Order(StringComparer.OrdinalIgnoreCase)) Take(file);
                    folders += Directory.EnumerateDirectories(path).Count(f => !Path.GetFileName(f).StartsWith('.'));
                }
                catch (Exception ex) when (AtomicFile.IsIo(ex))
                {
                    unreadable++;
                    problems.Add($"{path}: {ex.Message}");
                }
            }
            else if (File.Exists(path))
            {
                Take(path);
            }
            else
            {
                unreadable++;
                problems.Add($"{path}: not there");
            }
        }

        return ([.. sources.DistinctBy(s => s.Path, StringComparer.OrdinalIgnoreCase)], other, unreadable, folders);

        void Take(string file)
        {
            if (DatasetFiles.IsMacExtra(Path.GetFileName(file))) return;

            if (DatasetFiles.IsMedia(file) || DatasetFiles.IsCaption(file))
            {
                sources.Add(new Source(file, file));
            }
            else if (string.Equals(Path.GetExtension(file), ".zip", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var content = DatasetZip.Extract(file, Path.Combine(temp, (archives++).ToString()), ct);
                    sources.AddRange(content.Files.Select(f => new Source(f.Path, $"{Path.GetFileName(file)} » {f.EntryName}")));
                    other += content.Other;
                    unreadable += content.Unreadable;
                    if (content.Unreadable > 0) problems.Add($"{file}: {content.Unreadable} files in it could not be unpacked");
                }
                catch (Exception ex) when (AtomicFile.IsIo(ex) || ex is InvalidDataException)
                {
                    unreadable++;
                    problems.Add($"{file}: {ex.Message}");
                }
            }
            else
            {
                other++;
            }
        }
    }

    private static bool SameName(Source a, Source b) => string.Equals(a.BaseName, b.BaseName, StringComparison.OrdinalIgnoreCase);

    private static bool SameFolder(Source a, Source b) => string.Equals(a.Folder, b.Folder, StringComparison.OrdinalIgnoreCase);

    private static DatasetMedia ToMedia(FileInfo file) =>
        new(file.Name, file.FullName, DatasetFiles.IsVideo(file.Name), file.Length, file.LastWriteTimeUtc, null);

    // Null when it cannot be read: then it is asked about like any other difference.
    private static string? ReadCaption(string path)
    {
        try
        {
            return DatasetCaptions.Read(path);
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return null;
        }
    }

    internal static void TryDeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            // A leftover goes with one of the next imports.
        }
    }

    // Unpacked files of an import that Studio did not live to clean up.
    private void DeleteLeftovers()
    {
        try
        {
            if (!Directory.Exists(tempRoot)) return;
            foreach (var folder in new DirectoryInfo(tempRoot).EnumerateDirectories())
            {
                if (DateTime.UtcNow - folder.LastWriteTimeUtc > LeftoverAge) TryDeleteFolder(folder.FullName);
            }
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            // Tidying up never stands in the way of an import.
        }
    }

    /// <summary>One import, while it runs.</summary>
    private sealed class Run(DatasetEditor editor, string folder, ImportPlan plan, IProgress<FileProgress>? progress)
    {
        private readonly HashSet<string> _taken = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _nameOfPair = new();
        private readonly HashSet<string> _replaced = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ImageRating> _unrated = new();
        private readonly List<string> _failed = [];
        private readonly List<string> _arrived = [];
        private int _added, _replacedCount, _ignored, _done;

        public async Task<ImportResult> RunAsync(CancellationToken ct)
        {
            foreach (var name in new DirectoryInfo(folder).EnumerateFiles().Where(f => DatasetFiles.IsMedia(f.Name)).Select(f => f.Name))
                _taken.Add(DatasetFiles.BaseName(name));

            var steps = new List<Func<Task>>();
            steps.AddRange(plan.New.Select<ImportFile, Func<Task>>(f => () => AddAsync(f)));
            steps.AddRange(plan.CaptionsOnly.Select<ImportFile, Func<Task>>(f => () => WriteCaptionAsync(f, replace: false)));

            // Asked before the first step: afterwards another file may lie where a picture was compared with itself.
            var solved = plan.Clashes.Where(c => !IsIgnored(c)).ToList();
            steps.AddRange(solved.Select<ImportClash, Func<Task>>(c => () => SolveAsync(c)));
            _ignored = plan.Clashes.Count - solved.Count;

            // Asked between the pictures only: one that was begun is finished, so the result can name everything that arrived.
            var cancelled = false;
            foreach (var step in steps)
            {
                if (cancelled = ct.IsCancellationRequested) break;
                await step();
                progress?.Report(new FileProgress(++_done, steps.Count));
            }

            ClearRatings();
            return new ImportResult(_added, _replacedCount, _ignored, _failed, cancelled) { Arrived = _arrived };
        }

        // A picture never takes its own place, by whatever path it comes: the one that is there would go to the Recycle Bin for its copy, and
        // whoever moves files would then delete that copy as the original.
        private static bool IsIgnored(ImportClash clash) =>
            clash.Choice == NameClash.Ignore
            || (clash.File.MediaPath is null && clash.Choice == NameClash.Rename)
            || (clash.Choice == NameClash.Override && clash.File.MediaPath is { } path && FileIdentity.IsSameFile(path, clash.Existing.Path));

        private Task SolveAsync(ImportClash clash)
        {
            if (clash.File.MediaPath is null) return WriteCaptionAsync(clash.File, replace: true);

            // A second one for the same place would throw away the first, which the user also chose to keep.
            return clash.Choice == NameClash.Override && _replaced.Add(clash.Existing.Path)
                ? OverrideAsync(clash)
                : AddAsync(clash.File);
        }

        private Task AddAsync(ImportFile file) => TryAsync(file, async () =>
        {
            if (!_nameOfPair.TryGetValue(file.Pair, out var baseName)) _nameOfPair[file.Pair] = baseName = FreeName(file.BaseName);

            var name = baseName + Path.GetExtension(file.MediaPath);
            var target = Path.Combine(folder, name);
            AtomicFile.Copy(file.MediaPath!, target);
            if (DatasetFiles.IsVideo(target)) DatasetFiles.DeleteVideoPreviews(target);
            _added++;
            _arrived.Add(file.MediaPath!);
            _unrated[name] = ImageRating.None;
            if (file.CaptionPath is { } caption) await PutCaptionAsync(caption, DatasetFiles.CaptionPath(target));
        });

        private Task OverrideAsync(ImportClash clash) => TryAsync(clash.File, async () =>
        {
            var name = DatasetFiles.BaseName(clash.Existing.Name) + Path.GetExtension(clash.File.MediaPath);
            var target = Path.Combine(folder, name);
            await editor.ReplaceFileAsync(clash.Existing.Path, clash.File.MediaPath!, target, CancellationToken.None);
            _replacedCount++;
            _arrived.Add(clash.File.MediaPath!);

            // The rating judged the other picture.
            _unrated[name] = ImageRating.None;
            _unrated[clash.Existing.Name] = ImageRating.None;
            if (clash.File.CaptionPath is { } caption) await PutCaptionAsync(caption, DatasetFiles.CaptionPath(target));
        });

        private Task WriteCaptionAsync(ImportFile file, bool replace) => TryAsync(file, async () =>
        {
            await PutCaptionAsync(file.CaptionPath!, Path.Combine(folder, file.BaseName + DatasetFiles.CaptionExtension));
            if (replace) _replacedCount++;
            else _added++;
        });

        // A caption that is there with words in it is never just overwritten: it goes to the Recycle Bin.
        private async Task PutCaptionAsync(string source, string target)
        {
            if (File.Exists(target) && new FileInfo(target).Length > 0)
            {
                if (DatasetCaptions.Read(target) == DatasetCaptions.Read(source)) return;
                await editor.ReplaceFileAsync(target, source, target, CancellationToken.None);
            }
            else
            {
                AtomicFile.Copy(source, target, overwrite: true);
            }
        }

        private async Task TryAsync(ImportFile file, Func<Task> step)
        {
            try
            {
                await step();
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex) || ex is DatasetFileException)
            {
                _failed.Add($"{Path.GetFileName(file.MediaPath ?? file.CaptionPath)}: {ex.Message}");
            }
        }

        // "cat", "cat_1", "cat_2": free for a picture and for its caption. A caption that waits for a "cat" is meant for it;
        // one named "cat_1" was left behind by another picture.
        private string FreeName(string baseName)
        {
            if (_taken.Add(baseName)) return baseName;

            for (var i = 1; ; i++)
            {
                var name = $"{baseName}_{i}";
                if (!File.Exists(Path.Combine(folder, name + DatasetFiles.CaptionExtension)) && _taken.Add(name)) return name;
            }
        }

        private void ClearRatings()
        {
            if (_unrated.Count == 0) return;
            try
            {
                // A stale entry of a picture deleted outside the apps would rate the new one of its name.
                DatasetRatings.Set(folder, _unrated);
            }
            catch (DatasetFileException ex)
            {
                _failed.Add($"Ratings: {ex.Message}");
            }
        }
    }
}
