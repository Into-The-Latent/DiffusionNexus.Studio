using DiffusionNexus.Studio.Core.Logging;

namespace DiffusionNexus.Studio.Electron.Services.Console;

/// <summary>
/// Writes the errors nobody caught into the log (#99): one that ends Studio, and one of a task nobody waited for. It changes nothing else
/// about what happens then.
/// </summary>
public sealed class UncaughtErrors(ILogger<UncaughtErrors> logger, LogFile file, TimeProvider clock) : IDisposable
{
    /// <summary>For so long the same error of work nobody waited for is only counted: a library that fails in a loop would fill the log with it.</summary>
    internal static readonly TimeSpan Quiet = TimeSpan.FromMinutes(1);

    // Errors with a text of their own each time (a number in it) are not to stay here for ever.
    private const int MostKept = 100;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, (long Said, int LeftOut)> _said = new(StringComparer.Ordinal);

    /// <summary>How many errors are kept to be compared with the next one: for the test.</summary>
    internal int Kept
    {
        get { lock (_gate) return _said.Count; }
    }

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
        if (IsLeftOut(e.Exception, out var before)) return;

        const string message = "Work in the background failed, and nobody waited for it.";
        logger.Warning(before == 0 ? message : $"{message} Left out since the last line: {LogText.Count(before, "more like it", "more like it")}.", exception: e.Exception);
        file.FlushSoon();
    }

    /// <summary>The same error, by its types and messages, was written less than <see cref="Quiet"/> ago.</summary>
    /// <param name="before">How many were left out since then, when this one is written.</param>
    private bool IsLeftOut(AggregateException error, out int before)
    {
        var same = string.Join('\n', error.Flatten().InnerExceptions.Select(TextOf));

        // Not the time of day: that may be set back.
        var now = clock.GetTimestamp();
        lock (_gate)
        {
            before = 0;
            if (_said.TryGetValue(same, out var last))
            {
                if (clock.GetElapsedTime(last.Said, now) < Quiet)
                {
                    _said[same] = last with { LeftOut = last.LeftOut + 1 };
                    return true;
                }

                before = last.LeftOut;
            }

            if (_said.Count >= MostKept && !_said.ContainsKey(same)) _said.Remove(_said.MinBy(s => s.Value.Said).Key);
            _said[same] = (now, 0);
            return false;
        }
    }

    // On the finalizer thread an error of ours ends Studio, and an exception may throw when it is asked for its message.
    internal static string TextOf(Exception error)
    {
        try
        {
            return $"{error.GetType()}: {error.Message}";
        }
        catch (Exception)
        {
            return error.GetType().ToString();
        }
    }
}
