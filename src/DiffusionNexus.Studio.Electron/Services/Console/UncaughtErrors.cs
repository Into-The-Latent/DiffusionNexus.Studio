using DiffusionNexus.Studio.Core.Logging;

namespace DiffusionNexus.Studio.Electron.Services.Console;

/// <summary>
/// Writes the errors nobody caught into the log (#99): one that ends Studio, and one of a task nobody waited for. It changes nothing else
/// about what happens then.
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

    /// <summary>The file is written before this returns: after it there may be no Studio any more.</summary>
    internal void OnUnhandled(object? sender, UnhandledExceptionEventArgs e)
    {
        var message = e.IsTerminating ? "An error nobody caught ends Studio." : "An error nobody caught.";
        logger.Error(message, e.ExceptionObject as Exception, e.ExceptionObject is Exception ? null : e.ExceptionObject?.ToString());
        file.Flush();
    }

    /// <summary>
    /// A warning: nothing the user asked for failed, and mostly it is a library's. It comes on .NET's finalizer thread, which must not wait
    /// for a disk: the file is only asked to hurry.
    /// </summary>
    internal void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        logger.Warning("Work in the background failed, and nobody waited for it.", exception: e.Exception);
        file.FlushSoon();
    }
}
