using DiffusionNexus.Studio.Core.Logging;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>What is known of a run's folder.</summary>
public enum RunFolder
{
    /// <summary>Not answered yet: a drive or share that is off takes Windows many seconds.</summary>
    Unknown,
    There,

    /// <summary>Its drive or share is there, the folder is not. Also what is no full path: a run may have none.</summary>
    Gone,

    /// <summary>It cannot be found right now, and its drive or share does not answer either.</summary>
    Away
}

/// <summary>
/// Whether the folders of the recorded runs are still there (#25), asked off the page's thread: one that does not answer holds up only the folders
/// beside it on its own drive or share. A folder that is being asked is not asked again meanwhile: the page looks at every return to its window.
/// </summary>
public sealed class RunFolders(IFolderReachability reach, ILogger log)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, RunFolder> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task> _asked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The last answer; it stands until the next one is there.</summary>
    public RunFolder this[string folder]
    {
        get
        {
            if (!DesktopShellRules.IsShowablePath(folder)) return RunFolder.Gone;
            lock (_gate) return _known.GetValueOrDefault(folder);
        }
    }

    /// <summary>Asks for each folder again. Never throws.</summary>
    /// <param name="answered">Called on any thread each time a drive or share is through.</param>
    public Task AskAsync(IEnumerable<string> folders, Action? answered = null)
    {
        List<string> wanted = [.. folders.Where(DesktopShellRules.IsShowablePath).Distinct(StringComparer.OrdinalIgnoreCase)];
        List<Task> looks;
        lock (_gate)
        {
            foreach (var drive in wanted.Where(f => !_asked.ContainsKey(f)).GroupBy(f => Path.GetPathRoot(f) ?? "", StringComparer.OrdinalIgnoreCase).ToList())
            {
                // Its end waits for this lock, so it cannot take itself out before it is in.
                List<string> together = [.. drive];
                var look = Task.Run(() => LookAsync(together));
                foreach (var folder in together) _asked[folder] = look;
            }

            looks = [.. wanted.Select(f => _asked[f]).Distinct()];
        }

        return Task.WhenAll(looks.Select(async look =>
        {
            await look.ConfigureAwait(false);
            answered?.Invoke();
        }));
    }

    private async Task LookAsync(List<string> folders)
    {
        IReadOnlySet<string> away = new HashSet<string>(), gone = away;
        var isAnswered = false;
        try
        {
            away = await reach.FindUnreachableAsync(folders).ConfigureAwait(false);
            if (away.Count > 0) gone = await reach.FindGoneAsync([.. away]).ConfigureAwait(false);
            isAnswered = true;
        }
        catch (Exception ex)
        {
            // It says it never throws. If it does, what was known stands, and the button asks again.
            log.Warning("Whether the folders of the install history are there could not be asked.", string.Join('\n', folders), ex);
        }
        finally
        {
            lock (_gate)
            {
                foreach (var folder in folders)
                {
                    _asked.Remove(folder);
                    if (isAnswered) _known[folder] = gone.Contains(folder) ? RunFolder.Gone : away.Contains(folder) ? RunFolder.Away : RunFolder.There;
                }
            }
        }
    }
}
