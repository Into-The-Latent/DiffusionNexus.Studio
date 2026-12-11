namespace DiffusionNexus.Studio.Data.Tests.Support;

/// <summary>
/// A fresh folder under the temp path, deleted on dispose. Tests keep their database files here,
/// never in Studio's real folders.
/// </summary>
internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"dn-studio-data-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    /// <summary>A file path inside the folder; the file itself is not created.</summary>
    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        // A file a test left open must not fail the test run; the temp folder is cleaned up later.
        try { Directory.Delete(Path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
