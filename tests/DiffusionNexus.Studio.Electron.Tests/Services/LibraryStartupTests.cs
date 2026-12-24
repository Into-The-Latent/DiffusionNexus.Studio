using DiffusionNexus.Studio.Data.Store;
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

    // Review of the owner's decisions, point 4: an opening whose start blocks its caller (the folder, EF's model) must not
    // block Program.cs. An async fake never blocks, so this one does, synchronously, before it returns its task.
    [Fact]
    public async Task StartOpening_ReturnsAtOnce_WhileTheOpeningsStartBlocks()
    {
        using var release = new ManualResetEventSlim();
        var database = new BlockingStudioDatabase(release);

        var opening = LibraryStartup.StartOpening(database);

        opening.IsCompleted.Should().BeFalse("StartOpening returned while the opening's start still blocks");
        await database.Entered.Task.WaitAsync(HangGuard);
        opening.IsCompleted.Should().BeFalse();

        release.Set();
        await opening.WaitAsync(HangGuard);
    }

    /// <summary>An opening whose start blocks its caller until the test releases it (with a timeout as a hang guard).</summary>
    private sealed class BlockingStudioDatabase(ManualResetEventSlim release) : IStudioDatabase
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DatabaseStatus Status => DatabaseStatus.NotInitialized;

        public string? Error => null;

        public event Action? Changed { add { } remove { } }

        public Task InitializeAsync(CancellationToken ct = default)
        {
            Entered.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(10));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task AFailingOpening_DoesNotThrowOutOfIt()
    {
        var database = new FakeStudioDatabase { InitializeError = new InvalidOperationException("Fixture: the opening broke.") };

        var log = new DiffusionNexus.Studio.Tests.Support.TestLog();
        Task opening = Task.CompletedTask;
        var start = () => { opening = LibraryStartup.StartOpening(database, log.CreateLogger("DiffusionNexus.Studio.LibraryStartup")); };

        start.Should().NotThrow();
        await opening.WaitAsync(HangGuard);
        opening.IsCompletedSuccessfully.Should().BeTrue("nothing waits for this task, so it must never fault");
        log.Line("The opening of the library ended unexpectedly.").Detail.Should().Contain("Fixture: the opening broke.");
        database.InitializeCalls.Should().Be(1);
    }
}
