using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Studio.Core.Logging;
using LogLevel = DiffusionNexus.Installer.SDK.Models.Enums.LogLevel;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>
/// Tells the open pages that a run of Studio's own began or ended (#131). Of the installer's runs nobody tells: those are read when the user comes back to the
/// window.
/// </summary>
public sealed class OwnInstallRuns
{
    /// <summary>On any thread.</summary>
    public event Action? Changed;

    internal void RaiseChanged() => Changed?.Invoke();
}

/// <summary>The history both apps share, and the word to Studio's own pages when Studio writes into it.</summary>
internal sealed class ToldInstallHistory(IInstallHistory history, OwnInstallRuns own, ILogger<ToldInstallHistory> log) : IInstallHistory
{
    public IInstallRun Begin(InstallRunStart start)
    {
        var run = new Run(history.Begin(start), this);
        Tell();
        return run;
    }

    public Task<IReadOnlyList<InstallRunEntry>> ListAsync(CancellationToken cancellationToken = default) => history.ListAsync(cancellationToken);

    public Task<InstallRunEntry?> GetAsync(string id, CancellationToken cancellationToken = default) => history.GetAsync(id, cancellationToken);

    public Task<string?> ReadLogAsync(string id, CancellationToken cancellationToken = default) => history.ReadLogAsync(id, cancellationToken);

    public string? LogPath(string id) => history.LogPath(id);

    // The history promises never to throw, and a page that is just being closed must not end an installation.
    private void Tell()
    {
        try
        {
            own.RaiseChanged();
        }
        catch (Exception ex)
        {
            log.Warning("A page could not be told about an installation.", exception: ex);
        }
    }

    private sealed class Run(IInstallRun run, ToldInstallHistory history) : IInstallRun
    {
        public string? Id => run.Id;

        public void AppendLog(DateTimeOffset timestamp, LogLevel level, string message) => run.AppendLog(timestamp, level, message);

        public void Complete(InstallRunEnd end)
        {
            run.Complete(end);
            history.Tell();
        }
    }
}
