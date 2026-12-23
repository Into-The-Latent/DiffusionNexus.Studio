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

        _log.Messages.Where(m => !m.StartsWith("The list")).Should().ContainInOrder(
            "1 download was added", "A download: started", "A download was paused", "A download goes on", "A download: started", "A download was removed");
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
