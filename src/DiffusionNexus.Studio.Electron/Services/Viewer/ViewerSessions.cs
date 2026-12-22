using System.Collections.Concurrent;
using DiffusionNexus.Studio.Electron.Components.Grid;

namespace DiffusionNexus.Studio.Electron.Services.Viewer;

/// <summary>The open viewers, by id: how an undocked window (another Blazor session) finds its session.</summary>
public sealed class ViewerSessions(TimeProvider? time = null)
{
    private readonly ConcurrentDictionary<Guid, ViewerSession> _sessions = new();

    public ViewerSession Create(IReadOnlyList<IViewerItem> items, IViewerItem current, IReadOnlyList<Destination> destinations)
    {
        var session = new ViewerSession(items, current, destinations, time);
        _sessions[session.Id] = session;
        session.Closed += () => _sessions.TryRemove(session.Id, out _);
        return session;
    }

    public ViewerSession? Find(Guid id) => _sessions.TryGetValue(id, out var session) ? session : null;
}
