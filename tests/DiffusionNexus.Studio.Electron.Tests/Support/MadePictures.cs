using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>
/// Made pictures for the check of a dataset (#139), and what can be wrong with one. As much detail of every size as of any other, which is how photos are. The
/// same seed is the same picture; the caller disposes what it gets.
/// </summary>
internal static class MadePictures
{
    public static SKBitmap Scene(int seed, int width = 768, int height = 640)
    {
        var random = new Random(seed);
        var light = new float[width * height * 3];
        for (var size = 1; size <= Math.Max(width, height) / 3; size *= 2)
        {
            using var noise = new SKBitmap(new SKImageInfo(Math.Max(2, width / size), Math.Max(2, height / size), SKColorType.Rgba8888, SKAlphaType.Opaque));
            var pixels = noise.GetPixelSpan();
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var grey = random.Next(-40, 41);
                for (var c = 0; c < 3; c++) pixels[i + c] = (byte)(128 + grey + random.Next(-8, 9));
                pixels[i + 3] = 255;
            }

            using var large = noise.Resize(noise.Info.WithSize(width, height), new SKSamplingOptions(SKCubicResampler.CatmullRom));
            var part = large.GetPixelSpan();
            for (var i = 0; i < width * height; i++)
                for (var c = 0; c < 3; c++) light[i * 3 + c] += part[i * 4 + c] - 128;
        }

        var scene = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var result = scene.GetPixelSpan();
        for (var i = 0; i < width * height; i++)
        {
            for (var c = 0; c < 3; c++) result[i * 4 + c] = (byte)Math.Clamp(118 + light[i * 3 + c], 0, 255);
            result[i * 4 + 3] = 255;
        }

        return scene;
    }

    public static SKBitmap Blurred(SKBitmap picture, float by) => Drawn(picture, picture.Width, picture.Height, (canvas, image) =>
    {
        using var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(by, by, SKShaderTileMode.Clamp) };
        canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default, paint);
    });

    public static SKBitmap Enlarged(SKBitmap picture, int times)
    {
        using var small = picture.Resize(picture.Info.WithSize(picture.Width / times, picture.Height / times), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return small.Resize(picture.Info, new SKSamplingOptions(SKCubicResampler.CatmullRom));
    }

    public static SKBitmap Mirrored(SKBitmap picture) => Drawn(picture, picture.Width, picture.Height, (canvas, image) =>
    {
        canvas.Scale(-1, 1);
        canvas.DrawImage(image, -picture.Width, 0, SKSamplingOptions.Default);
    });

    /// <param name="off">The part of each side that is cut away.</param>
    public static SKBitmap Cropped(SKBitmap picture, double off) => Drawn(picture, (int)(picture.Width * (1 - off)), (int)(picture.Height * (1 - off)),
        (canvas, image) => canvas.DrawImage(image, (int)(-picture.Width * off / 3), (int)(-picture.Height * off / 2), SKSamplingOptions.Default));

    public static SKBitmap Tinted(SKBitmap picture, float red, float green, float blue)
    {
        var tinted = picture.Copy();
        var pixels = tinted.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = (byte)Math.Min(255, pixels[i] * red);
            pixels[i + 1] = (byte)Math.Min(255, pixels[i + 1] * green);
            pixels[i + 2] = (byte)Math.Min(255, pixels[i + 2] * blue);
        }

        return tinted;
    }

    public static SKBitmap Plain(SKColor colour, int width = 768, int height = 640)
    {
        var plain = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        plain.Erase(colour);
        return plain;
    }

    /// <summary>Saved as a JPEG and opened again.</summary>
    public static SKBitmap ThroughJpeg(SKBitmap picture, int quality) => SKBitmap.Decode(Encoded(picture, SKEncodedImageFormat.Jpeg, quality));

    public static byte[] Encoded(SKBitmap picture, SKEncodedImageFormat format = SKEncodedImageFormat.Png, int quality = 90)
    {
        using var image = SKImage.FromBitmap(picture);
        using var data = image.Encode(format, quality);
        return data.ToArray();
    }

    /// <summary>Writes it and disposes it.</summary>
    public static string Save(this SKBitmap picture, string path, SKEncodedImageFormat format = SKEncodedImageFormat.Png, int quality = 90)
    {
        using (picture)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, Encoded(picture, format, quality));
            return path;
        }
    }

    private static SKBitmap Drawn(SKBitmap picture, int width, int height, Action<SKCanvas, SKImage> draw)
    {
        var drawn = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(drawn);
        using var image = SKImage.FromBitmap(picture);
        draw(canvas, image);
        canvas.Flush();
        return drawn;
    }
}
