using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Tests.Support;

/// <summary>A Recycle Bin in the temp folder. It really takes the items away, and can refuse some by name.</summary>
internal sealed class FakeRecycleBin : IRecycleBin, IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dn-studio-bin").FullName;

    /// <summary>The names (without a folder) it refuses, as Windows refuses a file that is in use.</summary>
    public HashSet<string> Refused { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The full paths that were taken, in order.</summary>
    public List<string> Taken { get; } = [];

    /// <summary>The content of the last file taken under this name.</summary>
    public string ContentOf(string name) =>
        File.ReadAllText(Path.Combine(_folder, Taken.FindLastIndex(p => Path.GetFileName(p) == name).ToString(), name));

    /// <summary>The names of the files in the last folder taken under this name.</summary>
    public IEnumerable<string> FilesOf(string folder) =>
        Directory.GetFiles(Path.Combine(_folder, Taken.FindLastIndex(p => Path.GetFileName(p) == folder).ToString(), folder)).Select(p => Path.GetFileName(p));

    public Task<bool> MoveAsync(string path, CancellationToken ct = default)
    {
        if (Refused.Contains(Path.GetFileName(path)) || (!File.Exists(path) && !Directory.Exists(path)))
            return Task.FromResult(false);

        var target = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, Taken.Count.ToString())).FullName, Path.GetFileName(path));
        Directory.Move(path, target);
        Taken.Add(path);
        return Task.FromResult(true);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
