using System.Text;

namespace DiffusionNexus.Studio.Core.Tests.Support;

/// <summary>A dataset folder in the temp folder, built file by file and removed at the end of the test.</summary>
internal sealed class DatasetFolder : IDisposable
{
    public DatasetFolder() => Directory.CreateDirectory(Root);

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "dn-studio-datasets", Guid.NewGuid().ToString("N"));

    public string PathOf(params string[] parts) => Path.Combine([Root, .. parts]);

    /// <summary>Writes a file below the root, UTF-8 without a byte order mark, and returns its full path.</summary>
    public string Write(string relative, string content = "x")
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    public string Folder(string relative)
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(path);
        return path;
    }

    public void Settings(string dataset, string json) => Write(Path.Combine(dataset, ".dataset", "config.json"), json);

    /// <summary>Every file below the root with its size, its time and its content: equal before and after means untouched.</summary>
    public IReadOnlyList<string> Snapshot(string relative = "")
    {
        var folder = Path.Combine(Root, relative);
        return
        [
            .. Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
                .Order(StringComparer.Ordinal)
                .Select(p => File.Exists(p)
                    ? $"{Path.GetRelativePath(folder, p)}|{File.GetLastWriteTimeUtc(p).Ticks}|{Convert.ToHexString(File.ReadAllBytes(p))}"
                    : Path.GetRelativePath(folder, p)),
        ];
    }

    /// <summary>The names directly inside a folder, sorted.</summary>
    public IReadOnlyList<string> Names(params string[] parts) =>
        [.. Directory.EnumerateFileSystemEntries(PathOf(parts)).Select(p => Path.GetFileName(p)).Order(StringComparer.OrdinalIgnoreCase)];

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(Root, recursive: true);
    }
}
