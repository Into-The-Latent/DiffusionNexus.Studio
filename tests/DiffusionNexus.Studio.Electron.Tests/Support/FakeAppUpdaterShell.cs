using DiffusionNexus.Studio.Electron.Updates;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>Records what the app update check told Electron's updater, in order.</summary>
internal sealed class FakeAppUpdaterShell : IAppUpdaterShell
{
    public List<string> Calls { get; } = [];
    public bool IsAvailable { get; set; } = true;
    public Exception? CheckFailure { get; set; }
    public string? UpdateConfigPath { get; set; }

    public void SetAllowPrerelease(bool allow) => Calls.Add($"allowPrerelease={allow}");

    /// <summary>When set, turning install-on-quit off throws this.</summary>
    public Exception? AutoInstallFailure { get; set; }

    public void SetAutoInstallOnAppQuit(bool install)
    {
        if (AutoInstallFailure is not null) throw AutoInstallFailure;
        Calls.Add($"autoInstallOnAppQuit={install}");
    }

    public Exception? ConfigPathFailure { get; set; }

    public Task SetUpdateConfigPathAsync(string path)
    {
        Calls.Add($"configPath={path}");
        return ConfigPathFailure is null ? Task.CompletedTask : Task.FromException(ConfigPathFailure);
    }

    /// <summary>When set, the check parks here until the test completes it.</summary>
    public TaskCompletionSource? CheckGate { get; set; }

    public async Task CheckForUpdatesAsync()
    {
        Calls.Add("check");
        if (CheckGate is not null) await CheckGate.Task;
        if (CheckFailure is not null) throw CheckFailure;
    }
}
