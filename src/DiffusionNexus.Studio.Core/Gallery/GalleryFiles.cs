using System.IO.Enumeration;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Core.Gallery;

/// <summary>
/// Reads the gallery folders (#74). Which file is a picture, a video or a preview is <see cref="DatasetFiles"/>' answer: the
/// old app's lists, because both apps show the same folders. Reading changes nothing in them.
/// </summary>
public static class GalleryFiles
{
    // Everything is looked at, hidden files too, as the old app does. What is left out is left out below. A folder that may not
    // be read is an error and not an empty one.
    private static readonly EnumerationOptions Everything = new() { IgnoreInaccessible = false, AttributesToSkip = FileAttributes.None };

    /// <summary>
    /// Reads every folder in <paramref name="folders"/> with its sub-folders, each file once. Never throws for a folder or a
    /// file: a folder that cannot be read is named or counted, and the next look tries it again.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/>, looked at before each folder.</exception>
    public static GalleryRead Read(IReadOnlyList<string> folders, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ct.ThrowIfCancellationRequested();

        var asked = folders.Where(f => !string.IsNullOrWhiteSpace(f) && Path.IsPathFullyQualified(f)).Select(f => (Folder: f, Root: PlaceOf(f))).ToList();
        var look = new Look([.. asked.Select(a => a.Root).OfType<Place>()], ct);
        var notReachable = asked.Where(a => a.Root is null || !look.ReadRoot(a.Root)).Select(a => a.Folder).ToList();
        return look.Found(notReachable);
    }

    /// <summary>A folder to read. A link shows its files under its own path, while they really lie in its target.</summary>
    /// <param name="Real">Where the files really are: what tells whether a file was listed already.</param>
    private sealed record Place(string Root, string Shown, string Real);

