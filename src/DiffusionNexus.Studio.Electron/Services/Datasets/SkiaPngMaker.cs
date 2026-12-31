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
        using var decoded = new SKBitmap(codec.Info.WithColorType(SKColorType.Rgba8888).WithAlphaType(SKAlphaType.Premul));

        // Not even the part that is there of a file that is cut off: a trainer would learn the rest as black.
        if (codec.GetPixels(decoded.Info, decoded.GetPixels()) != SKCodecResult.Success) throw new InvalidDataException("The file is damaged.");

        // Trainers drop the transparency, and what is under it may be any colour. The tagger puts white there too.
        using var opaque = new SKBitmap(decoded.Info.WithAlphaType(SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(opaque))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(decoded, 0, 0, SKSamplingOptions.Default);
        }

        using var image = SKImage.FromBitmap(opaque);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100) ?? throw new InvalidDataException("It is too large.");
        data.SaveTo(png);
    }
}
