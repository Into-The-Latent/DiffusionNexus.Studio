using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>A channel service the test sets directly. Counts resolutions and records switches.</summary>
internal sealed class FakeUpdateChannelService : IUpdateChannelService
{
    public UpdateChannel Channel { get; set; } = UpdateChannel.Stable;
    public ChannelSource Source { get; set; } = ChannelSource.Settings;
    public bool SettingsWereReset { get; set; }
    public string? IgnoredEnvironmentValue { get; set; }

    public int ChannelResolutions { get; private set; }
    public List<UpdateChannel> Switches { get; } = [];

    /// <summary>When set, a switch throws this instead of saving.</summary>
    public Exception? SwitchFailure { get; set; }

    public event Action? Changed;

    public Task<UpdateChannel> ResolveAsync(CancellationToken ct = default)
    {
        ChannelResolutions++;
        return Task.FromResult(Channel);
    }

    public Task SwitchAsync(UpdateChannel channel, CancellationToken ct = default)
    {
        Switches.Add(channel);
        if (SwitchFailure is not null) return Task.FromException(SwitchFailure);
        Channel = channel;
        SettingsWereReset = false;
        Changed?.Invoke();
        return Task.CompletedTask;
    }
}
