namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>
/// Which of a list of folders cannot be found right now (#42): the Settings page's folder lists say "Not reachable right
/// now" for them. A seam, so tests can hold the look: on a network drive that dropped out it takes many seconds.
/// </summary>
public interface IFolderReachability
{
    /// <summary>The folders that are not there, case ignored. Never on the caller's thread; never throws for a path.</summary>
    Task<IReadOnlySet<string>> FindUnreachableAsync(IReadOnlyList<string> paths);

    /// <summary>
    /// The folders that no longer exist (#73): Windows says there is no folder at the path, while the root of the path is
    /// there. Not among them: a folder on a drive or share that is away, one that is there but may not be read, one that
    /// could not be asked for any other reason, and a path that is blank, not a full path, or cannot be read as one. Case
    /// ignored. Never on the caller's thread; never throws for a path.
    /// </summary>
    Task<IReadOnlySet<string>> FindGoneAsync(IReadOnlyList<string> paths);
}

/// <inheritdoc />
public sealed class FolderReachability : IFolderReachability
{
    // On the thread pool: Directory.Exists blocks until Windows gives up on a dead network path.
    public Task<IReadOnlySet<string>> FindUnreachableAsync(IReadOnlyList<string> paths) =>
        Task.Run<IReadOnlySet<string>>(() => paths.Where(p => !Directory.Exists(p)).ToHashSet(StringComparer.OrdinalIgnoreCase));

    public Task<IReadOnlySet<string>> FindGoneAsync(IReadOnlyList<string> paths) =>
        Task.Run<IReadOnlySet<string>>(() => paths.Where(IsGone).ToHashSet(StringComparer.OrdinalIgnoreCase));

    private static bool IsGone(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return false;

        try
        {
            // The root of the drive or share: without it, the folder may well be there again tomorrow.
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            return !string.IsNullOrEmpty(root) && !IsThere(path) && Directory.Exists(root);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException
                                      or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // By the error, never by Directory.Exists: that says false for every error, also for a folder that is there but may not
    // be read (review round 1). Any other error than these two goes to the caller, for whom it means "not gone".
    private static bool IsThere(string path)
    {
        try
        {
            return File.GetAttributes(path).HasFlag(FileAttributes.Directory);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }
}
