using DiffusionNexus.Studio.Core.Logging;

namespace DiffusionNexus.Studio.Electron.Services.Console;

/// <summary>The first lines of the log (#99). Here rather than in Program.cs, which no test can reach.</summary>
public static class StartUp
{
    /// <summary>
    /// Begins the log: the file, the errors nobody catches, the Installer SDK's own lines, and the first line. Called by <c>Program.cs</c> before the library
    /// is opened and before anything of the SDK is used (<see cref="SdkLog.Open"/> says why).
    /// </summary>
    /// <param name="dataFolder">Where Studio keeps its files: a detail.</param>
    /// <param name="arguments">The process's: one of them is a secret.</param>
    public static void BeginLog(IServiceProvider services, string dataFolder, IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.GetRequiredService<LogSecrets>().RegisterFrom(arguments);
        services.GetRequiredService<LogFile>().Start(AppVersion.Display);
        services.GetRequiredService<UncaughtErrors>().Listen();
        services.GetRequiredService<SdkLog>().Listen();
        LoggerOf(services).Info($"DiffusionNexus Studio {AppVersion.Display} is starting", $"Data folder: {dataFolder}");
    }

    /// <summary>
    /// Starts a part of the start that runs in the background and writes how it ended and how long it took. It begins on the caller's
    /// thread, as if it was called directly. <b>A part that returns has "finished", not succeeded:</b> most of them catch their own errors, so
    /// that Studio starts all the same, and write a warning where they do.
    /// </summary>
    /// <param name="name">What it does, in fixed words.</param>
    /// <returns>For tests. It never faults: nobody waits for it.</returns>
    public static async Task RunAsync(IServiceProvider services, string name, Func<Task> part)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(part);

        var step = LoggerOf(services).Step(name, clock: services.GetRequiredService<TimeProvider>());
        try
        {
            await part();
            step.Finished();
        }
        catch (OperationCanceledException)
        {
            step.Stopped();
        }
        catch (Exception ex)
        {
            step.Failed(ex);
        }
    }

    private static ILogger LoggerOf(IServiceProvider services) => services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(StartUp));
}
