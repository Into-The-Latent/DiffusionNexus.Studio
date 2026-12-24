using System.Text;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;
using Wait = DiffusionNexus.Studio.Electron.Tests.Support.Wait;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery.Tagging;

/// <summary>The tagger's files on the real download queue (#82, review round 1): what the user does in the Downloads panel, and when.</summary>
public sealed class TaggerFilesOnTheQueueTests : IDisposable
{
    private const string Model = "the model";
    private const string Words = "words";

    private readonly GalleryFixture _fixture = new();
    private readonly FakeTransport _transport = new();
    private readonly TestLog _log = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero));
    private readonly List<long> _progress = [];
    private readonly DownloadQueue _queue;
    private readonly TaggerFiles _files;

    public TaggerFilesOnTheQueueTests()
    {
        _queue = new DownloadQueue(
            _transport, new FakeStudioSettingsStore(), new FakeKeys(), [new StudioToolHandler()],
            new DownloadsOptions(_fixture.PathOf("downloads.json")) { Clock = _clock, FreeSpace = _ => long.MaxValue / 4, Reachable = _ => true },
            _log.For<DownloadQueue>());
        _files = new TaggerFiles(_queue, Folder, File("model.onnx", "tagger.onnx", Model), File("tags.csv", "tagger-tags.csv", Words), _log.For<TaggerFiles>());
    }

    public void Dispose()
    {
        _queue.Dispose();
        _fixture.Dispose();
    }

    private string Folder => _fixture.PathOf("models", "tagger");

    private static TaggerFile File(string remote, string name, string content) =>
        new(remote, name, remote, Encoding.UTF8.GetByteCount(content), DiffusionNexus.Studio.Downloads.Tests.Support.Wait.Sha256(content));

    private Task<TaggerPaths> GetAsync(CancellationToken ct = default) => _files.GetAsync((there, _) =>
    {
        lock (_progress) _progress.Add(there);
    }, ct);

    /// <summary>So many bytes of the model are there, and the run has seen it.</summary>
    private async Task ModelIsAt(FakeFetch model, long bytes, long all, Task get)
    {
        // The queue says so twice a second at most.
        _clock.Advance(TimeSpan.FromSeconds(1));
        model.Progress.Report(new TransportProgress(bytes, Model.Length, 1));
        await Wait.Until(() =>
        {
            lock (_progress) return get.IsCompleted || _progress.Contains(all);
        }, $"{all} bytes in all");
    }

    private async Task<FakeFetch> FetchOf(string file, int number = 1)
    {
        FakeFetch? fetch = null;
        await Wait.Until(
            () => (fetch = _transport.Fetches.Where(f => f.Request.DestinationPath.EndsWith(file, StringComparison.Ordinal)).ElementAtOrDefault(number - 1)) is not null,
            $"fetch {number} of {file}");
        return fetch!;
    }

    private int Jobs => _queue.Current.Jobs.Count;

    private Task IsDone(string detail) =>
        Wait.Until(() => _queue.Current.Jobs.Any(j => j.Request.Detail == detail && j.State == DownloadState.Done && !j.HandingOver), $"{detail} to be done");

    [Fact]
    public async Task ClearList_WhileTheOtherFileStillLoads_EndsNothing()
    {
        var get = GetAsync();
        (await FetchOf("tagger-tags.csv")).Complete(Words);
        await IsDone("tags.csv");
        await _queue.ClearFinishedAsync();
        Jobs.Should().Be(1, "the tag list is out of the list");

        (await FetchOf("tagger.onnx")).Complete(Model);

        (await get.WaitAsync(PatientWaits.Guard)).Should().Be(new TaggerPaths(Path.Combine(Folder, "tagger.onnx"), Path.Combine(Folder, "tagger-tags.csv")));
        _transport.Fetches.Should().HaveCount(2);
    }

    // The model is 361 MB, and the queue says something twice a second.
    [Fact]
    public async Task AFileWhoseJobWent_IsLookedAtOnce_NotAtEveryNews()
    {
        var get = GetAsync();
        (await FetchOf("tagger-tags.csv")).Complete(Words);
        await IsDone("tags.csv");
        await _queue.ClearFinishedAsync();
        var model = await FetchOf("tagger.onnx");
        await ModelIsAt(model, 4, 9, get);

        // Whoever looks again now finds nothing.
        var (words, away) = (Path.Combine(Folder, "tagger-tags.csv"), Path.Combine(Folder, "away"));
        System.IO.File.Move(words, away);
        await ModelIsAt(model, 6, 11, get);
        get.IsCompleted.Should().BeFalse();
        System.IO.File.Move(away, words);

        model.Complete(Model);
        await get.WaitAsync(PatientWaits.Guard);
    }

    // It got another name because a damaged file had its own, and then its job went.
    [Fact]
    public async Task AFileWithASuffix_IsFoundWithoutItsJob()
    {
        Directory.CreateDirectory(Folder);
        System.IO.File.WriteAllText(Path.Combine(Folder, "tagger-tags.csv"), "w0rds");
        var get = GetAsync();
        var words = await FetchOf(".csv");
        words.Request.DestinationPath.Should().NotEndWith("tagger-tags.csv");
        words.Complete(Words);
        await IsDone("tags.csv");
        await _queue.ClearFinishedAsync();

        (await FetchOf("tagger.onnx")).Complete(Model);

        (await get.WaitAsync(PatientWaits.Guard)).Words.Should().Be(words.Request.DestinationPath);

        // Nor does the next run ask the queue for anything.
        await _queue.ClearFinishedAsync();
        (await GetAsync().WaitAsync(PatientWaits.Guard)).Words.Should().Be(words.Request.DestinationPath);
        Jobs.Should().Be(0);
    }

    [Fact]
    public async Task ADownloadThatIsRemoved_IsStillCancelled()
    {
        var get = GetAsync();
        await FetchOf("tagger.onnx");

        await _queue.RemoveAsync(_queue.Current.Jobs.Single(j => j.Request.Detail == "model.onnx").Id);

        (await ((Func<Task>)(() => get.WaitAsync(PatientWaits.Guard))).Should().ThrowAsync<TaggerNotThereException>()).Which.Message.Should().Be(TaggerFiles.Cancelled);
    }

    // Review round 2: a virus scanner or a backup had the file, which counted as damaged, and 361 MB were fetched into a second file.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileAnotherProgramHolds_IsNotFetchedAgain(bool isCleared)
    {
        var get = GetAsync();
        (await FetchOf("tagger-tags.csv")).Complete(Words);
        (await FetchOf("tagger.onnx")).Complete(Model);
        var paths = await get.WaitAsync(PatientWaits.Guard);
        if (isCleared) await _queue.ClearFinishedAsync();

        using (new FileStream(paths.Model, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            (await ((Func<Task>)(() => GetAsync().WaitAsync(PatientWaits.Guard))).Should().ThrowAsync<TaggerNotThereException>()).Which.Message.Should().Be(TaggerFiles.Held);
            _files.BytesToFetch().Should().Be(0, "it is there");
        }

        Jobs.Should().Be(isCleared ? 0 : 2);
        _transport.Fetches.Should().HaveCount(2);
        Directory.GetFiles(Folder).Should().BeEquivalentTo(paths.Model, paths.Words);
        TaggerFiles.Held.Should().EndWith("Try again; the console says which file.");
        _log.Line("A file of the tagger cannot be read right now.").Detail.Should().Contain(paths.Model, "and so it does");
        _log.NoMessageHolds("tagger.onnx");

        (await GetAsync().WaitAsync(PatientWaits.Guard)).Should().Be(paths, "the next try finds it");
    }

    // Review round 2: 361 MB went on arriving for a run that had ended.
    [Fact]
    public async Task WhenOneFileIsCancelled_TheOtherOnePauses_AndTheNextStartFetchesBoth()
    {
        var get = GetAsync();
        var model = await FetchOf("tagger.onnx");
        await FetchOf("tagger-tags.csv");
        await _queue.RemoveAsync(_queue.Current.Jobs.Single(j => j.Request.Detail == "tags.csv").Id);
        await ((Func<Task>)(() => get.WaitAsync(PatientWaits.Guard))).Should().ThrowAsync<TaggerNotThereException>();

        await Wait.Until(() => model.Token.IsCancellationRequested, "the model to be told to stop");
        await Wait.Until(() => _queue.Current.Jobs.Single().State == DownloadState.Paused, "the model to pause");

        var again = GetAsync();
        (await FetchOf("tagger.onnx", number: 2)).Complete(Model);
        (await FetchOf("tagger-tags.csv", number: 2)).Complete(Words);
        await again.WaitAsync(PatientWaits.Guard);
    }

    // The queue says of a transfer that is still ending that it runs. It ended as paused, and the new run with it.
    [Fact]
    public async Task AStart_WhileTheOldTransferIsStillEnding_GoesOn()
    {
        Directory.CreateDirectory(Folder);
        System.IO.File.WriteAllText(Path.Combine(Folder, "tagger-tags.csv"), Words);
        var ends = new TaskCompletionSource();
        _transport.CancelsWaitFor = ends.Task;
        using var stop = new CancellationTokenSource();
        var first = GetAsync(stop.Token);
        var old = await FetchOf("tagger.onnx");
        await stop.CancelAsync();
        await ((Func<Task>)(() => first.WaitAsync(PatientWaits.Guard))).Should().ThrowAsync<OperationCanceledException>();
        old.Token.IsCancellationRequested.Should().BeTrue();
        _queue.Current.Jobs.Single().State.Should().Be(DownloadState.Running, "it is still ending");

        var second = GetAsync();
        await Wait.Until(() => second.IsCompleted || _log.Messages.Contains("A download goes on"), "the queue to be told to go on");
        ends.SetResult();
        (await FetchOf("tagger.onnx", number: 2)).Complete(Model);

        (await second.WaitAsync(PatientWaits.Guard)).Model.Should().Be(Path.Combine(Folder, "tagger.onnx"));
    }
}
