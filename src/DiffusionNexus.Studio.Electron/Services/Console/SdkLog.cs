using System.Globalization;
using DiffusionNexus.Studio.Core.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace DiffusionNexus.Studio.Electron.Services.Console;

/// <summary>
/// Brings what the Installer SDK writes for itself into Studio's log (#133): its warnings and errors, as of any library. The SDK writes them with Serilog, into
/// that library's one logger for the whole process, and nothing else here uses it. What the SDK said is all detail: it holds paths and names.
/// </summary>
public sealed class SdkLog(ILoggerFactory loggers, StudioLog log) : ILogEventSink, IDisposable
{
    // Lines with a text of their own each time are not to stay here for ever.
    private const int MostKept = 200;

    private const string Sdk = "DiffusionNexus.Installer.SDK";

    private static readonly Lock Opening = new();
    private static Logger? s_logger;
    private static volatile SdkLog? s_listening;

    private readonly Lock _gate = new();
    private readonly HashSet<string> _said = new(StringComparer.Ordinal);
    private int _clears;

    /// <summary>How many warnings are kept to be compared with the next one: for the test.</summary>
    internal int Kept
    {
        get { lock (_gate) return _said.Count; }
    }

    /// <summary>
    /// Sets the process's Serilog logger. <b>Before anything of the SDK is used:</b> its classes take their logger when they are first used and keep it, so
    /// one that was used earlier stays silent for good.
    /// </summary>
    internal static void Open()
    {
        lock (Opening)
        {
            Log.Logger = s_logger ??= LoggerInto(new Door());
        }
    }

    internal static Logger LoggerInto(ILogEventSink sink) =>
        new LoggerConfiguration().MinimumLevel.Warning().WriteTo.Sink(sink).CreateLogger();

    /// <summary>From now on the SDK's lines come here. Called once, by <see cref="StartUp.BeginLog"/>.</summary>
    public void Listen()
    {
        Open();
        s_listening = this;
    }

    public void Dispose() => Interlocked.CompareExchange(ref s_listening, null, this);

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        var source = logEvent.Properties.GetValueOrDefault(Constants.SourceContextPropertyName) is ScalarValue { Value: string name } ? name : Sdk;
        var said = logEvent.RenderMessage(CultureInfo.InvariantCulture);
        var logger = loggers.CreateLogger(source);
        if (logEvent.Level >= LogEventLevel.Error)
            logger.Error("The Installer SDK reported an error.", logEvent.Exception, said);
        else if (IsNew($"{source}\n{said}\n{(logEvent.Exception is { } error ? UncaughtErrors.TextOf(error) : null)}"))
            logger.Warning("The Installer SDK reported a warning.", said, logEvent.Exception);
        else
            logger.Debug("The Installer SDK reported the same warning again.", logEvent.Exception is { } again ? $"{said}\n{UncaughtErrors.TextOf(again)}" : said);
    }

    // The History tab looks whenever the user comes back to the window, and the SDK warns at every look. The footer's count must not climb by itself.
    // A cleared console has the first one no more, so the next one is news again.
    private bool IsNew(string warning)
    {
        lock (_gate)
        {
            var clears = log.Clears;
            if (_clears != clears) _said.Clear();
            _clears = clears;
            if (_said.Contains(warning)) return false;

            if (_said.Count >= MostKept) _said.Clear();
            return _said.Add(warning);
        }
    }

    /// <summary>What the SDK's classes hold on to. Who listens behind it may change: in the tests it does.</summary>
    private sealed class Door : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => s_listening?.Emit(logEvent);
    }
}
