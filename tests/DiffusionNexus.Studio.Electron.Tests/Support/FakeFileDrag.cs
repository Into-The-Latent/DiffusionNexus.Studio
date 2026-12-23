using DiffusionNexus.Studio.Electron.Services.Gallery;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>Remembers what would have been dragged.</summary>
internal sealed class FakeFileDrag : IFileDrag
{
    public List<(IReadOnlyList<string> Paths, byte[] Picture)> Started { get; } = [];

    /// <summary>When set, no drag can be started.</summary>
    public bool Refuses { get; set; }

    public bool Start(IReadOnlyList<string> paths, byte[] picturePng)
    {
        Started.Add((paths, picturePng));
        return !Refuses;
    }
}
