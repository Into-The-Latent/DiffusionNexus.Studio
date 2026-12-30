using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

/// <summary>Still pictures of videos, for their previews (#93).</summary>
public interface IVideoPictures
{
    /// <summary>
    /// A picture out of the video, the right way up. Null: there is none of this file. On the caller's thread, and it may take long.
    /// </summary>
    /// <param name="path">The video's full path.</param>
    /// <param name="longSide">How long its longer side is to be. It may be another size all the same.</param>
    SKBitmap? Read(string path, int longSide);
}
