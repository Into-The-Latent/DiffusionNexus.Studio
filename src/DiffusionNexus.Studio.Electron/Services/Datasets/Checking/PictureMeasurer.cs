using System.Security.Cryptography;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;
using DiffusionNexus.Studio.Electron.Services.Imaging;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

/// <summary>What a look at one file brought.</summary>
/// <param name="Content">The hash of the file.</param>
/// <param name="Grey">The picture as it is compared with the others; null when it cannot be: it moves, or it is none.</param>
internal sealed record Measured(PictureMeasure Measure, byte[] Content, GreyPicture? Grey);

/// <summary>Looks at a picture for the check of its dataset (#139). What the numbers mean is in <see cref="PictureMath"/>.</summary>
internal static class PictureMeasurer
{
    // The sharpness was tried at this size: of a larger picture nobody sees the finest detail, and no trainer uses it.
    private const int LongSide = 1024;

    /// <summary>The numbers and the hash are of the very same bytes: the file is read once.</summary>
    /// <exception cref="IOException">It cannot be read right now. A file that is no picture is no exception but a measure.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public static Measured Measure(DatasetMedia media, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(media);

        byte[] file;
        using (var stream = DatasetPreviews.Open(media.Path))
        using (var bytes = new MemoryStream())
        {
            stream.CopyTo(bytes);
            file = bytes.ToArray();
        }

        ct.ThrowIfCancellationRequested();

        var content = SHA256.HashData(file);
        using var again = new MemoryStream(file, writable: false);
        var kind = AnimatedPicture.Of(again);
        if (kind != PictureKind.Still) return new Measured(Nothing(kind == PictureKind.Animated ? MeasureState.Animated : MeasureState.Unreadable), content, null);

        using var picture = Decode(file);
        if (picture is null) return new Measured(Nothing(MeasureState.Unreadable), content, null);

        ct.ThrowIfCancellationRequested();

        var grid = PictureMath.Grid(Grey(picture), picture.Width, picture.Height);
        using var smaller = Within(picture, LongSide);
        var scaled = smaller ?? picture;
        var (a, b) = PictureMath.Light(scaled.GetPixelSpan());
        var measure = new PictureMeasure(
            media.Length, media.LastWriteUtc, MeasureState.Measured, picture.Width, picture.Height, Sharpness(scaled), grid, JpegTables.QualityOf(file), a, b,
            PictureMath.IsOneColour(scaled.GetPixelSpan()));

        // Always this size, also of a smaller picture: the pictures are compared by it.
        var scale = (double)SamePictures.LongSide / Math.Max(scaled.Width, scaled.Height);
        using var small = SkiaScaling.Resize(scaled, Side(scaled.Width * scale), Side(scaled.Height * scale));
        return new Measured(measure, content, new GreyPicture(Grey(small), small.Width, small.Height));

        PictureMeasure Nothing(MeasureState state) => new(media.Length, media.LastWriteUtc, state, 0, 0, null, 1, null, 0, 0, IsEmpty: false);
    }

    /// <summary>Upright and on white, as a trainer reads it. Null: damaged. A file that is cut off is damaged too: a trainer refuses it, though a browser shows a part.</summary>
    private static SKBitmap? Decode(byte[] file)
    {
        using var data = SKData.CreateCopy(file);
        using var codec = SKCodec.Create(data);
        if (codec is null) return null;

        var isOpaque = codec.Info.AlphaType == SKAlphaType.Opaque;
        var info = codec.Info.WithColorType(SKColorType.Rgba8888).WithAlphaType(isOpaque ? SKAlphaType.Opaque : SKAlphaType.Premul);

        // Four bytes for each of its points: what does not fit into one piece of memory is refused by a trainer too, and mostly a broken head.
        if (info.BytesSize64 > int.MaxValue) return null;

        var decoded = new SKBitmap(info);
        try
        {
            if (codec.GetPixels(info, decoded.GetPixels()) != SKCodecResult.Success) return null;
            if (!isOpaque) decoded = Instead(decoded, OnWhite(decoded));
            if (DatasetPreviews.Upright(decoded, codec.EncodedOrigin) is { } upright) decoded = Instead(decoded, upright);

            var result = decoded;
            decoded = null;
            return result;
        }
        finally
        {
            decoded?.Dispose();
        }
    }

    private static SKBitmap Instead(SKBitmap before, SKBitmap after)
    {
        before.Dispose();
        return after;
    }

    private static SKBitmap OnWhite(SKBitmap picture)
    {
        var white = new SKBitmap(picture.Info.WithAlphaType(SKAlphaType.Opaque));
        using var canvas = new SKCanvas(white);
        canvas.Clear(SKColors.White);
        canvas.DrawBitmap(picture, 0, 0, SKSamplingOptions.Default);
        canvas.Flush();
        return white;
    }

    private static double? Sharpness(SKBitmap picture)
    {
        // Too few tiles anyway, and nothing to divide.
        if (picture.Width < 64 || picture.Height < 64) return null;
        return PictureMath.Sharpness(Grey(picture), Without(2), Without(4), Without(8), picture.Width, picture.Height);

        byte[] Without(int part)
        {
            using var small = SkiaScaling.Resize(picture, picture.Width / part, picture.Height / part);
            using var large = SkiaScaling.Resize(small, picture.Width, picture.Height);
            return Grey(large);
        }
    }

    private static SKBitmap? Within(SKBitmap picture, int longSide)
    {
        var scale = (double)longSide / Math.Max(picture.Width, picture.Height);
        return scale >= 1 ? null : SkiaScaling.Resize(picture, Side(picture.Width * scale), Side(picture.Height * scale));
    }

    private static int Side(double length) => Math.Max(1, (int)Math.Round(length));

    private static byte[] Grey(SKBitmap picture)
    {
        var pixels = picture.GetPixelSpan();
        var grey = new byte[picture.Width * picture.Height];
        for (int i = 0, at = 0; i < grey.Length; i++, at += 4) grey[i] = (byte)(pixels[at] * 0.2126f + pixels[at + 1] * 0.7152f + pixels[at + 2] * 0.0722f + 0.5f);
        return grey;
    }
}
