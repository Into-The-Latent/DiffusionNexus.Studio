namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>
/// Which of a list of folders cannot be found right now (#42): the Settings page's folder lists say "Not reachable right
/// now" for them. A seam, so tests can hold the look: on a network drive that dropped out it takes many seconds.
/// </summary>
public interface IFolderReachability
{
    /// <summary>The folders that are not there, case ignored. Never on the caller's thread; never throws for a path.</summary>
    Task<IReadOnlySet<string>> FindUnreachableAsync(IReadOnlyList<string> paths);
}

/// <inheritdoc />
public sealed class FolderReachability : IFolderReachability
{
    // On the thread pool: Directory.Exists blocks until Windows gives up on a dead network path.
    public Task<IReadOnlySet<string>> FindUnreachableAsync(IReadOnlyList<string> paths) =>
        Task.Run<IReadOnlySet<string>>(() => paths.Where(p => !Directory.Exists(p)).ToHashSet(StringComparer.OrdinalIgnoreCase));
}
