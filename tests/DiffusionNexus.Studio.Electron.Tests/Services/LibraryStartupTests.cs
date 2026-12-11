using DiffusionNexus.Studio.Electron.Services.Library;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// Owner's decision of 2026-12-11: Program.cs starts opening the library and goes on to <c>app.Run()</c> at once, so the
/// window never waits for it. The opening is held by a gate the test completes; the timeouts only keep a broken test from
/// hanging.
/// </summary>
public class LibraryStartupTests
{
    private static readonly TimeSpan HangGuard = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task StartOpening_ReturnsAtOnce_WhileTheOpeningIsHeld()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var database = new FakeStudioDatabase { InitializeGate = gate.Task };

        var opening = LibraryStartup.StartOpening(database);

        await database.InitializeCalled.Task.WaitAsync(HangGuard);
        opening.IsCompleted.Should().BeFalse("the opening is still held");
        database.InitializeCalls.Should().Be(1);

        gate.SetResult();
        await opening.WaitAsync(HangGuard);
        database.InitializeCalls.Should().Be(1);
    }

    [Fact]
    public async Task AFailingOpening_DoesNotThrowOutOfIt()
    {
        var database = new FakeStudioDatabase { InitializeError = new InvalidOperationException("Fixture: the opening broke.") };

        Task opening = Task.CompletedTask;
        var start = () => { opening = LibraryStartup.StartOpening(database); };

        start.Should().NotThrow();
        await opening.WaitAsync(HangGuard);
        opening.IsCompletedSuccessfully.Should().BeTrue("nothing waits for this task, so it must never fault");
        database.InitializeCalls.Should().Be(1);
    }
}
