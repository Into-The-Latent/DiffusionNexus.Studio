using DiffusionNexus.Studio.Downloads.Tests.Support;
using DiffusionNexus.Studio.Downloads.Tests.Waitlist;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>
/// #102: a save of the list that another program refuses is tried again by itself. The wait between two tries runs on the test's
/// clock (<see cref="HandMovedClock"/>), so a try happens only when the test moves it.
/// </summary>
public sealed partial class DownloadQueueTests
{
    private const string PausedForAll = "\"allPaused\": true";
    private const string NotPausedForAll = "\"allPaused\": false";

    /// <summary>A queue whose waits end only when the test moves the clock; its first list is on the disk.</summary>
    private async Task<(DownloadQueue Queue, ManualClock Clock)> HandMovedClock()
    {
        var clock = new ManualClock(_clock.GetUtcNow());
        _otherClock = clock;
        var queue = await StartedQueue();
        await ListSaysAfterTries(clock, NotPausedForAll);
        return (queue, clock);
    }

    /// <summary>Moves the clock on, a try at a time, until the list on the disk says something. The queue is asked nothing.</summary>
    private Task ListSaysAfterTries(ManualClock clock, string text) =>
        AfterTries(clock, () => ListText().Contains(text), $"the list on the disk, which is the old one, to say {text}");

    private static Task AfterTries(ManualClock clock, Func<bool> condition, string what) => Wait.Until(() =>
    {
        clock.Advance(TimeSpan.FromSeconds(1));
        return condition();
    }, what);

    [Fact]
    public async Task ARefusedSave_IsTriedAgain_WithoutAnotherChange()
    {
        var (queue, clock) = await HandMovedClock();
        _beforeSave = _ => throw new IOException("Another program holds the list.");
        queue.PauseAll();
        (await SettledListAsync()).Should().Contain(NotPausedForAll, "the save was refused");

        _beforeSave = null;

        await ListSaysAfterTries(clock, PausedForAll);
    }

