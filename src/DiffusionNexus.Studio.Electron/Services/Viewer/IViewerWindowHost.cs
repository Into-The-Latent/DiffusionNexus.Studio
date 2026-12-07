namespace DiffusionNexus.Studio.Electron.Services.Viewer;

/// <summary>Opens and closes the undocked viewer's own window. The seam tests and non-Electron runs replace.</summary>
public interface IViewerWindowHost
{
    /// <summary>False outside Electron: "⧉ Undock" is hidden.</summary>
    bool IsAvailable { get; }

    /// <summary>Opens a window that shows /viewer/{session.Id}; a second call focuses the open one.</summary>
    Task OpenAsync(ViewerSession session);

    /// <summary>Closes the window without ending the session (the viewer docks back).</summary>
    Task CloseAsync(ViewerSession session);
}

/// <summary>Outside Electron (a browser during development, tests): there is nothing to undock into.</summary>
public sealed class NullViewerWindowHost : IViewerWindowHost
{
    public bool IsAvailable => false;

    public Task OpenAsync(ViewerSession session) => Task.CompletedTask;

    public Task CloseAsync(ViewerSession session) => Task.CompletedTask;
}
