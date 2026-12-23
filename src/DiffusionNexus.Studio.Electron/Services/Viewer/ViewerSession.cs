using DiffusionNexus.Studio.Electron.Components.Grid;

namespace DiffusionNexus.Studio.Electron.Services.Viewer;

/// <summary>
/// One open viewer: the visible pictures (already filtered by the content mode), the current one, and
/// the requests the owning page handles. Shared by the main window and an undocked window, which are
/// different Blazor sessions: every change runs under one lock, and events are raised after it, so
/// each subscriber can marshal to its own session with InvokeAsync.
/// </summary>
public sealed class ViewerSession
{
    private readonly object _gate = new();
    private IReadOnlyList<IViewerItem> _items;
    private int _index;
    private string? _hiddenNote;

    // The picture the note is about; null: about none.
    private IViewerItem? _noteAbout;

    // The note says why its picture left the list.
    private bool _saysWhyItLeft;
    private string? _emptyText;
    private bool _closed;

    // When another picture came on screen last; null: still the one it was opened with.
    private readonly TimeProvider _time;
    private long? _movedAt;

    /// <summary>A click this soon after another picture came was meant for the one before (<see cref="RequestMark"/>, <see cref="RequestFavorite"/>, <see cref="RequestUnblur"/>).</summary>
    internal static readonly TimeSpan MeantForTheOneBefore = TimeSpan.FromMilliseconds(400);

    public ViewerSession(IReadOnlyList<IViewerItem> items, IViewerItem current, IReadOnlyList<Destination> destinations, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(destinations);

        _items = items.ToArray();
        _index = IndexOf(_items, current);
        if (_index < 0 && _items.Count > 0) _index = 0;
        Destinations = destinations;
        _time = time ?? TimeProvider.System;
    }

    public Guid Id { get; } = Guid.NewGuid();

    public IReadOnlyList<IViewerItem> Items { get { lock (_gate) return _items; } }

    /// <summary>-1 when there is nothing to show.</summary>
    public int Index { get { lock (_gate) return _index; } }

    public IViewerItem? Current { get { lock (_gate) return _index >= 0 ? _items[_index] : null; } }

    public IReadOnlyList<Destination> Destinations { get; }

    public ViewerPlacement Placement { get; set; } = ViewerPlacement.Docked;

    /// <summary>
    /// Why the viewer moved on by itself ("img_014.png is hidden by SFW mode"), or why something it was
    /// asked to do did not happen; gone when the picture changes. The first kind also goes with the next list:
    /// its picture may be back, or be one that SFW mode hides by then. The second kind goes when the picture it
    /// is about, if any, is not in a list.
    /// </summary>
    public string? HiddenNote { get { lock (_gate) return _hiddenNote; } }

    /// <summary>What to say while there is no picture; null: the viewer's own sentence for the content mode.</summary>
    public string? EmptyText { get { lock (_gate) return _emptyText; } }

    public bool IsClosed { get { lock (_gate) return _closed; } }

    /// <summary>The current picture, the list or the note changed: both windows re-render.</summary>
    public event Action? Changed;

    public event Action<Destination, IViewerItem>? SendRequested;

    public event Action? DockRequested;

    public event Action? UndockRequested;

    /// <summary>A panel changed the picture (caption, rating): the grid re-renders its badges.</summary>
    public event Action<IViewerItem>? ItemEdited;

    public event Action? Closed;

    /// <summary>False when the item is not in the visible list.</summary>
    public bool Show(IViewerItem item)
    {
        bool changed;
        lock (_gate)
        {
            if (_closed) return false;
            var index = IndexOf(_items, item);
            if (index < 0) return false;

            // Showing the picture already on screen changes nothing, the note included: the grid
            // selects the picture the viewer moved to, and that must not wipe "… is hidden by SFW mode".
            changed = index != _index;
            if (changed)
            {
                _index = index;
                _movedAt = _time.GetTimestamp();
                SetNote(null);
            }
        }

        if (changed) Changed?.Invoke();
        return true;
    }

    public void Next() => MoveTo(i => i + 1);

    public void Previous() => MoveTo(i => i - 1);

    public void First() => MoveTo(_ => 0);

    public void Last() => MoveTo(_ => int.MaxValue);

    /// <summary>
    /// The visible list changed (an SFW switch, a filter). The current picture stays if it is still
    /// visible; otherwise the picture that took its place is shown, and the viewer says why.
    /// </summary>
    /// <param name="whyGone">What to say about the picture that left; null: that SFW mode hides it. Its answer null: nothing.</param>
    /// <param name="whyEmpty">What to say when no picture is left; null, or its answer null: the viewer's own sentence.</param>
    public void SetItems(IReadOnlyList<IViewerItem> items, Func<IViewerItem, string?>? whyGone = null, Func<string?>? whyEmpty = null)
    {
        ArgumentNullException.ThrowIfNull(items);

        lock (_gate)
        {
            if (_closed) return;

            var copy = items.ToArray();
            var current = _index >= 0 ? _items[_index] : null;
            _items = copy;
            _emptyText = copy.Length == 0 ? whyEmpty?.Invoke() : null;
            if (_noteAbout is { } about && (_saysWhyItLeft || IndexOf(copy, about) < 0)) SetNote(null);

            if (copy.Length == 0)
            {
                // What it says belongs to a picture that is no longer there, and may name one that SFW mode hides now.
                _index = -1;
                SetNote(null);
            }
            else if (current is null)
            {
                _index = 0;
            }
            else
            {
                var index = IndexOf(copy, current);
                if (index >= 0)
                {
                    _index = index;
                }
                else
                {
                    _index = Math.Min(_index, copy.Length - 1);
                    SetNote(whyGone is null ? $"{current.Title} is hidden by SFW mode" : whyGone(current), current, saysWhyItLeft: true);
                }
            }

            // Its place in the list may be another one without another picture on screen.
            if (_index >= 0 && !ReferenceEquals(copy[_index], current)) _movedAt = _time.GetTimestamp();
        }

        Changed?.Invoke();
    }

