using DiffusionNexus.Studio.Core.Logging;

namespace DiffusionNexus.Studio.Electron.Services.Console;

/// <summary>
/// Whether the console's drawer is open in this window, and which levels it shows (scoped: one per window, #99). Never saved: a new window
/// starts closed, with everything but Debug.
/// </summary>
public sealed class ConsolePanelState
{
    private readonly HashSet<LineLevel> _levels = [LineLevel.Info, LineLevel.Warning, LineLevel.Error];

    public bool IsOpen { get; private set; }

    /// <summary><see cref="IsOpen"/> or a level changed.</summary>
    public event Action? Changed;

    public bool Shows(LineLevel level) => _levels.Contains(level);

    public void Toggle()
    {
        IsOpen = !IsOpen;
        Changed?.Invoke();
    }

    /// <summary>Opens the drawer, or keeps it open, with this level and the worse ones alone: a click on "3 warnings".</summary>
    public void OpenFrom(LineLevel level)
    {
        IsOpen = true;
        _levels.Clear();
        _levels.UnionWith(Enum.GetValues<LineLevel>().Where(l => l >= level));
        Changed?.Invoke();
    }

    public void ToggleLevel(LineLevel level)
    {
        if (!_levels.Remove(level)) _levels.Add(level);
        Changed?.Invoke();
    }
}
