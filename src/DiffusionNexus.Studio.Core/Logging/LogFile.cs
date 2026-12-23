using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Logging;

/// <summary>The limits of <see cref="LogFile"/>. Tests make them small.</summary>
internal sealed record LogFileOptions
{
    /// <summary>A day's file that holds this much goes on in another one.</summary>
    public long LargestFile { get; init; } = 20L * 1024 * 1024;

    /// <summary>What all files together may hold after the clean-up at the start.</summary>
    public long LargestFolder { get; init; } = 200L * 1024 * 1024;

    public int DaysKept { get; init; } = 7;

    /// <summary>How long a line waits for the ones after it. An error waits for nothing.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>How often in a row the file must refuse before the console says it: a virus scanner holds one for a moment.</summary>
    public int TriesBeforeSaying { get; init; } = 3;

    /// <summary>Lines that wait for a file that cannot be written. Beyond it the oldest are lost, and the file says how many.</summary>
    public int MostWaiting { get; init; } = 100_000;

    /// <summary>The same bound for their text, in characters of two bytes: 32 MB.</summary>
    public long MostWaitingText { get; init; } = 16L * 1024 * 1024;

    /// <summary>Puts the bytes at the file's end. Tests replace it: a full drive takes a part of them and throws.</summary>
    public Action<FileStream, byte[]> Write { get; init; } = static (file, bytes) => file.Write(bytes);

    /// <summary>How long <see cref="LogFile.Flush"/> waits for a batch that is on its way to the disk.</summary>
    public TimeSpan LongestFlush { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>False in tests that take the background's turns themselves (<see cref="LogFile.Turn"/>): what is written when is then theirs.</summary>
    public bool InBackground { get; init; } = true;
}

/// <summary>
/// Keeps the log in a file (#99): <c>studio-YYYY-MM-DD.log</c>, one per local day, for the days when Studio crashed or was closed before
/// anybody looked. <b>Nothing is written and no folder is made before <see cref="Start"/></b>, which only the app itself calls: a test that
/// builds the container never reaches the user's folder.
/// </summary>
/// <remarks>
/// Studio's process is ended at once when its window closes, so nothing here counts on an orderly end: the lines wait a second at most,
/// an error for nothing, and the file is closed after each batch, so what was written is Windows' to keep.
/// </remarks>
public sealed partial class LogFile : IDisposable
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly StudioLog _log;
    private readonly LogSecrets _secrets;
    private readonly TimeProvider _clock;
    private readonly LogFileOptions _options;

    // Held for as long as a batch is on its way to the disk. Never by whoever logs.
    private readonly Lock _writing = new();

    // Guards the six below; held for a moment only.
    private readonly Lock _gate = new();
    private Queue<Entry> _waiting = [];
    private long _waitingText;
    private int _lost;
    private bool _hasLost;
    private bool _started;
    private bool _closed;

    private readonly CancellationTokenSource _closing = new();
    private readonly SemaphoreSlim _something = new(0, 1);
    private readonly SemaphoreSlim _urgent = new(0, 1);

    // The file that is written now. Under _writing.
    private DateOnly _day;
    private int _part;
    private int _refused;
    private bool _said;
    private bool _saidLost;

    public LogFile(StudioLog log, LogSecrets secrets, string folder, TimeProvider clock)
        : this(log, secrets, folder, clock, new LogFileOptions())
    {
    }

