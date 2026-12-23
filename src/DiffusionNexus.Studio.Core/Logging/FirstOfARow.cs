namespace DiffusionNexus.Studio.Core.Logging;

/// <summary>
/// For what is tried again and again and may fail each time (a picture per tile, a save every five seconds): only the first failure of a row
/// is worth a line, and after a success the next one is again (#99). For any number of threads.
/// </summary>
public sealed class FirstOfARow
{
    private int _failing;

    /// <summary>It failed. True: it had worked before, so this one is said.</summary>
    public bool Failed() => Interlocked.Exchange(ref _failing, 1) == 0;

    public void Worked() => Volatile.Write(ref _failing, 0);
}
