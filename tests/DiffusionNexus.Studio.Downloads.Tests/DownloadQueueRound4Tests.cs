using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>Review round 4 of #43: the transport's rename window, pauses that survive closing, files that are only away.</summary>
public sealed partial class DownloadQueueTests
{
    /// <summary>A list that holds one running job whose stored name is <c>toy.safetensors</c> (as Studio wrote it before a kill).</summary>
    private string ListWithARunningJob(DownloadRequest request)
    {
        var path = Path.Combine(Loras, "toy.safetensors");
        var job = new DownloadJob(Guid.NewGuid(), request, DownloadState.Running, 5, request.SizeBytes, 0, DownloadFailureKind.None, null, path,
            _clock.GetUtcNow(), null);
        new DownloadsFile(ListFile).Write(new DownloadsFile.Stored(DownloadsFile.Format, false, [new DownloadsFile.StoredJob(job, false)]));
        return path;
    }

    // ---------- Fix 1: a kill between the transport's rename and its state delete ----------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AKillBetweenTheTransportsRenameAndItsStateDelete_KnowsItsOwnFile(bool hashKnown)
    {
        // The SDK moves "<name>.part" to "<name>" and only then deletes "<name>.part.json": the kill came in between.
        var path = ListWithARunningJob(Request(size: "the bytes".Length, sha256: hashKnown ? Wait.Sha256("the bytes") : null, suffix: "42"));
        File.WriteAllText(path, "the bytes");
        File.WriteAllText(path + ".part.json", "{}");

        var queue = await StartedQueue();

        await StateIs(queue, Key, DownloadState.Done);
        _transport.Fetches.Should().BeEmpty("its complete file is at its stored name");
        Job(queue, Key).FinalPath.Should().Be(path);
        _transport.Deleted.Should().Contain(path, "the leftover state file goes");
        Directory.GetFiles(Loras).Select(Path.GetFileName).Should().NotContain("toy_42.safetensors");
    }

    [Fact]
    public async Task ALoneStateFileBesideAForeignName_StillMakesItTaken()
    {
        File.WriteAllText(Path.Combine(Loras, "V1.safetensors.part.json"), "{}");
        var queue = await StartedQueue();

        await queue.AddAsync([Request(fileName: "V1.safetensors", suffix: "42")]);

        (await _transport.FetchNumberAsync(1)).Request.DestinationPath.Should().Be(Path.Combine(Loras, "V1_42.safetensors"));
    }

    // ---------- Fix 2: no disk under the lock, also on the offline-share path ----------

    [Fact]
    public async Task AnOpenHandOverOnADriveThatIsNotThere_IsAnsweredOffTheLock()
    {
        _handler.Answer = "not yet";
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, Key, DownloadState.Done);
        var path = Job(queue, Key).FinalPath!;
        File.Move(path, path + ".away");
        _reachable = _ => false;

        await queue.RetryArrivalAsync(job.Id);

