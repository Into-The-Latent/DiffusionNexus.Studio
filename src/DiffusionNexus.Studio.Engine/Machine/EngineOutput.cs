using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Core.Logging;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Engine.Machine;

/// <summary>
/// What pip, git and ComfyUI print, for the log: collected and written as one Debug line every two seconds at most, so that a hundred lines of a program
/// do not push a hundred of Studio's out (#117). Any thread may add.
/// </summary>
/// <param name="who">Who prints, as the line says it: "The installer".</param>
internal sealed partial class EngineOutput(ILogger log, string who, TimeProvider clock) : IDisposable
{
    private const int KeptAtTheEnd = 50, MostInOneLine = 500;
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(2);

    private readonly Lock _gate = new();
    private readonly Queue<string> _last = new();
    private List<string> _waiting = [];
    private int _count;
    private ITimer? _timer;
    private bool _isDisposed;

    public void Add(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        var texts = Lines(line);
        if (texts.Count == 0) return;

        lock (_gate)
        {
            if (_isDisposed) return;

            foreach (var text in texts)
            {
                _last.Enqueue(text);
                if (_last.Count > KeptAtTheEnd) _last.Dequeue();
                if (_waiting.Count < MostInOneLine) _waiting.Add(text);
                _count++;
            }

            _timer ??= clock.CreateTimer(_ => Flush(), null, Pause, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>The last fifty lines: what a failure is explained with. Null: nothing was printed.</summary>
    public string? Last
    {
        get
        {
            lock (_gate) return _last.Count == 0 ? null : string.Join('\n', _last);
        }
    }

    /// <summary>Writes what is waiting now, so that it stands before the line of whoever calls.</summary>
    public void Flush()
    {
        List<string> lines;
        int count;
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            (lines, count) = (_waiting, _count);
            (_waiting, _count) = ([], 0);
        }

        if (count == 0) return;
        if (count > lines.Count) lines.Add($"… and {LogText.Count(count - lines.Count, "more", "more")}");
        log.Debug($"{who} wrote {LogText.Count(count, "line", "lines")}", string.Join('\n', lines));
    }

    public void Dispose()
    {
        lock (_gate) _isDisposed = true;
        Flush();
    }

    /// <summary>What was printed, line by line and without the empty ones: the SDK's own messages have several at times.</summary>
    internal static List<string> Lines(string printed) => [.. LineEnds().Split(printed).Select(Clean).Where(l => l.Length > 0)];

    // Colours, a window's title, a bell. Of a line that a program writes again and again over itself, the last state counts.
    private static string Clean(string line)
    {
        line = Escapes().Replace(line, "").TrimEnd('\r', '\n');
        var again = line.LastIndexOf('\r');
        return Controls().Replace(again < 0 ? line : line[(again + 1)..], "").TrimEnd();
    }

    [GeneratedRegex(@"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B]*(?:\x07|\x1B\\)|[@-Z\\^_])")]
    private static partial Regex Escapes();

    // pip's messages end with two returns.
    [GeneratedRegex(@"\r*\n")]
    private static partial Regex LineEnds();

    [GeneratedRegex(@"[\x00-\x08\x0B-\x1F\x7F]")]
    private static partial Regex Controls();
}
