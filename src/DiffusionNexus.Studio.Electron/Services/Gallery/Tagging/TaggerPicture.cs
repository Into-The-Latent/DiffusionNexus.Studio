using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

/// <summary>
/// A picture as the tagger's model takes it (#82), ported from the old app's <c>ImageTaggingService</c>: its longer side fills a square, the rest and
/// what is transparent is white, and the numbers are blue, green, red from 0 to 255 (not 0 to 1).
/// </summary>
/// <remarks>
/// Two differences to the old app: the picture is turned the way its camera held it, and a JPEG is decoded at a fraction of its size when that is
/// still at least twice what is needed.
/// </remarks>
internal static class TaggerPicture
{
    // As the old app: a cubic filter reads only 4 × 4 pixels, so what is much larger is halved with an exact average before.
    private static readonly SKSamplingOptions Halving = new(SKFilterMode.Linear);
    private static readonly SKSamplingOptions Final = new(SKCubicResampler.CatmullRom);

    /// <summary>Fills <paramref name="numbers"/> with <paramref name="size"/> × <paramref name="size"/> × 3 numbers, row by row.</summary>
    /// <exception cref="InvalidDataException">The file is no picture, or a damaged one.</exception>
    public static void Read(string path, int size, Span<float> numbers)
    {
        using var square = Square(path, size);
        var pixels = square.GetPixelSpan();
        var at = 0;
        for (var y = 0; y < size; y++)
        {
            var row = pixels.Slice(y * square.RowBytes, size * 4);
            for (var x = 0; x < row.Length; x += 4)
            {
                numbers[at++] = row[x + 2];
                numbers[at++] = row[x + 1];
                numbers[at++] = row[x];
            }
        }
    }

    /// <summary>The square the model looks at, RGBA without anything transparent. The caller disposes it.</summary>
    internal static SKBitmap Square(string path, int size)
    {
        using var decoded = Decode(path, size, out var origin);

        // The size it is made to is that of the pixels as they lie; turning them swaps the sides of both.
        var place = TaggerSquare.Of(decoded.Width, decoded.Height, size);
        using var small = Resize(decoded, place.Width, place.Height);
        using var turned = DatasetPreviews.Upright(small, origin);
        var picture = turned ?? small;

        var square = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(square);
        canvas.Clear(SKColors.White);
        canvas.DrawBitmap(picture, (size - picture.Width) / 2, (size - picture.Height) / 2, SKSamplingOptions.Default);
        canvas.Flush();
        return square;
    }

    private static SKBitmap Decode(string path, int size, out SKEncodedOrigin origin)
    {
        using var stream = DatasetPreviews.Open(path);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("The file is no picture that can be read.");
        origin = codec.EncodedOrigin;

        // Only a JPEG has smaller sizes to offer; for any other the answer is the picture's own.
        var full = codec.Info.Size;
        var scaled = codec.GetScaledDimensions(Math.Min(1f, 2f * size / Math.Max(full.Width, full.Height)));
        if (Math.Max(scaled.Width, scaled.Height) < size) scaled = full;

        // Premultiplied: the filters below would mix the colour of what is transparent into its neighbours.
        var info = codec.Info.WithSize(scaled.Width, scaled.Height).WithColorType(SKColorType.Rgba8888)
            .WithAlphaType(codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);

        // Incomplete: a file that is cut off is judged by the part that is there, which is what the Gallery shows of it.
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result is SKCodecResult.Success or SKCodecResult.IncompleteInput) return bitmap;

        bitmap.Dispose();
        throw new InvalidDataException($"The picture could not be decoded ({result}).");
    }

    private static SKBitmap Resize(SKBitmap source, int width, int height)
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
        ?? throw new InvalidDataException("The picture could not be made small.");
}
