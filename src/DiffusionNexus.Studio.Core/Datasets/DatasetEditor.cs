using System.Collections.Concurrent;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Files;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Core.Training;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>How far a longer piece of work is: "12 of 160".</summary>
public sealed record FileProgress(int Done, int Total);

/// <summary>What a new version takes along from another one.</summary>
public sealed record VersionCopy(
    DatasetVersion From, bool Ready, bool Unrated, bool Trash, bool Pictures, bool Videos, bool Captions, bool Ratings);

/// <param name="Deleted">How many of the versions or pictures are gone.</param>
/// <param name="NotDeleted">The full paths of what could not be deleted and is still there, captions included.</param>
/// <param name="Stopped">The user stopped it: what is neither deleted nor named was not touched.</param>
public sealed record DeleteResult(int Deleted, IReadOnlyList<string> NotDeleted, bool Stopped = false)
{
    /// <summary>The numbers of the versions that are gone, when versions were deleted.</summary>
    public IReadOnlyList<int> Versions { get; init; } = [];

    /// <summary>The numbers of the versions that could not be deleted.</summary>
    public IReadOnlyList<int> RefusedVersions { get; init; } = [];

    /// <summary>What is left on the disk of versions that are gone from the dataset: folders with files Windows would not delete.</summary>
    public IReadOnlyList<string> Leftovers { get; init; } = [];

    /// <summary>They were all the dataset had, so its folder is gone too.</summary>
    public bool WholeDataset { get; init; }
}

/// <summary>
/// Every change to the dataset folders. One at a time for each dataset, whole or not at all, and what is deleted or
/// replaced goes to the Recycle Bin. A failure is a <see cref="DatasetFileException"/> with a sentence for the page.
/// </summary>
public sealed class DatasetEditor(DatasetReader reader, IRecycleBin bin)
{
    // Folders of a dataset that belong to its pictures rather than to the dataset: they move along into "V1".
    private static readonly string[] VersionSubfolders =
        ["TrainingRuns", "Epochs", "Notes", "Presentation", "Release", DatasetFiles.ThumbnailFolder];

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Makes a dataset with an empty version 1.</summary>
    public Task<Dataset> CreateAsync(
        string root, string name, int? category, DatasetType? type, bool nsfw, CancellationToken ct = default) =>
        LockedAsync(Path.Combine(root, "."), () =>
        {
            if (DatasetNames.WhyNot(name, reader.ReadAll(root, ct).Select(d => d.Name)) is { } reason)
                throw new DatasetFileException(reason);

            var folder = Path.Combine(root, name);
            Directory.CreateDirectory(Path.Combine(folder, "V1"));
            try
            {
                DatasetSettingsFile.Update(folder, c =>
                {
                    c.SetCategory(category);
                    c.SetType(type);
                    c.AddVersion(1, madeFrom: null, nsfw);
                });
            }
            catch (DatasetFileException)
            {
                // Just made, and empty.
                TryDeleteFolder(folder);
                throw;
            }

            return Task.FromResult(reader.Read(root, name) ?? throw new DatasetFileException("The new dataset cannot be found."));
        }, "The dataset could not be made", ct);

    /// <summary>What a copy takes along. The dialog counts with it too, so its numbers are the result's.</summary>
    public static IReadOnlyList<DatasetItem> Select(DatasetContent content, VersionCopy copy)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(copy);

