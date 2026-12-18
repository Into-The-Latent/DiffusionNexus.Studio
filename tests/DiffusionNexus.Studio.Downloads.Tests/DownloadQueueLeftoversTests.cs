using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>The fifth review's leftovers (#53): a retried hand-over, a file held at the start, a sentence that stays, a second Remove.</summary>
public sealed partial class DownloadQueueTests
{
    // ---------- 1: a retried hand-over is a run a removal waits for ----------

    [Fact]
    public async Task ARemovalDuringARetriedHandOver_WaitsForIt()
    {
        _handler.Answer = "not yet";
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request(sha256: Wait.Sha256("the bytes")) with { Payload = "{}" }])).Single();
        (await _transport.FetchNumberAsync(1)).Complete();
        await Wait.Until(() => Job(queue, Key).HandOverOpen, "the hand-over to stay open");

        var release = new TaskCompletionSource();
        _handler.Answer = null;
        _handler.Gate = release.Task;
        var retry = queue.RetryArrivalAsync(job.Id);
        await Wait.Until(() => _handler.Arrived.Count == 2, "the retried hand-over to begin");

        var removal = queue.RemoveAsync(job.Id);
        var removedBeforeTheHandOverEnded = await Task.WhenAny(removal, Task.Delay(500)) == removal;

        // The same key again while the retried hand-over still runs: it waits for the removal, so its file is not handed over
        // a second time meanwhile.
        var addedAgain = queue.AddAsync([Request(sha256: Wait.Sha256("the bytes")) with { Payload = "{}" }]);
        await Task.Delay(200);
        var handOversMeanwhile = _handler.Arrived.Count;

        release.SetResult();
        await retry;
        await removal;
        await addedAgain;

        removedBeforeTheHandOverEnded.Should().BeFalse("a removal waits for a hand-over, also a retried one");
        handOversMeanwhile.Should().Be(2, "the file is never handed to the library twice at once");
        File.Exists(Path.Combine(Loras, "toy.safetensors")).Should().BeTrue("a complete file is never deleted");
    }

    [Fact]
    public async Task ARetriedHandOver_StaysOnTheFinishedList_AndIsNotCountedAsBeingAdded()
    {
        _handler.Answer = "not yet";
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request() with { Payload = "{}" }])).Single();
        (await _transport.FetchNumberAsync(1)).Complete();
        await Wait.Until(() => Job(queue, Key).HandOverOpen, "the hand-over to stay open");

        var release = new TaskCompletionSource();
        _handler.Answer = null;
        _handler.Gate = release.Task;
        var retry = queue.RetryArrivalAsync(job.Id);
        await Wait.Until(() => _handler.Arrived.Count == 2, "the retried hand-over to begin");

        // The queue's list shows only jobs that are not done: its line must not count one it does not show.
        Job(queue, Key).State.Should().Be(DownloadState.Done);
        Job(queue, Key).HandingOver.Should().BeFalse();

        release.SetResult();
        await retry;
        Job(queue, Key).HandOverOpen.Should().BeFalse();
    }

    // ---------- 2: a file another program holds at the start is not a stranger's ----------

    [Fact]
    public async Task AKillInTheRenameWindow_WithTheFileHeldAtTheStart_IsNotDownloadedAgain()
    {
        var path = ListWithARunningJob(Request(size: "the bytes".Length, sha256: Wait.Sha256("the bytes"), suffix: "42"));
        File.WriteAllText(path, "the bytes");
        File.WriteAllText(path + ".part.json", "{}");

        DownloadQueue queue;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            queue = await StartedQueue();
            await StateIs(queue, Key, DownloadState.Failed);
            Job(queue, Key).Message.Should().Be($"The file is in use by another program right now: {path}");

            // "Try again" while it is still held: the job's own name is not passed over for a new one.
            queue.Resume(Job(queue, Key).Id);
            await Task.Delay(300);
            await StateIs(queue, Key, DownloadState.Failed);
            Job(queue, Key).Message.Should().Be($"The file is in use by another program right now: {path}");
        }

        _transport.Fetches.Should().BeEmpty("the file was only held a moment");
        Directory.GetFiles(Loras).Select(Path.GetFileName).Should().NotContain("toy_42.safetensors");

        // Once free, "Try again" finds its own file: done, without a transfer.
        queue.Resume(Job(queue, Key).Id);
        await StateIs(queue, Key, DownloadState.Done);
        _transport.Fetches.Should().BeEmpty();
        Job(queue, Key).FinalPath.Should().Be(path);
    }

    [Fact]
    public async Task AKillInTheRenameWindow_WhoseNameNeverReachedTheList_IsNotDownloadedAgain()
    {
        // The list could not be saved when the name was chosen (another program held it), then Studio was killed between the
        // transport's rename and its state delete: the list knows no name, the folder holds the complete file and a lone state.
        var request = Request(size: "the bytes".Length, sha256: Wait.Sha256("the bytes"), suffix: "42");
        var job = new DownloadJob(Guid.NewGuid(), request, DownloadState.Running, 0, request.SizeBytes, 0, DownloadFailureKind.None, null, null,
            _clock.GetUtcNow(), null);
        new DownloadsFile(ListFile).Write(new DownloadsFile.Stored(DownloadsFile.Format, false, [new DownloadsFile.StoredJob(job, false)]));
        var path = Path.Combine(Loras, "toy.safetensors");
        File.WriteAllText(path, "the bytes");
        File.WriteAllText(path + ".part.json", "{}");

        var queue = await StartedQueue();

        await StateIs(queue, Key, DownloadState.Done);
        _transport.Fetches.Should().BeEmpty("its complete file lies in the folder");
        Job(queue, Key).FinalPath.Should().Be(path);
        _transport.Deleted.Should().Contain(path, "the leftover state file goes");
        Directory.GetFiles(Loras).Select(Path.GetFileName).Should().NotContain("toy_42.safetensors");
    }

    // ---------- 3: "not right now" goes once the file is its own again ----------

    [Fact]
    public async Task TheDriveAwaySentence_OnADoneJob_GoesWhenTheDriveIsBack()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request()]);
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, Key, DownloadState.Done);
        Job(queue, Key).HandOverOpen.Should().BeFalse();
        var path = Job(queue, Key).FinalPath!;

        File.Move(path, path + ".away");
        _reachable = _ => false;
        await queue.AddAsync([Request()]);
        Job(queue, Key).Message.Should().StartWith("The drive is not there right now");

        File.Move(path + ".away", path);
        _reachable = _ => true;
        await queue.AddAsync([Request()]);

        Job(queue, Key).Message.Should().BeNull("the drive is back and the file is its own");
        _transport.Fetches.Should().ContainSingle();
    }

    [Fact]
    public async Task TheInUseSentence_OnADoneJob_GoesWhenTheFileIsFree()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request(sha256: Wait.Sha256("the bytes"))]);
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, Key, DownloadState.Done);
        var path = Job(queue, Key).FinalPath!;

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            await queue.AddAsync([Request(sha256: Wait.Sha256("the bytes"))]);
        Job(queue, Key).Message.Should().Be($"The file is in use by another program right now: {path}");

        await queue.AddAsync([Request(sha256: Wait.Sha256("the bytes"))]);

        Job(queue, Key).Message.Should().BeNull();
    }

    // ---------- 5: a second Remove waits for the first ----------

    [Fact]
    public async Task ASecondRemove_WhileTheFirstRuns_WaitsForIt()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        var fetch = await _transport.FetchNumberAsync(1);
        _transport.Partials[fetch.Request.DestinationPath] = 5 * MB;
        _transport.DeleteFailures = 5; // the part is held a second: the first removal takes that long

        var first = queue.RemoveAsync(job.Id);
        await Task.Delay(50);
        var second = queue.RemoveAsync(job.Id);
        await Task.Delay(50);

        second.IsCompleted.Should().BeFalse("the removal the second caller asked for has not ended");
        await first;
        await second;
        queue.Current.Jobs.Should().BeEmpty();
    }

    [Fact]
    public async Task ASecondRemove_OfARemovalThatFails_IsAnsweredWhenItHasFailed()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        var fetch = await _transport.FetchNumberAsync(1);
        _transport.Partials[fetch.Request.DestinationPath] = 5 * MB;
        _transport.DeleteFailures = 100; // the part never goes

        var first = queue.RemoveAsync(job.Id);
        await Task.Delay(50);
        var second = queue.RemoveAsync(job.Id);
        await Task.Delay(50);
        second.IsCompleted.Should().BeFalse();

        await second;

        // The second caller is answered once the first removal has ended, and sees what came of it.
        Job(queue, Key).State.Should().Be(DownloadState.Failed);
        Job(queue, Key).Message.Should().StartWith("The download was stopped, but what had arrived could not be deleted:");
        await first;
    }

    // ---------- the #53 review, A: a file held only a moment is read again before it is "in use" ----------

    [Fact]
    public async Task AFileHeldOnlyAMomentAtTheStart_IsItsOwn_WithoutAFetch()
    {
        _heldRetry = TimeSpan.FromMilliseconds(100); // read again for about a second
        var path = ListWithARunningJob(Request(size: "the bytes".Length, sha256: Wait.Sha256("the bytes"), suffix: "42"));
        File.WriteAllText(path, "the bytes");
        File.WriteAllText(path + ".part.json", "{}");

        var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None); // a virus scanner, a moment
        var queue = await StartedQueue();
        await Task.Delay(150);
        held.Dispose();

        await StateIs(queue, Key, DownloadState.Done);
        Job(queue, Key).Message.Should().BeNull();
        Job(queue, Key).FinalPath.Should().Be(path);
        _transport.Fetches.Should().BeEmpty();
    }

    [Fact]
    public async Task AFileHeldOnlyAMoment_DuringAnAdd_IsStillItsOwn()
    {
        _heldRetry = TimeSpan.FromMilliseconds(100);
        var queue = await StartedQueue();
        await queue.AddAsync([Request(sha256: Wait.Sha256("the bytes"))]);
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, Key, DownloadState.Done);
        var path = Job(queue, Key).FinalPath!;

        var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var add = queue.AddAsync([Request(sha256: Wait.Sha256("the bytes"))]);
        await Task.Delay(150);
        held.Dispose();
        await add;

        Job(queue, Key).Message.Should().BeNull("the file was held only a moment");
    }

    // ---------- the #53 review, B: "Try again" recognises its own file by the start's rule (its hash, else its size) ----------

    /// <summary>
    /// Killed in the rename window, the drive away at the next start (the job failed), the drive back: the complete file and
    /// the lone state the kill left lie under its name.
    /// </summary>
    private async Task<(DownloadQueue Queue, string Path)> FailedWhileItsDriveWasAwayAsync(string? sha, string content)
    {
        var request = Request(size: "the bytes".Length, sha256: sha, suffix: "42");
        var path = Path.Combine(Loras, "toy.safetensors");
        var stored = new DownloadJob(Guid.NewGuid(), request, DownloadState.Failed, 0, request.SizeBytes, 0, DownloadFailureKind.FolderUnusable,
            $"The folder {Loras} cannot be written to.", path, _clock.GetUtcNow(), null);
        new DownloadsFile(ListFile).Write(new DownloadsFile.Stored(DownloadsFile.Format, false, [new DownloadsFile.StoredJob(stored, false)]));

        var queue = await StartedQueue();
        await StateIs(queue, Key, DownloadState.Failed);
        File.WriteAllText(path, content);
        File.WriteAllText(path + ".part.json", "{}");
        return (queue, path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryAgain_AfterTheDriveIsBack_FindsItsOwnFile(bool hashKnown)
    {
        var (queue, path) = await FailedWhileItsDriveWasAwayAsync(hashKnown ? Wait.Sha256("the bytes") : null, "the bytes");

        queue.Resume(Job(queue, Key).Id);

        await StateIs(queue, Key, DownloadState.Done);
        _transport.Fetches.Should().BeEmpty("its own complete file lies under its name");
        Job(queue, Key).FinalPath.Should().Be(path);
        Job(queue, Key).FileSha256.Should().Be(hashKnown ? Wait.Sha256("the bytes") : null, "only a hash that was compared is recorded");
        _transport.Deleted.Should().Contain(path, "the leftover state file goes");
    }

    [Fact]
    public async Task TryAgain_AFileOfAnotherSizeUnderItsName_IsNotTaken()
    {
        var (queue, path) = await FailedWhileItsDriveWasAwayAsync(null, "someone else's, longer");

        queue.Resume(Job(queue, Key).Id);

        (await _transport.FetchNumberAsync(1)).Request.DestinationPath.Should().Be(Path.Combine(Loras, "toy_42.safetensors"));
        File.ReadAllText(path).Should().Be("someone else's, longer", "a stranger's file is never touched");
    }

    [Fact]
    public async Task TryAgain_ItsOwnFileHeldLongerThanTheRetries_FailsInUse()
    {
        var (queue, path) = await FailedWhileItsDriveWasAwayAsync(Wait.Sha256("the bytes"), "the bytes");

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            queue.Resume(Job(queue, Key).Id);
            await Wait.Until(() => Job(queue, Key) is { State: DownloadState.Failed, Message: { } m } && m.StartsWith("The file is in use", StringComparison.Ordinal),
                "the job to fail \"in use\"");
        }

        Job(queue, Key).Message.Should().Be($"The file is in use by another program right now: {path}");
        _transport.Fetches.Should().BeEmpty();
    }
}
