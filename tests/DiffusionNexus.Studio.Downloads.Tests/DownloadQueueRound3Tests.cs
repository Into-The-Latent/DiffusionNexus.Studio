using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using DiffusionNexus.Studio.Downloads.Tests.Waitlist;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>Review round 3 of #43: a removal that survives a kill, the job's own file, and no disk under the lock.</summary>
public sealed partial class DownloadQueueTests
{
    private const string Key = "civitai:file:1";

    private const string NotDeleted =
        "The download was stopped, but what had arrived could not be deleted: This file is still being downloaded. \"Remove\" tries again.";

    /// <summary>A copy of the list as it is on the disk now: what the next start would read if Studio was killed now.</summary>
    private string CopyOfTheList()
    {
        var copy = Path.Combine(_root, "kills", $"downloads-{Guid.NewGuid():N}.json");
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Copy(ListFile, copy);
                return copy;
            }
            catch (IOException) when (attempt < 100)
            {
                // A save is moving the new list into place this moment.
                Thread.Sleep(5);
            }
        }
    }

    /// <summary>
    /// A file a queue may be saving this moment, read whole: a save writes beside it and moves the new file into place, and
    /// Windows refuses a read during the move. Read again for a moment; null when the file went (a save's temp file).
    /// </summary>
    private static string? ReadPatiently(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is FileNotFoundException or UnauthorizedAccessException)
            {
                // Gone, or its delete is pending (another handle still open): it is going.
                return null;
            }
            catch (IOException) when (attempt < 100)
            {
                Thread.Sleep(5);
            }
        }
    }

    /// <summary>The list as it is on the disk, once no save is under way (no temp file beside it).</summary>
    private async Task<string> SettledListAsync(string? path = null)
    {
        path ??= ListFile;
        await Wait.Until(() => !File.Exists(path + ".tmp"), "the last save to end");
        return ReadPatiently(path) ?? "";
    }

    /// <summary>
    /// To be awaited after a test read the list and before a save whose refusal changes what comes of it (a removal's, #102): a virus
    /// scanner looks at a file because somebody read it, and would refuse that save. Returns once a save worked after the read:
    /// nobody holds the list any more.
    /// </summary>
    private async Task NobodyHoldsTheListAsync(DownloadQueue queue)
    {
        var saved = false;
        _saved = path =>
        {
            if (path == ListFile) Volatile.Write(ref saved, true);
        };
        queue.PauseAll();
        await Wait.Until(() => Volatile.Read(ref saved), "a save after the test has read the list");
        _saved = null;
    }

    /// <summary>Waits until the list on the disk says something (a state is published before it is saved).</summary>
    private Task ListSays(string text) => Wait.Until(() => ListText().Contains(text), $"the list on the disk to say {text}");

    // ---------- Fix 1: the removal is saved before its run is cancelled ----------

    /// <summary>
    /// A running job with a part, and a removal whose mark is saved: it goes on to stop the run and delete the part once the test
    /// opens the transport's <see cref="FakeTransport.DiskGate"/>.
    /// </summary>
    private async Task<(DownloadQueue Queue, Task Removal, string Path)> RemovalUnderWayAsync()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        var fetch = await _transport.FetchNumberAsync(1);
        var path = fetch.Request.DestinationPath;
        _transport.Partials[path] = 5 * MB;
        _transport.DiskGate = new ManualResetEventSlim(false);

        var removal = queue.RemoveAsync(job.Id);
        await Wait.Until(() => fetch.Token.IsCancellationRequested, "the run to be cancelled");
        await Wait.Until(() => _transport.DiskCallsWaiting > 0, "the disk to be asked");
        removal.IsCompleted.Should().BeFalse("the part is still there");
        return (queue, removal, path);
    }

    [Fact]
    public async Task AKillDuringARemoval_DoesNotBringTheDownloadBack()
    {
        var (queue, removal, path) = await RemovalUnderWayAsync();

        // Studio is killed now; the next start reads what is on the disk, and the part is still there.
        var transport = new FakeTransport();
        transport.Partials[path] = 5 * MB;
        var after = await StartedQueue(transport, CopyOfTheList());
        await Task.Delay(200);

        transport.Fetches.Should().BeEmpty("a removed download never comes back");
        after.Current.Jobs.Should().BeEmpty();
        transport.Deleted.Should().Equal(path);

        // Not killed, the first queue ends its removal with the job off the list on the disk too.
        await NobodyHoldsTheListAsync(queue);
        _transport.DiskGate!.Set();
        await removal;
        queue.Current.Jobs.Should().BeEmpty();
        (await SettledListAsync()).Should().Contain("\"jobs\": []");
    }

    [Fact]
    public async Task AKillDuringARemoval_AndThePartStillCannotGoAtTheNextStart_StaysFailed_WithNothingRunning()
    {
        var (_, removal, path) = await RemovalUnderWayAsync();
        var copy = CopyOfTheList();
        _transport.DiskGate!.Set();
        await removal;

        var transport = new FakeTransport { DeleteFailures = int.MaxValue };
        transport.Partials[path] = 5 * MB;
        var after = await StartedQueue(transport, copy);
        await Task.Delay(100);

        var kept = Job(after, Key);
        (kept.State, kept.Message).Should().Be((DownloadState.Failed, NotDeleted));
        transport.Fetches.Should().BeEmpty();

        // The mark is off: the start after that shows it failed and tries nothing.
        await Wait.Until(() => (ReadPatiently(copy) ?? "").Contains("\"removing\": false"), "the list without the mark");
        var third = new FakeTransport();
        var later = await StartedQueue(third, copy);
        Job(later, Key).State.Should().Be(DownloadState.Failed);
        third.Deleted.Should().BeEmpty();
        third.Fetches.Should().BeEmpty();
    }

    [Fact]
    public async Task AKillDuringARemoval_AfterThePartWasDeleted_DoesNotDownloadItFromZero()
    {
        var (queue, removal, path) = await RemovalUnderWayAsync();
        var atTheKill = CopyOfTheList();
        await NobodyHoldsTheListAsync(queue);
        var saves = 0;
        _saved = _ => Interlocked.Increment(ref saves);

        _transport.DiskGate!.Set();
        await removal;

        _transport.Deleted.Should().Equal(path);
        saves.Should().Be(1, "from the mark on, the only list the removal saves is the one without the job");
        (await SettledListAsync()).Should().NotContain(Key);

        // Killed after the part went and before that save: the disk held the list with the job and its mark.
        var transport = new FakeTransport(); // the part is gone
        var after = await StartedQueue(transport, atTheKill);
        await Task.Delay(200);

        transport.Fetches.Should().BeEmpty("it would download from zero");
        after.Current.Jobs.Should().BeEmpty();
    }

    /// <summary>
    /// A running job with a part is removed, and once the removal's mark is on the disk another program holds the list: the save
    /// without the job is refused. The clock is the test's: nothing is tried again before it moves (#102).
    /// </summary>
    private async Task<(DownloadQueue Queue, ManualClock Clock, FileStream Holder, string Path)> RemovedWhileTheListIsHeldAsync()
    {
        var clock = new ManualClock(_clock.GetUtcNow());
        _otherClock = clock;
        FileStream? holder = null;
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        var path = (await _transport.FetchNumberAsync(1)).Request.DestinationPath;
        _transport.Partials[path] = 5 * MB;

        // The next save is the mark.
        _saved = list => holder ??= new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.Read);
        await queue.RemoveAsync(job.Id);
        holder.Should().NotBeNull("the mark is saved before the run is cancelled");
        _transport.Deleted.Should().Equal(path);
        return (queue, clock, holder!, path);
    }

    /// <summary>The next start on a list that a Studio left: the removed job is neither shown nor fetched.</summary>
    private async Task TheNextStartHasNoJobAsync(string list)
    {
        _saved = null;
        var transport = new FakeTransport();
        var after = await StartedQueue(transport, list);
        after.Current.Jobs.Should().BeEmpty("a removed download never comes back, not as a failed row either");
        transport.Fetches.Should().BeEmpty();
    }

    [Fact]
    public async Task ARemovalWhoseLastSaveIsRefused_IsDone_AndAKillStartsFromItsMark()
    {
        var (queue, _, holder, _) = await RemovedWhileTheListIsHeldAsync();
        string copy;
        using (holder)
        {
            queue.Current.Jobs.Should().BeEmpty("the mark on the disk has made the removal certain");
            _log.Line("A download was removed").Level.Should().Be(LineLevel.Info);
            _log.Messages.Count(m => m == "The list of downloads could not be saved.").Should().Be(1);
            _log.Messages.Should().NotContain("A download could not be removed.");

            // Killed now.
            copy = CopyOfTheList();
            ReadPatiently(copy).Should().Contain("\"removing\": true");
        }

        await TheNextStartHasNoJobAsync(copy);
    }

    [Fact]
    public async Task ARemovalWhoseLastSaveIsRefused_ThenStudioCloses_StaysRemoved()
    {
        var (queue, _, holder, _) = await RemovedWhileTheListIsHeldAsync();
        holder.Dispose();

        queue.Dispose(); // tries once more, on its own

        await TheNextStartHasNoJobAsync(ListFile);
    }

    [Fact]
    public async Task ARemovalWhoseLastSaveIsRefused_ThenTheRetryWrites_StaysRemoved()
    {
        var (queue, clock, holder, _) = await RemovedWhileTheListIsHeldAsync();
        var saves = 0;
        _saved = _ => Interlocked.Increment(ref saves);
        holder.Dispose();
        await AfterTries(clock, () => Volatile.Read(ref saves) > 0, "the retry to write");

        queue.Dispose();

        (await SettledListAsync()).Should().Contain("\"jobs\": []");
        await TheNextStartHasNoJobAsync(ListFile);
    }

    [Fact]
    public async Task AKillRightAfterARemovalsRefusedLastSave_IsFinishedFromTheMark()
    {
        var clock = new ManualClock(_clock.GetUtcNow());
        _otherClock = clock;
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        var path = (await _transport.FetchNumberAsync(1)).Request.DestinationPath;
        _transport.Partials[path] = 5 * MB;

        // The mark is on the disk; from then on the killed Studio writes nothing, neither its retry nor its end.
        var refused = 0;
        _saved = _ => _beforeSave = list =>
        {
            if (list != ListFile) return;
            Interlocked.Increment(ref refused);
            throw new IOException("Studio was killed.");
        };
        await queue.RemoveAsync(job.Id);
        await ARetryWaits(clock);
        clock.Advance(TimeSpan.FromSeconds(1));
        await Wait.Until(() => Volatile.Read(ref refused) > 1, "the retry's try");
        queue.Dispose();
        refused.Should().Be(3, "the last save, a retry, the end");
        _saved = null;

        var copy = CopyOfTheList();
        ReadPatiently(copy).Should().Contain("\"removing\": true");
        var transport = new FakeTransport();
        var after = await StartedQueue(transport, copy);

        after.Current.Jobs.Should().BeEmpty();
        transport.Deleted.Should().Equal([path], "the start finishes the removal");
        transport.Fetches.Should().BeEmpty();
    }

    [Fact]
    public async Task AJobThatTakesTheNameOfARemovedOne_WhoseLastSaveIsRefused_IsTheOnlyOneWithIt()
    {
        var clock = new ManualClock(_clock.GetUtcNow());
        _otherClock = clock;
        var queue = await StartedQueue();
        var a = (await queue.AddAsync([Request("a", "toy.safetensors")])).Single();
        var path = (await _transport.FetchNumberAsync(1)).Request.DestinationPath;
        queue.Pause(a.Id);
        await StateIs(queue, "a", DownloadState.Paused);
        _transport.DiskGate = new ManualResetEventSlim(false);
        var removal = queue.RemoveAsync(a.Id);
        await Wait.Until(() => _transport.DiskCallsWaiting > 0, "the part's delete");

        // a's part goes only once b is about to run. Every save after a has left the list waits until b has chosen its name, and
        // is refused: a's last one is among them.
        _beforeSave = _ =>
        {
            var jobs = queue.Current.Jobs;
            if (jobs.Any(j => j.Request.Key == "a"))
            {
                if (jobs.Any(j => j.Request.Key == "b" && j.State == DownloadState.Running))
                {
                    // b's transfer starts only after the save of "b runs" has returned, and that save is this one or waits behind it.
                    // So it is held here until a has left the list: b then finds the name free, however slow the PC is. a leaves
                    // before its removal asks for the file's lock, so nothing waits for anything here.
                    _transport.DiskGate!.Set();
                    SpinWait.SpinUntil(() => queue.Current.Jobs.All(j => j.Request.Key != "a"), Wait.Limit);
                }

                return;
            }

            SpinWait.SpinUntil(() => queue.Current.Jobs.Any(j => j.Request.Key == "b" && j.FinalPath is not null), Wait.Limit);
            throw new IOException("Another program holds the list.");
        };
        await Task.Run(() => queue.AddAsync([Request("b", "toy.safetensors", suffix: "2")]));
        await removal;
        var second = await _transport.FetchNumberAsync(2);

        second.Request.DestinationPath.Should().Be(path, "the name was free when b chose it");
        var only = queue.Current.Jobs.Should().ContainSingle().Subject;
        (only.Request.Key, only.FinalPath).Should().Be(("b", path));
        _transport.Open.Should().ContainSingle(f => f.Request.DestinationPath == path);

        // Saves work again: the list on the disk has b alone.
        _beforeSave = null;
        // Both at once: the save that was held above went through and has b beside a, so "b is there" is true before any retry.
        // The retry sets its timer on a thread of its own, and a clock that moves before that wakes nobody.
        await AfterTries(clock, () => ListText() is var list && list.Contains("\"key\": \"b\"") && !list.Contains("\"key\": \"a\""), "the list on the disk to have b alone");
    }

    // ---------- Fix 2: a removal always runs to its end ----------

    [Fact]
    public async Task ARemoveWithACancelledToken_StillRemovesTheJob_AndFreesItsSlot()
    {
        _limit = 1;
        var queue = await StartedQueue();
        var jobs = await queue.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors")]);
        await _transport.FetchNumberAsync(1);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        try { await queue.RemoveAsync(jobs[0].Id, cancelled.Token); }
        catch (OperationCanceledException) { }

        await Wait.Until(() => queue.Current.Jobs.All(j => j.Request.Key != "a"), "a to be removed all the same");
        (await _transport.FetchNumberAsync(2)).Request.DestinationPath.Should().EndWith("b.safetensors");

        var again = queue.AddAsync([Request("a", "a.safetensors")]);
        (await again.WaitAsync(TimeSpan.FromSeconds(5))).Single().Id.Should().NotBe(jobs[0].Id);
        await NothingRunsUnseenAsync(queue, _transport);
    }

    [Fact]
    public async Task AnAddWhoseTokenIsCancelled_WhileItWaitsForARemoval_Returns()
    {
        var (queue, job, release) = await HandingOverAsync();
        var removal = queue.RemoveAsync(job.Id); // waits for the hand-over
        using var soon = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        var add = queue.AddAsync([Request()], soon.Token);

        (await Task.WhenAny(add, Task.Delay(TimeSpan.FromSeconds(5)))).Should().BeSameAs(add, "the add's own token ends its wait");
        await FluentActions.Awaiting(() => add).Should().ThrowAsync<OperationCanceledException>();
        release.SetResult();
        await removal;
        queue.Current.Jobs.Should().BeEmpty();
    }

    [Fact]
    public async Task ARemoveBetweenTheCheckAndTheAdd_StillGivesOneJob()
    {
        var queue = await StartedQueue();
        var twice = 0;
        queue.Changed += () =>
        {
            if (queue.Current.Jobs.GroupBy(j => j.Request.Key).Any(g => g.Count() > 1))
                Interlocked.Increment(ref twice);
        };

        for (var round = 1; round <= 100; round++)
        {
            var job = (await queue.AddAsync([Request()])).Single();
            queue.Pause(job.Id);
            await StateIs(queue, Key, DownloadState.Paused);

            using var go = new Barrier(2);
            var remove = Task.Run(() => { go.SignalAndWait(); return queue.RemoveAsync(job.Id); });
            var add = Task.Run(() => { go.SignalAndWait(); return queue.AddAsync([Request()]); });
            await Task.WhenAll(remove, add);

            queue.Current.Jobs.Count(j => j.Request.Key == Key).Should().BeLessThanOrEqualTo(1, $"round {round}");
            foreach (var left in queue.Current.Jobs)
                await queue.RemoveAsync(left.Id);
        }

        twice.Should().Be(0, "no moment shows two jobs with one key");
        await NothingRunsUnseenAsync(queue, _transport);
    }

    // ---------- Fix 3: a kill between the rename and the "arrived" save ----------

    /// <summary>The transport moved the part to its final name; Studio dies before the queue saved that the file arrived.</summary>
    private async Task<(string Path, string ListAtTheKill)> KilledBetweenTheRenameAndTheArrivedSaveAsync(long? size, string? sha)
    {
        var before = await StartedQueue();
        await before.AddAsync([Request(size: size, sha256: sha)]);
        var fetch = await _transport.FetchNumberAsync(1);
        File.WriteAllText(fetch.Request.DestinationPath, "the bytes");
        return (fetch.Request.DestinationPath, CopyOfTheList());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task AKillBetweenTheRenameAndTheArrivedSave_KnowsItsOwnFile(bool sizeKnown, bool hashKnown)
    {
        var (path, list) = await KilledBetweenTheRenameAndTheArrivedSaveAsync(
            sizeKnown ? "the bytes".Length : null, hashKnown ? Wait.Sha256("the bytes") : null);

        var transport = new FakeTransport();
        var after = await StartedQueue(transport, list);

        await StateIs(after, Key, DownloadState.Done);
        transport.Fetches.Should().BeEmpty("the file is there, complete");
        Job(after, Key).FinalPath.Should().Be(path);
        _handler.Arrived.Should().ContainSingle().Which.FinalPath.Should().Be(path);
        Directory.GetFiles(Loras).Select(Path.GetFileName).Should().Equal("toy.safetensors");
    }

    [Fact]
    public async Task AKillBetweenTheRenameAndTheArrivedSave_WithNeitherSizeNorHash_DownloadsAgainBesideIt()
    {
        var (path, list) = await KilledBetweenTheRenameAndTheArrivedSaveAsync(size: null, sha: null);

        var transport = new FakeTransport();
        await StartedQueue(transport, list);

        // Nothing tells it apart from a stranger's file: as before, it is kept and the download gets another name.
        (await transport.FetchNumberAsync(1)).Request.DestinationPath.Should().Be(Path.Combine(Loras, "toy_2.safetensors"));
        File.ReadAllText(path).Should().Be("the bytes");
    }

    [Fact]
    public async Task AFileOfAnotherSize_AtTheJobsName_IsNotTakenForItsOwn()
    {
        var (path, list) = await KilledBetweenTheRenameAndTheArrivedSaveAsync(size: 10 * MB, sha: null);

        var transport = new FakeTransport();
        var after = await StartedQueue(transport, list);

        (await transport.FetchNumberAsync(1)).Request.DestinationPath.Should().Be(Path.Combine(Loras, "toy_2.safetensors"));
        File.ReadAllText(path).Should().Be("the bytes");
        _handler.Arrived.Should().BeEmpty();
        Job(after, Key).State.Should().Be(DownloadState.Running);
    }

    // ---------- Fix 4: a finished job is tied to its file, not to its path ----------

    [Fact]
    public async Task ADoneJobsFile_ReplacedByAnotherDownload_IsDownloadedAgain()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request("modelA", "V1.safetensors")]);
        (await _transport.FetchNumberAsync(1)).Complete("A's bytes");
        await StateIs(queue, "modelA", DownloadState.Done);
        var aPath = Job(queue, "modelA").FinalPath!;
        File.Delete(aPath); // the user deletes A's file

        await queue.AddAsync([Request("modelB", "V1.safetensors")]);
        var b = await _transport.FetchNumberAsync(2);
        b.Request.DestinationPath.Should().Be(aPath, "the name is free again");
        b.Complete("B's other bytes");
        await StateIs(queue, "modelB", DownloadState.Done);

        var again = (await queue.AddAsync([Request("modelA", "V1.safetensors")])).Single();

        again.State.Should().NotBe(DownloadState.Done, "B's file is not A's");
        (await _transport.FetchNumberAsync(3)).Request.DestinationPath.Should().NotBe(aPath);
        File.ReadAllText(aPath).Should().Be("B's other bytes");
        queue.Current.Jobs.Count(j => j.Request.Key == "modelA").Should().Be(1);
    }

    [Fact]
    public async Task AnOpenHandOver_NeverAddsAnotherFileUnderThisJobsDetails()
    {
        _handler.Answer = "not yet";
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        (await _transport.FetchNumberAsync(1)).Complete("the bytes");
        await StateIs(queue, Key, DownloadState.Done);
        var path = Job(queue, Key).FinalPath!;

        // Another file of the very same size lands under its name.
        File.WriteAllText(path, "the bytez");
        _handler.Answer = null;
        await queue.RetryArrivalAsync(job.Id);

        _handler.Arrived.Should().ContainSingle("another file is never handed over under this job's details");
        Job(queue, Key).HandOverOpen.Should().BeFalse();
        Job(queue, Key).Message.Should().Be($"The file is no longer there: {path}");
    }

    [Fact]
    public async Task AnArrivedJob_WhoseFileWasReplaced_IsNotHandedOverAtTheStart()
    {
        var path = await ClosedWhileTheHandlerRunsAsync(sha: Wait.Sha256("the bytes"));
        File.WriteAllText(path, "the bytez");

        var transport = new FakeTransport();
        var after = await StartedQueue(transport);

        await StateIs(after, Key, DownloadState.Failed);
        Job(after, Key).Message.Should().Be($"The file was there and is gone: {path}");
        _handler.Arrived.Should().ContainSingle("only the closed session's call");
        transport.Fetches.Should().BeEmpty();
    }

    // ---------- Fix 5: asking again for a job whose hand-over is open ----------

    [Fact]
    public async Task AskingAgainForADoneJobWhoseHandOverIsOpen_TriesTheHandOverAgain()
    {
        _handler.Answer = "not yet";
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, Key, DownloadState.Done);
        Job(queue, Key).HandOverOpen.Should().BeTrue();
        _handler.Answer = null;

        var again = (await queue.AddAsync([Request()])).Single();

        again.Id.Should().Be(job.Id);
        await Wait.Until(() => !Job(queue, Key).HandOverOpen, "the hand-over to be tried again");
        _handler.Arrived.Should().HaveCount(2);
        _transport.Fetches.Should().ContainSingle();
    }

    // ---------- Fix 6: a drive that is not there is not "gone" ----------

    [Fact]
    public async Task AnOpenHandOver_WhoseDriveIsNotThereAtTheStart_StaysOpen_AndIsTriedAgainLater()
    {
        _handler.Answer = "not yet";
        var before = await StartedQueue();
        await before.AddAsync([Request()]);
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(before, Key, DownloadState.Done);
        await ListSays("\"arrivalPending\": true");
        var path = Job(before, Key).FinalPath!;
        before.Dispose();

        // The drive is not mounted yet when Studio starts.
        File.Move(path, path + ".away");
        _reachable = _ => false;
        _handler.Answer = null;
        var after = await StartedQueue(new FakeTransport());

        var drive = $"The drive is not there right now: {Path.GetPathRoot(path)}";
        await Wait.Until(() => Job(after, Key).Message == drive, "the hand-over to say the drive is missing");
        Job(after, Key).HandOverOpen.Should().BeTrue();
        _handler.Arrived.Should().ContainSingle();

        // It mounts: the next try hands it over.
        File.Move(path + ".away", path);
        _reachable = _ => true;
        await after.RetryOpenArrivalsAsync();

        Job(after, Key).HandOverOpen.Should().BeFalse();
        _handler.Arrived.Should().HaveCount(2);
    }

    [Fact]
    public async Task AnArrivedJob_WhoseDriveIsNotThereAtTheStart_KeepsItsHandOverOpen()
    {
        var path = await ClosedWhileTheHandlerRunsAsync(sha: null);
        File.Move(path, path + ".away");
        _reachable = _ => false;

        var transport = new FakeTransport();
        var after = await StartedQueue(transport);

        await StateIs(after, Key, DownloadState.Done);
        Job(after, Key).HandOverOpen.Should().BeTrue();
        Job(after, Key).Message.Should().Be($"The drive is not there right now: {Path.GetPathRoot(path)}");
        transport.Fetches.Should().BeEmpty();
    }

    [Fact]
    public void AFileOnADriveThatIsNotThere_IsNotReachable()
    {
        DriveSpace.IsReachable(Path.Combine(Loras, "x.safetensors")).Should().BeTrue();
        DriveSpace.IsReachable(Path.Combine(Loras, "not there", "deeper", "x.safetensors")).Should().BeTrue("the drive is there, only the folder is not");

        var used = DriveInfo.GetDrives().Select(d => char.ToUpperInvariant(d.Name[0])).ToHashSet();
        var free = Enumerable.Range('G', 'Z' - 'G' + 1).Select(c => (char)c).FirstOrDefault(c => !used.Contains(c));
        if (free != default)
        {
            DriveSpace.IsReachable($@"{free}:\Loras\x.safetensors").Should().BeFalse();
            DriveSpace.RootOf($@"{free}:\Loras\x.safetensors").Should().Be($@"{free}:\");
        }
    }

    // ---------- Fix 8: no disk access under the lock ----------

    [Fact]
    public async Task ADiskThatDoesNotAnswer_NeverHoldsUpTheListOrTheButtons()
    {
        var queue = await StartedQueue();
        var jobs = await queue.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors")]);
        await _transport.FetchNumberAsync(2);
        await StateIs(queue, "b", DownloadState.Running);
        using var gate = new ManualResetEventSlim(false);
        _transport.DiskGate = gate;
        try
        {
            // a's run ends and asks the disk what its part holds: the disk does not answer.
            queue.Pause(jobs[0].Id);
            await Wait.Until(() => _transport.DiskCallsWaiting > 0, "a disk call to hang");

            var page = Task.Run(() =>
            {
                _ = queue.Current;
                queue.Pause(jobs[1].Id);
                return queue.Current;
            });

            (await Task.WhenAny(page, Task.Delay(TimeSpan.FromSeconds(2)))).Should().BeSameAs(page, "the list and the buttons never wait for a disk");
        }
        finally
        {
            _transport.DiskGate = null;
            gate.Set();
        }

        await StateIs(queue, "a", DownloadState.Paused);
        await StateIs(queue, "b", DownloadState.Paused);
    }
}
