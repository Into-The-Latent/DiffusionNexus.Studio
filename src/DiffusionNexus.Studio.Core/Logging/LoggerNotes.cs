using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Core.Logging;

/// <summary>
/// How every feature writes to the log (#99). <b>The message is fixed words and numbers</b> ("3 pictures could not be read"): the screen
/// shows it in SFW mode. A file name, a path, a title, a URL, a search text, a server's answer or an exception's text goes into the
/// detail, never into the message.
/// </summary>
public static class LoggerNotes
{
    /// <summary>For finding a fault: which step came when. Off on the screen until the user asks for it; the file has it.</summary>
    public static void Debug(this ILogger logger, string message, string? detail = null) =>
        Write(logger, LogLevel.Debug, message, detail, null);

    /// <summary>A step a user would recognize. Never one per file: a line per batch, or per run.</summary>
    public static void Info(this ILogger logger, string message, string? detail = null) =>
        Write(logger, LogLevel.Information, message, detail, null);

    /// <summary>Something did not work and Studio goes on without it.</summary>
    public static void Warning(this ILogger logger, string message, string? detail = null, Exception? exception = null) =>
        Write(logger, LogLevel.Warning, message, detail, exception);

    /// <summary>What the user asked for failed.</summary>
    public static void Error(this ILogger logger, string message, Exception? exception = null, string? detail = null) =>
        Write(logger, LogLevel.Error, message, detail, exception);

    /// <summary>
    /// Begins a step that is measured. It writes "X: started" now, so that a step that never ends is found in the log, and one line at its
    /// end: whoever starts it calls <see cref="LogStep.Done"/>, <see cref="LogStep.Failed"/> or <see cref="LogStep.Stopped"/>.
    /// </summary>
    /// <param name="name">What the step does, in fixed words: "Opening the library".</param>
    /// <param name="detail">What it is about: a folder, a file.</param>
    /// <param name="clock">Null: the PC's.</param>
    /// <param name="startLevel">The level of "X: started".</param>
    public static LogStep Step(
        this ILogger logger, string name, string? detail = null, TimeProvider? clock = null, LogLevel startLevel = LogLevel.Debug)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(name);

        Write(logger, startLevel, $"{name}: started", detail, null);
        return new LogStep(logger, name, clock ?? TimeProvider.System);
    }

    // The exception travels inside the note, never as the logger's own argument: .NET's other listeners would print it with its paths.
    internal static void Write(ILogger logger, LogLevel level, string message, string? detail, Exception? exception)
    {
        ArgumentNullException.ThrowIfNull(logger);
        if (logger.IsEnabled(level))
            logger.Log(level, default, new LogNote(message, detail, exception), null, static (note, _) => note.Message);
    }
}

/// <summary>A step that is being measured (<see cref="LoggerNotes.Step"/>). Its first end counts; any later one writes nothing.</summary>
public sealed class LogStep
{
    private readonly ILogger _logger;
    private readonly string _name;
    private readonly TimeProvider _clock;
    private readonly long _started;
    private int _ended;

    internal LogStep(ILogger logger, string name, TimeProvider clock) =>
        (_logger, _name, _clock, _started) = (logger, name, clock, clock.GetTimestamp());

    /// <summary>"X: done in 2.1 s", with a result "X: done in 2.1 s (5,300 files)".</summary>
    /// <param name="result">Fixed words and numbers, as any message.</param>
    /// <param name="level">For a step that comes so often that its end is only of use to find a fault.</param>
    public void Done(string? result = null, string? detail = null, LogLevel level = LogLevel.Information) =>
        End(level, "done in", result, detail, null);

    /// <summary>
    /// "X: finished in 0.1 s": it returned, and whoever measures it cannot know whether it did what it was for. What went wrong in it is a
    /// line of its own.
    /// </summary>
    public void Finished() => End(LogLevel.Information, "finished in", null, null, null);

    /// <summary>"X: failed after 2.1 s", the exception as detail.</summary>
    public void Failed(Exception? exception = null, string? detail = null, string? result = null) =>
        End(LogLevel.Error, "failed after", result, detail, exception);

    /// <summary>"X: stopped after 2.1 s": the user or the app's end stopped it.</summary>
    /// <param name="level">For a step that stops again and again for the same reason: only the first one is news.</param>
    public void Stopped(string? result = null, string? detail = null, LogLevel level = LogLevel.Information) =>
        End(level, "stopped after", result, detail, null);

    private void End(LogLevel level, string how, string? result, string? detail, Exception? exception)
    {
        if (Interlocked.Exchange(ref _ended, 1) != 0)
            return;

        var took = DurationText.Of(_clock.GetElapsedTime(_started));
        LoggerNotes.Write(_logger, level, $"{_name}: {how} {took}{(result is null ? null : $" ({result})")}", detail, exception);
    }
}
