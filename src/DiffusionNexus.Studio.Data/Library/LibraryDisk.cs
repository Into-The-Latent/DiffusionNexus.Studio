namespace DiffusionNexus.Studio.Data.Library;

/// <summary>
/// What the missing-files check asks the disk. The real answers by default; tests pass their own, so a drive that
/// drops out or a link whose target is offline can be played without one.
/// </summary>
internal sealed class LibraryDisk
{
    /// <summary>The real disk.</summary>
    public static LibraryDisk Real { get; } = new();

    /// <summary>Whether a path root (<c>D:\</c>, <c>\\server\share\</c>) can be reached right now.</summary>
    public Func<string, bool> RootReachable { get; init; } = Directory.Exists;

    public Func<string, bool> FileExists { get; init; } = File.Exists;

    public Func<string, bool> DirectoryExists { get; init; } = Directory.Exists;

    /// <summary>
    /// Whether an existing directory is a link (a junction or a symbolic link) whose final target is gone or lies on a
    /// root that cannot be reached: everything under it looks absent although it may only be offline.
    /// </summary>
    public Func<string, bool> IsBrokenLink { get; init; } = IsBrokenLinkOnDisk;

    // Any failure while resolving counts as broken: a file flagged missing by mistake can be removed and dismissed for
    // good, one left unknown costs nothing.
    private static bool IsBrokenLinkOnDisk(string directory)
    {
        try
        {
            var info = new DirectoryInfo(directory);
            if (!info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return false;

            // Null: a reparse point that is no link (a cloud placeholder, say), an ordinary folder for this check.
            if (info.ResolveLinkTarget(returnFinalTarget: true) is not { } target)
                return false;

            var root = Path.GetPathRoot(target.FullName);
            return string.IsNullOrEmpty(root) || !Directory.Exists(root) || !Directory.Exists(target.FullName);
        }
        catch (Exception)
        {
            return true;
        }
    }
}
