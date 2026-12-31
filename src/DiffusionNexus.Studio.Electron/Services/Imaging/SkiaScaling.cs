using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Services.Imaging;

/// <summary>
/// Makes a picture another size with a cubic filter, as the old app did. Such a filter reads only 4 × 4 pixels, so what is much larger is halved with an exact average
/// before. The Gallery's tagger (#82) and the check of a dataset (#139) were both tried with exactly this: their numbers belong to it.
/// </summary>
internal static class SkiaScaling
{
    private static readonly SKSamplingOptions Halving = new(SKFilterMode.Linear);
    private static readonly SKSamplingOptions Final = new(SKCubicResampler.CatmullRom);

    /// <summary>Always a picture of its own, also in the same size. The caller disposes it.</summary>
    public static SKBitmap Resize(SKBitmap source, int width, int height)
    {
        var current = source;
        try
        {
            while (current.Width >= width * 2 || current.Height >= height * 2)
            {
                var half = To(
                    current,
                    current.Width >= width * 2 ? current.Width / 2 : current.Width,
                    current.Height >= height * 2 ? current.Height / 2 : current.Height,
                    Halving);
                if (!ReferenceEquals(current, source)) current.Dispose();
                current = half;
            }

            return To(current, width, height, Final);
        }
        finally
        {
            if (!ReferenceEquals(current, source)) current.Dispose();
        }
    }

    private static SKBitmap To(SKBitmap bitmap, int width, int height, SKSamplingOptions sampling) =>
        bitmap.Resize(bitmap.Info.WithSize(width, height), sampling)
        ?? throw new InvalidDataException("The picture could not be made another size.");
}
