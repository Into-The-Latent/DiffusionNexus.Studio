using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Core.Content;

/// <summary>The app-wide SFW / NSFW mode and the mode Studio starts in.</summary>
public interface IContentModeService
{
    /// <summary>SFW until <see cref="LoadAsync"/> has run: nothing NSFW shows before the settings are read.</summary>
    ContentMode Mode { get; }

    /// <summary><see cref="Content.StartMode.AsLeft"/> until <see cref="LoadAsync"/> has run.</summary>
    StartMode StartMode { get; }

    /// <summary>Raised after <see cref="Mode"/> or <see cref="StartMode"/> changed.</summary>
    event Action? Changed;

    /// <summary>Reads the settings once and works out the mode to start in; later calls reuse it. Never throws for a bad file.</summary>
    Task LoadAsync(CancellationToken ct = default);

    /// <summary>Takes effect at once, then is saved. A failed save is ignored: the mode still applies for this run.</summary>
    Task SetModeAsync(ContentMode mode, CancellationToken ct = default);

    /// <summary>Takes effect for the next start, and is saved. A failed save is ignored.</summary>
    Task SetStartModeAsync(StartMode start, CancellationToken ct = default);
}

/// <inheritdoc />
public sealed class ContentModeService(IStudioSettingsStore store) : IContentModeService
{
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private bool _loaded;

    public ContentMode Mode { get; private set; } = ContentMode.Sfw;

    public StartMode StartMode { get; private set; } = StartMode.AsLeft;

    public event Action? Changed;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (_loaded) return;

        var changed = false;
        await _loadGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_loaded) return;

            var settings = (await store.LoadAsync(ct).ConfigureAwait(false)).Settings;
            StartMode = settings.StartMode;
            Mode = settings.StartMode switch
            {
                StartMode.Sfw => ContentMode.Sfw,
                StartMode.Nsfw => ContentMode.Nsfw,
                _ => settings.ContentMode
            };
            _loaded = true;
            changed = Mode != ContentMode.Sfw || StartMode != StartMode.AsLeft;
        }
        finally
        {
            _loadGate.Release();
        }

        // Anything rendered with the defaults before the load finished hears about the real values.
        if (changed) Changed?.Invoke();
    }

    public async Task SetModeAsync(ContentMode mode, CancellationToken ct = default)
    {
        // A choice made before the load finished wins over the file's value (as in ShellSettings).
        _loaded = true;
        if (Mode != mode)
        {
            Mode = mode;
            Changed?.Invoke();
        }

        // Always saved, whatever the start setting: "As I left it" needs the last mode.
        await SaveQuietlyAsync(() => store.SaveContentModeAsync(mode, ct)).ConfigureAwait(false);
    }

    public async Task SetStartModeAsync(StartMode start, CancellationToken ct = default)
    {
        _loaded = true;
        if (StartMode != start)
        {
            StartMode = start;
            Changed?.Invoke();
        }

        await SaveQuietlyAsync(() => store.SaveStartModeAsync(start, ct)).ConfigureAwait(false);
    }

    private static async Task SaveQuietlyAsync(Func<Task> save)
    {
        try
        {
            await save().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The mode still works for this run; it just starts the old way next time.
        }
    }
}
