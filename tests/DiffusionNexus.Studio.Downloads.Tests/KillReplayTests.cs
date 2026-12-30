using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>
/// The checker of the kill tests itself (#128): it blames the queue for what the queue did, and it leaves nothing running that meets the next replay.
/// </summary>
public sealed class KillReplayTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"dn-studio-replay-{Guid.NewGuid():N}");
    private readonly object _disk = new();
    private readonly CheckingHandler _handler = new(1) { Chaos = false };
    private readonly DiskTransport _transport;
    private readonly DownloadQueue _queue;
    private readonly KillReplay _replay;
    private bool _refusing;

    public KillReplayTests()
    {
        var list = Path.Combine(_root, "data", "downloads.json");
        Directory.CreateDirectory(Loras);
        Directory.CreateDirectory(Path.GetDirectoryName(list)!);
        _replay = new KillReplay(_root, Loras, list);
        _transport = new DiskTransport(_disk, () => { });
        _queue = new DownloadQueue(_transport, Keys.Settings(1), new FakeKeys(), [_handler], new DownloadsOptions(list)
        {
            FreeSpace = _ => long.MaxValue / 4,
            HeldFileRetry = Keys.HeldFileRetry,
            SaveRetry = Keys.SaveRetry,
            BeforeSave = _ =>
            {
                if (Volatile.Read(ref _refusing)) throw new IOException("Another program holds the list.");
            },
        });
    }

    private string Loras => Path.Combine(_root, "loras");

    public void Dispose()
    {
        _queue.Dispose();
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // GitHub, seed 16: the list was held by another program when k6 began, so it never learned k6's name. After a kill nobody can find the part, with or
    // without a Remove, and the Remove had not deleted anything yet.
    [Fact]
    public async Task ADownloadWhoseNameNeverReachedTheList_IsNotARemovalThatLostItsBytes()
    {
        await _queue.StartAsync();
        _queue.PauseAll();
        var job = (await _queue.AddAsync([Keys.Request("k6", Loras)])).Single();
        Volatile.Write(ref _refusing, true);
        await StartsWithFourBytesAsync();

        RemoveIsPressed(job.Id);

        Stored().FinalPath.Should().BeNull("the list was held all the time");
        (await _replay.ReplayAllAsync(1, 10)).Broken.Should().BeEmpty();
    }

    // What the check is for: the list knows the job and its name, its removal is not marked, and the part is gone all the same.
    [Fact]
    public async Task APartThatIsGoneBeforeTheRemovalIsMarked_IsStillFound()
    {
        await _queue.StartAsync();
        var job = (await _queue.AddAsync([Keys.Request("k6", Loras)])).Single();
        await StartsWithFourBytesAsync();
        await Wait.Until(() => Stored().FinalPath is not null, "the name to be in the list");
        foreach (var part in Directory.GetFiles(Loras)) File.Delete(part);

        _replay.RemovePressed(job.Id, "k6", 4);
        _replay.Capture();

        (await _replay.ReplayAllAsync(1, 10)).Broken.Should().ContainSingle().Which.Should().Contain("k6's Remove was pressed with 4 bytes in its part");
    }

    // GitHub, seed 16 as well: a start hands an open file over again in the background, and reads it for that. The next replay could not delete it.
    [Fact]
    public async Task AReplay_EndsOnlyWhenItsQueueReadsNothingAnyMore()
    {
        _handler.Answer = "The file is saved, but Studio could not add it to the library: not yet.";
        await _queue.StartAsync();
        await _queue.AddAsync([Keys.Request("k3", Loras)]);
        await Wait.Until(() => _transport.Open.Count == 1, "k3 to run");
        _transport.Open.Single().Complete(Keys.Content("k3"));
        await Wait.Until(() => _queue.Current.Jobs.Single().HandOverOpen && Stored().State == "Done", "k3's hand-over to stay open");
        _replay.Capture();
        var (begun, ended) = (0, 0);
        void Slowly(string path)
        {
            if (!path.StartsWith(_root, StringComparison.OrdinalIgnoreCase)) return;
            Interlocked.Increment(ref begun);
            Thread.Sleep(300);
            Interlocked.Increment(ref ended);
        }

        CollisionPolicy.Hashing += Slowly;
        try
        {
            var broken = await _replay.ReplayAsync(_replay.Moments.Single(), 1);

            (broken.Count, Volatile.Read(ref begun)).Should().Be((0, Volatile.Read(ref ended)));
            ended.Should().BePositive("the file was handed over again, or this proves nothing");
        }
        finally
        {
            CollisionPolicy.Hashing -= Slowly;
        }
    }

    private async Task StartsWithFourBytesAsync()
    {
        _queue.ResumeAll();
        await Wait.Until(() => _transport.Open.Count == 1, "k6 to run");
        _transport.Open.Single().Some(Keys.Content("k6"), 4);
    }

    /// <summary>The kill comes right after the press, before the queue has marked anything.</summary>
    private void RemoveIsPressed(Guid id)
    {
        lock (_disk)
        {
            _replay.RemovePressed(id, "k6", KillReplay.PartBytes(_queue.Current.Jobs.Single()));
            _replay.Capture();
        }

        _replay.Moments.Single().Asked.Removed.Should().ContainKey(id);
    }

    /// <summary>The job as the list on the disk has it. The queue may be putting a new list in its place: the read neither stands in its way nor fails for it.</summary>
    private KillReplay.StoredJob Stored()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var file = new FileStream(Path.Combine(_root, "data", "downloads.json"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(file);
                return KillReplay.Parse(reader.ReadToEnd()).Single();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 100)
            {
                Thread.Sleep(5);
            }
        }
    }
}
