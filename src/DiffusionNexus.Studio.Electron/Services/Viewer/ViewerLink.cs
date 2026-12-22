using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Components.Grid;

namespace DiffusionNexus.Studio.Electron.Services.Viewer;

/// <summary>
/// Ties one grid's selection to its image viewer, so no page writes viewer code of its own:
/// <list type="bullet">
/// <item>a double-click opens the viewer docked, on the grid's visible list;</item>
/// <item>the viewer's picture becomes the grid's selection, and a single grid pick shows in the viewer;</item>
/// <item>list changes (SFW, filters) reach the viewer; another list means another link, so the viewer closes;</item>
/// <item>undock and dock move the viewer between this window and its own.</item>
/// </list>
/// Viewer events can come from an undocked window's Blazor session, so everything that touches the
/// selection, the docked host or the page runs through <c>dispatch</c> (the page's InvokeAsync).
/// </summary>
public sealed class ViewerLink<TItem> : IDisposable where TItem : class, IViewerItem
{
    private readonly SelectionModel<TItem> _selection;
    private readonly ViewerSessions _sessions;
    private readonly DockedViewerHost _docked;
    private readonly IViewerWindowHost _windows;
    private readonly IReadOnlyList<Destination> _destinations;
    private readonly Func<Func<Task>, Task> _dispatch;
    private readonly Func<Exception, Task>? _onError;
    private readonly Func<IViewerItem, string?>? _whyGone;
    private readonly Func<string?>? _whyEmpty;
    private ViewerSession? _undocking;
    private IViewerItem? _lastShown;

    /// <param name="whyGone">See <see cref="ViewerSession.SetItems"/>.</param>
    /// <param name="whyEmpty">See <see cref="ViewerSession.SetItems"/>.</param>
    public ViewerLink(SelectionModel<TItem> selection, ViewerSessions sessions, DockedViewerHost docked,
                      IViewerWindowHost windows, IReadOnlyList<Destination> destinations, Func<Func<Task>, Task> dispatch,
                      Func<Exception, Task>? onError = null, Func<IViewerItem, string?>? whyGone = null,
                      Func<string?>? whyEmpty = null)
    {
        _selection = selection;
        _sessions = sessions;
        _docked = docked;
        _windows = windows;
        _destinations = destinations;
        _dispatch = dispatch;
        _onError = onError;
        _whyGone = whyGone;
        _whyEmpty = whyEmpty;

        _selection.Changed += OnSelectionChanged;
        _selection.ItemsChanged += OnItemsChanged;
    }

    public ViewerSession? Session { get; private set; }

    /// <summary>"Send To…" from the viewer: the page handles it like its bar's Send To.</summary>
    public event Action<Destination, TItem>? SendRequested;

    /// <summary>A viewer panel changed a picture (caption, rating): the page re-renders.</summary>
    public event Action<TItem>? Edited;

    /// <summary>The user wants a picture deleted from the viewer.</summary>
    public event Action<TItem>? DeleteRequested;

    /// <summary>The user marks a picture in the viewer, or takes his mark back (null): the page does it.</summary>
    public event Action<TItem, bool?>? MarkRequested;

    /// <summary>The user makes a picture a favorite in the viewer, or takes that back: the page does it.</summary>
    public event Action<TItem, bool>? FavoriteRequested;

    /// <summary>The user wants to see a picture that is blurred: the page does it.</summary>
    public event Action<TItem>? UnblurRequested;

    /// <summary>Opens the viewer at <paramref name="item"/>, docked; with a viewer already open, shows the item there.</summary>
    public void Open(TItem item)
    {
        if (Session is { } open)
        {
            if (!open.IsClosed)
            {
                open.Show(item);

                // Undocked, opening again brings the viewer's window forward.
                if (open.Placement == ViewerPlacement.Undocked) Run(() => _windows.OpenAsync(open));
                return;
            }

            // Ended by its window's ✕ before the page heard of it: start a new viewer.
            Detach();
        }

        var session = _sessions.Create(_selection.Items.Cast<IViewerItem>().ToList(), item, _destinations);
        Attach(session);
        _docked.Open(session);
        _selection.Click(item);
    }

    public void Dispose()
    {
        _selection.Changed -= OnSelectionChanged;
        _selection.ItemsChanged -= OnItemsChanged;

        var session = Session;
        Detach();
        session?.Close();
    }

    private void Attach(ViewerSession session)
    {
        Session = session;
        _lastShown = session.Current;
        session.Changed += OnViewerChanged;
        session.SendRequested += OnSendRequested;
        session.ItemEdited += OnItemEdited;
        session.DeleteRequested += OnDeleteRequested;
        session.MarkRequested += OnMarkRequested;
        session.FavoriteRequested += OnFavoriteRequested;
        session.UnblurRequested += OnUnblurRequested;
        session.UndockRequested += OnUndockRequested;
        session.DockRequested += OnDockRequested;
        session.Closed += OnClosed;
    }

