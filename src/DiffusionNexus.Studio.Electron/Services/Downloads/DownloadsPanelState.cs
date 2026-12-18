namespace DiffusionNexus.Studio.Electron.Services.Downloads;

/// <summary>Whether the Downloads panel is open in this window, and on which tab (scoped: one per window).</summary>
public sealed class DownloadsPanelState
{
    public const string Queue = "Queue";
    public const string Finished = "Finished";

    public bool IsOpen { get; private set; }

    public string Tab { get; private set; } = Queue;

    /// <summary><see cref="IsOpen"/> or <see cref="Tab"/> changed.</summary>
    public event Action? Changed;

    public void Open(string tab = Queue)
    {
        IsOpen = true;
        Tab = tab == Finished ? Finished : Queue;
        Changed?.Invoke();
    }

    public void Close()
    {
        IsOpen = false;
        Changed?.Invoke();
    }

    /// <summary>The footer's cell: opens the panel on its tab, or closes it.</summary>
    public void Toggle()
    {
        if (IsOpen) Close(); else Open(Tab);
    }
}
