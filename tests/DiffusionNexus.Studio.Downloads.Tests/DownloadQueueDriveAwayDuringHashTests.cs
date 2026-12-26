using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>
/// #109: a job's file is looked at twice, its size and then its hash. A drive that goes away between the two is still only
/// away: the file is not "gone", whichever look misses it.
/// </summary>
public sealed partial class DownloadQueueTests
{
    /// <summary>The drive drops out right before the hash of <paramref name="path"/> is read: its size was read a moment ago.</summary>
    private Action<string> TheDriveGoesBeforeTheHashOf(string path) => hashed =>
    {
        // The event is the whole test project's: only this test's own file.
        if (!string.Equals(hashed, path, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            return;

        File.Move(path, path + ".away");
        _reachable = _ => false;
    };

    [Fact]
    public async Task AnAdd_WhoseFilesDriveGoesAwayBetweenTheSizeAndTheHash_KeepsTheDoneJob()
    {
        var queue = await StartedQueue();
        var first = (await queue.AddAsync([Request(size: "the bytes".Length, sha256: Wait.Sha256("the bytes"))])).Single();
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, Key, DownloadState.Done);
        var path = Job(queue, Key).FinalPath!;
        Job(queue, Key).FileSha256.Should().NotBeNull("the hash is read only when one was recorded");

        var goes = TheDriveGoesBeforeTheHashOf(path);
        CollisionPolicy.Hashing += goes;
        DownloadJob again;
        try
        {
            again = (await queue.AddAsync([Request(size: "the bytes".Length, sha256: Wait.Sha256("the bytes"))])).Single();
        }
        finally
        {
            CollisionPolicy.Hashing -= goes;
        }

        File.Exists(path).Should().BeFalse("the drive went while the file was looked at");
        again.Id.Should().Be(first.Id, "a file on a drive that is not there is not gone");
        again.State.Should().Be(DownloadState.Done);
        again.Message.Should().Be($"The drive is not there right now: {Path.GetPathRoot(path)}");
        _transport.Fetches.Should().ContainSingle("nothing is fetched again");
    }

    [Fact]
    public async Task AHandOver_WhoseFilesDriveGoesAwayBetweenTheSizeAndTheHash_StaysOpen()
    {
        _handler.Answer = "not yet";
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request(size: "the bytes".Length, sha256: Wait.Sha256("the bytes")) with { Payload = "{\"lora\":1}" }])).Single();
        (await _transport.FetchNumberAsync(1)).Complete();
        await Wait.Until(() => Job(queue, Key).HandOverOpen, "the hand-over to stay open");
        var path = Job(queue, Key).FinalPath!;

        var goes = TheDriveGoesBeforeTheHashOf(path);
        CollisionPolicy.Hashing += goes;
        try
        {
            await queue.RetryArrivalAsync(job.Id);
        }
        finally
        {
            CollisionPolicy.Hashing -= goes;
        }

        File.Exists(path).Should().BeFalse("the drive went while the file was looked at");
        Job(queue, Key).HandOverOpen.Should().BeTrue("it is tried again when the drive is back");
        Job(queue, Key).Message.Should().Be($"The drive is not there right now: {Path.GetPathRoot(path)}");
        Job(queue, Key).Request.Payload.Should().NotBeNull("the handler needs it then");
    }

    // ---------- Review round 1: the drive comes back between "is the file there?" and "is its drive there?" ----------

    /// <summary>
    /// The drive is away, and back by the time the queue asks whether it is there: the file was "not found", the drive is
    /// "there". A share that wakes up answers in this order.
    /// </summary>
    private void TheDriveIsAway_AndBackWhenItIsAskedFor(string path)
    {
        File.Move(path, path + ".away");
        _reachable = _ =>
        {
            if (File.Exists(path + ".away"))
                File.Move(path + ".away", path);

            return true;
        };
    }

    [Fact]
    public async Task AnAdd_WhoseFilesDriveComesBackWhileItIsLookedAt_KeepsTheDoneJob()
    {
        var queue = await StartedQueue();
        var first = (await queue.AddAsync([Request(size: "the bytes".Length, sha256: Wait.Sha256("the bytes"))])).Single();
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, Key, DownloadState.Done);
        var path = Job(queue, Key).FinalPath!;
        TheDriveIsAway_AndBackWhenItIsAskedFor(path);

        var again = (await queue.AddAsync([Request(size: "the bytes".Length, sha256: Wait.Sha256("the bytes"))])).Single();

        File.Exists(path).Should().BeTrue("the drive came back while the file was looked at");
        again.Id.Should().Be(first.Id, "the file is there again: it was never gone");
        again.State.Should().Be(DownloadState.Done);
        _transport.Fetches.Should().ContainSingle("nothing is fetched again");
    }

    [Fact]
    public async Task AHandOver_WhoseFilesDriveComesBackWhileItIsLookedAt_IsNotClosed()
    {
        _handler.Answer = "not yet";
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request(size: "the bytes".Length, sha256: Wait.Sha256("the bytes")) with { Payload = "{\"lora\":1}" }])).Single();
        (await _transport.FetchNumberAsync(1)).Complete();
        await Wait.Until(() => Job(queue, Key).HandOverOpen, "the hand-over to stay open");
        var path = Job(queue, Key).FinalPath!;
        TheDriveIsAway_AndBackWhenItIsAskedFor(path);

        await queue.RetryArrivalAsync(job.Id);

        File.Exists(path).Should().BeTrue("the drive came back while the file was looked at");
        Job(queue, Key).HandOverOpen.Should().BeTrue("the file is there: its hand-over is still owed");
        Job(queue, Key).Message.Should().Be("not yet", "the handler was asked again, with the file that is there");
        Job(queue, Key).Request.Payload.Should().NotBeNull("the handler needs it the next time");
    }
}