        return
        [
            .. content.Items
                .Where(i => i.Media.IsVideo ? copy.Videos : copy.Pictures)
                .Where(i => i.Rating switch { ImageRating.Ready => copy.Ready, ImageRating.Trash => copy.Trash, _ => copy.Unrated }),
        ];
    }

    /// <summary>Why a dataset cannot get another version, as the sentence <see cref="AddVersionAsync"/> refuses with; null when it can.</summary>
    public static string? WhyNoNewVersion(Dataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        return dataset.SettingsError is { } error ? $"{error} A new version needs it." : null;
    }

    /// <summary>
    /// Adds a version after the highest one and returns its number. It gets its name when it is complete: one that is
    /// cancelled or fails leaves nothing behind.
    /// </summary>
    /// <param name="open">The version an empty one counts as made from.</param>
    /// <param name="copy">What to copy; null for an empty version.</param>
    public Task<int> AddVersionAsync(
        Dataset dataset, DatasetVersion open, VersionCopy? copy, IProgress<FileProgress>? progress, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(open);

        return LockedAsync(dataset.Folder, () =>
        {
            var now = ReadAgain(dataset);
            if (WhyNoNewVersion(now) is { } reason) throw new DatasetFileException(reason);

            // The version as it is on disk now: its folder changes when an old dataset gets its "V1".
            var source = copy is null ? null : Find(now, copy.From.Number);
            var parent = source ?? Find(now, open.Number);
            var number = now.Versions.Max(v => v.Number) + 1;
            var temp = Path.Combine(now.Folder, ".new-version-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(temp);
                if (source is not null) Copy(source, copy!, temp, progress, ct);

                // Only now: until the copy is complete, a cancel or a failure leaves everything where it was.
                if (parent.IsDatasetRoot) MoveIntoVersionOne(now);

                var folder = Path.Combine(now.Folder, $"V{number}");
                AtomicFile.Patiently(() => Directory.Move(temp, folder));
                try
                {
                    DatasetSettingsFile.Update(now.Folder, c => c.AddVersion(number, parent.Number, parent.IsNsfw));
                }
                catch (DatasetFileException)
                {
                    // Without its settings an NSFW copy would show in SFW mode. It holds nothing but copies.
                    TryDeleteFolder(folder);
                    throw;
                }
            }
            finally
            {
                TryDeleteFolder(temp);
            }

            return Task.FromResult(number);
        }, "The new version could not be made", ct);
    }

    /// <summary>
    /// Deletes versions. When the dataset has no other version on disk, its whole folder goes; a version the caller does
    /// not name, such as one SFW mode hides, always stays.
    /// </summary>
    /// <param name="forGood">Without the Recycle Bin. Only after the user confirmed exactly that.</param>
    public Task<DeleteResult> DeleteVersionsAsync(
        Dataset dataset, IReadOnlyCollection<int> versions, bool forGood, IProgress<FileProgress>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(versions);

        return LockedAsync(dataset.Folder, async () =>
        {
            var now = ReadAgain(dataset);
            var chosen = now.Versions.Where(v => versions.Contains(v.Number)).ToList();
            if (chosen.Count == 0) throw new DatasetFileException("What was chosen is no longer there.");

            var leftovers = new List<string>();
            if (chosen.Count == now.Versions.Count)
            {
                return await DeleteAsync(now.Folder, forGood, leftovers)
                    ? new DeleteResult(chosen.Count, []) { Versions = Numbers(chosen), WholeDataset = true, Leftovers = leftovers }
                    : new DeleteResult(0, [now.Folder]) { RefusedVersions = Numbers(chosen) };
            }

            var left = now.Versions.Select(v => v.Number).ToHashSet();
            var gone = new List<DatasetVersion>();
            var stayed = new List<DatasetVersion>();
            for (var i = 0; i < chosen.Count; i++)
            {
                if (ct.IsCancellationRequested) return Result(stopped: true);

                var version = chosen[i];
                if (await DeleteAsync(version.Folder, forGood, leftovers))
                {
                    gone.Add(version);
                    left.Remove(version.Number);
                    try
                    {
                        DatasetSettingsFile.Update(now.Folder, c => c.RemoveVersion(version.Number, left.Max(), forGood));
                    }
                    catch (DatasetFileException)
                    {
                        // The version is gone either way. What the file still says about it is forgotten when its number
                        // is used again.
                    }
                }
                else
                {
                    stayed.Add(version);
                }

                progress?.Report(new FileProgress(i + 1, chosen.Count));
            }

            return Result(stopped: false);

            DeleteResult Result(bool stopped) => new(gone.Count, [.. stayed.Select(v => v.Folder)], stopped)
            {
                Versions = Numbers(gone), RefusedVersions = Numbers(stayed), Leftovers = leftovers
            };
        }, "The version could not be deleted", CancellationToken.None);

        static IReadOnlyList<int> Numbers(IEnumerable<DatasetVersion> of) => [.. of.Select(v => v.Number)];
    }

    /// <summary>
    /// Deletes pictures with their captions and ratings. A caption two pictures share goes with the last of them.
    /// </summary>
    /// <param name="forGood">Without the Recycle Bin. Only after the user confirmed exactly that.</param>
    /// <param name="ct">Stops it between two pictures. What went until then is in the result, with its captions and ratings gone too.</param>
    public Task<DeleteResult> DeleteMediaAsync(
        DatasetVersion version, IReadOnlyCollection<DatasetMedia> media, bool forGood, IProgress<FileProgress>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(media);

        return LockedAsync(DatasetFolder(version), async () =>
        {
            // With its drive off, every picture looks as if it had been deleted already.
            if (!Directory.Exists(version.Folder)) throw new DatasetFileException("This version is no longer there. Nothing was deleted.");
            ThrowIfMoved(version);

            var gone = new List<DatasetMedia>();
            var stayed = new List<string>();
            var stopped = false;
            foreach (var item in media)
            {
                if (stopped = ct.IsCancellationRequested) break;

                // Deleted in Explorer meanwhile: that is what the user wants.
                if (!File.Exists(item.Path) || await DeleteAsync(item.Path, forGood)) gone.Add(item);
                else stayed.Add(item.Path);
                progress?.Report(new FileProgress(gone.Count + stayed.Count, media.Count));
            }

            await DeleteWhatBelongsToAsync(version.Folder, gone, stayed, forGood);
            return new DeleteResult(gone.Count, stayed, stopped);
        }, "The pictures could not be deleted", CancellationToken.None);
    }

    /// <summary>
    /// Puts another file in a picture's place. The name (with the new file's extension), the caption and the rating stay;
    /// the old picture goes to the Recycle Bin. When that is refused, nothing changes. False: it is the picture itself, and
    /// nothing was done.
    /// </summary>
    public Task<bool> ReplaceAsync(DatasetVersion version, DatasetMedia old, string newFile, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(old);

        return LockedAsync(DatasetFolder(version), async () =>
        {
            if (!DatasetFiles.IsMedia(newFile) || !File.Exists(newFile))
                throw new DatasetFileException($"{Path.GetFileName(newFile)} is not a picture or video that can be used here.");
            ThrowIfMoved(version);
            if (FileIdentity.IsSameFile(newFile, old.Path)) return false;

            var name = DatasetFiles.BaseName(old.Name) + Path.GetExtension(newFile);
            var rating = RatingOf(version.Folder, old);
            await ReplaceFileAsync(old.Path, newFile, Path.Combine(version.Folder, name), ct);

            if (!string.Equals(name, old.Name, StringComparison.OrdinalIgnoreCase) && rating != ImageRating.None)
                DatasetRatings.Set(version.Folder, new Dictionary<string, ImageRating> { [name] = rating });
            return true;
        }, "The picture could not be replaced", ct);
    }

    public Task ChangeSettingsAsync(Dataset dataset, Action<DatasetSettingsChange> change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        return LockedAsync(dataset.Folder, () =>
        {
            DatasetSettingsFile.Update(dataset.Folder, change);
            return Task.FromResult(true);
        }, "The dataset could not be changed", ct);
    }

    /// <summary>Rates pictures by file name; None clears a rating.</summary>
    public Task SetRatingsAsync(DatasetVersion version, IReadOnlyDictionary<string, ImageRating> ratings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        return LockedAsync(DatasetFolder(version), () =>
        {
            ThrowIfMoved(version);
            DatasetRatings.Set(version.Folder, ratings);
            return Task.FromResult(true);
        }, "The rating could not be saved", ct);
    }

    /// <inheritdoc cref="DatasetCaptions.Save"/>
    public Task<string?> SaveCaptionAsync(DatasetMedia media, string text, string expected, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(media);

        // One gate for the caption's folder is enough: nothing else writes caption files of a version at the same time
        // except an import, which takes the dataset's gate and asks about names that are taken.
        return LockedAsync(Path.GetDirectoryName(media.Path)!,
            () => Task.FromResult(DatasetCaptions.Save(media.Path, text, expected)), "The caption could not be saved", ct);
    }

    /// <inheritdoc cref="DatasetCaptions.SaveIfStill"/>
    public Task<bool> SaveCaptionIfStillAsync(DatasetMedia media, string text, string expected, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(media);

        // The same gate as the user's save: comparing and writing are one step.
        return LockedAsync(Path.GetDirectoryName(media.Path)!,
            () => Task.FromResult(DatasetCaptions.SaveIfStill(media.Path, text, expected)), "The caption could not be saved", ct);
    }

    /// <summary>The folder of the dataset a version belongs to: what the changes of one dataset wait for.</summary>
    internal static string DatasetFolder(DatasetVersion version) =>
        version.IsDatasetRoot ? version.Folder : Path.GetDirectoryName(version.Folder)!;

    /// <summary>
    /// An old dataset's pictures move into "V1" when it gets a second version, which the old app can do at any time. Who
    /// still knows them in their old place must look again: there, every picture looks deleted and a new one belongs to
    /// no version.
    /// </summary>
    internal static void ThrowIfMoved(DatasetVersion version)
    {
        if (version.IsDatasetRoot && DatasetReader.HasVersionFolders(version.Folder))
            throw new DatasetFileException("This dataset has got version folders meanwhile, so nothing was changed. Look at it again and repeat it.");
    }

    /// <summary>
    /// Runs one change of a dataset on the thread pool, after the ones before it. An I/O error becomes a sentence.
    /// </summary>
    internal async Task<T> LockedAsync<T>(string folder, Func<Task<T>> change, string failure, CancellationToken ct)
    {
        var gate = _gates.GetOrAdd(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(change, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            throw new DatasetFileException($"{failure}: {ex.Message}", ex);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Copies the new file beside the old one, moves the old one to the Recycle Bin and gives the new one its name, in
    /// that order: whatever fails, the old picture is there or in the Recycle Bin.
    /// </summary>
    internal async Task ReplaceFileAsync(string oldPath, string newFile, string target, CancellationToken ct)
    {
        // By their names: another name in the folder is taken, also when both lead to one file.
        if (!string.Equals(Path.GetFullPath(target), Path.GetFullPath(oldPath), StringComparison.OrdinalIgnoreCase) && File.Exists(target))
            throw new DatasetFileException($"There is already a file named {Path.GetFileName(target)} in this version.");

        // ".tmp": the reader does not take it for a picture while it is there.
        var temp = Path.Combine(Path.GetDirectoryName(target)!, $".new-{Guid.NewGuid():N}.tmp");
        try
        {
            AtomicFile.Copy(newFile, temp);
            if (File.Exists(oldPath) && !await bin.MoveAsync(oldPath, ct).ConfigureAwait(false))
            {
                throw new DatasetFileException(
                    $"{Path.GetFileName(oldPath)} could not be moved to the Recycle Bin, so it was not replaced. It may be in use, or its drive has no Recycle Bin.");
            }

            try
            {
                File.Move(temp, target);
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                throw new DatasetFileException(
                    $"{Path.GetFileName(oldPath)} is in the Recycle Bin, but the new file could not take its place: {ex.Message}", ex);
            }

            if (DatasetFiles.IsVideo(oldPath)) DatasetFiles.DeleteVideoPreviews(oldPath);
        }
        finally
        {
            AtomicFile.TryDelete(temp);
        }
    }

    // The captions no picture uses any more, the old app's video previews and the ratings.
    private async Task DeleteWhatBelongsToAsync(
        string folder, List<DatasetMedia> gone, List<string> stayed, bool forGood)
    {
        if (gone.Count == 0 || !Directory.Exists(folder)) return;

        var inUse = Directory.EnumerateFiles(folder).Where(DatasetFiles.IsMedia)
            .Select(DatasetFiles.BaseName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in gone.Select(m => Path.Combine(folder, DatasetFiles.BaseName(m.Name)))
                     .Where(p => !inUse.Contains(Path.GetFileName(p)))
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .Select(p => p + DatasetFiles.CaptionExtension)
                     .Where(File.Exists))
        {
            if (!await DeleteAsync(path, forGood)) stayed.Add(path);
        }

        foreach (var preview in gone.Select(m => m.VideoPreviewPath).OfType<string>()) AtomicFile.TryDelete(preview);
        DatasetRatings.Forget(folder, [.. gone.Select(m => m.Name)]);
    }

    // Not to be cancelled: whether the item went must be known.
    private async Task<bool> DeleteAsync(string path, bool forGood, List<string>? leftovers = null)
    {
        if (!forGood) return await bin.MoveAsync(path, CancellationToken.None).ConfigureAwait(false);

        try
        {
            if (Directory.Exists(path))
            {
                if (DeleteFolderForGood(path) is { } leftover) leftovers?.Add(leftover);
            }
            else
            {
                var file = new FileInfo(path);
                if (file.Exists) AtomicFile.MakeWritable(file);
                file.Delete();
            }

            return true;
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return false;
        }
    }

    // Windows deletes file by file and stops at one that is in use: most of the version would be gone, and the answer "not
    // deleted". A new name is given to all of it or not at all, and not while a file in it is in use.
    // With that the folder is gone for both apps. Should Windows keep a file all the same, the rest's place is returned.
    private static string? DeleteFolderForGood(string path)
    {
        var doomed = Path.Combine(Path.GetDirectoryName(path)!, ".deleting-" + Guid.NewGuid().ToString("N"));
        Directory.Move(path, doomed);
        try
        {
            // Folders too. Not through a link: what it leads to is not deleted either.
            var own = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var entry in new DirectoryInfo(doomed).EnumerateFileSystemInfos("*", own).Prepend(new DirectoryInfo(doomed)))
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReadOnly)) entry.Attributes &= ~FileAttributes.ReadOnly;
            }

            AtomicFile.Patiently(() => Directory.Delete(doomed, recursive: true));
            return null;
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return doomed;
        }
    }

    private void Copy(DatasetVersion source, VersionCopy copy, string target, IProgress<FileProgress>? progress, CancellationToken ct)
    {
        var content = reader.ReadContent(source, ct);
        if (copy.Ratings && content.RatingsError is { } error) throw new DatasetFileException(error);

        var items = Select(content, copy);
        var ratings = new Dictionary<string, ImageRating>();
        for (var i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var media = items[i].Media;
            AtomicFile.Copy(media.Path, Path.Combine(target, media.Name));

            var caption = DatasetFiles.CaptionPath(media.Path);
            var captionTarget = DatasetFiles.CaptionPath(Path.Combine(target, media.Name));
            if (copy.Captions && File.Exists(caption) && !File.Exists(captionTarget)) AtomicFile.Copy(caption, captionTarget);

            if (media.VideoPreviewPath is { } preview)
            {
                var previews = Directory.CreateDirectory(Path.Combine(target, DatasetFiles.ThumbnailFolder)).FullName;
                AtomicFile.Copy(preview, Path.Combine(previews, Path.GetFileName(preview)), overwrite: true);
            }

            if (copy.Ratings && items[i].Rating != ImageRating.None) ratings[media.Name] = items[i].Rating;
            progress?.Report(new FileProgress(i + 1, items.Count));
        }

        ct.ThrowIfCancellationRequested();
        DatasetRatings.Set(target, ratings);
        CheckFile.TakeAlong(source.Folder, target);
    }

    // An old dataset keeps its pictures directly in its folder. With a second version they need a folder of their own.
    private static void MoveIntoVersionOne(Dataset dataset)
    {
        var folder = new DirectoryInfo(dataset.Folder);
        var target = Directory.CreateDirectory(Path.Combine(dataset.Folder, "V1")).FullName;
        var files = folder.EnumerateFiles()
            .Where(f => DatasetFiles.IsImage(f.Name) || DatasetFiles.IsVideo(f.Name) || DatasetFiles.IsCaption(f.Name)
                        || string.Equals(f.Name, DatasetRatings.FileName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(f.Name, CheckFile.FileName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(f.Name, TrainingFile.FileName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(f.Extension, DatasetRatings.OldExtension, StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Name);
        var folders = folder.EnumerateDirectories().Select(d => d.Name).Where(n => VersionSubfolders.Contains(n, StringComparer.OrdinalIgnoreCase));

        var moved = new List<string>();
        try
        {
            foreach (var name in files.Concat(folders).ToList())
            {
                Directory.Move(Path.Combine(dataset.Folder, name), Path.Combine(target, name));
                moved.Add(name);
            }
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            // Back as it was: half of the pictures in "V1" would look as if the other half were gone.
            foreach (var name in moved) Directory.Move(Path.Combine(target, name), Path.Combine(dataset.Folder, name));
            TryDeleteFolder(target);
            throw;
        }
    }

    private Dataset ReadAgain(Dataset dataset) =>
        reader.Read(Path.GetDirectoryName(dataset.Folder)!, dataset.Name)
        ?? throw new DatasetFileException($"The dataset \"{dataset.Name}\" is no longer there.");

    private static DatasetVersion Find(Dataset dataset, int number) =>
        dataset.Versions.FirstOrDefault(v => v.Number == number)
        ?? throw new DatasetFileException($"V{number} is no longer there.");

    private static ImageRating RatingOf(string folder, DatasetMedia media)
    {
        var loaded = DatasetRatings.Load(folder);
        if (loaded.Error is { } error) throw new DatasetFileException(error);
        return loaded.Ratings.TryGetValue(media.Name, out var rating) ? rating
            : loaded.State == DatasetRatings.FileState.Missing ? DatasetRatings.ReadOld(media.Path)
            : ImageRating.None;
    }

    // Only for folders this class made itself and that hold nothing but copies.
    private static void TryDeleteFolder(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            // The reader ignores a leftover ".new-version-…".
        }
    }
}
