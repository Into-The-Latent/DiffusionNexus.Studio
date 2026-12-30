namespace DiffusionNexus.Studio.Core.Logging;

/// <summary>
/// The Unified Console's lines (#99): the last <see cref="Most"/> of this run and, apart from them, the last <see cref="MostDebug"/> Debug
/// lines, in memory, for the whole app; less of them when their text takes more than <see cref="MostText"/>. Adding one never throws and
/// never waits for the file (<see cref="LogFile"/>). Whatever gets here has no key in it any more: <see cref="StudioLogProvider"/> sees to it.
/// </summary>
public sealed class StudioLog
{
    /// <summary>How many lines from Info on are kept; the oldest goes for each one more.</summary>
    public const int Most = 5000;

    /// <summary>The same for the Debug lines. They have a place of their own, so that no number of them pushes an error out.</summary>
    public const int MostDebug = 2000;

    /// <summary>The text of all of them together, in characters of two bytes: 32 MB. Beyond it the Debug lines go first, then the oldest of the others.</summary>
    public const long MostText = 16L * 1024 * 1024;

    private readonly long _mostText;
    private readonly Lock _gate = new();
    private readonly Queue<LogLine> _lines = new();
    private readonly Queue<LogLine> _debug = new();
    private Action<LogLine>? _writer;
    private long _last;
    private long _text;
    private int _warnings, _errors, _clears;

    public StudioLog()
        : this(MostText)
    {
    }

    /// <param name="mostText">Tests make it small.</param>
    internal StudioLog(long mostText) => _mostText = mostText;

    /// <summary>A line was added, or all were cleared. Raised on whatever thread did it, for every line: whoever draws limits itself.</summary>
    public event Action? Changed;

    /// <summary>
    /// How many warnings are in <see cref="Lines"/>. One that was dropped for a newer line is not counted any more: a number in the footer never
    /// speaks of a line that nobody can look at.
    /// </summary>
    public int Warnings
    {
        get { lock (_gate) return _warnings; }
    }

    /// <summary>How many errors, counted as <see cref="Warnings"/>.</summary>
    public int Errors
    {
        get { lock (_gate) return _errors; }
    }

    /// <summary>How often the lines were cleared: whoever says a thing only once says it again after that.</summary>
    public int Clears
    {
        get { lock (_gate) return _clears; }
    }

    /// <summary>The lines as they are now, in the order they were written, the Debug lines among the others.</summary>
    public IReadOnlyList<LogLine> Lines
    {
        get { lock (_gate) return Merged(); }
    }

    public void Add(DateTimeOffset time, LineLevel level, string source, string message, string? detail = null)
    {
        lock (_gate)
        {
            var line = new LogLine(++_last, time.ToUniversalTime(), level, source, message, string.IsNullOrWhiteSpace(detail) ? null : detail);
            var (ring, most) = level == LineLevel.Debug ? (_debug, MostDebug) : (_lines, Most);
            ring.Enqueue(line);
            Count(line, 1);
            while (ring.Count > most)
                Count(ring.Dequeue(), -1);
            while (_text > _mostText && _lines.Count + _debug.Count > 1)
                Count((_debug.Count > 0 ? _debug : _lines).Dequeue(), -1);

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
            _debug.Clear();
            _warnings = _errors = 0;
            _clears++;
            _text = 0;
        }

        RaiseChanged();
    }

    /// <summary>Gives every line so far, then each new one, to the file's queue. The writer must not wait, throw or log.</summary>
    internal void WriteTo(Action<LogLine> writer)
    {
        lock (_gate)
        {
            foreach (var line in Merged())
                writer(line);
            _writer = writer;
        }
    }

    // Under the lock, for every line that comes (1) or goes (-1).
    private void Count(LogLine line, int by)
    {
        if (line.Level == LineLevel.Warning) _warnings += by;
        if (line.Level == LineLevel.Error) _errors += by;
        _text += by * (line.Message.Length + (line.Detail?.Length ?? 0));
    }

    // Both are in their order already.
    private LogLine[] Merged()
    {
        var (lines, debug) = (_lines.ToArray(), _debug.ToArray());
        var merged = new LogLine[lines.Length + debug.Length];
        for (int i = 0, l = 0, d = 0; i < merged.Length; i++)
            merged[i] = d == debug.Length || (l < lines.Length && lines[l].Number < debug[d].Number) ? lines[l++] : debug[d++];
        return merged;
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
