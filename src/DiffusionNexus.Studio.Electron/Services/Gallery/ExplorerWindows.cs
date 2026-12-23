namespace DiffusionNexus.Studio.Electron.Services.Gallery;

/// <summary>Which Explorer windows show the selected files (#79): one per folder, however many files are in it.</summary>
internal static class ExplorerWindows
{
    /// <summary>More than these are only opened after a question.</summary>
    internal const int WithoutAsking = 3;

    /// <summary>
    /// For each folder, in the order of the files, the first file of it: Explorer opens its folder and selects that one. Folders are the
    /// same without regard to case, as Windows compares them; a sub-folder is a folder of its own.
    /// </summary>
    /// <param name="paths">Full paths of files.</param>
    internal static IReadOnlyList<string> For(IEnumerable<string> paths) =>
        [.. paths.DistinctBy(p => Path.GetDirectoryName(p), StringComparer.OrdinalIgnoreCase)];
}
