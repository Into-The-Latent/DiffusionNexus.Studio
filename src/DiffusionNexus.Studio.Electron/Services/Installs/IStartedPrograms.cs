using DiffusionNexus.Studio.Core.Installations;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>
/// The programs Studio has started for the user (#166). They run on when Studio is closed, and a Studio that is started later knows them by their installation's id. Every call asks Windows, so none
/// belongs on a page's thread. The seam the tests replace.
/// </summary>
public interface IStartedPrograms
{
    /// <summary>Starts it without a window. What it writes goes into the file, which begins anew.</summary>
    /// <returns>False: it runs already, and nothing was started.</returns>
    /// <exception cref="InstallationException">Windows did not start it.</exception>
    bool Start(string id, LaunchCommand command, string outputFile);

    /// <summary>Runs a tool to its end, without a window. What it writes goes to the end of the file. It goes on to its end when Studio is closed.</summary>
    /// <param name="program">A full path; the call's own name for it does not count.</param>
    /// <param name="cancellationToken">Ends it, and everything it has started.</param>
    /// <returns>Its exit code.</returns>
    /// <exception cref="InstallationException">Windows did not start it.</exception>
    Task<int> RunAsync(string id, string program, Core.Installations.Updating.ToolCall call, string outputFile, CancellationToken cancellationToken);

    /// <summary>Whether it, or anything it has started, runs.</summary>
    bool IsRunning(string id);

    /// <summary>Ends it and everything it has started, at once.</summary>
    /// <returns>False: something of it still runs.</returns>
    bool End(string id);

    /// <summary>Of these folders, the ones a program runs from right now, whoever has started it.</summary>
    IReadOnlySet<string> RunningFrom(IReadOnlyList<string> folders);
}
