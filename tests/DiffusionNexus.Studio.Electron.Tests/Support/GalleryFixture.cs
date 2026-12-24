using DiffusionNexus.Studio.Core.Settings;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>Real gallery folders in the temp folder (#74), removed at the end of the test.</summary>
internal sealed class GalleryFixture : IDisposable
{
    private static readonly DateTime Noon = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    public GalleryFixture() => Directory.CreateDirectory(Root);

    private string Home { get; } = Path.Combine(Path.GetTempPath(), "dn-studio-gallery", Guid.NewGuid().ToString("N"));

    /// <summary>The gallery folder of <see cref="StudioSettings"/>.</summary>
    public string Root => Path.Combine(Home, "gallery");

    public string Previews => Path.Combine(Home, "previews");

    public string PathOf(params string[] parts) => Path.Combine([Home, .. parts]);

    /// <summary>A real picture below <see cref="Root"/>, created <paramref name="minutes"/> after noon.</summary>
    public string Picture(string relative, int minutes = 0, int width = 4, int height = 4)
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, DatasetFixture.Encode(width, height, SKColors.Teal, SKEncodedImageFormat.Png));
        File.SetCreationTimeUtc(path, Noon.AddMinutes(minutes));
        return path;
    }

    /// <summary>A real picture with this settings text (A1111's "parameters") in it.</summary>
    public string PictureMadeWith(string relative, string parameters, int minutes = 0, int width = 4, int height = 4)
    {
        var path = Picture(relative, minutes, width, height);
        var png = File.ReadAllBytes(path);
        byte[] text = [.. "parameters\0"u8, .. System.Text.Encoding.Latin1.GetBytes(parameters)];
        var length = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, text.Length);

        // Behind the signature and the header (8 + 25 bytes). Nobody checks the sum of a text chunk.
        File.WriteAllBytes(path, [.. png[..33], .. length, .. "tEXt"u8, .. text, 0, 0, 0, 0, .. png[33..]]);
        File.SetCreationTimeUtc(path, Noon.AddMinutes(minutes));
        return path;
    }

    /// <summary>A JPEG whose pixels are half one colour, half the other, side by side, with the camera's word on how it was held (6: a quarter turn).</summary>
    public string TurnedPhoto(string relative, int width, int height, SKColor left, SKColor right, byte orientation = 6)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(left);
            using var paint = new SKPaint { Color = right };
            canvas.DrawRect(width / 2f, 0, width / 2f, height, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        var jpeg = data.ToArray();
        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, 0, 0, 0, 0
        ];
        var path = Path.Combine(Root, relative);
        File.WriteAllBytes(path, [.. jpeg[..2], .. exif, .. jpeg[2..]]);
        return path;
    }

    /// <summary>A file that only has a video's name.</summary>
    public string Video(string relative, int minutes = 0)
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "video");
        File.SetCreationTimeUtc(path, Noon.AddMinutes(minutes));
        return path;
    }

    /// <summary>The file was created at this moment of the PC's local time ("2026-12-21 23:59").</summary>
    public string Created(string path, string local)
    {
        File.SetCreationTimeUtc(path, DateTime.SpecifyKind(DateTime.Parse(local, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Local).ToUniversalTime());
        return path;
    }

    /// <summary>Settings with these gallery folders, all switched on.</summary>
    public static StudioSettings SettingsWith(params string[] folders) => SettingsWith([.. folders.Select(f => new FolderSetting(f, true))]);

    public static StudioSettings SettingsWith(IReadOnlyList<FolderSetting>? folders) =>
        new(UpdateChannel.Stable, Imported: ImportedSettings.None with { GalleryFolders = folders });

    public void Dispose()
    {
        // A look at the folders, or a preview being made, may outlive the page that asked for it.
        for (var attempt = 0; Directory.Exists(Home); attempt++)
        {
            try
            {
                Directory.Delete(Home, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 100)
            {
                Thread.Sleep(50);
            }
        }
    }
}