    private static Place? PlaceOf(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return null;

            var shown = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            return new Place(folder, shown, TryTarget(shown, out var target) && target is not null ? target : shown);
        }
        catch (Exception ex) when (IsAboutTheFile(ex))
        {
            return null;
        }
    }

    /// <summary>Where a link finally leads; null for a folder that is no link. False: it cannot be found out.</summary>
    private static bool TryTarget(string folder, out string? target)
    {
        try
        {
            target = Directory.ResolveLinkTarget(folder, returnFinalTarget: true)?.FullName;
            return true;
        }
        catch (Exception ex) when (IsAboutTheFile(ex))
        {
            target = null;
            return false;
        }
    }

    private static bool IsAboutTheFile(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException;

    private readonly record struct Entry(string Name, FileAttributes Attributes, long Length, DateTime CreatedUtc, DateTime LastWriteUtc)
    {
        public bool IsFolder => Attributes.HasFlag(FileAttributes.Directory);
    }

    // Size and times come with the folder's listing: no FileInfo, so no further question to the disk, per file.
    private static FileSystemEnumerable<Entry> EntriesOf(string folder) => new(
        folder,
        static (ref FileSystemEntry e) => new Entry(
            e.FileName.ToString(), e.Attributes, e.IsDirectory ? 0 : e.Length, e.CreationTimeUtc.UtcDateTime, e.LastWriteTimeUtc.UtcDateTime),
        Everything);

    /// <summary>One look at all folders: what is found, and what must not be found twice.</summary>
    private sealed class Look(IReadOnlyList<Place> roots, CancellationToken ct)
    {
        private readonly List<GalleryFile> _files = [];
        private readonly List<GalleryFavoriteList> _favorites = [];
        private readonly HashSet<string> _listed = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _previews = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _followed = [];

        // By where they really are, so folders that overlap count one once.
        private readonly HashSet<string> _notRead = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _rootsNotRead = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>False: the gallery folder itself could not be read.</summary>
        public bool ReadRoot(Place root)
        {
            // The links wait until the folder itself is read, so a file is shown under its plain path where it has one.
            var links = new Queue<Place>();
            if (!ReadPlace(root, links))
            {
                _rootsNotRead.Add(root.Real);
                return false;
            }

            while (links.TryDequeue(out var link))
            {
                if (!ReadPlace(link, links)) _notRead.Add(link.Real);
            }

            return true;
        }

        public GalleryRead Found(IReadOnlyList<string> notReachable)
        {
            var videos = 0;
            for (var i = 0; i < _files.Count; i++)
            {
                if (!_files[i].Media.IsVideo) continue;

                // Now that every folder's previews are known: the first place the old app keeps one in, without asking the
                // disk per video.
                videos++;
                var media = _files[i].Media;
                if (DatasetFiles.VideoPreviews(media.Path).FirstOrDefault(_previews.Contains) is { } preview)
                    _files[i] = _files[i] with { Media = media with { VideoPreviewPath = preview } };
            }

            _files.Sort(static (a, b) => b.CreatedUtc.CompareTo(a.CreatedUtc) is var newest and not 0
                ? newest
                : string.Compare(a.Media.Path, b.Media.Path, StringComparison.OrdinalIgnoreCase));
            // A gallery folder inside another one is named already.
            return new GalleryRead(_files, _files.Count - videos, videos, notReachable, _notRead.Count(f => !_rootsNotRead.Contains(f)), _favorites);
        }

        /// <summary>False: the place itself could not be read. Folders inside it that cannot are counted.</summary>
        private bool ReadPlace(Place place, Queue<Place> links)
        {
            var folders = new Stack<string>([place.Shown]);
            while (folders.TryPop(out var folder))
            {
                ct.ThrowIfCancellationRequested();
                var isPreviews = IsPreviewFolder(folder);
                List<Entry> entries;
                try
                {
                    // Whole or not at all: "its pictures are missing here" is then true to the last one.
                    entries = [.. EntriesOf(folder)];
                }
                catch (Exception ex) when (IsAboutTheFile(ex))
                {
                    if (folder == place.Shown) return false;

                    // Previews are no pictures of the gallery, and a folder somebody deleted meanwhile holds none. One that is gone
                    // because its drive is, does.
                    if (!isPreviews && !(ex is DirectoryNotFoundException && Directory.Exists(place.Shown))) _notRead.Add(RealPath(place, folder));
                    continue;
                }

                var root = isPreviews ? place.Root : RootOf(folder);
                foreach (var entry in entries)
                {
                    var path = Path.Join(folder, entry.Name);
                    if (DatasetFiles.IsThumbnail(entry.Name)) _previews.Add(path);
                    if (isPreviews) continue;

                    if (!entry.IsFolder) Take(place, root, folder, path, entry);
                    else if (!IsLeftOut(entry) && IsPlainFolder(place, path, entry, links)) folders.Push(path);
                }
            }

            return true;
        }

        /// <summary>
        /// The innermost gallery folder that holds a folder, whatever the order they are read in (review round 1 of #76): a file that
        /// lies directly in one of them must not count as in a sub-folder of another. A link is asked for by its own path, like
        /// everything else that is shown.
        /// </summary>
        private string RootOf(string folder) =>
            roots.Where(r => FolderPaths.Same(r.Shown, folder) || FolderPaths.IsInside(folder, r.Shown)).MaxBy(r => r.Shown.Length)!.Root;

        private void Take(Place place, string root, string folder, string path, Entry entry)
        {
            if (string.Equals(entry.Name, GalleryFavorites.FileName, StringComparison.OrdinalIgnoreCase))
            {
                // Once per folder, and with the files it speaks of, however often the folder is reached.
                if (_listed.Add(RealPath(place, path))) _favorites.Add(new GalleryFavoriteList(folder, entry.Length, entry.LastWriteUtc));
                return;
            }

            if (!DatasetFiles.IsMedia(entry.Name) || DatasetFiles.IsMacExtra(entry.Name) || !_listed.Add(RealPath(place, path))) return;

            var media = new DatasetMedia(entry.Name, path, DatasetFiles.IsVideo(entry.Name), entry.Length, entry.LastWriteUtc, null);
            _files.Add(new GalleryFile(media, entry.CreatedUtc, root));
        }

        private static string RealPath(Place place, string path) =>
            ReferenceEquals(place.Real, place.Shown) ? path : Path.Join(place.Real, path.AsSpan(place.Shown.Length).TrimStart('\\'));

        private static bool IsPreviewFolder(string folder) =>
            string.Equals(Path.GetFileName(folder), DatasetFiles.ThumbnailFolder, StringComparison.OrdinalIgnoreCase);

        private static bool IsLeftOut(Entry entry) =>
            // Windows' own folders on a drive: a picture in the Recycle Bin is deleted, not in the gallery.
            entry.Attributes.HasFlag(FileAttributes.Hidden | FileAttributes.System)
            // Only the folder's name counts here, not a file named "._…": hence the separator.
            || DatasetFiles.IsMacExtra(entry.Name + "/");

        /// <summary>
        /// Whether a folder is read as part of the one above it. A link is not: it waits in <paramref name="links"/>, or is left
        /// alone when it leads back into the gallery, above it, or to where another link led before. So nothing is read in
        /// circles.
        /// </summary>
        private bool IsPlainFolder(Place place, string path, Entry entry, Queue<Place> links)
        {
            // A name Windows' usual calls read as another folder ("..." is the folder above, "a." is "a"): it cannot be read, and
            // trying would read the other one twice, or in circles.
            var unusable = Path.GetFullPath(path).Length != path.Length;
            if (!unusable && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;

            string? target = null;
            if (unusable || !TryTarget(path, out target))
            {
                _notRead.Add(RealPath(place, path));
                return false;
            }

            // Marked like a link and none: a folder OneDrive keeps in the cloud.
            if (target is null) return true;

            if (Directory.Exists(target) && !_followed.Exists(f => FolderPaths.Same(f, target))
                && !roots.Any(r => Overlap(r.Shown, target) || Overlap(r.Real, target)))
            {
                _followed.Add(target);
                links.Enqueue(new Place(place.Root, path, target));
            }

            return false;
        }

        private static bool Overlap(string a, string b) =>
            FolderPaths.Same(a, b) || FolderPaths.IsInside(a, b) || FolderPaths.IsInside(b, a);
    }
}
