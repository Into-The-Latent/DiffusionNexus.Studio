namespace DiffusionNexus.Studio.Engine.Tests.Support;

/// <summary>A folder of the test's own; its name has a blank and an umlaut, as the user's folders do. It is short: Python's packages need the rest of a path.</summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateDirectory(
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"Künstlich {Guid.NewGuid().ToString("N")[..10]}")).FullName;

    public string At(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    /// <summary>A file with that many bytes; its folders are made.</summary>
    public string File(string path, long bytes = 10)
    {
        var full = At(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        using var stream = System.IO.File.Create(full);
        stream.SetLength(bytes);
        return full;
    }

    public string Folder(string path) => Directory.CreateDirectory(At(path)).FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows' own cleaning takes it.
        }
    }
}
