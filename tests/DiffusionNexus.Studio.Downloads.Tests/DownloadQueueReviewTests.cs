using System.Diagnostics;
using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>Review round 1 of #43: removing, arriving, resuming, names and space, each pinned.</summary>
public sealed partial class DownloadQueueTests
{
    /// <summary>
    /// The queue's invariant after a scenario has settled: one open fetch per running job, and no fetch open for a job that is
    /// not in the list (a transfer nobody can see or stop).
    /// </summary>
    private static async Task NothingRunsUnseenAsync(DownloadQueue queue, FakeTransport transport)
    {
        await Wait.Until(() =>
        {
            var jobs = queue.Current.Jobs;
            var open = transport.Open;
            return open.Count == jobs.Count(j => j.State == DownloadState.Running)
                && open.All(f => jobs.Any(j => j.State == DownloadState.Running && string.Equals(j.FinalPath, f.Request.DestinationPath, StringComparison.OrdinalIgnoreCase)));
        }, "the open fetches to match the running jobs");
    }

    /// <summary>The list's text; empty while a save moves the new file into place.</summary>
    private string ListText()
    {
        try { return File.ReadAllText(ListFile); }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Limit 1: a runs, b has run once (it has a part) and waits behind a.</summary>
    private async Task<(DownloadQueue Queue, DownloadJob A, DownloadJob B, string BPath)> BWaitsBehindAAsync()
    {
        _limit = 2;
        var queue = await StartedQueue();
        var jobs = await queue.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors")]);
        await _transport.FetchNumberAsync(2);
        queue.Pause(jobs[1].Id);
        await StateIs(queue, "b", DownloadState.Paused);
        var bPath = Job(queue, "b").FinalPath!;
        _limit = 1;
        queue.Resume(jobs[1].Id);
        await StateIs(queue, "b", DownloadState.Queued);
        await Task.Delay(50);
        _transport.Fetches.Count.Should().Be(2, "b waits behind a");
        return (queue, jobs[0], jobs[1], bPath);
    }

    // ---------- Fix 1: a job being removed is never started ----------

    [Fact]
    public async Task RemoveAQueuedJob_WhileASlotFrees_NeverStartsIt()
    {
        var (queue, _, b, bPath) = await BWaitsBehindAAsync();
        _transport.DeleteFailures = 3;

        var removal = queue.RemoveAsync(b.Id);
        _transport.Fetches.Single(f => f.Request.DestinationPath.EndsWith("a.safetensors")).Complete();
        await removal;

        queue.Current.Jobs.Should().NotContain(j => j.Request.Key == "b");
        _transport.Fetches.Count(f => f.Request.DestinationPath == bPath).Should().Be(1, "b never ran again");
        await StateIs(queue, "a", DownloadState.Done);
        await NothingRunsUnseenAsync(queue, _transport);
        _handler.Arrived.Should().ContainSingle("only a arrived").Which.Job.Request.Key.Should().Be("a");
    }

    [Fact]
    public async Task RemoveAQueuedJob_WhileASlotFrees_AndThePartCannotBeDeleted_StaysFailed_WithNothingRunning()
    {
        var (queue, _, b, bPath) = await BWaitsBehindAAsync();
        _transport.DeleteFailures = int.MaxValue;

        var removal = queue.RemoveAsync(b.Id);
        _transport.Fetches.Single(f => f.Request.DestinationPath.EndsWith("a.safetensors")).Complete();
        await removal;

        Job(queue, "b").State.Should().Be(DownloadState.Failed);
        _transport.Fetches.Count(f => f.Request.DestinationPath == bPath).Should().Be(1);
        await NothingRunsUnseenAsync(queue, _transport);
    }

    [Fact]
    public async Task Resume_DuringARemoval_DoesNothing()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        await _transport.FetchNumberAsync(1);
        queue.Pause(job.Id);
        await StateIs(queue, "civitai:file:1", DownloadState.Paused);
        _transport.DeleteFailures = 3;

        var removal = queue.RemoveAsync(job.Id);
        queue.Resume(job.Id);
        await removal;

        queue.Current.Jobs.Should().BeEmpty();
        _transport.Fetches.Should().ContainSingle();
        await NothingRunsUnseenAsync(queue, _transport);
    }

    [Fact]
    public async Task ResumeAll_DuringARemoval_LeavesItAlone()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        await _transport.FetchNumberAsync(1);
        queue.PauseAll();
        await StateIs(queue, "civitai:file:1", DownloadState.Paused);
        _transport.DeleteFailures = 3;

        var removal = queue.RemoveAsync(job.Id);
        queue.ResumeAll();
        await removal;

