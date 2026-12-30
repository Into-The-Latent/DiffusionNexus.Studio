using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Installs;

/// <summary>Whether the runs' folders are still there (#25), when a drive does not answer.</summary>
public class RunFoldersTests
{
    private readonly TestLog _log = new();

    /// <summary>Two drives: Q: answers when the test says so, R: at once.</summary>
    private sealed class TwoDrives : IFolderReachability
    {
        public TaskCompletionSource Q { get; set; } = new();

        public List<string> Asked { get; } = [];

        public Exception? Error { get; set; }

        public async Task<IReadOnlySet<string>> FindUnreachableAsync(IReadOnlyList<string> paths)
        {
            lock (Asked) Asked.Add(string.Join('|', paths));
            if (Error is not null) throw Error;
            if (paths[0].StartsWith("Q:", StringComparison.Ordinal)) await Q.Task;
            return paths.Where(p => !p.EndsWith("there", StringComparison.Ordinal)).ToHashSet();
        }

        public Task<IReadOnlySet<string>> FindGoneAsync(IReadOnlyList<string> paths) =>
            Task.FromResult<IReadOnlySet<string>>(paths.Where(p => p.EndsWith("gone", StringComparison.Ordinal)).ToHashSet());
    }

    [Fact]
    public async Task ADriveThatDoesNotAnswer_HoldsUpOnlyItsOwnFolders()
    {
        var drives = new TwoDrives();
        var folders = new RunFolders(drives, _log.For<RunFolders>());
        var answers = 0;

        var all = folders.AskAsync([@"Q:\there", @"R:\there", @"R:\gone", @"R:\else"], () => Interlocked.Increment(ref answers));
        await Wait.Until(() => Volatile.Read(ref answers) == 1, "R: to answer");

        (folders[@"R:\there"], folders[@"R:\gone"], folders[@"R:\else"]).Should().Be((RunFolder.There, RunFolder.Gone, RunFolder.Away));
        folders[@"Q:\there"].Should().Be(RunFolder.Unknown);
        all.IsCompleted.Should().BeFalse();

        drives.Q.SetResult();
        await all.WaitAsync(PatientWaits.Guard);
        folders[@"q:\THERE"].Should().Be(RunFolder.There);
        answers.Should().Be(2);
    }

    // The SDK keeps a run without a folder as an empty text. "Cannot be reached right now" would send the user looking for a drive.
    [Theory]
    [InlineData("")]
    [InlineData("ComfyUI")]
    [InlineData("C:")]
    [InlineData(@"\Windows")]
    public async Task WhatIsNoFullPath_IsNoFolder_AndIsNotAsked(string folder)
    {
        var drives = new TwoDrives();
        var folders = new RunFolders(drives, _log.For<RunFolders>());

        await folders.AskAsync([folder]).WaitAsync(PatientWaits.Guard);

        folders[folder].Should().Be(RunFolder.Gone);
        drives.Asked.Should().BeEmpty();
    }

    // Every return to the window asks: with a drive that is off, each would take one more thread for many seconds.
    [Fact]
    public async Task AFolderThatIsBeingAsked_IsNotAskedAgain()
    {
        var drives = new TwoDrives();
        var folders = new RunFolders(drives, _log.For<RunFolders>());
        var first = folders.AskAsync([@"Q:\there"]);
        var second = folders.AskAsync([@"Q:\there"]);

        drives.Q.SetResult();
        await Task.WhenAll(first, second).WaitAsync(PatientWaits.Guard);
        drives.Asked.Should().ContainSingle();

        await folders.AskAsync([@"Q:\there"]).WaitAsync(PatientWaits.Guard);
        drives.Asked.Should().HaveCount(2, "the first question is over");
    }

    [Fact]
    public async Task AnAnswerThatFails_LeavesWhatWasKnown_AndIsAskedAgain()
    {
        var drives = new TwoDrives();
        var folders = new RunFolders(drives, _log.For<RunFolders>());
        await folders.AskAsync([@"R:\there"]);

        drives.Error = new InvalidOperationException("the look failed");
        await folders.AskAsync([@"R:\there"]).WaitAsync(PatientWaits.Guard);
        folders[@"R:\there"].Should().Be(RunFolder.There);
        _log.Line("Whether the folders of the install history are there could not be asked.").Detail.Should().Contain(@"R:\there").And.Contain("the look failed");

        drives.Error = null;
        await folders.AskAsync([@"R:\there"]).WaitAsync(PatientWaits.Guard);
        drives.Asked.Should().HaveCount(3);
    }
}
