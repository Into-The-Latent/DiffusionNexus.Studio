namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>The update channel in effect, where it came from, and switching it.</summary>
public interface IUpdateChannelService
{
    /// <summary>The channel in effect. Stable until <see cref="ResolveAsync"/> has run once.</summary>
    UpdateChannel Channel { get; }

    ChannelSource Source { get; }

    /// <summary>The settings file existed but could not be used, so Stable applies until the next switch saves it.</summary>
    bool SettingsWereReset { get; }

    /// <summary>The environment variable's value when it is set to something that is neither Stable nor Preview.</summary>
    string? IgnoredEnvironmentValue { get; }

    /// <summary>Raised after a successful switch.</summary>
    event Action? Changed;

    /// <summary>Reads the settings once (later calls reuse them) and applies the environment override.</summary>
    Task<UpdateChannel> ResolveAsync(CancellationToken ct = default);

    /// <summary>
    /// Saves the channel, then puts it in effect. Throws <see cref="InvalidOperationException"/> while the
    /// environment variable pins the channel, and whatever the store throws when the save fails; in both
    /// cases the channel in effect is unchanged.
    /// </summary>
    Task SwitchAsync(UpdateChannel channel, CancellationToken ct = default);
}

/// <inheritdoc />
public sealed class UpdateChannelService(IStudioSettingsStore store, Func<string?> readEnvironment) : IUpdateChannelService
{
    /// <summary>
    /// The installer's variable, on purpose: for a tester it already means "this machine follows
    /// Preview", and one variable is one thing to remember.
    /// </summary>
    public const string EnvironmentVariable = "DIFFUSIONNEXUS_CATALOG_CHANNEL";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _resolved;
    private UpdateChannel _saved = UpdateChannel.Stable;
    private UpdateChannel? _pinned;

    public UpdateChannel Channel => _pinned ?? _saved;

    public ChannelSource Source => _pinned is null ? ChannelSource.Settings : ChannelSource.Environment;

    public bool SettingsWereReset { get; private set; }

    public string? IgnoredEnvironmentValue { get; private set; }

    public event Action? Changed;

    public async Task<UpdateChannel> ResolveAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureResolvedAsync(ct).ConfigureAwait(false);
            return Channel;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SwitchAsync(UpdateChannel channel, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureResolvedAsync(ct).ConfigureAwait(false);
            if (_pinned is not null)
            {
                throw new InvalidOperationException($"The update channel is set by {EnvironmentVariable} for this run.");
            }

            await store.UpdateAsync(s => s with { Channel = channel }, ct).ConfigureAwait(false);
            _saved = channel;
            SettingsWereReset = false;
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke();
    }

    private async Task EnsureResolvedAsync(CancellationToken ct)
    {
        if (_resolved) return;

        var load = await store.LoadAsync(ct).ConfigureAwait(false);
        _saved = load.Settings.Channel;
        SettingsWereReset = load.WasReset;

        var raw = readEnvironment()?.Trim();
        if (!string.IsNullOrEmpty(raw))
        {
            if (Enum.TryParse<UpdateChannel>(raw, ignoreCase: true, out var pinned) && Enum.IsDefined(pinned))
            {
                _pinned = pinned;
            }
            else
            {
                IgnoredEnvironmentValue = raw;
            }
        }

        _resolved = true;
    }
}
