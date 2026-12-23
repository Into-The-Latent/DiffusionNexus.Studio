using System.Text;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Core.Logging;

/// <summary>
/// The one bridge from .NET's logging into <see cref="StudioLog"/> (#99). It keeps apart what Studio's own helpers
/// (<see cref="LoggerNotes"/>) wrote and what came any other way: <b>a foreign line is all detail</b>, because its text may hold any name.
/// </summary>
public sealed class StudioLogProvider(StudioLog log, LogSecrets secrets, TimeProvider clock) : ILoggerProvider
{
    /// <summary>A detail is cut here, so that no single line takes much of the room <see cref="StudioLog"/> has for all of them.</summary>
    public const int LongestDetail = 16_000;

    private const string Studio = "DiffusionNexus";
    private const string HostLifetime = "Microsoft.Hosting.Lifetime";

    // Whose line it is, in fixed words, by the category's beginning. The first that fits.
    private static readonly (string Prefix, string Name)[] Origins =
    [
        ("Microsoft.AspNetCore", "ASP.NET Core"),
        ("Microsoft.EntityFrameworkCore", "The database"),
        ("Microsoft.Hosting", ".NET"),
        ("Microsoft.Extensions", ".NET"),
        ("System", ".NET"),
        ("ElectronNET", "Electron.NET"),
        (Studio, "Studio"),
    ];

    /// <summary>
    /// What gets into the log: everything Studio's own code writes from Debug on, warnings and errors of everything else, and the host's
    /// few notes about its start.
    /// </summary>
    public static bool Takes(string? category, LogLevel level) => level != LogLevel.None && level >= category switch
    {
        null => LogLevel.Warning,
        HostLifetime => LogLevel.Information,
        _ when IsUnder(category, Studio) => LogLevel.Debug,
        _ => LogLevel.Warning,
    };

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    /// <summary>"GalleryList" of "DiffusionNexus.Studio.Electron.Services.Gallery.GalleryList": no name space, no type arguments.</summary>
    internal static string ShortName(string category)
    {
        var end = category.AsSpan().IndexOfAny("`<[");
        var name = end < 0 ? category : category[..end];
        return name[(name.LastIndexOfAny(['.', '+']) + 1)..];
    }

    private static bool IsUnder(string category, string prefix) =>
        category.StartsWith(prefix, StringComparison.Ordinal) && (category.Length == prefix.Length || category[prefix.Length] == '.');

    private static LineLevel LevelOf(LogLevel level) => level switch
    {
        LogLevel.Critical or LogLevel.Error => LineLevel.Error,
        LogLevel.Warning => LineLevel.Warning,
        LogLevel.Information => LineLevel.Info,
        _ => LineLevel.Debug,
    };

    private static string ForeignMessage(string category, LineLevel level)
    {
        var origin = "A library";
        foreach (var (prefix, name) in Origins)
        {
            if (IsUnder(category, prefix))
            {
                origin = name;
                break;
            }
        }

        return level switch
        {
            LineLevel.Error => $"{origin} reported an error.",
            LineLevel.Warning => $"{origin} reported a warning.",
            _ => $"{origin} reported something.",
        };
    }

    private void Write(string category, LogLevel level, LogNote? note, string? text, Exception? exception)
    {
        var line = LevelOf(level);
        var message = note is null ? ForeignMessage(category, line) : OneLine(secrets.Redact(note.Message));
        if (note?.Message.Length > LogSecrets.LongestText) message += " … (cut)";
        var whole = Joined(note is null ? text : note.Detail, note?.Exception ?? exception);
        var detail = secrets.Redact(whole);

        // Cut after the keys are gone: half a key would not be found.
        if (detail?.Length > LongestDetail)
            detail = string.Concat(detail.AsSpan(0, LongestDetail), "\n… (cut)");
        else if (whole?.Length > LogSecrets.LongestText)
            detail += "\n… (cut)";

        log.Add(clock.GetUtcNow(), line, ShortName(category), message, detail);
    }

    // A line that is missing leaves a trace, at most once a minute: whoever writes it wrong does so again and again.
    private long _lostSaid;

    private void SayLost(string category)
    {
        try
        {
            var now = clock.GetTimestamp();
            var last = Interlocked.Read(ref _lostSaid);
            if (last != 0 && clock.GetElapsedTime(last, now) < TimeSpan.FromMinutes(1)) return;

            // Of two at once only one says it.
            if (Interlocked.CompareExchange(ref _lostSaid, now, last) == last)
                log.Add(clock.GetUtcNow(), LineLevel.Warning, ShortName(category), "A log line could not be written.");
        }
        catch (Exception)
        {
            // Then nothing can be said at all.
        }
    }

    private static string OneLine(string message) => message.ReplaceLineEndings(" ");

    private static string? Joined(string? text, Exception? exception)
    {
        if (exception is null) return text;

        var joined = new StringBuilder(text);
        if (joined.Length > 0) joined.Append('\n');
        return joined.Append(TextOf(exception)).ToString();
    }

    // An exception may throw while it is made into a text. The line that says that something failed is written all the same.
    private static string TextOf(Exception exception)
    {
        try
        {
            return exception.ToString();
        }
        catch (Exception)
        {
            return exception.GetType().FullName ?? nameof(Exception);
        }
    }

    private sealed class Logger(StudioLogProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => Takes(category, logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            try
            {
                var note = state as LogNote;
                provider.Write(category, logLevel, note, note is null ? formatter(state, exception) : null, exception);
            }
            catch (Exception)
            {
                // A text that cannot be made (a foreign ToString that throws) must not break the feature that logged it.
                provider.SayLost(category);
            }
        }
    }
}
