using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

/// <summary>
/// One picture or video of the gallery, as the grid and the viewer share it (#74). The instance stays the same from one look
/// at the folders to the next while the file does, so its tile stays and so does the selection.
/// </summary>
public sealed class GalleryItem(GalleryFile file, DatasetMediaKeys keys) : IViewerItem
{
    // Written by the thread that reads the size, before the flag; read by the page after it.
    private double _ratio;
    private volatile bool _sizeKnown;

    public GalleryFile File { get; } = file;

    /// <summary>The full path: one name may be in many folders.</summary>
    public string Key => File.Media.Path;

    public string Title => File.Media.Name;

    /// <summary>
    /// The picture's own proportions once <see cref="ReadSize"/> was called, else a square (a video: 16:9). Never reads the file
    /// itself: a render asks for it, for hundreds of tiles at once.
    /// </summary>
    public double AspectRatio => _sizeKnown ? _ratio : Unknown;

    /// <summary><see cref="ReadSize"/> was called, whether or not the file told its size.</summary>
    public bool SizeKnown => _sizeKnown;

    /// <summary>A video the window cannot play has no address: the viewer says so.</summary>
    public ViewerPicture Picture => new(
        File.Media.IsVideo && !DatasetMediaEndpoint.IsPlayable(File.Media.Name) ? null : keys.Url(File.Media, MediaSize.Full), null, File.Media.IsVideo);

    private double Unknown => File.Media.IsVideo ? 16.0 / 9 : 1;

    /// <summary>Reads the picture's size from its header; of a video, that of its preview picture. On the caller's thread.</summary>
    public void ReadSize(DatasetPreviews previews)
    {
        ArgumentNullException.ThrowIfNull(previews);

        var media = File.Media;
        var picture = !media.IsVideo ? media
            : media.VideoPreviewPath is { } preview ? media with { Path = preview, IsVideo = false, VideoPreviewPath = null }
            : null;
        _ratio = picture is not null && previews.Dimensions(picture) is { Width: > 0, Height: > 0 } size ? (double)size.Width / size.Height : Unknown;
        _sizeKnown = true;
    }
}
