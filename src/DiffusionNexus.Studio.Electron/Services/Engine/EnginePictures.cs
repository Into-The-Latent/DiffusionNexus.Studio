using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Services.Engine;

/// <summary>
/// The copies of dataset pictures the engine looks at (#117): small, because more pixels only cost room in the model, and the right way up, because
/// ComfyUI does not turn them as the picture says.
/// </summary>
internal sealed class EnginePictures : IEnginePictures
{
    public Task<bool> CopyAsync(DatasetMedia media, string target, int longSide, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(media);
        return media.IsVideo ? Task.FromResult(false) : Task.Run(() => Copy(media.Path, target, longSide), ct);
    }

    private static bool Copy(string source, string target, int longSide)
    {
        using var stream = DatasetPreviews.Open(source);
        using var codec = SKCodec.Create(stream);
        if (codec is null) return false;

        var scale = Math.Min(1f, (float)longSide / Math.Max(codec.Info.Width, codec.Info.Height));

        // A JPEG is decoded at a fraction of its size, twice the needed one at least.
        var decodeSize = codec.GetScaledDimensions(Math.Min(1f, scale * 2));
        using var decoded = new SKBitmap(new SKImageInfo(decodeSize.Width, decodeSize.Height, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
        if (codec.GetPixels(decoded.Info, decoded.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) return false;

        var size = new SKImageInfo(
            Math.Max(1, (int)Math.Round(codec.Info.Width * scale)), Math.Max(1, (int)Math.Round(codec.Info.Height * scale)), SKImageInfo.PlatformColorType,
            SKAlphaType.Premul);
        using var small = decoded.Info.Size == size.Size ? null : decoded.Resize(size, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var upright = DatasetPreviews.Upright(small ?? decoded, codec.EncodedOrigin);

        // What is see-through is white for the engine too, not black.
        using var surface = SKSurface.Create(new SKImageInfo((upright ?? small ?? decoded).Width, (upright ?? small ?? decoded).Height, SKImageInfo.PlatformColorType, SKAlphaType.Opaque));
        if (surface is null) return false;

        surface.Canvas.Clear(SKColors.White);
        surface.Canvas.DrawBitmap(upright ?? small ?? decoded, 0, 0, SKSamplingOptions.Default);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        if (data is null) return false;

        try
        {
            using var file = File.Create(target);
            data.SaveTo(file);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not the picture's fault, and the next one would not get further.
            throw new EngineProblemException("Studio cannot write into its own folder for the engine's pictures. Is the disk full?", ex.Message);
        }
    }
}
