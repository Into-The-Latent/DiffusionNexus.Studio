using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Downloads;

/// <summary>
/// Where the old app keeps the files Studio brings over once and only reads: its waitlist (#47) and its recipes (#49). One
/// rule for both, so a test run can never read the owner's real files through one of them.
/// </summary>
public static class OldAppFolder
{
    /// <summary>
    /// The old app's folder (review rounds 1 and 2 of #47). In a normal run always its usual place,
    /// <c>%LocalAppData%\DiffusionNexus</c>: the old app writes its files there whatever its database's place. In a run with a
    /// data folder of its own (<see cref="StudioPaths.HasOwnDataFolder"/>, a test run) only the folder above a database that
    /// lies in a folder named <c>Data</c> (a scratch <c>…\oldapp\Data\…</c>), never that usual place, and nothing for a path
    /// that is not a plain local one (a share or a device or long-path prefix: two separators at its start; relative; blank),
    /// which could hide the usual place from the comparison. A junction that leads to the usual place is accepted as it is:
    /// only someone writing a test run's settings can make one.
    /// </summary>
    /// <param name="databasePath">The old database the library import would read (<c>legacyDatabasePath</c>, else the default).</param>
    /// <param name="localAppData">The user's local application data folder (a seam for tests).</param>
    /// <returns>The folder, or null when this run reads nothing of the old app's.</returns>
    public static string? Find(string databasePath, bool ownDataFolder, string localAppData)
    {
        var usual = Path.Combine(localAppData, "DiffusionNexus");
        if (!ownDataFolder)
            return usual;

        if (!IsPlainLocal(databasePath))
            return null;

        var data = Path.GetDirectoryName(databasePath);
        if (string.IsNullOrEmpty(data)
            || !string.Equals(Path.GetFileName(data), "Data", StringComparison.OrdinalIgnoreCase)
            || Path.GetDirectoryName(data) is not { Length: > 0 } folder)
        {
            return null;
        }

        return SameFolder(folder, usual) ? null : folder;
    }

    /// <summary>A full local path: not blank, not relative, not starting with two separators (a share, <c>\\?\</c>, <c>\\.\</c>).</summary>
    private static bool IsPlainLocal(string path) =>
        !string.IsNullOrWhiteSpace(path)
        && Path.IsPathFullyQualified(path)
        && !(path.Length >= 2 && IsSeparator(path[0]) && IsSeparator(path[1]));

    private static bool IsSeparator(char c) => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar;

    /// <summary>Two folders are the same: full paths, case ignored, trailing separators ignored.</summary>
    private static bool SameFolder(string a, string b) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            StringComparison.OrdinalIgnoreCase);
}
