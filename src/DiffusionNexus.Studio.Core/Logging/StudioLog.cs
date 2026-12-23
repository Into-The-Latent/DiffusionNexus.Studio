namespace DiffusionNexus.Studio.Core.Logging;

/// <summary>
/// The Unified Console's lines (#99): the last <see cref="Most"/> of this run, in memory, for the whole app. Adding one never throws and
/// never waits for the file (<see cref="LogFile"/>). Whatever gets here has no key in it any more: <see cref="StudioLogProvider"/> sees to it.
/// </summary>
public sealed class StudioLog
{
    /// <summary>How many lines are kept; the oldest goes for each one more.</summary>
    public const int Most = 5000;

    private readonly Lock _gate = new();
    private readonly Queue<LogLine> _lines = new();
    private Action<LogLine>? _writer;
    private long _last;
    private int _warnings, _errors;

    /// <summary>A line was added, or all were cleared. Raised on whatever thread did it, for every line: whoever draws limits itself.</summary>
    public event Action? Changed;

    /// <summary>The warnings since the start or the last <see cref="Clear"/>, also those that are no longer kept.</summary>
    public int Warnings
    {
        get { lock (_gate) return _warnings; }
    }

    /// <summary>The errors, counted as <see cref="Warnings"/>.</summary>
    public int Errors
    {
        get { lock (_gate) return _errors; }
    }

    /// <summary>The lines as they are now, the oldest first.</summary>
    public IReadOnlyList<LogLine> Lines
    {
        get { lock (_gate) return [.. _lines]; }
    }

    public void Add(DateTimeOffset time, LineLevel level, string source, string message, string? detail = null)
    {
        lock (_gate)
        {
            var line = new LogLine(++_last, time.ToUniversalTime(), level, source, message, string.IsNullOrWhiteSpace(detail) ? null : detail);
            _lines.Enqueue(line);
            while (_lines.Count > Most)
                _lines.Dequeue();

            if (level == LineLevel.Warning) _warnings++;
            if (level == LineLevel.Error) _errors++;

            // Under the lock, so the file has the lines in their order. It only puts the line into its queue.
            _writer?.Invoke(line);
        }

        RaiseChanged();
    }

    /// <summary>Forgets every line and starts the counts at 0. The file keeps what it has.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _lines.Clear();
            _warnings = _errors = 0;
        }

        RaiseChanged();
    }

    /// <summary>Gives every line so far, then each new one, to the file's queue. The writer must not wait, throw or log.</summary>
    internal void WriteTo(Action<LogLine> writer)
    {
        lock (_gate)
        {
            foreach (var line in _lines)
                writer(line);
            _writer = writer;
        }
    }

    // A window that listens must not break the feature that logged.
    private void RaiseChanged()
    {
        foreach (var handler in Delegate.EnumerateInvocationList(Changed))
        {
            try
            {
                handler();
            }
            catch (Exception)
            {
                // Nothing to write it to: this is the log.
            }
        }
    }
}
