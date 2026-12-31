using Bunit;
using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Studio.Electron.Components.Pages.InstallerManager;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Components.Settings;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Electron.Tests.Components.InstallerManager;

/// <summary>The install history's pages (#25) over the runs a test makes up, and a clock the test moves.</summary>
public abstract class InstallerManagerContext : BunitContext
{
    internal const string Installer = "Easy Workload Installer";
    internal const string Studio = "DiffusionNexus Studio";

    internal FakeInstallHistory History { get; } = new();

    internal SettingsSectionContext.HeldReachability Reach { get; } = new();

    internal FakeDesktopShell Desktop { get; } = new();

    internal FakeClipboard Clipboard { get; } = new();

    internal WindowFocus Focus { get; } = new();

    internal OwnInstallRuns Own { get; } = new();

    internal TestLog Log { get; } = new();

    internal ManualClock Clock { get; } = new(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));

    protected InstallerManagerContext()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IInstallHistory>(History);
        Services.AddSingleton<IFolderReachability>(Reach);
        Services.AddSingleton<IDesktopShell>(Desktop);
        Services.AddSingleton<IClipboard>(Clipboard);
        Services.AddSingleton(Focus);
        Services.AddSingleton(Own);
        Services.AddSingleton<TimeProvider>(Clock);
        Services.AddSingleton<ILogger<RunHistoryPage>>(Log.For<RunHistoryPage>());
        Services.AddSingleton<ILogger<InstallRunPage>>(Log.For<InstallRunPage>());
        Services.AddSingleton<ILogger<RunLogButtons>>(Log.For<RunLogButtons>());
        AddMore();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    /// <summary>For the services of a derived context: after the renderer's info is set, none can be added. It runs before that context's own constructor.</summary>
    protected virtual void AddMore()
    {
    }

    /// <summary>A run that ended an hour before the clock's noon after eleven minutes, unless the test says something else.</summary>
    internal InstallRunEntry Run(
        string id, InstallRunStatus status = InstallRunStatus.Completed, string app = Installer, string? folder = null, bool hasLog = true, string? message = null,
        IReadOnlyList<InstallReportEntry>? report = null)
    {
        var start = Clock.GetUtcNow().AddHours(-1);
        var hasEnd = status is not (InstallRunStatus.Running or InstallRunStatus.DidNotFinish);
        var record = new InstallRunRecord
        {
            Id = id,
            App = new InstallRunApp(app, "9.8.7"),
            Kind = InstallRunKind.Install,
            WorkloadName = $"Workload {id}",
            TargetFolder = folder ?? Path.GetTempPath(),
            StartedAt = start,
            EndedAt = hasEnd ? start.AddMinutes(11) : null,
            Message = hasEnd ? message ?? $"Message of {id}" : null,
            Report = report ?? [],
        };
        return new InstallRunEntry(record, status, hasLog);
    }

    /// <summary>A history whose runs are what the test says.</summary>
    internal sealed class FakeInstallHistory : IInstallHistory
    {
        public List<InstallRunEntry> Runs { get; } = [];

        public Dictionary<string, string> Logs { get; } = [];

        /// <summary>Holds each list until it is completed; the list is the one of the moment it was asked for.</summary>
        public Queue<TaskCompletionSource> Gates { get; } = [];

        public int Lists;

        /// <summary>Holds the next look at a run with this id; its answer is the run of the moment it was asked for.</summary>
        public Dictionary<string, TaskCompletionSource> HeldRuns { get; } = [];

        public int Gets;

        /// <summary>When set, it answers instead.</summary>
        public IInstallHistory? Real { get; set; }

        public IInstallRun Begin(InstallRunStart start) => throw new NotSupportedException("A page only reads.");

        public async Task<IReadOnlyList<InstallRunEntry>> ListAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Lists);
            if (Real is not null) return await Real.ListAsync(cancellationToken);

            List<InstallRunEntry> now = [.. Runs];
            if (Gates.TryDequeue(out var gate)) await gate.Task;
            return now;
        }

        public Task<InstallRunEntry?> GetAsync(string id, CancellationToken cancellationToken = default) =>
            Real?.GetAsync(id, cancellationToken) ?? OneAsync(id);

        private async Task<InstallRunEntry?> OneAsync(string id)
        {
            Interlocked.Increment(ref Gets);
            var now = Runs.FirstOrDefault(r => r.Record.Id == id);
            if (HeldRuns.Remove(id, out var held)) await held.Task;
            return now;
        }

        public Task<string?> ReadLogAsync(string id, CancellationToken cancellationToken = default) =>
            Real?.ReadLogAsync(id, cancellationToken) ?? Task.FromResult(Logs.GetValueOrDefault(id));

        public string? LogPath(string id) => Logs.ContainsKey(id) ? $@"C:\history\{id}.log.txt" : null;
    }
}
