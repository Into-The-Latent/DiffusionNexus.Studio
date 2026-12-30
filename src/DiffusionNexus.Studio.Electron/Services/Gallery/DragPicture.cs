using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

/// <summary>
/// The picture beside the mouse while files are dragged out of the Gallery (#81): the dragged file's small preview, and the number of files
/// when there are several. The mouse button is down while it is made, so it is a plain sign when the preview is not there in time.
/// </summary>
public sealed class DragPicture
{
    internal const int Side = 96;

    /// <summary>How long the drag waits for the preview.</summary>
    internal static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(150);

    private static readonly SKColor Dark = new(0x24, 0x28, 0x31);
    private static readonly SKColor Edge = new(0xFF, 0xFF, 0xFF, 0xB0);

    // --accent of app.css.
    private static readonly SKColor Accent = new(0x1F, 0xB8, 0xA6);

    private readonly Func<DatasetMedia, Task<string?>> _previewOf;
    private readonly TimeProvider _clock;

    public DragPicture(DatasetPreviews previews, TimeProvider clock)
        : this(media => previews.GetAsync(media), clock)
    {
    }

    /// <param name="previewOf"><see cref="DatasetPreviews.GetAsync"/>.</param>
    internal DragPicture(Func<DatasetMedia, Task<string?>> previewOf, TimeProvider clock) => (_previewOf, _clock) = (previewOf, clock);

    /// <summary>A PNG of <see cref="Side"/> × <see cref="Side"/> px, in <see cref="Limit"/> at most. Never throws for the file.</summary>
    /// <param name="media">The file under the mouse.</param>
    /// <param name="isBlurred">SFW mode blurs it: nothing of it is shown here either, and its preview is not even asked for.</param>
    /// <param name="files">How many files are dragged.</param>
    public async Task<byte[]> MakeAsync(DatasetMedia media, bool isBlurred, int files)
    {
        ArgumentNullException.ThrowIfNull(media);

        // Both off the window's thread, and at once: the sign is ready when the time for the preview is over.
        var sign = Task.Run(() => Draw(null, files));
        if (isBlurred) return await sign;

        try
        {
            var shown = Task.Run(async () =>
            {
                using var preview = await _previewOf(media) is { } path ? SKBitmap.Decode(path) : null;
                return preview is null ? null : Draw(preview, files);
            });
            return await shown.WaitAsync(Limit, _clock) ?? await sign;
        }
        catch (Exception)
        {
            // Not in time, or the preview could not be read: a drag without it is better than none.
            return await sign;
        }
    }

    /// <summary>"3"; "999+" for more than fit.</summary>
    internal static string? BadgeText(int files) => files switch { <= 1 => null, > 999 => "999+", _ => LibraryText.Number(files) };

    private static byte[] Draw(SKBitmap? preview, int files)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(Side, Side, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(Dark);
            if (preview is null) DrawSign(canvas);
            else DrawCropped(canvas, preview);

            using var edge = new SKPaint { Color = Edge, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
            canvas.DrawRect(0.5f, 0.5f, Side - 1, Side - 1, edge);
            if (BadgeText(files) is { } number) DrawBadge(canvas, number);
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // The middle of it, as the tiles show it.
    private static void DrawCropped(SKCanvas canvas, SKBitmap preview)
    {
        float side = Math.Min(preview.Width, preview.Height);
        var middle = SKRect.Create((preview.Width - side) / 2, (preview.Height - side) / 2, side, side);
        using var image = SKImage.FromBitmap(preview);
        canvas.DrawImage(image, middle, SKRect.Create(Side, Side), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
    }

    // A frame with a sun and a mountain.
    private static void DrawSign(SKCanvas canvas)
    {
        using var line = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 4, IsAntialias = true };
        using var fill = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawRoundRect(SKRect.Create(22, 27, 52, 42), 5, 5, line);
        canvas.DrawCircle(36, 40, 4.5f, fill);
        using var mountain = new SKPathBuilder();
        mountain.MoveTo(28, 63);
        mountain.LineTo(42, 50);
        mountain.LineTo(48, 55);
        mountain.LineTo(57, 43);
        mountain.LineTo(68, 63);
        mountain.Close();
        using var path = mountain.Detach();
        canvas.DrawPath(path, fill);
    }

    // Bottom right. Round, and as wide as its number.
    private static void DrawBadge(SKCanvas canvas, string number)
    {
        const float height = 28, gap = 4;
        using var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
        using var font = new SKFont(typeface, 15);
        using var dark = new SKPaint { Color = Dark, IsAntialias = true };
        using var accent = new SKPaint { Color = Accent, IsAntialias = true };
        var width = Math.Max(height, font.MeasureText(number) + 14);
        var badge = SKRect.Create(Side - gap - width, Side - gap - height, width, height);
        canvas.DrawRoundRect(badge, height / 2, height / 2, accent);
        canvas.DrawText(number, badge.MidX, badge.MidY - (font.Metrics.Ascent + font.Metrics.Descent) / 2, SKTextAlign.Center, font, dark);
    }
}
