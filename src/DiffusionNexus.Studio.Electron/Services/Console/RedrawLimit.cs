namespace DiffusionNexus.Studio.Electron.Services.Console;

/// <summary>
/// Draws at most four times a second, however often it is asked (#99): thousands of lines may come in one second. <b>It never draws on the
/// thread that asks</b>, which is that of the feature that logged, maybe with a lock in its hands.
/// </summary>
internal sealed class RedrawLimit : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);

    private readonly TimeProvider _clock;
    private readonly Action _draw;
    private readonly ITimer _timer;

    // 1: a drawing is on its way, and will show whatever comes until then.
    private int _asked;
    private long _last;

    /// <param name="draw">Called on a timer's thread.</param>
    public RedrawLimit(TimeProvider clock, Action draw)
    {
        (_clock, _draw) = (clock, draw);
        _last = clock.GetTimestamp() - clock.TimestampFrequency;
        _timer = clock.CreateTimer(_ => Draw(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public void Ask()
    {
        if (Volatile.Read(ref _asked) == 1 || Interlocked.Exchange(ref _asked, 1) == 1)
            return;

        var wait = Interval - _clock.GetElapsedTime(Interlocked.Read(ref _last));
        _timer.Change(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    public void Dispose() => _timer.Dispose();

    private void Draw()
    {
        // First, so a line that comes while it draws asks for another one.
        Interlocked.Exchange(ref _last, _clock.GetTimestamp());
        Volatile.Write(ref _asked, 0);
        _draw();
    }
}
