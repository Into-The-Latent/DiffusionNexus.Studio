using System.Security.Cryptography;
using System.Text;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery.Tagging;

/// <summary>Where the tagger's files come from (#82): Studio's own queue, once, and only what is really there counts.</summary>
public sealed class TaggerFilesTests : IDisposable
{
    private readonly GalleryFixture _fixture = new();
    private readonly FakeDownloads _downloads = new();
    private readonly TestLog _log = new();
    private readonly TaggerFile _model = File("model.onnx", "tagger.onnx", "model", "the model");
    private readonly TaggerFile _words = File("tags.csv", "tagger-tags.csv", "tag list", "words");
    private readonly List<(long There, long All)> _progress = [];
    private readonly TaggerFiles _files;

    public TaggerFilesTests()
    {
        Directory.CreateDirectory(Folder);
        _files = new TaggerFiles(_downloads, Folder, _model, _words, _log.For<TaggerFiles>());
    }

    public void Dispose() => _fixture.Dispose();

    private string Folder => _fixture.PathOf("models", "tagger");

    private static TaggerFile File(string remote, string name, string detail, string content) =>
        new(remote, name, detail, Encoding.UTF8.GetByteCount(content), Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))));

    private string Put(string name, string content)
    {
        var path = Path.Combine(Folder, name);
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    private Task<TaggerPaths> GetAsync(CancellationToken ct = default) => _files.GetAsync((there, all) => _progress.Add((there, all)), ct);

    private void Set(TaggerFile file, Func<DownloadJob, DownloadJob> change, bool? allPaused = null)
    {
        var now = _downloads.Current;
        _downloads.Current = now with { Jobs = [.. now.Jobs.Select(j => j.Request.Key == file.Key ? change(j) : j)], AllPaused = allPaused ?? now.AllPaused };
        _downloads.RaiseChanged();
    }

    private void Arrive(TaggerFile file, string name, string content)
    {
        var path = Put(name, content);
        Set(file, j => j with { State = DownloadState.Done, FinalPath = path });
    }

    [Fact]
    public async Task FilesThatAreThere_AreNotAskedForAgain()
    {
        var (model, words) = (Put("tagger.onnx", "the model"), Put("tagger-tags.csv", "words"));

        _files.BytesToFetch().Should().Be(0);
        (await GetAsync()).Should().Be(new TaggerPaths(model, words));

        _downloads.Added.Should().BeEmpty();
        _progress.Should().BeEmpty();
        _log.Line("Looking at the tagger's files: done in * (they are there)");
    }

    [Fact]
    public async Task WhatIsMissing_ComesThroughTheQueue_IntoStudiosFolder()
    {
        _files.BytesToFetch().Should().Be(14);
        var get = GetAsync();
        await Wait.Until(() => _progress.Count > 0, "the files to be asked for");

        var asked = _downloads.Added.Single();
        asked.Select(r => (r.Title, r.Detail, r.AskedBy, r.Kind, r.Auth, r.TargetDirectory)).Should().Equal(
            ("Picture tagger", "model", "Studio", DownloadKind.StudioTool, DownloadAuth.None, Folder),
            ("Picture tagger", "tag list", "Studio", DownloadKind.StudioTool, DownloadAuth.None, Folder));
        asked.Select(r => (r.Sha256, r.SizeBytes)).Should().Equal((_model.Sha256, 9), (_words.Sha256, 5));

        Set(_model, j => j with { State = DownloadState.Running, BytesDone = 4 });
        await Wait.Until(() => _progress.Contains((4, 14)), "the progress");
        Arrive(_words, "tagger-tags.csv", "words");
        get.IsCompleted.Should().BeFalse("the model is still on its way");
        Arrive(_model, "tagger.onnx", "the model");

        (await get.WaitAsync(PatientWaits.Guard)).Should().Be(new TaggerPaths(Path.Combine(Folder, "tagger.onnx"), Path.Combine(Folder, "tagger-tags.csv")));
        _progress[^1].Should().Be((14, 14));
        _downloads.ChangedListeners.Should().Be(0);
        _log.Line("Fetching the tagger: done in *");
        _log.NoMessageHolds("tagger.onnx", "tagger-tags", "model.onnx");
    }

    // Another file had the name: the queue never writes over one, and says where it put this one.
    [Fact]
    public async Task TheFile_IsTakenFromWhereTheQueueSaysItIs()
    {
        Put("tagger.onnx", "damaged!!");
        Put("tagger-tags.csv", "words");
        var get = GetAsync();
        await Wait.Until(() => _progress.Count > 0, "the files to be asked for");
        _downloads.Added.Single().Select(r => r.Detail).Should().Equal("model");
        Arrive(_model, "tagger_2.onnx", "the model");

        (await get.WaitAsync(PatientWaits.Guard)).Model.Should().Be(Path.Combine(Folder, "tagger_2.onnx"));
        _log.Line("A file of the tagger is damaged.").Detail.Should().Contain("tagger.onnx");

        // And the next run finds it there without a word to the queue.
        (await GetAsync()).Model.Should().Be(Path.Combine(Folder, "tagger_2.onnx"));
        _downloads.Added.Should().ContainSingle();
    }

    [Fact]
    public async Task AFileOfAnotherSize_IsFetchedAgain()
    {
        Put("tagger.onnx", "the mod");
        Put("tagger-tags.csv", "words");

        _files.BytesToFetch().Should().Be(9);
        var get = GetAsync();
        await Wait.Until(() => _progress.Count > 0, "the files to be asked for");
        Arrive(_model, "tagger_2.onnx", "the model");

        await get.WaitAsync(PatientWaits.Guard);
    }

    public static TheoryData<string, string> Ends => new()
    {
        { "cancelled", TaggerFiles.Cancelled },
        { "paused", TaggerFiles.Paused },
        { "failed", TaggerFiles.Failed },
        { "all paused", TaggerFiles.AllPaused },
    };

    [Theory]
    [MemberData(nameof(Ends))]
    public async Task ADownloadThatDoesNotCome_EndsTheWait_WithWhy(string what, string sentence)
    {
        var get = GetAsync();
        await Wait.Until(() => _progress.Count > 0, "the files to be asked for");

        switch (what)
        {
            case "cancelled":
                _downloads.Current = _downloads.Current with { Jobs = [.. _downloads.Current.Jobs.Where(j => j.Request.Key != _model.Key)] };
                _downloads.RaiseChanged();
                break;
            case "paused": Set(_model, j => j with { State = DownloadState.Paused }); break;
            case "failed": Set(_model, j => j with { State = DownloadState.Failed, Message = @"The folder X:\pictures cannot be written to." }); break;
            default: Set(_model, j => j, allPaused: true); break;
        }

        (await ((Func<Task>)(() => get.WaitAsync(PatientWaits.Guard))).Should().ThrowAsync<TaggerNotThereException>()).Which.Message.Should().Be(sentence);
        _downloads.ChangedListeners.Should().Be(0);
        _log.Line("The tagger did not arrive.").Detail.Should().Be(sentence);
    }

    // What arrived is not what the constants say: said, and not fetched in circles.
    [Fact]
    public async Task FilesThatArriveWrong_EndTheWait()
    {
        var get = GetAsync();
        await Wait.Until(() => _progress.Count > 0, "the files to be asked for");
        Arrive(_words, "tagger-tags.csv", "words");
        Arrive(_model, "tagger.onnx", "THE MODEL");

        (await ((Func<Task>)(() => get.WaitAsync(PatientWaits.Guard))).Should().ThrowAsync<TaggerNotThereException>()).Which.Message.Should().Be(TaggerFiles.Damaged);
        _downloads.Added.Should().ContainSingle();
    }

    [Fact]
    public async Task ADownloadThatWasPausedBefore_GoesOn()
    {
        var request = _model.Request(Folder);
        Put("tagger-tags.csv", "words");
        var paused = FakeDownloads.Job(request, DownloadState.Paused, done: 3);
        _downloads.Answer = _ => [paused];
        _downloads.Current = _downloads.Current with { Jobs = [paused] };
        _downloads.OnResume = _ => Set(_model, j => j with { State = DownloadState.Running });

        var get = GetAsync();
        await Wait.Until(() => _progress.Contains((3, 9)), "the download to go on");

        _downloads.Calls.Should().Equal(("Resume", paused.Id));
        Arrive(_model, "tagger.onnx", "the model");
        await get.WaitAsync(PatientWaits.Guard);
    }

    [Fact]
    public async Task AStop_PausesWhatIsBeingFetched()
    {
        using var stop = new CancellationTokenSource();
        var get = GetAsync(stop.Token);
        await Wait.Until(() => _progress.Count > 0, "the wait to begin");
        await stop.CancelAsync();

        await ((Func<Task>)(() => get.WaitAsync(PatientWaits.Guard))).Should().ThrowAsync<OperationCanceledException>();
        _downloads.Calls.Where(c => c.Call == "Pause").Should().BeEquivalentTo(_downloads.Current.Jobs.Select(j => ("Pause", j.Id))).And.HaveCount(2);
        _log.Line("Fetching the tagger: stopped after *");
    }

    // The Gallery and a dataset's check want them at the same time (#141).
    [Fact]
    public async Task OneOfTwoWhoGivesUp_PausesNothing_AndTheLastOneDoes()
    {
        _downloads.Answer = asked => [.. asked.Select(r => _downloads.Current.Jobs.FirstOrDefault(j => j.Request.Key == r.Key) ?? FakeDownloads.Job(r, DownloadState.Running))];
        _downloads.Current = _downloads.Current with { Jobs = [FakeDownloads.Job(_model.Request(Folder), DownloadState.Running), FakeDownloads.Job(_words.Request(Folder), DownloadState.Running)] };
        using CancellationTokenSource first = new(), second = new();
        var (began, alsoBegan) = (0, 0);
        var one = _files.GetAsync((_, _) => began++, first.Token);
        var other = _files.GetAsync((_, _) => alsoBegan++, second.Token);
        await Wait.Until(() => began > 0 && alsoBegan > 0, "both to wait");

        await first.CancelAsync();
        await ((Func<Task>)(() => one.WaitAsync(PatientWaits.Guard))).Should().ThrowAsync<OperationCanceledException>();
        _downloads.Calls.Should().NotContain(c => c.Call == "Pause");

        await second.CancelAsync();
        await ((Func<Task>)(() => other.WaitAsync(PatientWaits.Guard))).Should().ThrowAsync<OperationCanceledException>();
        _downloads.Calls.Count(c => c.Call == "Pause").Should().Be(2);
    }

    /// <summary>Holds each one that is about to say that it stopped until both are there.</summary>
    private sealed class BothAtOnce : ILogger<TaggerFiles>
    {
        private readonly Barrier _both = new(2);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (formatter(state, exception).Contains("stopped after")) _both.SignalAndWait(PatientWaits.Guard);
        }
    }

    // The small file fails: both learn it in the same moment, and the large one would go on for nobody.
    [Fact]
    public async Task TwoWhoGiveUpInTheSameMoment_PauseTheRest()
    {
        var files = new TaggerFiles(_downloads, Folder, _model, _words, new BothAtOnce());
        var (model, words) = (FakeDownloads.Job(_model.Request(Folder), DownloadState.Running), FakeDownloads.Job(_words.Request(Folder), DownloadState.Running));
        _downloads.Answer = asked => [.. asked.Select(r => r.Key == _model.Key ? model : words)];
        _downloads.Current = _downloads.Current with { Jobs = [model, words] };
        var (began, alsoBegan) = (0, 0);
        var one = files.GetAsync((_, _) => began++, CancellationToken.None);
        var other = files.GetAsync((_, _) => alsoBegan++, CancellationToken.None);
        await Wait.Until(() => began > 0 && alsoBegan > 0, "both to wait");

        Set(_words, j => j with { State = DownloadState.Failed });

        foreach (var get in new[] { one, other }) await ((Func<Task>)(() => get.WaitAsync(PatientWaits.Guard))).Should().ThrowAsync<TaggerNotThereException>();
        _downloads.Calls.Should().Contain(("Pause", model.Id));
    }

    // Review round 3: whatever goes wrong while it waits, nobody waits for the downloads any more. And why it went wrong is what is told,
    // also when they cannot be paused either.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnErrorNobodyExpected_PausesTheDownloads_AndIsTheOneThatIsTold(bool cannotBePaused)
    {
        if (cannotBePaused) _downloads.PauseError = new InvalidOperationException("the queue is gone");

        var get = () => _files.GetAsync((_, _) => throw new IOException("the page fell over"), CancellationToken.None);

        await get.Should().ThrowAsync<IOException>().WithMessage("the page fell over");
        _downloads.Calls.Where(c => c.Call == "Pause").Should().BeEquivalentTo(_downloads.Current.Jobs.Select(j => ("Pause", j.Id))).And.HaveCount(2);
        _log.Line("Fetching the tagger: failed after *").Detail.Should().Contain("the page fell over");
        _log.Messages.Count(m => m == "A download of the tagger could not be paused.").Should().Be(cannotBePaused ? 2 : 0);
        _downloads.ChangedListeners.Should().Be(0);
    }

    // Read from Hugging Face on 2026-12-24. Another revision is another model: what is written here belongs together.
    [Fact]
    public void TheRealFiles_AreOneFixedRevision()
    {
        TaggerModel.Model.Request("X:").Url.Should().Be("https://huggingface.co/SmilingWolf/wd-vit-tagger-v3/resolve/7f6b584d0bd3f55c4531f14ba3d4761b2bccdc0f/model.onnx");
        TaggerModel.Words.Request("X:").Url.Should().EndWith("/7f6b584d0bd3f55c4531f14ba3d4761b2bccdc0f/selected_tags.csv");
        (TaggerModel.Model.Size, TaggerModel.Words.Size).Should().Be((378_536_310, 308_468));
        new[] { TaggerModel.Model.Sha256, TaggerModel.Words.Sha256 }.Should().OnlyContain(h => h.Length == 64);
        TaggerModel.Model.Key.Should().NotBe(TaggerModel.Words.Key);
    }
}
