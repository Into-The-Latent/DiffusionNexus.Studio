using DiffusionNexus.Studio.Core.Logging;

namespace DiffusionNexus.Studio.Electron.Services.Console;

/// <summary>
/// Whether the console's drawer is open in this window, which levels it shows (scoped: one per window, #99), and whether it shows Studio's own log
/// or what one of the user's programs writes (#170). Never saved: a new window starts closed, with everything but Debug.
/// </summary>
public sealed class ConsolePanelState
{
    private readonly HashSet<LineLevel> _levels = [LineLevel.Info, LineLevel.Warning, LineLevel.Error];

    public bool IsOpen { get; private set; }

    /// <summary>The installation whose output is shown; null: Studio's own log. It may be off the list by now.</summary>
    public string? Program { get; private set; }

    /// <summary><see cref="IsOpen"/>, a level or <see cref="Program"/> changed.</summary>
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
        (IsOpen, Program) = (true, null);
        _levels.Clear();
        _levels.UnionWith(Enum.GetValues<LineLevel>().Where(l => l >= level));
        Changed?.Invoke();
    }

    /// <summary>Opens the drawer with what this program writes: it was started, or somebody asked for it. Only for a click, so that a drawer the user
    /// has closed stays closed.</summary>
    public void OpenProgram(string id)
    {
        (IsOpen, Program) = (true, id);
        Changed?.Invoke();
    }

    /// <summary>Another program's output, or Studio's own log (null).</summary>
    public void Show(string? program)
    {
        Program = program;
        Changed?.Invoke();
    }

    public void ToggleLevel(LineLevel level)
    {
        if (!_levels.Remove(level)) _levels.Add(level);
        Changed?.Invoke();
    }
}
