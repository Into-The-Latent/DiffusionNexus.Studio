namespace DiffusionNexus.Studio.Electron.Services.Viewer;

/// <summary>
/// The viewer docked in this window (one per Blazor session): MainLayout draws it over the page and the
/// sidebar while it is open. Opening another session closes the first: one viewer at a time.
/// </summary>
public sealed class DockedViewerHost
{
    public ViewerSession? Session { get; private set; }

    public event Action? Changed;

    public void Open(ViewerSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.IsClosed || ReferenceEquals(Session, session)) return;

        var previous = Session;
        Detach();
        previous?.Close();

        session.Placement = ViewerPlacement.Docked;
        Session = session;
        session.Closed += OnClosed;
        Changed?.Invoke();
    }

    /// <summary>Takes the viewer out of this window without ending it (undocking).</summary>
    public void Close()
    {
        if (Session is null) return;
        Detach();
        Changed?.Invoke();
    }

    private void OnClosed()
    {
        Detach();
        Changed?.Invoke();
    }

    private void Detach()
    {
        if (Session is not null) Session.Closed -= OnClosed;
        Session = null;
    }
}