        queue.Current.Jobs.Should().BeEmpty();
        _transport.Fetches.Should().ContainSingle();
        await NothingRunsUnseenAsync(queue, _transport);
    }

    [Fact]
    public async Task AddingTheSameKey_DuringARemoval_IsANewJob()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        await _transport.FetchNumberAsync(1);
        queue.Pause(job.Id);
        await StateIs(queue, "civitai:file:1", DownloadState.Paused);
        _transport.DeleteFailures = 3;

        var removal = queue.RemoveAsync(job.Id);
        var again = (await queue.AddAsync([Request()])).Single();
        await removal;

        again.Id.Should().NotBe(job.Id);
        queue.Current.Jobs.Should().ContainSingle().Which.Id.Should().Be(again.Id);
        await NothingRunsUnseenAsync(queue, _transport);
    }

    // ---------- Fix 2: what arrived is never downloaded again ----------

    private async Task<string> ClosedWhileTheHandlerRunsAsync(string? sha)
    {
        _handler.Gate = new TaskCompletionSource().Task; // never ends: Studio is closed meanwhile
        var before = await StartedQueue();
        await before.AddAsync([Request(sha256: sha)]);
        var fetch = await _transport.FetchNumberAsync(1);
        fetch.Complete("the bytes");
        await Wait.Until(() => _handler.Arrived.Count == 1, "the handler to be called");
        _handler.Gate = null;
        return fetch.Request.DestinationPath;
    }

    [Fact]
    public async Task ClosedWhileTheHandlerRuns_NoHash_TheNextStartDoesNotDownloadAgain()
    {
        var path = await ClosedWhileTheHandlerRunsAsync(sha: null);

        var transport = new FakeTransport();
        var after = await StartedQueue(transport);

        await StateIs(after, "civitai:file:1", DownloadState.Done);
        transport.Fetches.Should().BeEmpty();
        Job(after, "civitai:file:1").FinalPath.Should().Be(path);
        Directory.GetFiles(Loras).Select(Path.GetFileName).Should().Equal("toy.safetensors");
    }

    [Fact]
    public async Task ClosedWhileTheHandlerRuns_RunsTheHandlerOnce_AndIsDone()
    {
        var path = await ClosedWhileTheHandlerRunsAsync(sha: Wait.Sha256("the bytes"));

        var transport = new FakeTransport();
        var after = await StartedQueue(transport);

        await StateIs(after, "civitai:file:1", DownloadState.Done);
        await Task.Delay(100);
        _handler.Arrived.Count.Should().Be(2, "once in the closed session, once at the next start");
        _handler.Arrived.Last().FinalPath.Should().Be(path);
        transport.Fetches.Should().BeEmpty();
    }

    [Fact]
    public async Task ArrivedButTheFileIsGone_SaysSo()
    {
        var path = await ClosedWhileTheHandlerRunsAsync(sha: null);
        File.Delete(path);

        var transport = new FakeTransport();
        var after = await StartedQueue(transport);

        await StateIs(after, "civitai:file:1", DownloadState.Failed);
        Job(after, "civitai:file:1").Message.Should().Be($"The file was there and is gone: {path}");
        transport.Fetches.Should().BeEmpty();
    }

    // ---------- Fix 4 and 5: pause and go on at once ----------

    [Fact]
    public async Task PauseAll_ThenResumeAll_AtOnce_EverythingGoesOn()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors")]);
        await _transport.FetchNumberAsync(2);

        for (var round = 1; round <= 50; round++)
        {
            queue.PauseAll();
            queue.ResumeAll();
            await _transport.FetchNumberAsync(2 + 2 * round);
            await Wait.Until(() => queue.Current.Jobs.All(j => j.State == DownloadState.Running), $"both running again, round {round}");
        }

        await NothingRunsUnseenAsync(queue, _transport);
    }

    [Fact]
    public async Task Pause_ThenResume_AtOnce_GoesOn()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        await _transport.FetchNumberAsync(1);

        queue.Pause(job.Id);
        queue.Resume(job.Id);

        await _transport.FetchNumberAsync(2);
        await StateIs(queue, "civitai:file:1", DownloadState.Running);
        await NothingRunsUnseenAsync(queue, _transport);
    }

    [Fact]
    public async Task AResumeRightAsAPauseEnds_StillLetsTheNextPauseStopIt()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        await _transport.FetchNumberAsync(1);
        var resumed = 0;
        queue.Changed += () =>
        {
            if (queue.Current.Jobs.Single().State == DownloadState.Paused && Interlocked.Exchange(ref resumed, 1) == 0)
                queue.Resume(job.Id);
        };

        queue.Pause(job.Id);
        var second = await _transport.FetchNumberAsync(2);
        await StateIs(queue, "civitai:file:1", DownloadState.Running);
        await Task.Delay(50);
        queue.Pause(job.Id);

        await Wait.Until(() => second.Token.IsCancellationRequested, "the second run to be stopped");
        await StateIs(queue, "civitai:file:1", DownloadState.Paused);
    }

    // ---------- Fix 6: every path stays in the folder ----------

    [Theory]
    [InlineData(@"1\..\..\evil")]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData("..")]
    [InlineData("CON")]
    [InlineData("  ")]
    [InlineData(".")]
    public async Task AHostileSuffix_NeverLeavesTheFolder(string suffix)
    {
        File.WriteAllText(Path.Combine(Loras, "V1.safetensors"), "someone else's");
        var queue = await StartedQueue();

        await queue.AddAsync([Request(fileName: "V1.safetensors", suffix: suffix)]);

        var fetch = await _transport.FetchNumberAsync(1);
        Path.GetDirectoryName(fetch.Request.DestinationPath).Should().Be(Loras);
        Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Should().NotContain(f => f.Contains("evil"));
    }

    [Fact]
    public async Task TheChosenName_IsAlwaysCheckedToLieInTheFolder()
    {
        // A list file changed by hand: a paused job whose stored name lies outside its folder.
        var before = await StartedQueue();
        var job = (await before.AddAsync([Request()])).Single();
        await _transport.FetchNumberAsync(1);
        before.Pause(job.Id);
        await StateIs(before, "civitai:file:1", DownloadState.Paused);
        before.Dispose();
        var list = JsonNode.Parse(File.ReadAllText(ListFile))!;
        list["jobs"]![0]!["job"]!["finalPath"] = Path.Combine(_root, "elsewhere.safetensors");
        File.WriteAllText(ListFile, list.ToJsonString());

        var transport = new FakeTransport();
        var after = await StartedQueue(transport);
        after.Resume(job.Id);

        await StateIs(after, "civitai:file:1", DownloadState.Failed);
        Job(after, "civitai:file:1").Failure.Should().Be(DownloadFailureKind.Other);
        transport.Fetches.Should().BeEmpty();
    }

    // ---------- Fix 7 and 8: parts ----------

    [Fact]
    public async Task AForeignPartFile_IsNeverTakenOver()
    {
        File.WriteAllText(Path.Combine(Loras, "V1.safetensors.part"), "someone else's half file");
        var queue = await StartedQueue();

        await queue.AddAsync([Request(fileName: "V1.safetensors", suffix: "42")]);

        (await _transport.FetchNumberAsync(1)).Request.DestinationPath.Should().Be(Path.Combine(Loras, "V1_42.safetensors"));
        File.ReadAllText(Path.Combine(Loras, "V1.safetensors.part")).Should().Be("someone else's half file");
    }

    [Fact]
    public async Task TheJobsOwnPart_IsStillContinued()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request(fileName: "V1.safetensors")])).Single();
        var first = await _transport.FetchNumberAsync(1);
        queue.Pause(job.Id);
        await StateIs(queue, "civitai:file:1", DownloadState.Paused);
        File.WriteAllText(first.Request.DestinationPath + ".part", "my own half file");

        queue.Resume(job.Id);

        (await _transport.FetchNumberAsync(2)).Request.DestinationPath.Should().Be(first.Request.DestinationPath);
    }

    [Fact]
    public async Task ANameTakenMeanwhile_LeavesNoOldPartBehind()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request(fileName: "V1.safetensors", suffix: "42")])).Single();
        var first = await _transport.FetchNumberAsync(1);
        queue.Pause(job.Id);
        await StateIs(queue, "civitai:file:1", DownloadState.Paused);
        File.WriteAllText(first.Request.DestinationPath, "someone put a file here meanwhile");

        queue.Resume(job.Id);

        (await _transport.FetchNumberAsync(2)).Request.DestinationPath.Should().NotBe(first.Request.DestinationPath);
        _transport.Deleted.Should().Contain(first.Request.DestinationPath);
    }

    // ---------- Fix 9: long names ----------

    [Fact]
    public async Task AVeryLongName_IsShortened_ToFitWithItsPart()
    {
        var name = new string('x', 312) + ".safetensors";
        var queue = await StartedQueue();

        await queue.AddAsync([Request(fileName: name, suffix: "3204603")]);

        var destination = (await _transport.FetchNumberAsync(1)).Request.DestinationPath;
        (destination + ".part.json").Length.Should().BeLessThanOrEqualTo(240);
        destination.Should().EndWith(".safetensors");
        Path.GetDirectoryName(destination).Should().Be(Loras);
    }

    [Fact]
    public async Task AFolderTooLongForAnyName_SaysSo()
    {
        var folder = Path.Combine(_root, new string('f', 236 - _root.Length));
        var queue = await StartedQueue();

        await queue.AddAsync([Request(folder: folder)]);

        await StateIs(queue, "civitai:file:1", DownloadState.Failed);
        Job(queue, "civitai:file:1").Message.Should().Be($"The folder's path is too long for this file: {folder}");
        _transport.Fetches.Should().BeEmpty();
    }

    // ---------- Fix 11: Review Focus 3 ----------

    [Fact]
    public async Task TheFolderComesBack_TryAgain_GoesOnFromThePart_AndFinishes()
    {
        var folder = Path.Combine(_root, "removable");
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request(folder: folder)])).Single();
        var first = await _transport.FetchNumberAsync(1);
        _transport.Partials[first.Request.DestinationPath] = 1234;
        Directory.Delete(folder, recursive: true);
        first.Fail(partialKept: true, error: "Could not find a part of the path.");
        await StateIs(queue, "civitai:file:1", DownloadState.Failed);
        Job(queue, "civitai:file:1").Failure.Should().Be(DownloadFailureKind.FolderUnusable);

        Directory.CreateDirectory(folder);
        queue.Resume(job.Id);

        var second = await _transport.FetchNumberAsync(2);
        second.Request.DestinationPath.Should().Be(first.Request.DestinationPath, "it goes on from the kept part");
        second.Complete();
        await StateIs(queue, "civitai:file:1", DownloadState.Done);
        _transport.Deleted.Should().BeEmpty();
    }

    // ---------- Fix 15 and 17: the hand-over ----------

    [Fact]
    public async Task ADoneJob_KeepsNoPayload()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request() with { Payload = "{\"big\":\"payload\"}" }]);
        (await _transport.FetchNumberAsync(1)).Complete();

        await StateIs(queue, "civitai:file:1", DownloadState.Done);
        Job(queue, "civitai:file:1").Request.Payload.Should().BeNull();
        await Wait.Until(() => ListText() is { Length: > 0 } text && !text.Contains("big"), "the list without the payload");
    }

    [Fact]
    public async Task AJobWhoseHandOverIsOpen_KeepsItsPayload_AndCanBeTriedAgainNow()
    {
        _handler.Answer = "The file is saved, but Studio could not add it to the library: it is still opening.";
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request() with { Payload = "{\"big\":\"payload\"}" }])).Single();
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, "civitai:file:1", DownloadState.Done);
        Job(queue, "civitai:file:1").Request.Payload.Should().NotBeNull();
        Job(queue, "civitai:file:1").HandOverOpen.Should().BeTrue();

        _handler.Answer = null;
        await queue.RetryArrivalAsync(job.Id);

        Job(queue, "civitai:file:1").HandOverOpen.Should().BeFalse();
        Job(queue, "civitai:file:1").Message.Should().BeNull();
        Job(queue, "civitai:file:1").Request.Payload.Should().BeNull();
        _handler.Arrived.Should().HaveCount(2);
    }

    [Fact]
    public async Task ClearFinished_LeavesTheJobsWhoseHandOverIsOpen()
    {
        _handler.Answer = "not yet";
        var queue = await StartedQueue();
        await queue.AddAsync([Request()]);
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, "civitai:file:1", DownloadState.Done);

        await queue.ClearFinishedAsync();

        queue.Current.Jobs.Should().ContainSingle();
    }

    [Fact]
    public async Task OpenHandOvers_AreTriedAgain_WhenAsked_InTheSameSession()
    {
        _handler.Answer = "not yet";
        var queue = await StartedQueue();
        await queue.AddAsync([Request()]);
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, "civitai:file:1", DownloadState.Done);

        _handler.Answer = null;
        await queue.RetryOpenArrivalsAsync();

        Job(queue, "civitai:file:1").HandOverOpen.Should().BeFalse();
    }

    // ---------- Fix 3: the real drive ----------

    [Fact]
    public void TheRealFolder_FollowsAJunction()
    {
        var target = Path.Combine(_root, "real");
        var link = Path.Combine(_root, "link");
        Directory.CreateDirectory(target);
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false })!)
            mklink.WaitForExit();

        DriveSpace.RealFolder(Path.Combine(link, "not there yet", "deeper")).Should().Be(Path.Combine(target, "not there yet", "deeper"));
        DriveSpace.FreeBytes(Path.Combine(link, "not there yet")).Should().BeGreaterThan(0, "the free space of the nearest folder that is there");
    }
}
