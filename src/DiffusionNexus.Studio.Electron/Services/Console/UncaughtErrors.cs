using DiffusionNexus.Studio.Core.Logging;

namespace DiffusionNexus.Studio.Electron.Services.Console;

/// <summary>
/// Writes the errors nobody caught into the log (#99): one that ends Studio, and one of a task nobody waited for. It changes nothing else
/// about what happens then. The file is written before the handler returns: after it there may be no Studio any more.
/// </summary>
public sealed class UncaughtErrors(ILogger<UncaughtErrors> logger, LogFile file) : IDisposable
{
    /// <summary>Called once by <c>Program.cs</c>.</summary>
    public void Listen()
    {
        AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += OnUnobserved;
    }

    public void Dispose()
    {
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandled;
        TaskScheduler.UnobservedTaskException -= OnUnobserved;
    }

    internal void OnUnhandled(object? sender, UnhandledExceptionEventArgs e)
    {
        var message = e.IsTerminating ? "An error nobody caught ends Studio." : "An error nobody caught.";
        logger.Error(message, e.ExceptionObject as Exception, e.ExceptionObject is Exception ? null : e.ExceptionObject?.ToString());
        file.Flush();
    }

    internal void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        logger.Error("Work in the background failed, and nobody waited for it.", e.Exception);
        file.Flush();
    }
}
