namespace DiffusionNexus.Studio.Core.Selection;

/// <summary>
/// The one selection for every list in Studio, with Windows Explorer's clicks. It works on the
/// ordered list of <i>visible</i> items the page gives it (already filtered by the content mode and
/// any filter), so a hidden item can never be selected, counted or acted on. It knows nothing about
/// layout or tiles: a Shift range follows list order, whatever the grid draws.
/// </summary>
/// <param name="comparer">Item identity; by default reference identity for classes (the module's own objects).</param>
/// <remarks>
/// The items must be distinct both under the comparer and under <c>Equals</c> (a grid keys its tiles
/// by item), and a page must pass the same instances from render to render: rebuilt wrappers would
/// count as new items, and the selection would empty on every render.
/// </remarks>
public sealed class SelectionModel<T>(IEqualityComparer<T>? comparer = null) : ISelectionState where T : notnull
{
    private readonly IEqualityComparer<T> _comparer = comparer ?? DefaultComparer();
    private IReadOnlyList<T> _items = [];
    private Dictionary<T, int> _index = new(DefaultComparer());
    private HashSet<T>? _selected;

    // Not "Anchor is null": a value type has no null, so 0 could pass for "no anchor".
    private bool _hasAnchor;

    private HashSet<T> SelectedSet => _selected ??= new HashSet<T>(_comparer);

    /// <summary>The visible items, in order.</summary>
    public IReadOnlyList<T> Items => _items;

    public IReadOnlyCollection<T> Selected => SelectedSet;

    /// <summary>The selection in list order: what an action receives.</summary>
    public IReadOnlyList<T> SelectedInOrder => _items.Where(SelectedSet.Contains).ToList();

    public int Count => SelectedSet.Count;

    /// <inheritdoc />
    public int Total => _items.Count;

    /// <summary>Where a Shift range starts; set by a click, a Ctrl click or a checkbox.</summary>
    public T? Anchor => _hasAnchor ? _anchor : default;

    private T? _anchor;

    /// <summary>Raised only when the set of selected items really changed.</summary>
    public event Action? Changed;

    /// <summary>Raised when the visible list itself changed (other items or another order), e.g. for an open viewer.</summary>
    public event Action? ItemsChanged;

    public bool IsSelected(T item) => SelectedSet.Contains(item);

    /// <summary>
    /// The visible items changed (a mode switch, a filter, another version). Selected items that are
    /// no longer visible leave the selection, and so does the anchor.
    /// </summary>
    public void SetItems(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var sameItems = items.Count == _items.Count && items.Select((item, i) => _comparer.Equals(item, _items[i])).All(x => x);

        // A copy: the caller's list may be sorted or edited in place before the next render.
        _items = items.ToArray();
        _index = new Dictionary<T, int>(_comparer);
        for (var i = 0; i < _items.Count; i++) _index.TryAdd(_items[i], i);

        if (_hasAnchor && !_index.ContainsKey(_anchor!)) ClearAnchor();

        var removed = SelectedSet.RemoveWhere(item => !_index.ContainsKey(item));
        if (removed > 0) Changed?.Invoke();
        if (!sameItems) ItemsChanged?.Invoke();
    }

    /// <summary>A plain click: only this item.</summary>
    public void Click(T item)
    {
        if (!_index.ContainsKey(item)) return;

        SetAnchor(item);
        Replace([item]);
    }

    /// <summary>Ctrl+click: add or remove this item.</summary>
    public void CtrlClick(T item)
    {
        if (!_index.ContainsKey(item)) return;

        SetAnchor(item);
        if (!SelectedSet.Remove(item)) SelectedSet.Add(item);
        Changed?.Invoke();
    }

    /// <summary>The hover checkbox: the same as Ctrl+click.</summary>
    public void Toggle(T item) => CtrlClick(item);

    /// <summary>Shift+click: the range from the anchor replaces the selection; the anchor stays.</summary>
    public void ShiftClick(T item)
    {
        if (!_index.ContainsKey(item)) return;
        if (!_hasAnchor) { Click(item); return; }

        Replace(Range(_anchor!, item));
    }

    /// <summary>Ctrl+Shift+click: the range from the anchor is added to the selection.</summary>
    public void CtrlShiftClick(T item)
    {
        if (!_index.ContainsKey(item)) return;
        if (!_hasAnchor)
        {
            // Ctrl+Shift only ever adds: never toggle an item off (e.g. right after Ctrl+A).
            SetAnchor(item);
            if (SelectedSet.Add(item)) Changed?.Invoke();
            return;
        }

        var before = SelectedSet.Count;
        SelectedSet.UnionWith(Range(_anchor!, item));
        if (SelectedSet.Count != before) Changed?.Invoke();
    }

    /// <summary>Every visible item, and only those.</summary>
    public void SelectAll() => Replace(_items);

    /// <summary>Selects exactly these items, as far as they are in the list. A range starts at the first of them.</summary>
    public void Select(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var chosen = items.Where(_index.ContainsKey).OrderBy(i => _index[i]).ToList();
        if (chosen.Count > 0) SetAnchor(chosen[0]);
        Replace(chosen);
    }

    public void Clear() => Replace([]);

    private void SetAnchor(T item)
    {
        _anchor = item;
        _hasAnchor = true;
    }

    private void ClearAnchor()
    {
        _anchor = default;
        _hasAnchor = false;
    }

    private IEnumerable<T> Range(T from, T to)
    {
        var a = _index[from];
        var b = _index[to];
        var (start, end) = a <= b ? (a, b) : (b, a);
        for (var i = start; i <= end; i++) yield return _items[i];
    }

    private void Replace(IEnumerable<T> items)
    {
        var next = new HashSet<T>(items, _comparer);
        if (next.SetEquals(SelectedSet)) return;

        _selected = next;
        Changed?.Invoke();
    }

    private static IEqualityComparer<T> DefaultComparer() =>
        typeof(T).IsValueType ? EqualityComparer<T>.Default : (IEqualityComparer<T>)(object)ReferenceEqualityComparer.Instance;
}
