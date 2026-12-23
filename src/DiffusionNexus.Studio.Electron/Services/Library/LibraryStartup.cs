using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Data.Store;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services.Library;

/// <summary>
/// Opens Studio's library in the background at startup (owner's decision, 2026-12-11): the window never waits for it.
/// Opening is no time at all normally, seconds when a migration with its backup is pending, and up to the busy timeout
/// per step when another program holds the file; meanwhile the pages say "Opening your library…" and load once
/// <see cref="IStudioDatabase.Changed"/> says it is ready. Here rather than in Program.cs, which no test can reach.
/// </summary>
public static class LibraryStartup
{
    /// <summary>
    /// Starts the opening on the thread pool and returns at once, also the synchronous start of the opening (the folder,
    /// EF's model). Called by Program.cs after the settings are loaded and before <c>app.Run()</c>.
    /// </summary>
    /// <param name="logger">Null: nothing is written.</param>
    /// <returns>The background opening, for tests. It never faults: nothing waits for it.</returns>
    public static Task StartOpening(IStudioDatabase database, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(database);

        return Task.Run(async () =>
        {
            try
            {
                await database.InitializeAsync();
            }
            catch (Exception ex)
            {
                // The opening reports a broken or locked library through its status, which the pages read, and into the log itself.
                // Anything else must not end in an unobserved task.
                (logger ?? NullLogger.Instance).Error("The opening of the library ended unexpectedly.", ex);
            }
        });
    }
}