    internal LogFile(StudioLog log, LogSecrets secrets, string folder, TimeProvider clock, LogFileOptions options)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        (_log, _secrets, Folder, _clock, _options) = (log, secrets, folder, clock, options);
    }

    // A line of the log, or the start's header.
    private readonly record struct Entry(DateTimeOffset Time, LogLine? Line, string? Header)
    {
        /// <summary>About how many characters it holds.</summary>
        public long Size => 100 + (Header?.Length ?? 0) + (Line is null ? 0 : Line.Message.Length + (Line.Detail?.Length ?? 0));
    }

    /// <summary>Where the files are. It may not be there yet.</summary>
    public string Folder { get; }

    /// <summary>The background, which ends after <see cref="Dispose"/>; null before <see cref="Start"/>.</summary>
    internal Task? Background { get; private set; }

    /// <summary>
    /// Begins to write, in the background: the start's header, what was logged so far, and every line from now on. Called once by
    /// <c>Program.cs</c>; a second call does nothing.
    /// </summary>
    /// <param name="version">Studio's, for the header.</param>
    public void Start(string version)
    {
        lock (_gate)
        {
            if (_started) return;
            _started = true;
        }

        var now = _clock.GetUtcNow();
        Put(new Entry(now, null, Header(version, Local(now))));
        _log.WriteTo(line => Put(new Entry(line.Time, line, null)));
        if (_options.InBackground) Background = Task.Run(RunAsync);
    }

    /// <summary>
    /// Writes what waits, on this thread, before it returns: for an error that ends Studio. It gives up after 2 seconds
    /// (<see cref="LogFileOptions.LongestFlush"/>) when the file is being written by the background right now. Never throws, and does nothing before <see cref="Start"/>.
    /// </summary>
    public void Flush()
    {
        if (!_writing.TryEnter(_options.LongestFlush))
            return;

        try
        {
            // Another program may hold the file for a moment.
            for (var tries = 0; !WriteWaiting() && tries < 3; tries++)
                Thread.Sleep(50);
        }
        finally
        {
            _writing.Exit();
        }
    }

    /// <summary>Asks the background to write now, and waits for nothing.</summary>
    public void FlushSoon() => Signal(_urgent);

    /// <summary>Writes what waits and ends. Nothing counts on it: Studio's process is mostly gone before.</summary>
    public void Dispose()
    {
        Flush();
        lock (_gate)
        {
            _closed = true;
            (_waiting, _waitingText) = ([], 0);
        }

        // Not disposed: the background may be about to wait on it, and it holds nothing but memory.
        _closing.Cancel();
    }

    /// <summary>One line about the start: Studio's version, the local time with its offset, Windows' version. No name of a user, a PC or a folder.</summary>
    internal static string Header(string version, DateTimeOffset local) => string.Create(
        CultureInfo.InvariantCulture,
        $"===== DiffusionNexus Studio {version} started {local:yyyy-MM-dd HH:mm:ss zzz} on {Environment.OSVersion.VersionString} =====");

    /// <summary>"studio-2026-12-23.log", then "studio-2026-12-23_2.log".</summary>
    internal static string NameOf(DateOnly day, int part) =>
        $"studio-{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}{(part < 2 ? null : $"_{part.ToString(CultureInfo.InvariantCulture)}")}.log";

    private DateTimeOffset Local(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, _clock.LocalTimeZone);

    private void Put(Entry entry)
    {
        lock (_gate)
        {
            if (_closed) return;
            Wait(entry);
        }

        Signal(_something);
        if (entry.Line?.Level == LineLevel.Error)
            Signal(_urgent);
    }

    // Under _gate. The oldest go for what is too much. It says nothing itself: whoever logs may be in the middle of it.
    private void Wait(Entry entry)
    {
        _waiting.Enqueue(entry);
        _waitingText += entry.Size;
        while (_waiting.Count > 1 && (_waiting.Count > _options.MostWaiting || _waitingText > _options.MostWaitingText))
        {
            _waitingText -= _waiting.Dequeue().Size;
            _lost++;
            _hasLost = true;
        }
    }

    private static void Signal(SemaphoreSlim signal)
    {
        try
        {
            if (signal.CurrentCount == 0) signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // Another thread was faster: it is signalled.
        }
    }

    private async Task RunAsync()
    {
        CleanUp();

        try
        {
            while (true)
            {
                await _something.WaitAsync(_closing.Token).ConfigureAwait(false);
                await _urgent.WaitAsync(_options.Interval, _closing.Token).ConfigureAwait(false);

                if (Turn()) continue;

                // They wait for the next try, in a while and also when nothing new comes.
                await Task.Delay(_options.Interval, _closing.Token).ConfigureAwait(false);
                Signal(_something);
            }
        }
        catch (OperationCanceledException)
        {
            // Closed.
        }
    }

    /// <summary>What the background does each time it wakes up. False: something still waits, because the file cannot be written.</summary>
    internal bool Turn()
    {
        bool written;
        lock (_writing) written = WriteWaiting();
        SayLost();
        return written;
    }

    // Once per run, from the background only.
    private void SayLost()
    {
        lock (_gate)
        {
            if (!_hasLost || _saidLost) return;
            _saidLost = true;
        }

        _log.Add(_clock.GetUtcNow(), LineLevel.Warning, nameof(LogFile), "Lines are missing in the log file: more came than it could take.");
    }

    // Under _writing. False: something still waits, because the file cannot be written.
    private bool WriteWaiting()
    {
        List<Entry> batch;
        int lost;
        lock (_gate)
        {
            if (_waiting.Count == 0) return true;
            (batch, _waiting, _waitingText) = ([.. _waiting], [], 0);
            (lost, _lost) = (_lost, 0);
        }

        var done = 0;
        try
        {
            Directory.CreateDirectory(Folder);
            while (done < batch.Count)
            {
                done += WriteSome(batch, done, lost);
                lost = 0;
            }

            _refused = 0;
            return true;
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                if (_closed) return true;

                // In front of what came meanwhile, and all of it under the same bound.
                var newer = _waiting;
                (_waiting, _waitingText) = ([], 0);
                _lost += lost;
                foreach (var entry in batch.Skip(done).Concat(newer)) Wait(entry);
            }

            // Once per run: it would say it every second.
            if (++_refused >= _options.TriesBeforeSaying && !_said)
            {
                _said = true;
                _log.Add(_clock.GetUtcNow(), LineLevel.Warning, nameof(LogFile), "The log file cannot be written.", _secrets.Redact(ex.Message));
            }

            return false;
        }
    }

    // Writes entries of one day into one file and says how many.
    private int WriteSome(List<Entry> batch, int from, int lost)
    {
        var day = DayOf(batch[from]);
        if (day != _day || _part == 0)
            (_day, _part) = (day, LastPartOf(day));

        while (true)
        {
            using var file = new FileStream(
                Path.Combine(Folder, NameOf(_day, _part)), FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, bufferSize: 1);
            var before = file.Length;
            if (before >= _options.LargestFile)
            {
                _part++;
                continue;
            }

            var text = new StringBuilder();
            var bytes = before;
            var count = 0;
            if (lost > 0)
                text.AppendLine(CultureInfo.InvariantCulture, $"===== {lost:N0} lines are missing here =====");

            for (var i = from; i < batch.Count && bytes < _options.LargestFile; i++, count++)
            {
                var entry = batch[i];
                if (i > from && DayOf(entry) != _day) break;

                var start = text.Length;
                if (entry.Line is { } line) text.AppendLogLine(line, _clock.LocalTimeZone);
                else text.AppendLine(entry.Header);
                bytes += Utf8.GetByteCount(text.ToString(start, text.Length - start));
            }

            try
            {
                file.Seek(0, SeekOrigin.End);
                _options.Write(file, Utf8.GetBytes(text.ToString()));
            }
            catch (IOException)
            {
                // A full drive took a part of it: it comes whole with the next try.
                TryCut(file, before);
                throw;
            }

            return count;
        }
    }

    private DateOnly DayOf(Entry entry) => DateOnly.FromDateTime(Local(entry.Time).DateTime);

    private static void TryCut(FileStream file, long length)
    {
        try
        {
            file.SetLength(length);
        }
        catch (IOException)
        {
            // Then some lines stand there twice.
        }
    }

    private int LastPartOf(DateOnly day) => Math.Max(1, FilesOf(Folder).Where(f => f.Day == day).Select(f => f.Part).DefaultIfEmpty(1).Max());

    /// <summary>
    /// Once, when the background begins: what is older than the days kept goes, then the oldest until the rest is small enough. Only files with
    /// the log's own names, and never the one that is written next.
    /// </summary>
    internal void CleanUp()
    {
        lock (_writing) CleanUpNow();
    }

    private void CleanUpNow()
    {
        try
        {
            if (!Directory.Exists(Folder)) return;

            var today = DateOnly.FromDateTime(Local(_clock.GetUtcNow()).DateTime);
            var kept = new List<Found>();
            foreach (var file in FilesOf(Folder).OrderBy(f => f.Day).ThenBy(f => f.Part))
            {
                if (file.Day >= today.AddDays(-_options.DaysKept) || !TryDelete(file.Path))
                    kept.Add(file);
            }

            var size = kept.Sum(f => f.Length);
            foreach (var file in kept.SkipLast(1))
            {
                if (size <= _options.LargestFolder) break;
                if (TryDelete(file.Path)) size -= file.Length;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next start tries again; whether the folder can be written shows with the first line.
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private readonly record struct Found(string Path, DateOnly Day, int Part, long Length);

    private static IEnumerable<Found> FilesOf(string folder)
    {
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("studio-*.log"))
        {
            if (OwnName().Match(file.Name) is { Success: true } name
                && DateOnly.TryParseExact(name.Groups["day"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                yield return new Found(file.FullName, day, name.Groups["part"].Success ? int.Parse(name.Groups["part"].Value, CultureInfo.InvariantCulture) : 1, file.Length);
            }
        }
    }

    [GeneratedRegex(@"^studio-(?<day>\d{4}-\d{2}-\d{2})(?:_(?<part>[0-9]{1,6}))?\.log$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OwnName();
}
