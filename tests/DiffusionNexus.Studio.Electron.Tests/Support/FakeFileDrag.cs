using DiffusionNexus.Studio.Electron.Services.Gallery;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>Remembers what would have been dragged.</summary>
internal sealed class FakeFileDrag : IFileDrag
{
    public List<(IReadOnlyList<string> Paths, byte[] Picture)> Started { get; } = [];

    /// <summary>What the next ones are answered with.</summary>
    public FileDragResult Answer { get; set; }

    public FileDragResult Start(IReadOnlyList<string> paths, byte[] picturePng)
    {
        Started.Add((paths, picturePng));
        return Answer;
    }
}
