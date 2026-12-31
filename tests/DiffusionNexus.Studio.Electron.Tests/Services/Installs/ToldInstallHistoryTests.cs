using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;
using LogLevel = DiffusionNexus.Installer.SDK.Models.Enums.LogLevel;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Installs;

/// <summary>Studio's own runs (#131): recorded by the SDK's history, and the pages hear of them.</summary>
public sealed class ToldInstallHistoryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"dn-history-{Guid.NewGuid():N}");
    private readonly OwnInstallRuns _own = new();
    private readonly TestLog _log = new();
    private readonly ToldInstallHistory _history;

    public ToldInstallHistoryTests() =>
        _history = new ToldInstallHistory(new FileInstallHistory(new InstallHistoryOptions { Folder = _folder }), _own, _log.For<ToldInstallHistory>());

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task WhoeverIsTold_FindsTheRunAsItIsNow()
    {
        List<Task<IReadOnlyList<InstallRunEntry>>> seen = [];
        _own.Changed += () => seen.Add(_history.ListAsync());

        var run = Begin();

        // The SDK gives up replacing the record when somebody reads it for longer than half a second, and on a busy PC this read did.
        await Task.WhenAll(seen);
        run.AppendLog(DateTimeOffset.Now, LogLevel.Info, "a line");
        run.Complete(End);

        var statuses = (await Task.WhenAll(seen)).Select(list => list.Single().Status);
        statuses.Should().Equal(InstallRunStatus.Running, InstallRunStatus.Completed);
        (await _history.ReadLogAsync(run.Id!)).Should().Contain("a line");
        (await _history.GetAsync(run.Id!))!.Record.Headline.Should().Be("Installation complete");
        _history.LogPath(run.Id!).Should().StartWith(_folder);
    }

    [Fact]
    public async Task APageThatFails_DoesNotDisturbTheInstallation()
    {
        _own.Changed += () => throw new ObjectDisposedException("page");

        Begin().Complete(End);

        (await _history.ListAsync()).Single().Status.Should().Be(InstallRunStatus.Completed);
        _log.Messages.Should().Equal("A page could not be told about an installation.", "A page could not be told about an installation.");
    }

    private IInstallRun Begin() => _history.Begin(new InstallRunStart
    {
        App = new InstallRunApp("DiffusionNexus Studio", "9.8.7"), Kind = InstallRunKind.Install, WorkloadName = "Engine", TargetFolder = _folder, StartedAt = DateTimeOffset.Now,
    });

    private static InstallRunEnd End => new()
    {
        Outcome = InstallRunOutcome.Completed, Headline = "Installation complete", Message = "m", OutcomeText = "o", EndedAt = DateTimeOffset.Now,
    };
}
