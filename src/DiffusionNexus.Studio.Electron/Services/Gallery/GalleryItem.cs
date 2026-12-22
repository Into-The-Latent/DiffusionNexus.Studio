using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

/// <summary>
/// One picture or video of the gallery, as the grid and the viewer share it (#74). One instance per path for as long as the file
/// is listed, also when the file changes: then <see cref="File"/> is another one. So it stays selected and open in the viewer.
/// </summary>
public sealed class GalleryItem(GalleryFile file, DatasetMediaKeys keys) : IViewerItem
{
    /// <param name="Ratio">Null until some size was read. Of a changed file, the one before until its own is read.</param>
    private sealed record Known(GalleryFile File, double? Ratio, bool IsRead);

    // Replaced as one value, by the list's thread and the threads that read sizes; read by the page.
    private Known _known = new(file, null, false);
    private readonly Lock _reading = new();

    /// <summary>The file as the last look found it. An unchanged file keeps the instance.</summary>
    public GalleryFile File => Volatile.Read(ref _known).File;

    /// <summary>The full path: one name may be in many folders.</summary>
    public string Key => File.Media.Path;

    public string Title => File.Media.Name;

    /// <summary>
    /// The picture's own proportions once <see cref="ReadSize"/> was called, else a square (a video: 16:9). Never reads the file
    /// itself: a render asks for it, for hundreds of tiles at once.
    /// </summary>
    public double AspectRatio => Volatile.Read(ref _known).Ratio ?? UnknownOf(File);

    /// <summary>
    /// <see cref="ReadSize"/> has read the file as it is, whether or not it is a picture that has one. Not true of a file that
    /// could not be read: whoever needs the size next asks again.
    /// </summary>
    public bool SizeKnown => Volatile.Read(ref _known).IsRead;

    /// <summary>A video the window cannot play has no address: the viewer says so.</summary>
    public ViewerPicture Picture => new(
        File.Media.IsVideo && !DatasetMediaEndpoint.IsPlayable(File.Media.Name) ? null : keys.Url(File.Media, MediaSize.Full), null, File.Media.IsVideo);

    private static double UnknownOf(GalleryFile file) => file.Media.IsVideo ? 16.0 / 9 : 1;

    /// <summary>The file changed on the disk: its size is not known any more.</summary>
    internal void Change(GalleryFile file)
    {
        var before = Volatile.Read(ref _known);
        while (Interlocked.CompareExchange(ref _known, new Known(file, before.Ratio, false), before) is var now && !ReferenceEquals(now, before))
            before = now;
    }

    /// <summary>
    /// Reads the picture's size from its header; of a video, that of its preview picture. On the caller's thread. At most one read
    /// per file, however many callers ask at once: the others wait for it.
    /// </summary>
    /// <param name="sizeOf"><see cref="DatasetPreviews.ReadDimensions"/>.</param>
    internal void ReadSize(Func<DatasetMedia, PictureSize> sizeOf)
    {
        ArgumentNullException.ThrowIfNull(sizeOf);

        lock (_reading)
        {
            var known = Volatile.Read(ref _known);
            if (known.IsRead) return;

            var media = known.File.Media;
            var picture = !media.IsVideo ? media
                : media.VideoPreviewPath is { } preview ? media with { Path = preview, IsVideo = false, VideoPreviewPath = null }
                : null;
            var answer = picture is null ? new PictureSize(null, WasRead: true) : sizeOf(picture);
            if (!answer.WasRead) return;

            var ratio = answer.Size is { Width: > 0, Height: > 0 } size ? (double)size.Width / size.Height : UnknownOf(known.File);

            // Not when the file changed while it was read: its size is asked for again.
            Interlocked.CompareExchange(ref _known, new Known(known.File, ratio, true), known);
        }
    }
}
