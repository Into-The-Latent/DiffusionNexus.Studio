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
    // Everything is looked at, hidden files too, as the old app does. What is left out is left out below.
    private static readonly EnumerationOptions Everything = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.None };

    /// <summary>
    /// Reads every folder in <paramref name="folders"/> with its sub-folders, each file once. Never throws for a folder or a
    /// file: a sub-folder that fails is left out, and the next look tries it again.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/>, looked at before each folder.</exception>
    public static GalleryRead Read(IReadOnlyList<string> folders, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ct.ThrowIfCancellationRequested();

        var notReachable = new List<string>();
        var roots = new List<Place>();
        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder)) continue;

            if (PlaceOf(folder) is { } root) roots.Add(root);
            else notReachable.Add(folder);
        }

        var look = new Look(roots, ct);
        foreach (var root in roots) look.ReadRoot(root);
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
        private readonly HashSet<string> _listed = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _previews = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _followed = [];

        public void ReadRoot(Place root)
        {
            // The links wait until the folder itself is read, so a file is shown under its plain path where it has one.
            var links = new Queue<Place>([root]);
            while (links.TryDequeue(out var place)) ReadPlace(place, links);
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
            return new GalleryRead(_files, _files.Count - videos, videos, notReachable);
        }

        private void ReadPlace(Place place, Queue<Place> links)
        {
            var folders = new Stack<string>([place.Shown]);
            while (folders.TryPop(out var folder))
            {
                ct.ThrowIfCancellationRequested();
                var isPreviews = IsPreviewFolder(folder);
                try
                {
                    foreach (var entry in EntriesOf(folder))
                    {
                        var path = Path.Join(folder, entry.Name);
                        if (DatasetFiles.IsThumbnail(entry.Name)) _previews.Add(path);
                        if (isPreviews) continue;

                        if (!entry.IsFolder) Take(place, path, entry);
                        else if (!IsLeftOut(path, entry) && IsPlainFolder(place, path, entry, links)) folders.Push(path);
                    }
                }
                catch (Exception ex) when (IsAboutTheFile(ex))
                {
                    // It went meanwhile, or may not be read: what was found stays, and the other folders are read.
                }
            }
        }

        private void Take(Place place, string path, Entry entry)
        {
            if (!DatasetFiles.IsMedia(entry.Name) || DatasetFiles.IsMacExtra(entry.Name) || !_listed.Add(RealPath(place, path))) return;

            var media = new DatasetMedia(entry.Name, path, DatasetFiles.IsVideo(entry.Name), entry.Length, entry.LastWriteUtc, null);
            _files.Add(new GalleryFile(media, entry.CreatedUtc, place.Root));
        }

        private static string RealPath(Place place, string path) =>
            ReferenceEquals(place.Real, place.Shown) ? path : Path.Join(place.Real, path.AsSpan(place.Shown.Length).TrimStart('\\'));

        private static bool IsPreviewFolder(string folder) =>
            string.Equals(Path.GetFileName(folder), DatasetFiles.ThumbnailFolder, StringComparison.OrdinalIgnoreCase);

        private static bool IsLeftOut(string path, Entry entry) =>
            // Windows' own folders on a drive: a picture in the Recycle Bin is deleted, not in the gallery.
            entry.Attributes.HasFlag(FileAttributes.Hidden | FileAttributes.System)
            // Only the folder's name counts here, not a file named "._…": hence the separator.
            || DatasetFiles.IsMacExtra(entry.Name + "/")
            // A name Windows' usual calls read as another folder ("..." is the folder above): it would never end.
            || Path.GetFullPath(path).Length != path.Length;

        /// <summary>
        /// Whether a folder is read as part of the one above it. A link is not: it waits in <paramref name="links"/>, or is left
        /// alone when it leads back into the gallery, above it, or to where another link led before. So nothing is read in
        /// circles.
        /// </summary>
        private bool IsPlainFolder(Place place, string path, Entry entry, Queue<Place> links)
        {
            if (!entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
            if (!TryTarget(path, out var target)) return false;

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
