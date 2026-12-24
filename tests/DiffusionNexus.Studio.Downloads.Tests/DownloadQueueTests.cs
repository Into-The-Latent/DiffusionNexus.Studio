using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;
using DiffusionNexus.Studio.Data.Library;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>
/// The queue against a transport the test holds, in a temp folder that stands for Studio's data folder and a LoRA folder.
/// Nothing here opens a connection.
/// </summary>
public sealed partial class DownloadQueueTests : IDisposable
{
    private const long MB = 1024 * 1024;

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"dn-studio-downloads-{Guid.NewGuid():N}");
    private readonly FakeTransport _transport = new();
    private readonly FakeKeys _keys = new();
    private readonly FakeHandler _handler = new();
    private readonly FakeClock _clock = new();
    private readonly List<DownloadQueue> _queues = [];
    private readonly DiffusionNexus.Studio.Tests.Support.TestLog _log = new();

    private int _limit = 2;
    private Func<string, long?> _freeSpace = _ => 1_000_000 * MB;
    private Func<string, bool> _reachable = _ => true;
    private Action<string>? _saved;
    private Action<string>? _beforeSave;

    // Set by a test that moves the queue's waits by hand (#102); else they pass by themselves, whatever _clock says.
    private TimeProvider? _otherClock;

    // Short in tests: a held file is read again ten times this far apart before it counts as "in use".
    private TimeSpan _heldRetry = TimeSpan.FromMilliseconds(20);

    public DownloadQueueTests()
    {
        Directory.CreateDirectory(DataFolder);
        Directory.CreateDirectory(Loras);
    }

    public void Dispose()
    {
        _transport.DiskGate?.Set(); // a test that failed leaves no thread waiting
        foreach (var queue in _queues)
            queue.Dispose();

        // Switched on for the whole project (DiskUnderLockGuard): no queue asked the disk while it held its lock.
        DiskUnderLockGuard.AssertNone();

        // Whatever a test does, no line of the log names a download outside its detail (#99).
        if (_log.Log.Lines.Count > 0) _log.NoMessageHolds("Plastic", ".safetensors", "civitai");

        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string DataFolder => Path.Combine(_root, "data");

    private string Loras => Path.Combine(_root, "loras");

    private string ListFile => Path.Combine(DataFolder, "downloads.json");

    private DownloadQueue Queue(FakeTransport? transport = null, string? listFile = null)
    {
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new SettingsLoad(new StudioSettings(UpdateChannel.Stable, DownloadsAtOnce: _limit), WasReset: false));

        var queue = new DownloadQueue(transport ?? _transport, settings.Object, _keys, [_handler], new DownloadsOptions(listFile ?? ListFile)
        {
            Clock = _otherClock ?? _clock,
            FreeSpace = path => _freeSpace(path),
            Reachable = path => _reachable(path),
            Saved = path => _saved?.Invoke(path),
            BeforeSave = path => _beforeSave?.Invoke(path),
            HeldFileRetry = _heldRetry,
        }, _log.For<DownloadQueue>());
        _queues.Add(queue);
        return queue;
    }

    private async Task<DownloadQueue> StartedQueue(FakeTransport? transport = null, string? listFile = null)
    {
        var queue = Queue(transport, listFile);
        await queue.StartAsync();
        return queue;
    }

    private DownloadRequest Request(
        string key = "civitai:file:1",
        string fileName = "toy.safetensors",
        DownloadAuth auth = DownloadAuth.None,
        long? size = 10 * MB,
        string? sha256 = null,
        string? suffix = null,
        string? folder = null) => new()
        {
            Key = key,
            Title = "Plastic Toy World",
            Detail = "v2.0 · Krea 2",
            Kind = DownloadKind.Lora,
            Url = $"https://civitai.com/api/download/models/{key.GetHashCode() & 0xFFFF}",
            Auth = auth,
            FileName = fileName,
            TargetDirectory = folder ?? Loras,
            SizeBytes = size,
            Sha256 = sha256,
            CollisionSuffix = suffix,
            AskedBy = "a link",
        };

    private static DownloadJob Job(IDownloads queue, string key) => queue.Current.Jobs.Single(j => j.Request.Key == key);

    private static Task StateIs(IDownloads queue, string key, DownloadState state) =>
        Wait.Until(() => queue.Current.Jobs.Any(j => j.Request.Key == key && j.State == state), $"{key} to be {state}");

    // ---- Adding and starting ----

    [Fact]
    public async Task Add_StartsAtOnce_UpToTheLimit()
    {
        var queue = await StartedQueue();

        await queue.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors"), Request("c", "c.safetensors")]);

        await _transport.FetchNumberAsync(2);
        await StateIs(queue, "b", DownloadState.Running);
        await Task.Delay(50);
        _transport.Fetches.Should().HaveCount(2);
        Job(queue, "c").State.Should().Be(DownloadState.Queued);
        queue.Current.Jobs.Select(j => j.Request.Key).Should().Equal("a", "b", "c");
    }

    [Fact]
    public async Task Add_TheSameKeyTwice_IsOneJob()
    {
        var queue = await StartedQueue();

        var first = await queue.AddAsync([Request()]);
        var second = await queue.AddAsync([Request()]);

        second.Single().Id.Should().Be(first.Single().Id);
        queue.Current.Jobs.Should().ContainSingle();
    }

    [Fact]
    public async Task Add_TheSameKeyFromTwoThreads_IsOneJob()
    {
        var queue = await StartedQueue();

        var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => queue.AddAsync([Request()]))));

        answers.Select(a => a.Single().Id).Distinct().Should().ContainSingle();
        queue.Current.Jobs.Should().ContainSingle();
    }

    [Fact]
    public async Task Add_AFailedKey_QueuesItAgain()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request()]);
        (await _transport.FetchNumberAsync(1)).Fail(status: 404);
        await StateIs(queue, "civitai:file:1", DownloadState.Failed);

        var again = await queue.AddAsync([Request()]);

        await _transport.FetchNumberAsync(2);
        again.Single().Id.Should().Be(queue.Current.Jobs.Single().Id);
        queue.Current.Jobs.Should().ContainSingle();
    }

    [Fact]
    public async Task Add_ADoneKeyWhoseFileIsGone_IsANewJob()
    {
        var queue = await StartedQueue();
        var first = (await queue.AddAsync([Request()])).Single();
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, "civitai:file:1", DownloadState.Done);

        // While the file is there, the done job is the answer.
        (await queue.AddAsync([Request()])).Single().Id.Should().Be(first.Id);

        File.Delete(Job(queue, "civitai:file:1").FinalPath!);
        var second = (await queue.AddAsync([Request()])).Single();

        second.Id.Should().NotBe(first.Id);
        await _transport.FetchNumberAsync(2);
        queue.Current.Jobs.Should().ContainSingle(j => j.Request.Key == "civitai:file:1");
    }

    [Fact]
    public async Task Finishing_StartsTheNext_InOrder()
    {
        _limit = 1;
        var queue = await StartedQueue();
        await queue.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors"), Request("c", "c.safetensors")]);

        (await _transport.FetchNumberAsync(1)).Complete();
        var second = await _transport.FetchNumberAsync(2);

        second.Request.DestinationPath.Should().EndWith("b.safetensors");
        Job(queue, "c").State.Should().Be(DownloadState.Queued);
    }

    [Fact]
    public async Task Pause_KeepsThePart_AndFreesTheSlot()
    {
        _limit = 1;
        var queue = await StartedQueue();
        var jobs = await queue.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors")]);
        await _transport.FetchNumberAsync(1);

        queue.Pause(jobs[0].Id);

        await StateIs(queue, "a", DownloadState.Paused);
        (await _transport.FetchNumberAsync(2)).Request.DestinationPath.Should().EndWith("b.safetensors");
        _transport.Deleted.Should().BeEmpty();
    }

    [Fact]
    public async Task Resume_GoesOn()
    {
        _limit = 1;
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        var first = await _transport.FetchNumberAsync(1);
        queue.Pause(job.Id);
        await StateIs(queue, "civitai:file:1", DownloadState.Paused);

        queue.Resume(job.Id);

        var second = await _transport.FetchNumberAsync(2);
        second.Request.DestinationPath.Should().Be(first.Request.DestinationPath, "it goes on from its part");
        await StateIs(queue, "civitai:file:1", DownloadState.Running);
    }

    [Fact]
    public async Task PauseAll_StopsEverything_AndNewJobsWait()
    {
        _limit = 1;
        var queue = await StartedQueue();
        await queue.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors")]);
        await _transport.FetchNumberAsync(1);

        queue.PauseAll();
        await StateIs(queue, "a", DownloadState.Paused);
        await queue.AddAsync([Request("c", "c.safetensors")]);
        await Task.Delay(50);

        queue.Current.AllPaused.Should().BeTrue();
        _transport.Fetches.Should().HaveCount(1);
        Job(queue, "b").State.Should().Be(DownloadState.Paused);
        Job(queue, "c").State.Should().Be(DownloadState.Queued);
    }

    [Fact]
    public async Task ResumeAll_StartsAgain()
    {
        _limit = 1;
        var queue = await StartedQueue();
        await queue.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors")]);
        await _transport.FetchNumberAsync(1);
        queue.PauseAll();
        await StateIs(queue, "a", DownloadState.Paused);

        queue.ResumeAll();

        (await _transport.FetchNumberAsync(2)).Request.DestinationPath.Should().EndWith("a.safetensors");
        queue.Current.AllPaused.Should().BeFalse();
        Job(queue, "b").State.Should().Be(DownloadState.Queued);
    }

    [Fact]
    public async Task Remove_CancelsAndDeletesThePart()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        var fetch = await _transport.FetchNumberAsync(1);

        await queue.RemoveAsync(job.Id);

        fetch.Token.IsCancellationRequested.Should().BeTrue();
        _transport.Deleted.Should().Equal(fetch.Request.DestinationPath);
        queue.Current.Jobs.Should().BeEmpty();
    }

    [Fact]
    public async Task Remove_WhileThePartIsStillHeld_TriesAgain()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        var fetch = await _transport.FetchNumberAsync(1);
        _transport.DeleteFailures = 2;

        await queue.RemoveAsync(job.Id);

        _transport.Deleted.Should().Equal(fetch.Request.DestinationPath);
        queue.Current.Jobs.Should().BeEmpty();
    }

    [Fact]
    public async Task Remove_WhenThePartCannotBeDeleted_KeepsTheJob_AndSaysSo()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        await _transport.FetchNumberAsync(1);
        _transport.DeleteFailures = int.MaxValue;

        await queue.RemoveAsync(job.Id);

        var kept = Job(queue, "civitai:file:1");
        (kept.State, kept.Failure).Should().Be((DownloadState.Failed, DownloadFailureKind.Other));
        kept.Message.Should().Be("The download was stopped, but what had arrived could not be deleted: This file is still being downloaded. \"Remove\" tries again.");
    }

    [Fact]
    public async Task ClearFinished_KeepsTheRest()
    {
        _limit = 1;
        var queue = await StartedQueue();
        await queue.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors")]);
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(queue, "a", DownloadState.Done);

        await queue.ClearFinishedAsync();

        queue.Current.Jobs.Select(j => j.Request.Key).Should().Equal("b");
        File.Exists(Path.Combine(Loras, "a.safetensors")).Should().BeTrue("clearing the list never deletes a file");
    }

    [Fact]
    public async Task Limit_ChangedInSettings_AppliesToTheNextStart()
    {
        _limit = 1;
        var queue = await StartedQueue();
        await queue.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors"), Request("c", "c.safetensors")]);
        var first = await _transport.FetchNumberAsync(1);

        _limit = 2;
        first.Complete();

        await _transport.FetchNumberAsync(3);
        _transport.Open.Should().HaveCount(2);
    }

    // ---- After a restart ----

    [Fact]
    public async Task Restart_RunningBecomesQueued_AndGoesOn()
    {
        var before = await StartedQueue();
        await before.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors")]);
        var a = await _transport.FetchNumberAsync(1);
        await _transport.FetchNumberAsync(2);

        // As if Studio was killed: the first queue never ends its transfers; a second one reads the same file.
        var transport = new FakeTransport();
        var after = Queue(transport);
        await after.StartAsync();

        await transport.FetchNumberAsync(2);
        transport.Fetches.Should().Contain(f => f.Request.DestinationPath == a.Request.DestinationPath, "it continues into the same part");
        transport.Fetches.Select(f => Path.GetFileName(f.Request.DestinationPath)).Should().BeEquivalentTo("a.safetensors", "b.safetensors");
        after.Current.Jobs.Should().HaveCount(2).And.OnlyContain(j => j.State == DownloadState.Running);
    }

    [Fact]
    public async Task Restart_PausedStaysPaused()
    {
        var before = await StartedQueue();
        var job = (await before.AddAsync([Request()])).Single();
        await _transport.FetchNumberAsync(1);
        before.Pause(job.Id);
        await StateIs(before, "civitai:file:1", DownloadState.Paused);
        // The state is published before it is saved: the next start reads the disk.
        await Wait.Until(() => ListText().Contains("\"Paused\""), "the pause to be saved");

        var transport = new FakeTransport();
        var after = await StartedQueue(transport);
        await Task.Delay(50);

        Job(after, "civitai:file:1").State.Should().Be(DownloadState.Paused);
        transport.Fetches.Should().BeEmpty();
    }

    [Fact]
    public async Task Restart_AllPausedIsRemembered()
    {
        var before = await StartedQueue();
        await before.AddAsync([Request()]);
        await _transport.FetchNumberAsync(1);
        before.PauseAll();
        await StateIs(before, "civitai:file:1", DownloadState.Paused);

        var transport = new FakeTransport();
        var after = await StartedQueue(transport);
        await after.AddAsync([Request("new", "new.safetensors")]);
        await Task.Delay(50);

        after.Current.AllPaused.Should().BeTrue();
        transport.Fetches.Should().BeEmpty();
    }

    [Fact]
    public async Task Restart_BytesDoneComeFromThePart()
    {
        var before = await StartedQueue();
        var job = (await before.AddAsync([Request()])).Single();
        var fetch = await _transport.FetchNumberAsync(1);
        before.Pause(job.Id);
        await StateIs(before, "civitai:file:1", DownloadState.Paused);

        var transport = new FakeTransport();
        transport.Partials[fetch.Request.DestinationPath] = 4321;
        var after = await StartedQueue(transport);

        Job(after, "civitai:file:1").BytesDone.Should().Be(4321);
    }

    // ---- The file ----

    [Fact]
    public async Task TheFile_IsWrittenAtomically()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request("a", "a.safetensors")]);
        await _transport.FetchNumberAsync(1);
        var before = await SettledListAsync();

        // Another program holds the file without letting it be replaced: the write fails, and the old file stays whole.
        using (new FileStream(ListFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await queue.AddAsync([Request("b", "b.safetensors")]);
            await _transport.FetchNumberAsync(2);
            File.ReadAllText(ListFile).Should().Be(before);
        }

        // The next change writes it whole again, and nothing is left beside it.
        queue.PauseAll();
        await StateIs(queue, "a", DownloadState.Paused);
        await StateIs(queue, "b", DownloadState.Paused);
        // The last change's write is the one that holds both as paused.
        await Wait.Until(() => (ReadPatiently(ListFile) ?? "").Split("\"Paused\"").Length == 3, "the list to be written again");
        // A later save (each run's end saves too) may be writing its temp file this moment: nothing stays once it ended.
        await Wait.Until(() => !File.Exists(ListFile + ".tmp"), "the last save to end");
        Directory.GetFiles(DataFolder).Select(Path.GetFileName).Should().Equal("downloads.json");
        JsonNode.Parse(await SettledListAsync()).Should().NotBeNull();
    }

    [Fact]
    public async Task TheFile_Unreadable_IsSetAside_AndTheQueueIsEmpty()
    {
        File.WriteAllText(ListFile, "{ not json");

        var queue = await StartedQueue();

        queue.Current.Jobs.Should().BeEmpty();
        queue.Current.Notice.Should().Be("The list of downloads could not be read and was set aside.");
        File.ReadAllText(ListFile + ".unreadable").Should().Be("{ not json");
    }

    [Fact]
    public async Task TheFile_OfANewerFormat_IsSetAside_NeverOverwritten()
    {
        File.WriteAllText(ListFile, """{"format":99,"jobs":[]}""");
        File.WriteAllText(ListFile + ".unreadable", "an older one");

        var queue = await StartedQueue();
        await queue.AddAsync([Request()]);

        queue.Current.Notice.Should().NotBeNull();
        File.ReadAllText(ListFile + ".unreadable").Should().Be("an older one");
        File.ReadAllText(ListFile + ".unreadable.2").Should().Be("""{"format":99,"jobs":[]}""");
    }

    [Fact]
    public async Task TheFile_HoldsNoKey()
    {
        const string key = "fixture-secret-civitai-key-1234";
        _keys.Civitai = key;
        var queue = await StartedQueue();

        await queue.AddAsync([Request(auth: DownloadAuth.Civitai)]);
        var fetch = await _transport.FetchNumberAsync(1);
        fetch.Request.BearerToken.Should().Be(key);
        fetch.Complete();
        await StateIs(queue, "civitai:file:1", DownloadState.Done);

        // The last save may still be on its way (its temp file is not shared while it is written).
        await Wait.Until(() => !File.Exists(ListFile + ".tmp"), "the last save to end");
        // A later save may replace the list while it is read: each file is read again for a moment (one that went was a
        // save's temp file).
        foreach (var file in Directory.GetFiles(_root, "*", SearchOption.AllDirectories))
            (ReadPatiently(file) ?? "").Should().NotContain(key, $"{file} must not hold the key");
        queue.Current.ToString().Should().NotContain(key);
    }

    // ---- Names ----

    [Theory]
    [InlineData(@"..\x.safetensors", "x.safetensors")]
    [InlineData("a/b.safetensors", "b.safetensors")]
    [InlineData("CON.safetensors", "_CON.safetensors")]
    [InlineData("com1.safetensors", "_com1.safetensors")]
    [InlineData("x. ", "x")]
    [InlineData("a<b>.safetensors", "a_b_.safetensors")]
    [InlineData("", "download")]
    [InlineData("..", "download")]
    public void Name_IsMadeSafe(string name, string safe) => DownloadNames.Safe(name).Should().Be(safe);

    [Fact]
    public async Task Name_LeavingTheFolder_NeverWritesOutside()
    {
        var queue = await StartedQueue();

        await queue.AddAsync([Request(fileName: @"..\..\evil.safetensors")]);

        var fetch = await _transport.FetchNumberAsync(1);
        Path.GetDirectoryName(fetch.Request.DestinationPath).Should().Be(Loras);
        Path.GetFileName(fetch.Request.DestinationPath).Should().Be("evil.safetensors");
    }

    [Fact]
    public async Task Name_TakenBySameContent_IsDone_WithoutATransfer_AndTheHandlerRuns()
    {
        File.WriteAllText(Path.Combine(Loras, "V1.safetensors"), "mine");
        var queue = await StartedQueue();

        await queue.AddAsync([Request(fileName: "V1.safetensors", sha256: Wait.Sha256("mine").ToLowerInvariant(), suffix: "3204603")]);

        await StateIs(queue, "civitai:file:1", DownloadState.Done);
        _transport.Fetches.Should().BeEmpty();
        Job(queue, "civitai:file:1").FinalPath.Should().Be(Path.Combine(Loras, "V1.safetensors"));
        _handler.Arrived.Should().ContainSingle().Which.FinalPath.Should().Be(Path.Combine(Loras, "V1.safetensors"));
    }

    [Fact]
    public async Task Name_TakenByOtherContent_GetsTheSuffix()
    {
        File.WriteAllText(Path.Combine(Loras, "V1.safetensors"), "someone else's");
        var queue = await StartedQueue();

        await queue.AddAsync([Request(fileName: "V1.safetensors", sha256: Wait.Sha256("mine"), suffix: "3204603")]);

        (await _transport.FetchNumberAsync(1)).Request.DestinationPath.Should().Be(Path.Combine(Loras, "V1_3204603.safetensors"));
        File.ReadAllText(Path.Combine(Loras, "V1.safetensors")).Should().Be("someone else's");
    }

    [Fact]
    public async Task Name_NoSuffix_WalksNumbers()
    {
        File.WriteAllText(Path.Combine(Loras, "V1.safetensors"), "first");
        File.WriteAllText(Path.Combine(Loras, "V1_2.safetensors"), "second");
        var queue = await StartedQueue();

        await queue.AddAsync([Request(fileName: "V1.safetensors")]);

        (await _transport.FetchNumberAsync(1)).Request.DestinationPath.Should().Be(Path.Combine(Loras, "V1_3.safetensors"));
    }

    [Fact]
    public async Task Name_TwoJobsWithOneName_GetTwoFiles()
    {
        var queue = await StartedQueue();

        await queue.AddAsync([Request("a", "V1.safetensors", suffix: "11"), Request("b", "V1.safetensors", suffix: "22")]);

        await _transport.FetchNumberAsync(2);
        // Whichever job picks first gets the plain name; the other its own suffix, never the same file.
        _transport.Fetches.Select(f => Path.GetFileName(f.Request.DestinationPath)).Should().OnlyHaveUniqueItems().And.Contain("V1.safetensors");
        Path.GetFileName(Job(queue, "a").FinalPath).Should().BeOneOf("V1.safetensors", "V1_11.safetensors");
        Path.GetFileName(Job(queue, "b").FinalPath).Should().BeOneOf("V1.safetensors", "V1_22.safetensors");
    }

    // ---- Before a transfer ----

    [Fact]
    public async Task NoSpace_Fails_WithTheSentence()
    {
        _freeSpace = _ => 100 * MB;
        var queue = await StartedQueue();

        await queue.AddAsync([Request(size: 1024 * MB)]);

        await StateIs(queue, "civitai:file:1", DownloadState.Failed);
        var job = Job(queue, "civitai:file:1");
        job.Failure.Should().Be(DownloadFailureKind.NoSpace);
        var letter = Path.GetPathRoot(Loras)!.TrimEnd('\\', ':');
        job.Message.Should().Be($"Not enough room on {letter}: 1.2 GB needed, 100.0 MB free.");
        _transport.Fetches.Should().BeEmpty();
    }

    [Fact]
    public async Task SpaceUnknown_Runs()
    {
        _freeSpace = _ => null;
        var queue = await StartedQueue();

        await queue.AddAsync([Request(size: 1024 * MB)]);

        await _transport.FetchNumberAsync(1);
    }

    [Fact]
    public async Task FolderCannotBeMade_Fails()
    {
        var blocker = Path.Combine(_root, "a-file");
        File.WriteAllText(blocker, "not a folder");
        var folder = Path.Combine(blocker, "loras");
        var queue = await StartedQueue();

        await queue.AddAsync([Request(folder: folder)]);

        await StateIs(queue, "civitai:file:1", DownloadState.Failed);
        Job(queue, "civitai:file:1").Failure.Should().Be(DownloadFailureKind.FolderUnusable);
        Job(queue, "civitai:file:1").Message.Should().Be($"The folder {folder} cannot be written to.");
    }

    // ---- Results ----

    [Fact]
    public async Task Status401_NoKey_IsNeedsKey()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request(auth: DownloadAuth.Civitai)]);

        (await _transport.FetchNumberAsync(1)).Fail(status: 401);

        await StateIs(queue, "civitai:file:1", DownloadState.Failed);
        Job(queue, "civitai:file:1").Failure.Should().Be(DownloadFailureKind.NeedsKey);
        Job(queue, "civitai:file:1").Message.Should().Be("Civitai wants a key for this download. Add one in Settings.");
    }

    [Fact]
    public async Task Status403_WithKey_IsRefused()
    {
        _keys.Civitai = "fixture-key";
        var queue = await StartedQueue();
        await queue.AddAsync([Request(auth: DownloadAuth.Civitai)]);

        (await _transport.FetchNumberAsync(1)).Fail(status: 403);

        await StateIs(queue, "civitai:file:1", DownloadState.Failed);
        Job(queue, "civitai:file:1").Failure.Should().Be(DownloadFailureKind.Refused);
        Job(queue, "civitai:file:1").Message.Should().Be("Civitai refused this download. It may be in early access, paid, or need a membership.");
    }

    [Fact]
    public async Task Status401_HuggingFace_NamesHuggingFace()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request(auth: DownloadAuth.HuggingFace)]);

        (await _transport.FetchNumberAsync(1)).Fail(status: 401);

        await StateIs(queue, "civitai:file:1", DownloadState.Failed);
        Job(queue, "civitai:file:1").Message.Should().Be("Hugging Face wants a key for this download. Add one in Settings.");
    }

    [Fact]
    public async Task Status404_IsGone()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request()]);

        (await _transport.FetchNumberAsync(1)).Fail(status: 404);

        await StateIs(queue, "civitai:file:1", DownloadState.Failed);
        Job(queue, "civitai:file:1").Failure.Should().Be(DownloadFailureKind.Gone);
        Job(queue, "civitai:file:1").Message.Should().Be("This file is no longer there.");
    }

    [Fact]
    public async Task WrongHash_IsDamaged()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request(sha256: Wait.Sha256("mine"))]);

        (await _transport.FetchNumberAsync(1)).Fail(TransportOutcome.HashMismatch, partialKept: false);

        await StateIs(queue, "civitai:file:1", DownloadState.Failed);
        Job(queue, "civitai:file:1").Failure.Should().Be(DownloadFailureKind.Damaged);
        Job(queue, "civitai:file:1").Message.Should().Be("The file arrived damaged and was removed. \"Try again\" downloads it again.");
    }

    [Fact]
    public async Task ConnectionLost_KeepsThePart_AndTryAgainGoesOn()
    {
        var queue = await StartedQueue();
        var job = (await queue.AddAsync([Request()])).Single();
        var first = await _transport.FetchNumberAsync(1);
        _transport.Partials[first.Request.DestinationPath] = 500;

        first.Fail(partialKept: true);

        await StateIs(queue, "civitai:file:1", DownloadState.Failed);
        Job(queue, "civitai:file:1").Failure.Should().Be(DownloadFailureKind.Connection);
        Job(queue, "civitai:file:1").Message.Should().Be("The connection broke off at 500 B. What is there is kept; \"Try again\" goes on from it.");
        _transport.Deleted.Should().BeEmpty();

        queue.Resume(job.Id);

        (await _transport.FetchNumberAsync(2)).Request.DestinationPath.Should().Be(first.Request.DestinationPath);
    }

    [Fact]
    public async Task TheFolderWentAway_DuringTheTransfer_IsFolderUnusable()
    {
        var folder = Path.Combine(_root, "removable");
        var queue = await StartedQueue();
        await queue.AddAsync([Request(folder: folder)]);
        var fetch = await _transport.FetchNumberAsync(1);

        Directory.Delete(folder, recursive: true);
        File.WriteAllText(folder, "a file where the folder was");
        fetch.Fail(partialKept: true, error: "Could not find a part of the path.");

        await StateIs(queue, "civitai:file:1", DownloadState.Failed);
        Job(queue, "civitai:file:1").Failure.Should().Be(DownloadFailureKind.FolderUnusable);
    }

    [Fact]
    public async Task TheKey_IsReadWhenTheTransferStarts()
    {
        _limit = 1;
        var queue = await StartedQueue();
        await queue.AddAsync([Request("a", "a.safetensors"), Request("b", "b.safetensors", auth: DownloadAuth.Civitai)]);
        var first = await _transport.FetchNumberAsync(1);
        first.Request.BearerToken.Should().BeNull("a request without Auth never gets a key");

        _keys.Civitai = "fixture-saved-later";
        first.Complete();

        (await _transport.FetchNumberAsync(2)).Request.BearerToken.Should().Be("fixture-saved-later");
    }

    // ---- The handler, the events ----

    [Fact]
    public async Task Handler_RunsAfterTheFileIsThere_WithTheHash()
    {
        var queue = await StartedQueue();
        await queue.AddAsync([Request(sha256: Wait.Sha256("the bytes"))]);

        (await _transport.FetchNumberAsync(1)).Complete("the bytes");

        await StateIs(queue, "civitai:file:1", DownloadState.Done);
        var arrived = _handler.Arrived.Should().ContainSingle().Subject;
        arrived.FileWasThere.Should().BeTrue();
        arrived.Sha256.Should().Be(Wait.Sha256("the bytes"));
        arrived.FinalPath.Should().Be(Path.Combine(Loras, "toy.safetensors"));
        Job(queue, "civitai:file:1").Message.Should().BeNull();
        Job(queue, "civitai:file:1").FinishedAt.Should().Be(_clock.GetUtcNow());
    }

    [Fact]
    public async Task Handler_Throws_TheJobIsStillDone_WithAMessage()
    {
        _handler.Throws = new LibraryNotOpenException("Studio's library is still opening.");
        var queue = await StartedQueue();
        await queue.AddAsync([Request()]);

        (await _transport.FetchNumberAsync(1)).Complete();

        await StateIs(queue, "civitai:file:1", DownloadState.Done);
        Job(queue, "civitai:file:1").Message.Should().Be("The file is saved, but Studio could not finish with it: Studio's library is still opening.");
    }

    [Fact]
    public async Task Handler_Answered_ASentence_RunsAgainAtTheNextStart()
    {
        _handler.Answer = "The file is saved, but Studio could not add it to the library: it is still opening.";
        var before = await StartedQueue();
        await before.AddAsync([Request()]);
        (await _transport.FetchNumberAsync(1)).Complete();
        await StateIs(before, "civitai:file:1", DownloadState.Done);
        Job(before, "civitai:file:1").Message.Should().Be(_handler.Answer);

        _handler.Answer = null;
        var after = await StartedQueue(new FakeTransport());

        await Wait.Until(() => _handler.Arrived.Count == 2, "the handler to run again");
        await Wait.Until(() => Job(after, "civitai:file:1").Message is null, "the message to go");
    }

    [Fact]
    public async Task Progress_IsRaisedAtMostTwiceASecond()
    {
        var queue = await StartedQueue();
        var raised = 0;
        queue.Progressed += () => Interlocked.Increment(ref raised);
        await queue.AddAsync([Request()]);
        var fetch = await _transport.FetchNumberAsync(1);

        for (var i = 1; i <= 10; i++)
            fetch.Progress.Report(new TransportProgress(i * MB, 10 * MB, 2 * MB));
        await Wait.Until(() => Job(queue, "civitai:file:1").BytesDone == 10 * MB, "the bytes to count");
        var inOneMoment = raised;

        _clock.Advance(TimeSpan.FromMilliseconds(500));
        fetch.Progress.Report(new TransportProgress(10 * MB, 10 * MB, 2 * MB));
        await Wait.Until(() => raised == inOneMoment + 1, "one more event half a second later");

        inOneMoment.Should().Be(1);
        Job(queue, "civitai:file:1").BytesTotal.Should().Be(10 * MB);
        Job(queue, "civitai:file:1").BytesPerSecond.Should().Be(2 * MB);
    }

    [Fact]
    public async Task Changed_IsRaisedForEveryStateChange()
    {
        var queue = await StartedQueue();
        var states = new System.Collections.Concurrent.ConcurrentQueue<DownloadState>();
        queue.Changed += () =>
        {
            if (queue.Current.Jobs.FirstOrDefault() is { } job)
                states.Enqueue(job.State);
        };

        var added = (await queue.AddAsync([Request()])).Single();
        var fetch = await _transport.FetchNumberAsync(1);
        queue.Pause(added.Id);
        // Waits for the event, not for the state: the state is published before the list is saved, and the event comes
        // after the save. A Resume in between would make the event read "Queued" (a cold first save takes ~300 ms).
        await Wait.Until(() => states.Contains(DownloadState.Paused), "the event that says paused");
        queue.Resume(added.Id);
        (await _transport.FetchNumberAsync(2)).Complete();
        await Wait.Until(() => states.Contains(DownloadState.Done), "the event that says done");

        states.Distinct().Should().Equal(DownloadState.Queued, DownloadState.Running, DownloadState.Paused, DownloadState.Done);
        states.Should().ContainInOrder(DownloadState.Queued, DownloadState.Running, DownloadState.Paused, DownloadState.Queued, DownloadState.Running, DownloadState.Done);
        fetch.Token.IsCancellationRequested.Should().BeTrue();
    }
}
