namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>The shell's own remembered state: for now whether the sidebar is collapsed.</summary>
public interface IShellSettings
{
    /// <summary>Open (<c>false</c>) until <see cref="LoadAsync"/> has run.</summary>
    bool SidebarCollapsed { get; }

    /// <summary>Raised after <see cref="SidebarCollapsed"/> changed.</summary>
    event Action? Changed;

    /// <summary>Reads the settings once; later calls reuse the value. Never throws for a bad file.</summary>
    Task LoadAsync(CancellationToken ct = default);

    /// <summary>
    /// Takes effect at once and is then saved. A failed save is ignored: the sidebar still works for
    /// this run, it just opens the old way next time.
    /// </summary>
    Task SetSidebarCollapsedAsync(bool collapsed, CancellationToken ct = default);
}

/// <inheritdoc />
public sealed class ShellSettings(IStudioSettingsStore store) : IShellSettings
{
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private bool _loaded;

    public bool SidebarCollapsed { get; private set; }

    public event Action? Changed;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (_loaded) return;

        await _loadGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_loaded) return;
            SidebarCollapsed = (await store.LoadAsync(ct).ConfigureAwait(false)).Settings.SidebarCollapsed;
            _loaded = true;
        }
        finally
        {
            _loadGate.Release();
        }
    }

    public async Task SetSidebarCollapsedAsync(bool collapsed, CancellationToken ct = default)
    {
        // A choice made before the load finished wins over the file's value. Not under _loadGate: a load
        // already past its check can still overwrite this toggle. It cannot happen in the app, where
        // the prerender loads before anything can be clicked.
        _loaded = true;
        if (SidebarCollapsed != collapsed)
        {
            SidebarCollapsed = collapsed;
            Changed?.Invoke();
        }

        try
        {
            await store.SaveSidebarCollapsedAsync(collapsed, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Not worth interrupting anyone over: see the interface comment.
        }
    }
}
