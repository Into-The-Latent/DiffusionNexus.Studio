using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Electron.Services.Library;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// A run's end is a new end-state instance of the import's state, whatever was seen before it: a page that never saw the
/// run going (a short run, or events handled late) still learns of its end, once.
/// </summary>
public class ImportRunWatcherTests
{
    private readonly FakeLegacyImportService _import = new();

    private static ImportProgress Running(int done = 1) => new(ImportPhase.ImportingLoras, done, 10, null);

    private static ImportProgress Ended(ImportPhase phase = ImportPhase.Completed, string? message = null) => new(phase, 10, 10, message);

    [Fact]
    public void AnEnd_SeenAfterARunningState_IsReportedOnce()
    {
        var watcher = new ImportRunWatcher(_import);
        _import.Current = Running();
        watcher.TakeEnded().Should().BeNull();
        watcher.IsRunning.Should().BeTrue();

        var end = Ended();
        _import.Current = end;

        watcher.IsRunning.Should().BeFalse();
        watcher.TakeEnded().Should().BeSameAs(end);
        watcher.TakeEnded().Should().BeNull();
    }

    [Theory]
    [InlineData(ImportPhase.Completed)]
    [InlineData(ImportPhase.Failed)]
    [InlineData(ImportPhase.Cancelled)]
    public void AnEnd_WithNoRunningStateSeenBefore_IsReportedOnce(ImportPhase phase)
    {
        var watcher = new ImportRunWatcher(_import);

        var end = Ended(phase, phase == ImportPhase.Failed ? "disk full" : null);
        _import.Current = end;

        watcher.TakeEnded().Should().BeSameAs(end);
        watcher.TakeEnded().Should().BeNull();
    }

    [Fact]
    public void TheSameEndInstance_IsReportedOnlyOnce_ButAnEqualNewOne_IsANewEnd()
    {
        var watcher = new ImportRunWatcher(_import);
        var end = Ended();
        _import.Current = end;
        watcher.TakeEnded().Should().BeSameAs(end);

        // The same instance again (another event for the same state).
        _import.Current = end;
        watcher.TakeEnded().Should().BeNull();

        // A record with the same values is another run's end: the service makes a new instance for every end.
        var again = Ended();
        _import.Current = again;
        watcher.TakeEnded().Should().BeSameAs(again);
    }

    [Theory]
    [InlineData(ImportPhase.Completed)]
    [InlineData(ImportPhase.Failed)]
    [InlineData(ImportPhase.Cancelled)]
    public void TheEndPresentAtConstruction_IsNotReported(ImportPhase phase)
    {
        _import.Current = Ended(phase);

        var watcher = new ImportRunWatcher(_import);

        watcher.TakeEnded().Should().BeNull();
        watcher.IsRunning.Should().BeFalse();
    }

    [Fact]
    public void TwoRunsInARow_AreReportedTwice()
    {
        var watcher = new ImportRunWatcher(_import);

        _import.Current = Running();
        var first = Ended();
        _import.Current = first;
        watcher.TakeEnded().Should().BeSameAs(first);

        _import.Current = Running(2);
        watcher.TakeEnded().Should().BeNull();
        var second = Ended(ImportPhase.Failed, "disk full");
        _import.Current = second;
        watcher.TakeEnded().Should().BeSameAs(second);
        watcher.TakeEnded().Should().BeNull();
    }

    [Theory]
    [InlineData(ImportPhase.Idle, false)]
    [InlineData(ImportPhase.CopyingDatabase, true)]
    [InlineData(ImportPhase.ImportingLoras, true)]
    [InlineData(ImportPhase.ImportingSettings, true)]
    [InlineData(ImportPhase.ImportingGalleryRatings, true)]
    [InlineData(ImportPhase.Completed, false)]
    [InlineData(ImportPhase.Failed, false)]
    [InlineData(ImportPhase.Cancelled, false)]
    public void IsRunning_FollowsThePhase(ImportPhase phase, bool running)
    {
        var watcher = new ImportRunWatcher(_import);
        _import.Current = new ImportProgress(phase, 0, 0, null);

        watcher.IsRunning.Should().Be(running);
        ImportRunWatcher.IsRunningPhase(phase).Should().Be(running);
    }

    [Fact]
    public void Idle_IsNeverAnEnd()
    {
        var watcher = new ImportRunWatcher(_import);
        _import.Current = new ImportProgress(ImportPhase.Idle, 0, 0, null);

        watcher.TakeEnded().Should().BeNull();
    }
}
