using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>What the queue writes into the log (#99).</summary>
public sealed partial class DownloadQueueTests
{
    [Fact]
    public async Task Log_ADownload_IsAddedStartedAndDone()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request() with { Url = "https://civitai.com/api/download/models/7?type=Model&token=s3cr3t" }]);
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, "civitai:file:1", DownloadState.Done);

        _log.Line("The list of downloads holds 0 downloads").Level.Should().Be(LineLevel.Info);
        _log.Line("1 download was added").Detail.Should().Be($"Plastic Toy World · Lora · from https://civitai.com/api/download/models/7 · to {Loras}");
        _log.Line("A download: started").Level.Should().Be(LineLevel.Info);
        var done = _log.Line("A download: done in *");
        done.Message.Should().EndWith($"({DiffusionNexus.Studio.Core.SizeText.Of(new FileInfo(Job(queue, "civitai:file:1").FinalPath!).Length)})");
        done.Detail.Should().Contain("Plastic Toy World").And.Contain("toy.safetensors");
        await Wait.Until(() => _log.Messages.Contains("A downloaded file was handed over"), "the hand-over");
        _log.Log.Lines.Should().NotContain(l => (l.Detail ?? "").Contains("s3cr3t") || (l.Detail ?? "").Contains("type=Model"));
    }

    [Theory]
    [InlineData(404, DownloadFailureKind.Gone, "the file is gone from the site")]
    [InlineData(401, DownloadFailureKind.NeedsKey, "a key is needed")]
    public async Task Log_AFailure_NamesItsKind_AndTheSentenceIsADetail(int status, DownloadFailureKind kind, string words)
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request()]);
        (await _transport.FetchNumberAsync(1)).Fail(status: status);
        await StateIs(queue, "civitai:file:1", DownloadState.Failed);

        var job = Job(queue, "civitai:file:1");
        job.Failure.Should().Be(kind);
        var line = _log.Line("A download: failed after *");
        line.Level.Should().Be(LineLevel.Error);
        line.Message.Should().EndWith($"({words})");
        line.Detail.Should().StartWith(job.Message).And.Contain("Plastic Toy World").And.Contain("https://civitai.com/api/download/models/");
    }

    [Fact]
    public void Log_EveryKindOfFailure_HasItsWords() =>
        Enum.GetValues<DownloadFailureKind>().Where(k => k is not (DownloadFailureKind.None or DownloadFailureKind.Other))
            .Select(DownloadLog.WordsOf).Should().OnlyHaveUniqueItems().And.NotContain("another reason");

    [Fact]
    public async Task Log_PauseResumeAndRemove()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        await _transport.FetchNumberAsync(1);

        queue.Pause(job.Id);
        await StateIs(queue, "civitai:file:1", DownloadState.Paused);
        queue.Resume(job.Id);
        await _transport.FetchNumberAsync(2);
        await queue.RemoveAsync(job.Id);

        // The second start may stand before "goes on": another thread may begin it before this one has written its line.
        _log.Messages.Should().ContainInOrder("1 download was added", "A download: started", "A download was paused", "A download goes on", "A download was removed")
            .And.ContainInOrder("A download was paused", "A download: started", "A download was removed");
        _log.Messages.Should().Contain(m => m.StartsWith("A download: stopped after"));
        _log.Line("A download was removed").Detail.Should().Contain("Plastic Toy World");
        _log.Log.Errors.Should().Be(0, "a pause is no error");
    }

    // The list is saved every five seconds of a download: a held file must not fill the log.
    [Fact]
    public async Task Log_AListThatCannotBeSaved_IsSaidOnce_UntilASaveWorksAgain()
    {
        var queue = await StartedQueue();
        _beforeSave = _ => throw new IOException(@"X:\somebody\downloads.json is in use");
        for (var i = 0; i < 5; i++) queue.PauseAll();

        _log.Line("The list of downloads could not be saved.").Detail.Should().Contain("somebody");

        _beforeSave = null;
        queue.PauseAll();
        _beforeSave = _ => throw new IOException("in use");
        queue.PauseAll();
        _log.Messages.Count(m => m == "The list of downloads could not be saved.").Should().Be(2);
    }

    [Fact]
    public async Task Log_AHandOverThatFails_IsAWarning()
    {
        _handler.Throws = new InvalidOperationException("the library is broken");
        var queue = await StartedQueue();
        await queue.AddAsync([Request()]);
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, "civitai:file:1", DownloadState.Done);

        _log.Line("A downloaded file is saved, but something is left to do.").Should().Match<LogLine>(
            l => l.Level == LineLevel.Warning && l.Detail!.Contains("the library is broken") && l.Detail.Contains("Plastic Toy World"));
    }

    [Fact]
    public async Task Log_ClearFinished_SaysHowMany()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors")]);
        (await _transport.FetchNumberAsync(1)).Complete();
        await _transport.FetchNumberAsync(2);
        _transport.Fetches[1].Complete();
        await StateIs(queue, "a", DownloadState.Done);
        await StateIs(queue, "b", DownloadState.Done);

        await queue.ClearFinishedAsync();
        await queue.ClearFinishedAsync();

        var line = _log.Line("2 finished downloads were taken off the list");
        line.Level.Should().Be(LineLevel.Info);
        line.Detail.Should().Contain("a.safetensors").And.Contain("b.safetensors");
        _log.Messages.Should().NotContain(m => m.StartsWith("0 finished"));
    }

    private const string AwayMessage = "* downloaded file* cannot be reached right now. Studio tries again.";

    private async Task<DownloadQueue> ThreeDoneOnADriveThatGoes()
    {
        _limit = 3;
        _handler.Answer = "not yet";
        var queue = await StartedQueue();
        await queue.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors"), Request("c", "c.safetensors")]);
        await _transport.FetchNumberAsync(3);
        foreach (var fetch in _transport.Fetches) fetch.Complete();
        foreach (var key in new[] { "a", "b", "c" }) await Wait.Until(() => Job(queue, key).HandOverOpen, "the hand-over to stay open");
        foreach (var file in Directory.GetFiles(Loras)) File.Move(file, file + ".away");
        _reachable = _ => false;
        _handler.Answer = null;
        return queue;
    }

    private IEnumerable<LogLine> AwayLines => _log.Log.Lines.Where(l => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(AwayMessage, l.Message));

    // The library reports itself Ready, the user clicks, the library is Ready again: the drive is still away.
    [Fact]
    public async Task Log_FilesOnADriveThatIsAway_AreOneLine_UntilTheyWereThereAgain()
    {
        var queue = await ThreeDoneOnADriveThatGoes();

        await queue.RetryOpenArrivalsAsync();
        await queue.RetryOpenArrivalsAsync();
        await queue.RetryArrivalAsync(Job(queue, "b").Id);

        var line = AwayLines.Should().ContainSingle().Subject;
        (line.Level, line.Message).Should().Be((LineLevel.Warning, "3 downloaded files cannot be reached right now. Studio tries again."));
        line.Detail!.Split('\n').Should().HaveCount(3).And.OnlyContain(l => l.StartsWith("The drive is not there right now: "));
        line.Detail.Should().Contain("a.safetensors").And.Contain("b.safetensors").And.Contain("c.safetensors");

        // One comes back, its hand-over stays open, and it goes again: that is news. The others are not.
        File.Move(Path.Combine(Loras, "b.safetensors.away"), Path.Combine(Loras, "b.safetensors"));
        _handler.Answer = "not yet";
        await queue.RetryArrivalAsync(Job(queue, "b").Id);
        File.Move(Path.Combine(Loras, "b.safetensors"), Path.Combine(Loras, "b.safetensors.away"));
        await queue.RetryOpenArrivalsAsync();
        AwayLines.Should().HaveCount(2);
        AwayLines.Last().Message.Should().Be("1 downloaded file cannot be reached right now. Studio tries again.");
        AwayLines.Last().Detail.Should().Contain("b.safetensors").And.NotContain("a.safetensors");
    }

    [Fact]
    public async Task Log_AtTheStart_FilesThatAreAway_AreOneLineToo()
    {
        var before = await ThreeDoneOnADriveThatGoes();
        before.Dispose();
        _log.Log.Clear();

        var queue = await StartedQueue();
        await Wait.Until(() => AwayLines.Any(), "the line");
        await queue.RetryOpenArrivalsAsync();

        AwayLines.Should().ContainSingle().Which.Message.Should().StartWith("3 downloaded files");
    }

    // Studio was closed while the files were being handed over: another way through the start.
    [Fact]
    public async Task Log_AtTheStart_FilesThatHadArrived_AreOneLineToo()
    {
        _limit = 3;
        _handler.Gate = new TaskCompletionSource().Task;
        var before = await StartedQueue();
        await before.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors")]);
        await _transport.FetchNumberAsync(2);
        foreach (var fetch in _transport.Fetches) fetch.Complete();
        await Wait.Until(() => _handler.Arrived.Count == 2, "both to be handed over");
        var list = File.ReadAllText(ListFile);
        before.Dispose();
        var other = Path.Combine(DataFolder, "after the kill.json");
        File.WriteAllText(other, list);
        foreach (var file in Directory.GetFiles(Loras)) File.Move(file, file + ".away");
        _reachable = _ => false;
        _log.Log.Clear();

        var queue = await StartedQueue(listFile: other);
        await Wait.Until(() => AwayLines.Any(), "the line");
        await queue.RetryOpenArrivalsAsync();

        var line = AwayLines.Should().ContainSingle().Subject;
        line.Message.Should().StartWith("2 downloaded files");
        line.Detail.Should().Contain("a.safetensors").And.Contain("b.safetensors");
        Job(queue, "a").HandOverOpen.Should().BeTrue();
    }

    [Fact]
    public async Task Log_AFileThatIsGone_BeforeItWasHandedOver_IsSaid()
    {
        var queue = await ThreeDoneOnADriveThatGoes();
        _reachable = _ => true;

        await queue.RetryArrivalAsync(Job(queue, "a").Id);

        _log.Log.Lines.Should().ContainSingle(l => l.Detail != null && l.Detail.StartsWith("The file is no longer there.")).Which.Level.Should().Be(LineLevel.Warning);
        AwayLines.Should().BeEmpty();
    }

    // Part of the start: a file that is held fails its job without the transfer's own way of saying so.
    [Fact]
    public async Task Log_AFileThatIsHeldAtTheStart_IsAnError()
    {
        var path = ListWithARunningJob(Request(size: "the bytes".Length, sha256: Wait.Sha256("the bytes")));
        File.WriteAllText(path, "the bytes");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var queue = await StartedQueue();
            await StateIs(queue, "civitai:file:1", DownloadState.Failed);
        }

        _log.Line("A download failed (another reason)").Detail.Should().Contain("in use by another program").And.Contain(path);
    }

    [Theory]
    [InlineData("https://me:pw@x.test:8443/a/b.bin?token=1#f", "https://x.test:8443/a/b.bin")]
    [InlineData("not an address?token=1", "not an address")]
    public void Log_AnAddress_LosesItsQueryAndItsUser(string url, string shown) => DownloadLog.WithoutQuery(url).Should().Be(shown);
}
