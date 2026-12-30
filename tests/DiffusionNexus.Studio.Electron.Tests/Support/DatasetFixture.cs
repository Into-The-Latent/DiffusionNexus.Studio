using System.Text;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Settings;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>Real dataset folders in the temp folder for the pages' tests, and a Recycle Bin that can refuse.</summary>
internal sealed class DatasetFixture : IDisposable
{
    public DatasetFixture() => Directory.CreateDirectory(Root);

    private string Home { get; } = Path.Combine(Path.GetTempPath(), "dn-studio-pages", Guid.NewGuid().ToString("N"));

    public string Root => Path.Combine(Home, "datasets");

    /// <summary>A folder outside the datasets, for exports and files to add.</summary>
    public string Other => Directory.CreateDirectory(Path.Combine(Home, "other")).FullName;

    public string Previews => Path.Combine(Home, "previews");

    public FixtureBin Bin { get; } = new();

    public string PathOf(params string[] parts) => Path.Combine([Root, .. parts]);

    public string Write(string relative, string content = "x")
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    public string Picture(string relative, int width = 4, int height = 4, SKColor? color = null)
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Encode(width, height, color ?? SKColors.Teal, SKEncodedImageFormat.Png));
        return path;
    }

    /// <summary>The first bytes of a PNG that says it has 60,000 × 60,000 pixels: no memory is big enough for it.</summary>
    public static byte[] HugePicture()
    {
        byte[] header = [.. "IHDR"u8, 0, 0, 0xEA, 0x60, 0, 0, 0xEA, 0x60, 8, 6, 0, 0, 0];
        var sum = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(sum, Crc(header));
        return [0x89, .. "PNG"u8, 13, 10, 26, 10, 0, 0, 0, 13, .. header, .. sum, 0, 0, 0, 4, .. "IDAT"u8, 0, 0, 0, 0, 0, 0, 0, 0];
    }

    private static uint Crc(ReadOnlySpan<byte> bytes)
    {
        var crc = uint.MaxValue;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) == 0 ? crc >> 1 : (crc >> 1) ^ 0xEDB88320;
        }

        return ~crc;
    }

    public static byte[] Encode(int width, int height, SKColor color, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    public void Settings(string dataset, string json) => Write(Path.Combine(dataset, ".dataset", "config.json"), json);

    public StudioSettings StudioSettings(params string[] categories) => new(UpdateChannel.Stable, Imported: ImportedSettings.None with
    {
        DatasetStoragePath = Root,
        DatasetCategories = categories.Length == 0 ? null : [.. categories.Select(c => new DatasetCategorySetting(c))]
    });

    public Dataset Read(string name) => new DatasetReader().Read(Root, name)!;

    public DatasetContent Content(string name, int version) =>
        new DatasetReader().ReadContent(Read(name).Versions.Single(v => v.Number == version));

    /// <summary>A file in a version that Windows refuses to delete, while the version's folder can be renamed.</summary>
    public void Undeletable(string dataset, string version)
    {
        var file = Write(Path.Combine(dataset, version, "Notes", "keep.txt"));
        _denied.Add(Path.GetFileName(Path.GetDirectoryName(file))!);
        Access(file, "/deny", $"{Me}:(D)");
        Access(Path.GetDirectoryName(file)!, "/deny", $"{Me}:(DC)");
    }

    private readonly List<string> _denied = [];

    private static string Me => $"{Environment.UserDomainName}\\{Environment.UserName}";

    private static void Access(string path, params string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo("icacls") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in (string[])[path, .. arguments]) start.ArgumentList.Add(argument);
        using var icacls = System.Diagnostics.Process.Start(start)!;
        icacls.StandardOutput.ReadToEnd();
        icacls.WaitForExit();
    }

    public void Dispose()
    {
        if (_denied.Count > 0) Access(Home, "/remove:d", Me, "/T", "/C");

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

/// <summary>Really deletes, so a page that reads again sees it; refuses the names a test sets.</summary>
internal sealed class FixtureBin : IRecycleBin
{
    public HashSet<string> Refused { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Taken { get; } = [];

    /// <summary>Everything it was given, also what it refused.</summary>
    public List<string> Asked { get; } = [];

    /// <summary>Set: it throws it for these names, as if the way to Electron were gone.</summary>
    public HashSet<string> Broken { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Set: every item waits for a release, so a test can act while a deletion is under way.</summary>
    public SemaphoreSlim? Gate { get; set; }

    public async Task<bool> MoveAsync(string path, CancellationToken ct = default)
    {
        Asked.Add(path);
        if (Gate is not null) await Gate.WaitAsync(CancellationToken.None);
        if (Broken.Contains(Path.GetFileName(path))) throw new InvalidOperationException("The bridge is gone.");
        if (Refused.Contains(Path.GetFileName(path))) return false;
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        else if (File.Exists(path)) File.Delete(path);
        else return false;

        Taken.Add(path);
        return true;
    }
}