    private volatile bool _sideHidden;

    /// <summary>
    /// The panels beside the picture are out of sight (#78): for as long as this viewer is open, whatever picture it shows and in
    /// whichever window. Nothing of it is saved (the old app's rule).
    /// </summary>
    public bool IsSideHidden => _sideHidden;

    public void ToggleSide()
    {
        lock (_gate)
        {
            if (_closed) return;
            _sideHidden = !_sideHidden;
        }

        Changed?.Invoke();
    }

    /// <summary>Tells the user why something did not happen, e.g. the viewer window could not open.</summary>
    /// <param name="about">
    /// The picture the note is about, or whose folder it names: it goes with that one, and is not shown when it is not listed any more.
    /// Null: it is about none.
    /// </param>
    public void ShowNote(string note, IViewerItem? about = null)
    {
        lock (_gate)
        {
            if (_closed || (about is not null && IndexOf(_items, about) < 0)) return;
            SetNote(note, about);
        }

        Changed?.Invoke();
    }

    /// <summary>The user sends a picture on. Nothing happens when another one is on screen by now: he would be asked about one he did not mean.</summary>
    /// <param name="item">The picture the click was made on.</param>
    public void RequestSend(Destination destination, IViewerItem item)
    {
        if (!IsClosed && ReferenceEquals(Current, item)) SendRequested?.Invoke(destination, item);
    }

    /// <summary>The user wants the picture on screen deleted. The page that opened the viewer asks and does it.</summary>
    public event Action<IViewerItem>? DeleteRequested;

    public void RequestDelete()
    {
        var current = Current;
        if (current is IDeletableItem && !IsClosed) DeleteRequested?.Invoke(current);
    }

    /// <summary>The user marks a picture NSFW (true) or safe (false), or takes his mark back (null). The page that opened the viewer does it.</summary>
    public event Action<IViewerItem, bool?>? MarkRequested;

    /// <summary>
    /// Not right after another picture came on screen: in SFW mode a mark moves the viewer on at once, so the second click of a
    /// double-click lands on the next picture's button although it was meant for the one before. Nobody has looked at a picture
    /// in that time.
    /// </summary>
    /// <param name="item">The picture the click was made on, not the one on screen now: the click may still have been on its way.</param>
    public void RequestMark(IViewerItem item, bool? isNsfw)
    {
        if (item is INsfwMarkItem && IsMeantForWhatIsOnScreen()) MarkRequested?.Invoke(item, isNsfw);
    }

    /// <summary>The user makes a picture a favorite (true), or takes that back (false). The page that opened the viewer does it.</summary>
    public event Action<IViewerItem, bool>? FavoriteRequested;

    /// <summary>
    /// Not right after another picture came on screen, as <see cref="RequestMark"/>: while the page shows only favorites, taking a
    /// star back moves the viewer on at once.
    /// </summary>
    /// <param name="item">The picture the click was made on.</param>
    public void RequestFavorite(IViewerItem item, bool favorite)
    {
        if (item is IFavoriteItem && IsMeantForWhatIsOnScreen()) FavoriteRequested?.Invoke(item, favorite);
    }

    /// <summary>The user wants to see a blurred picture. The page that opened the viewer decides, and shows it.</summary>
    public event Action<IViewerItem>? UnblurRequested;

    /// <summary>Not right after another picture came on screen, as <see cref="RequestMark"/>: nobody has asked to see that one.</summary>
    /// <param name="item">The picture the click was made on.</param>
    public void RequestUnblur(IViewerItem item)
    {
        if (item is IBlurredItem && IsMeantForWhatIsOnScreen()) UnblurRequested?.Invoke(item);
    }

    private bool IsMeantForWhatIsOnScreen()
    {
        lock (_gate) return !_closed && !(_movedAt is { } at && _time.GetElapsedTime(at) < MeantForTheOneBefore);
    }

    /// <summary>Something about the pictures changed that the viewer shows, e.g. that a caption could not be saved.</summary>
    public void Refresh()
    {
        if (!IsClosed) Changed?.Invoke();
    }

    public void RequestDock()
    {
        if (!IsClosed) DockRequested?.Invoke();
    }

    public void RequestUndock()
    {
        if (!IsClosed) UndockRequested?.Invoke();
    }

    public void NotifyEdited(IViewerItem item)
    {
        if (IsClosed) return;
        ItemEdited?.Invoke(item);
        Changed?.Invoke();
    }

    public void Close()
    {
        lock (_gate)
        {
            if (_closed) return;
            _closed = true;
        }

        Closed?.Invoke();
    }

    private void MoveTo(Func<int, int> target)
    {
        lock (_gate)
        {
            if (_closed || _items.Count == 0) return;

            var index = Math.Clamp(target(_index), 0, _items.Count - 1);
            if (index == _index && _hiddenNote is null) return;
            if (index != _index) _movedAt = _time.GetTimestamp();
            _index = index;
            SetNote(null);
        }

        Changed?.Invoke();
    }

    // Under the lock.
    private void SetNote(string? note, IViewerItem? about = null, bool saysWhyItLeft = false) =>
        (_hiddenNote, _noteAbout, _saysWhyItLeft) = (note, note is null ? null : about, saysWhyItLeft);

    private static int IndexOf(IReadOnlyList<IViewerItem> items, IViewerItem? item)
    {
        if (item is null) return -1;
        for (var i = 0; i < items.Count; i++)
        {
            if (ReferenceEquals(items[i], item)) return i;
        }

        return -1;
    }
}
