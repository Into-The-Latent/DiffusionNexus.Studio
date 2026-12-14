namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>
/// Tells the pages of this window that the user came back to it. What they show of the disk may have changed meanwhile
/// (Explorer, the old app). Scoped: one per window. <c>shell.js</c> reports it through MainLayout.
/// </summary>
public sealed class WindowFocus
{
    public event Action? Returned;

    public void RaiseReturned() => Returned?.Invoke();
}