    [Fact]
    public async Task ASaveRefusedByAProgramThatHoldsTheFile_IsTriedAgain_OnceItLetsGo()
    {
        var (queue, clock) = await HandMovedClock();
        using (new FileStream(ListFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            queue.PauseAll();
            File.ReadAllText(ListFile).Should().Contain(NotPausedForAll, "the save was refused");
        }

        await ListSaysAfterTries(clock, PausedForAll);
    }

    /// <summary>Every save is refused from now on; the count says how many were.</summary>
    private Func<int> RefuseSaves()
    {
        var refused = 0;
        _beforeSave = _ =>
        {
            Interlocked.Increment(ref refused);
            throw new IOException("Another program holds the list.");
        };
        return () => Volatile.Read(ref refused);
    }

    private static Task ARetryWaits(ManualClock clock) => Wait.Until(() => clock.Timers > 0, "a retry to wait for its next try");

    [Fact]
    public async Task ANewerList_RefusedWhileTheRetryIsWriting_IsWrittenToo()
    {
        var (queue, clock) = await HandMovedClock();
        RefuseSaves();
        queue.PauseAll();

        // The retry has just put its list on the disk and has not ended yet: this moment a newer list is refused.
        var newerRefused = false;
        _saved = _ =>
        {
            _saved = null;
            RefuseSaves();
            queue.ResumeAll();
            Volatile.Write(ref newerRefused, true);
        };
        _beforeSave = null;
        await AfterTries(clock, () => Volatile.Read(ref newerRefused), "the retry to write, and the newer list to be refused");
        (await SettledListAsync()).Should().Contain(PausedForAll, "the newer list was refused");

        _beforeSave = null;

        await ListSaysAfterTries(clock, NotPausedForAll);
    }

    [Fact]
    public async Task ANewerList_RefusedWhileTheRetryWaits_IsWritten_ByTheSameRetry()
    {
        var (queue, clock) = await HandMovedClock();
        RefuseSaves();
        queue.PauseAll();
        await ARetryWaits(clock);
        queue.ResumeAll();
        queue.PauseAll();

        var saves = 0;
        _saved = _ => Interlocked.Increment(ref saves);
        _beforeSave = null;

        await AfterTries(clock, () => Volatile.Read(ref saves) > 0, "the retry to write");
        (await SettledListAsync()).Should().Contain(PausedForAll);
        saves.Should().Be(1, "one list was owed, the newest");
    }

    [Fact]
    public async Task ARetry_NeverWritesAnOlderList_OverANewerOne()
    {
        var (queue, clock) = await HandMovedClock();
        var saves = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        _saved = path => saves.Enqueue((ReadPatiently(path) ?? "").Contains(PausedForAll));
        RefuseSaves();
        queue.PauseAll();
        await ARetryWaits(clock);

        // A newer list is written before the retry's turn comes: the retry has nothing left to write.
        _beforeSave = null;
        queue.ResumeAll();
        await AfterTries(clock, () => !saves.IsEmpty, "the newer list to be written");

        // The next refusal is retried as the first one was, whether that retry had ended or not.
        RefuseSaves();
        queue.PauseAll();
        _beforeSave = null;
        await AfterTries(clock, () => saves.Count > 1, "the newest list to be written");
        saves.Should().Equal([false, true], "each list is written once, the newer after the older");
    }

    [Fact]
    public async Task ADisposedQueue_WritesNothingMore_AlsoWhenSavesWorkAgain()
    {
        var (queue, clock) = await HandMovedClock();
        RefuseSaves();
        queue.PauseAll();
        await ARetryWaits(clock);

        queue.Dispose();
        var late = 0;
        _beforeSave = _ => Interlocked.Increment(ref late);
        await Wait.Until(DataFolderIsDeleted, "the data folder to go");

        await Wait.Until(() => clock.Timers == 0, "the retry to end");
        for (var i = 0; i < 5; i++) clock.Advance(TimeSpan.FromSeconds(1));
        late.Should().Be(0);
        Directory.Exists(DataFolder).Should().BeFalse("a disposed queue makes no folder");
    }

    /// <summary>
    /// A queue whose last change was refused, with a retry that waits for the clock. The list was not read: a virus scanner that
    /// looks at it because somebody read it would hold up the one save that <see cref="DownloadQueue.Dispose"/> makes.
    /// </summary>
    private async Task<(DownloadQueue Queue, ManualClock Clock, Func<int> Refused)> LastChangeRefused()
    {
        var clock = new ManualClock(_clock.GetUtcNow());
        _otherClock = clock;
        var queue = await StartedQueue();
        var refused = RefuseSaves();
        queue.PauseAll();
        await ARetryWaits(clock);
        return (queue, clock, refused);
    }

    [Fact]
    public async Task Closing_WritesTheListThatWasRefused_BeforeItReturns()
    {
        var (queue, _, _) = await LastChangeRefused();
        _beforeSave = null;

        queue.Dispose();

        (await SettledListAsync()).Should().Contain(PausedForAll);
    }

    [Fact]
    public async Task Closing_AKilledQueue_WritesNothing_AndAsksOnce()
    {
        var (queue, clock, refused) = await LastChangeRefused();

        queue.Dispose();
        queue.Dispose();

        refused().Should().Be(2, "the change, and the one try when the queue closed");
        for (var i = 0; i < 5; i++) clock.Advance(TimeSpan.FromSeconds(1));
        refused().Should().Be(2);
        (await SettledListAsync()).Should().Contain(NotPausedForAll);
        _log.Messages.Count(m => m == "The list of downloads could not be saved.").Should().Be(1, "it was said when the change was refused");
    }

    [Fact]
    public async Task Closing_WithNothingOwed_WritesNothing_AndTwiceIsHarmless()
    {
        var (queue, clock, _) = await LastChangeRefused();
        var tries = 0;
        var written = false;
        _saved = _ => Volatile.Write(ref written, true);
        _beforeSave = null;
        await AfterTries(clock, () => Volatile.Read(ref written), "the retry to write");
        _beforeSave = _ => Interlocked.Increment(ref tries);

        queue.Dispose();
        queue.Dispose();

        tries.Should().Be(0);
    }

    /// <summary>Deletes Studio's data folder; false while another program has the list open.</summary>
    private bool DataFolderIsDeleted()
    {
        try { Directory.Delete(DataFolder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return !Directory.Exists(DataFolder);
    }

    [Fact]
    public async Task ARetryThatFails_AddsNoLine_AndALaterRefusalIsSaidAgain()
    {
        const string line = "The list of downloads could not be saved.";
        var (queue, clock) = await HandMovedClock();
        var refused = RefuseSaves();
        queue.PauseAll();
        for (var i = 1; i <= 5; i++)
        {
            await ARetryWaits(clock);
            refused().Should().Be(i, "one retry at a time tries once each time its wait ends");
            clock.Advance(TimeSpan.FromSeconds(1));
            await Wait.Until(() => refused() > i, "the retry's next try");
        }

        await ARetryWaits(clock); // the last try has said what it had to say
        _log.Messages.Count(m => m == line).Should().Be(1, "a list that is held is said once");
        ListText().Should().NotContain(PausedForAll);

        _beforeSave = null;
        await ListSaysAfterTries(clock, PausedForAll);
        await Wait.Until(() =>
        {
            RefuseSaves();
            queue.PauseAll();
            _beforeSave = null;
            queue.PauseAll();
            return _log.Messages.Count(m => m == line) > 1;
        }, "a refusal after a save that worked to be said again");
    }

    [Fact]
    public async Task ARetryThatEndsUnexpectedly_SaysSo_AndTheNextRefusedSaveIsTriedAgain()
    {
        var (queue, clock) = await HandMovedClock();
        RefuseSaves();
        queue.PauseAll();
        _saved = _ =>
        {
            _saved = null;
            throw new InvalidOperationException("Nobody expected this.");
        };
        _beforeSave = null;
        await AfterTries(clock, () => _log.Messages.Contains("Saving the list of downloads again ended unexpectedly."), "the retry to end");
        var line = _log.Line("Saving the list of downloads again ended unexpectedly.");
        line.Level.Should().Be(DiffusionNexus.Studio.Core.Logging.LineLevel.Warning);
        line.Detail.Should().Contain("Nobody expected this.");

        RefuseSaves();
        queue.ResumeAll();
        await ARetryWaits(clock);
        _beforeSave = null;

        await ListSaysAfterTries(clock, NotPausedForAll);
    }

    /// <summary>
    /// The rule for every save, the retry's too: a list that could not be set aside is not written over. It holds without the retry as
    /// well: such a list's saves are not refused, so none is ever owed.
    /// </summary>
    [Fact]
    public async Task AListThatMustNotBeWrittenOver_IsNotRetriedEither()
    {
        var clock = new ManualClock(_clock.GetUtcNow());
        _otherClock = clock;
        File.WriteAllText(ListFile, "{ not json");
        DownloadQueue queue;
        var tries = 0;
        _beforeSave = _ => Interlocked.Increment(ref tries);
        using (new FileStream(ListFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            // It cannot be read, and it cannot be set aside.
            queue = await StartedQueue();
            queue.PauseAll();
        }

        for (var i = 0; i < 5; i++) clock.Advance(TimeSpan.FromSeconds(1));
        queue.ResumeAll();

        (tries, clock.Timers).Should().Be((0, 0));
        File.ReadAllText(ListFile).Should().Be("{ not json");
    }
}