        Job(queue, Key).Message.Should().Be($"The drive is not there right now: {Path.GetPathRoot(path)}");
        DiskUnderLockGuard.AssertNone();
    }

    // ---------- Fix 3: a pause survives Studio closing before the transfer has stopped ----------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APauseThenCloseBeforeTheRunUnwinds_StaysPausedAtTheNextStart(bool all)
    {
        var holdUnwinding = new TaskCompletionSource();
        _transport.CancelsWaitFor = holdUnwinding.Task; // the transfer takes a moment to stop
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        await _transport.FetchNumberAsync(1); // the list says "Running": it is saved before the transfer starts

        if (all) queue.PauseAll(); else queue.Pause(job.Id);
        queue.Dispose();
        var copy = CopyOfTheList();
        holdUnwinding.SetResult();

        var transport = new FakeTransport();
        var after = await StartedQueue(transport, copy);
        await Task.Delay(200);

        Job(after, Key).State.Should().Be(DownloadState.Paused, "the user paused it");
        transport.Fetches.Should().BeEmpty();
    }

    // ---------- Fix 4: an add while the drive is away keeps the done job ----------

    [Fact]
    public async Task AnAddWhileTheDriveIsAway_KeepsTheDoneJob_AndItsOpenHandOver()
    {
        _handler.Answer = "not yet";
        var queue = await StartedQueue();
        var first = (await queue.AddAsync([Request() with { Payload = "{\"lora\":1}" }])).Single();
        (await _transport.FetchNumberAsync(1)).Complete();
        await Wait.Until(() => Job(queue, Key).HandOverOpen, "the hand-over to stay open");
        var path = Job(queue, Key).FinalPath!;
        File.Move(path, path + ".away");
        _reachable = _ => false;

        var again = (await queue.AddAsync([Request() with { Payload = "{\"lora\":1}" }])).Single();

        again.Id.Should().Be(first.Id, "a file on a drive that is not there is not gone");
        again.HandOverOpen.Should().BeTrue();
        again.Message.Should().Be($"The drive is not there right now: {Path.GetPathRoot(path)}");
        again.Request.Payload.Should().NotBeNull();
        _transport.Fetches.Should().ContainSingle();
    }

    // ---------- Fix 5: a file another program holds a moment is not gone ----------

    [Fact]
    public async Task AFileHeldByAnotherProgram_KeepsTheHandOverOpen()
    {
        _handler.Answer = "not yet";
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request() with { Payload = "{\"lora\":1}" }])).Single();
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, Key, DownloadState.Done);
        var path = Job(queue, Key).FinalPath!;
        _handler.Answer = null;

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            await queue.RetryArrivalAsync(job.Id);

        Job(queue, Key).HandOverOpen.Should().BeTrue();
        Job(queue, Key).Message.Should().Be($"The file is in use by another program right now: {path}");
        Job(queue, Key).Request.Payload.Should().NotBeNull();

        await queue.RetryArrivalAsync(job.Id);
        Job(queue, Key).HandOverOpen.Should().BeFalse("once free it is handed over");
    }

    [Fact]
    public async Task AFileHeldByAnotherProgramAtTheStart_KeepsTheHandOverOpen()
    {
        var path = await ClosedWhileTheHandlerRunsAsync(sha: Wait.Sha256("the bytes"));

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var after = await StartedQueue(new FakeTransport());
            await StateIs(after, Key, DownloadState.Done);
            Job(after, Key).HandOverOpen.Should().BeTrue();
            Job(after, Key).Message.Should().Be($"The file is in use by another program right now: {path}");
        }
    }

    // ---------- Fix 6: an add tells two files of the same size apart by the hash ----------

    [Fact]
    public async Task AnAdd_TellsTwoFilesOfTheSameSizeApart_ByTheirHash()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request("modelA", "V1.safetensors")]);
        (await _transport.FetchNumberAsync(1)).Complete("A's bytes");
        await StateIs(queue, "modelA", DownloadState.Done);
        var path = Job(queue, "modelA").FinalPath!;
        File.Delete(path);
        await queue.AddAsync([Request("modelB", "V1.safetensors")]);
        (await _transport.FetchNumberAsync(2)).Complete("B's bytes"); // the very same size
        await StateIs(queue, "modelB", DownloadState.Done);

        var again = (await queue.AddAsync([Request("modelA", "V1.safetensors")])).Single();

        again.State.Should().NotBe(DownloadState.Done, "B's file is not A's");
        (await _transport.FetchNumberAsync(3)).Request.DestinationPath.Should().NotBe(path);
    }

    // ---------- Fix 9: every name that may hold the content is looked at first ----------

    [Fact]
    public async Task ACopyUnderTheSuffixedName_IsReused_NotFetchedIntoTheFreedPlainName()
    {
        File.WriteAllText(Path.Combine(Loras, "V1_42.safetensors"), "mine");
        var queue = await StartedQueue();

        await queue.AddAsync([Request(fileName: "V1.safetensors", sha256: Wait.Sha256("mine"), suffix: "42")]);

        await StateIs(queue, Key, DownloadState.Done);
        _transport.Fetches.Should().BeEmpty();
        Job(queue, Key).FinalPath.Should().Be(Path.Combine(Loras, "V1_42.safetensors"));
        File.Exists(Path.Combine(Loras, "V1.safetensors")).Should().BeFalse();
    }

    [Fact]
    public async Task ACopyUnderANumberedName_IsReused_UpToTheFirstGap()
    {
        File.WriteAllText(Path.Combine(Loras, "V1_2.safetensors"), "someone else's");
        File.WriteAllText(Path.Combine(Loras, "V1_3.safetensors"), "mine");
        var queue = await StartedQueue();

        await queue.AddAsync([Request(fileName: "V1.safetensors", sha256: Wait.Sha256("mine"))]);

        await StateIs(queue, Key, DownloadState.Done);
        Job(queue, Key).FinalPath.Should().Be(Path.Combine(Loras, "V1_3.safetensors"));
        _transport.Fetches.Should().BeEmpty();
    }

    // ---------- Fix 10: only a hash that was checked is recorded ----------

    [Fact]
    public async Task AHashTheTransferDidNotCheck_IsNotRecorded()
    {
        _handler.Answer = "not yet";
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request(sha256: "not-a-hash")])).Single();
        var fetch = await _transport.FetchNumberAsync(1);
        fetch.Finish(new TransportResult(TransportOutcome.Completed, fetch.Request.DestinationPath, null, null, false, null));
        await StateIs(queue, Key, DownloadState.Done);

        Job(queue, Key).FileSha256.Should().BeNull("the transport did not check it");
        _handler.Answer = null;
        await queue.RetryArrivalAsync(job.Id);

        Job(queue, Key).HandOverOpen.Should().BeFalse("its own file is handed over");
        Job(queue, Key).Message.Should().BeNull();
    }

    // ---------- Found by the stronger random test: a removal asked again while the first one ends ----------

    [Fact]
    public async Task ARemovalAskedAgain_WhileTheFirstStillEnds_BothReturn()
    {
        // The first removal's mark cannot be saved: it gives up, and waits for the hand-over before it ends. Meanwhile the job
        // can be reached again, and a second removal begins.
        var (queue, job, release) = await HandingOverAsync();
        var refused = 0;
        _beforeSave = _ =>
        {
            Interlocked.Increment(ref refused);
            throw new IOException("Another program holds the list.");
        };
        var first = queue.RemoveAsync(job.Id);
        await Wait.Until(() => Volatile.Read(ref refused) > 0, "the first removal's mark to be refused");
        await Task.Delay(50);
        _beforeSave = null;

        var second = queue.RemoveAsync(job.Id);
        release.SetResult();

        var both = Task.WhenAll(first, second);
        (await Task.WhenAny(both, Task.Delay(TimeSpan.FromSeconds(5)))).Should().BeSameAs(both, "both callers get their answer");
        queue.Current.Jobs.Should().BeEmpty("the second removal took it");
    }
}
