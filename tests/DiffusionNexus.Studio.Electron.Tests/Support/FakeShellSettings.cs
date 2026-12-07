using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>In-memory shell settings: the test presets the value and counts loads and saves.</summary>
internal sealed class FakeShellSettings : IShellSettings
{
    public bool SidebarCollapsed { get; set; }

    public int Loads { get; private set; }

    public int Saves { get; private set; }

    public event Action? Changed;

    public Task LoadAsync(CancellationToken ct = default)
    {
        Loads++;
        return Task.CompletedTask;
    }

    public Task SetSidebarCollapsedAsync(bool collapsed, CancellationToken ct = default)
    {
        SidebarCollapsed = collapsed;
        Saves++;
        Changed?.Invoke();
        return Task.CompletedTask;
    }
}
