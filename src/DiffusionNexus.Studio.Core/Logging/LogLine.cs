namespace DiffusionNexus.Studio.Core.Logging;

/// <summary>How serious a line of the log is.</summary>
public enum LineLevel
{
    Debug,
    Info,
    Warning,
    Error,
}

/// <summary>One line of the Unified Console (#99).</summary>
/// <param name="Number">Counts up over the whole run: the line's identity on the page.</param>
/// <param name="Time">In UTC; every place that shows it makes it local.</param>
/// <param name="Source">The short name of the class that logged it.</param>
/// <param name="Message">Fixed words and numbers. SFW mode shows it, so it never holds a name, a path or a foreign text.</param>
/// <param name="Detail">Everything that came from outside: names, paths, an exception with its stack. Null: nothing.</param>
public sealed record LogLine(long Number, DateTimeOffset Time, LineLevel Level, string Source, string Message, string? Detail = null);

/// <summary>
/// What Studio's own code hands to an <c>ILogger</c>, through <see cref="LoggerNotes"/> only: the message and, apart from it, the
/// details. A line that reaches the log as anything else is taken for all detail.
/// </summary>
public sealed record LogNote(string Message, string? Detail = null, Exception? Exception = null)
{
    /// <summary>The message alone: whatever else listens to .NET's logging is given no name and no path.</summary>
    public override string ToString() => Message;
}