    private void Detach()
    {
        if (Session is not { } session) return;

        session.Changed -= OnViewerChanged;
        session.SendRequested -= OnSendRequested;
        session.ItemEdited -= OnItemEdited;
        session.DeleteRequested -= OnDeleteRequested;
        session.MarkRequested -= OnMarkRequested;
        session.FavoriteRequested -= OnFavoriteRequested;
        session.UnblurRequested -= OnUnblurRequested;
        session.UndockRequested -= OnUndockRequested;
        session.DockRequested -= OnDockRequested;
        session.Closed -= OnClosed;
        Session = null;
    }

    // Grid → viewer: one picked picture shows in the viewer; with several picked it stays where it is.
    // The grid drops hidden pictures from the selection before it announces the new list: when the
    // viewer's own picture is the one leaving, the viewer waits for the list, so it can say why.
    private void OnSelectionChanged()
    {
        if (Session is not { } session || _selection.Count != 1) return;
        if (session.Current is TItem shown && !_selection.Items.Contains(shown)) return;

        session.Show(_selection.SelectedInOrder[0]);
    }

    /// <summary>
    /// Gives the viewer the list it has once more, for a switch of the content mode that hides none of the pictures in it: a note may
    /// be about one that had left it before, and is hidden now.
    /// </summary>
    public void GiveItemsAgain() => OnItemsChanged();

    private void OnItemsChanged() => Session?.SetItems(_selection.Items.Cast<IViewerItem>().ToList(), _whyGone, _whyEmpty);

    // Every handler of a viewer event runs on the page (the viewer may live in another Blazor session),
    // and an exception there reaches the page instead of vanishing in a discarded task.
    private void Run(Func<Task> work) => _ = _dispatch(async () =>
    {
        try
        {
            await work();
        }
        catch (Exception ex) when (_onError is not null)
        {
            await _onError(ex);
        }
    });

    // Viewer → grid: a new picture on screen becomes the grid's selection. Other changes (a rating, a
    // note, a list change that keeps the picture) leave a multi-selection alone.
    private void OnViewerChanged() => Run(() =>
    {
        if (Session?.Current is not TItem current || ReferenceEquals(current, _lastShown)) return Task.CompletedTask;

        _lastShown = current;
        if (!(_selection.Count == 1 && _selection.IsSelected(current))) _selection.Click(current);
        return Task.CompletedTask;
    });

    private void OnSendRequested(Destination destination, IViewerItem item) => Run(() =>
    {
        if (item is TItem typed) SendRequested?.Invoke(destination, typed);
        return Task.CompletedTask;
    });

    private void OnDeleteRequested(IViewerItem item) => Run(() =>
    {
        if (item is TItem typed) DeleteRequested?.Invoke(typed);
        return Task.CompletedTask;
    });

    private void OnMarkRequested(IViewerItem item, bool? isNsfw) => Run(() =>
    {
        if (item is TItem typed) MarkRequested?.Invoke(typed, isNsfw);
        return Task.CompletedTask;
    });

    private void OnFavoriteRequested(IViewerItem item, bool favorite) => Run(() =>
    {
        if (item is TItem typed) FavoriteRequested?.Invoke(typed, favorite);
        return Task.CompletedTask;
    });

    private void OnUnblurRequested(IViewerItem item) => Run(() =>
    {
        if (item is TItem typed) UnblurRequested?.Invoke(typed);
        return Task.CompletedTask;
    });

    private void OnItemEdited(IViewerItem item) => Run(() =>
    {
        if (item is TItem typed) Edited?.Invoke(typed);
        return Task.CompletedTask;
    });

    // A second click on Undock while the window is still opening is ignored: one viewer, one window.
    // A window that cannot open leaves the viewer docked and says so; it is not worth the page.
    private void OnUndockRequested() => Run(async () =>
    {
        if (Session is not { IsClosed: false } session || ReferenceEquals(_undocking, session)) return;

        _undocking = session;
        try
        {
            await _windows.OpenAsync(session);
        }
        catch (Exception)
        {
            session.ShowNote("The viewer window could not open.");
            return;
        }
        finally
        {
            if (ReferenceEquals(_undocking, session)) _undocking = null;
        }

        if (session.IsClosed) return;
        session.Placement = ViewerPlacement.Undocked;
        _docked.Close();
    });

    private void OnDockRequested() => Run(async () =>
    {
        if (Session is not { IsClosed: false } session) return;

        await _windows.CloseAsync(session);

        // Its window's ✕ may have ended it meanwhile: never dock an overlay nothing can close.
        if (!session.IsClosed) _docked.Open(session);
    });

    // After the viewer closes, the last picture shown is the grid's selection. The page may already have
    // opened a new viewer before this runs (a click right after the window's ✕): that one is left alone.
    private void OnClosed() => Run(() =>
    {
        if (Session is not { IsClosed: true } session) return Task.CompletedTask;

        if (session.Current is TItem current && _selection.Items.Contains(current)
            && !(_selection.Count == 1 && _selection.IsSelected(current)))
        {
            _selection.Click(current);
        }

        Detach();
        return Task.CompletedTask;
    });
}
