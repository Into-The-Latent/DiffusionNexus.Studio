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

/// <summary>Really deletes, so a page that reads again sees it; refuses the names a test sets.</summary>
internal sealed class FixtureBin : IRecycleBin
{
    public HashSet<string> Refused { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Taken { get; } = [];

    /// <summary>Set: every item waits for a release, so a test can act while a deletion is under way.</summary>
    public SemaphoreSlim? Gate { get; set; }

    public async Task<bool> MoveAsync(string path, CancellationToken ct = default)
    {
        if (Gate is not null) await Gate.WaitAsync(CancellationToken.None);
        if (Refused.Contains(Path.GetFileName(path))) return false;
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        else if (File.Exists(path)) File.Delete(path);
        else return false;

        Taken.Add(path);
        return true;
    }
}
