namespace DiffusionNexus.Studio.Core.Library;

/// <summary>
/// Folder paths compared the way a user means them (#42): <c>E:\AI\Loras\</c> and <c>e:/ai/loras</c> are one folder.
/// Text only, no disk access, so it answers the same for a drive that is not there right now.
/// </summary>
public static class FolderPaths
{
    /// <summary>The same folder: case ignored, / and \ alike, a trailing separator ignored.</summary>
    public static bool Same(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether <paramref name="path"/> lies inside <paramref name="folder"/>, by whole segments: <c>D:\ModelsOld</c> is
    /// not inside <c>D:\Models</c>, and a folder is not inside itself.
    /// </summary>
    public static bool IsInside(string path, string folder)
    {
        var p = Normalize(path);
        var f = Normalize(folder);
        // The folder's own separator is added, so only a whole segment matches; a drive root ("E:") gets one too.
        return p.Length > f.Length + 1
            && p.StartsWith(f + '\\', StringComparison.OrdinalIgnoreCase);
    }

    // Backslashes only and no separator at the end: "E:\" becomes "E:", which is how a root then compares to itself and
    // to the folders below it. Ordinal-ignore-case, as every path comparison in Studio (SQLite's NOCASE folds ASCII only).
    private static string Normalize(string path) => path.Trim().Replace('/', '\\').TrimEnd('\\');
}
