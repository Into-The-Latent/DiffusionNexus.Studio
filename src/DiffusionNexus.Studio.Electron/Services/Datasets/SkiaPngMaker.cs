using DiffusionNexus.Studio.Core.Datasets;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

/// <inheritdoc cref="IPngMaker" />
internal sealed class SkiaPngMaker : IPngMaker
{
    public void Make(string picture, Stream png)
    {
        using var stream = DatasetPreviews.Open(picture);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("It is no picture, or a damaged one.");

        // The header alone says how large it is, and a damaged one says anything.
        var info = codec.Info.WithColorType(SKColorType.Rgba8888).WithAlphaType(SKAlphaType.Unpremul);
        using var decoded = new SKBitmap();
        if (info.BytesSize64 > int.MaxValue || !decoded.TryAllocPixels(info)) throw new InvalidDataException("It is too large.");

        // Not even the part that is there of a file that is cut off: a trainer would learn the rest as black.
        if (codec.GetPixels(info, decoded.GetPixels()) != SKCodecResult.Success) throw new InvalidDataException("The file is damaged.");

        PutOnWhite(decoded.GetPixelSpan(), codec.EncodedFormat == SKEncodedImageFormat.Bmp);

        // Packed quickly: as small as it can be takes seconds for a large picture.
        // A photo that was given one of these endings says how to turn it, and a PNG cannot.
        using var turned = DatasetPreviews.Upright(decoded, codec.EncodedOrigin);
        var upright = turned ?? decoded;
        using var opaque = new SKPixmap(upright.Info.WithAlphaType(SKAlphaType.Opaque), upright.GetPixels());
        using var data = opaque.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 1)) ?? throw new InvalidDataException("It is too large.");
        data.SaveTo(png);
    }

    // Trainers drop the transparency, and what is under it may be any colour. The tagger puts white there too.
    private static void PutOnWhite(Span<byte> pixels, bool isBmp)
    {
        // Some programs name the transparency of a BMP and leave it at 0 everywhere: then it says nothing.
        var isMeant = !isBmp;
        for (var i = 3; i < pixels.Length && !isMeant; i += 4) isMeant = pixels[i] != 0;

        for (var i = 0; i < pixels.Length; i += 4)
        {
            var alpha = pixels[i + 3];
            pixels[i + 3] = 255;
            if (alpha == 255 || !isMeant) continue;

            for (var c = i; c < i + 3; c++) pixels[c] = (byte)((pixels[c] * alpha + 255 * (255 - alpha) + 127) / 255);
        }
    }
}
