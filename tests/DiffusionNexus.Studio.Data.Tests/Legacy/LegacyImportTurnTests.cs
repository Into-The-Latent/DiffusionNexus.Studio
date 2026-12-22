using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Legacy;

/// <summary>A write of the user goes before the import's next batch (#75, review round 1): the models' batches, the gallery's and the marks'.</summary>
public class LegacyImportTurnTests : IDisposable
{
    private const string Marked = @"X:\Fixture\Gallery\marked by the user.png";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly TempDir _dir = new();
    private readonly LegacyImporterTests.RecordingProgress _progress = new();

    public void Dispose() => _dir.Dispose();

    /// <summary>Two batches of each kind, one row per batch.</summary>
    private string Fixture() => LegacyFixture.Create(_dir.File("old"), b =>
    {
        for (var i = 0; i < 2; i++)
        {
            b.AddModel();
            b.AddGalleryRating();
            b.AddGalleryOverride($@"X:\Fixture\Gallery\{i}.png", true);
        }
    });

    private Task<ImportRunSummary> ImportAsync(StudioTestDb studio, string source, UserWrites writes, CancellationToken ct = default)
    {
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.SaveImportedIfAbsentAsync(It.IsAny<ImportedSettings>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var importer = new LegacyImporter(studio, new StudioDataOptions(studio.File, _dir.File("thumbnails")), settings.Object, batchSize: 1)
        {
            TempRoot = _dir.File("snapshots"),
            GalleryBatchSize = 1,
            UserWrites = writes,
        };
        return Task.Run(() => importer.RunAsync(source, _progress, () => { }, () => { }, ct)).WaitAsync(Patience);
    }

    /// <summary>Stands in the saves of the import that add a <typeparamref name="T"/>, while the batch holds the write lock.</summary>
    private sealed class AtBatch<T>(Func<int, Task> action) : SaveChangesInterceptor where T : class
    {
        private int _batch;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<T>().Any(e => e.State == EntityState.Added)) await action(++_batch);
            return result;
        }
    }

    [Fact]
    public Task AMarkAskedForDuringABatchOfModels_IsSavedBeforeTheNext() => IsSavedBeforeTheNextBatchOf<Model>();

    [Fact]
    public Task AMarkAskedForDuringABatchOfRatings_IsSavedBeforeTheNext() => IsSavedBeforeTheNextBatchOf<GalleryFileCheck>();

    [Fact]
    public Task AMarkAskedForDuringABatchOfOldMarks_IsSavedBeforeTheNext() => IsSavedBeforeTheNextBatchOf<GalleryFileMark>();

    private async Task IsSavedBeforeTheNextBatchOf<T>() where T : class
    {
        var plain = await StudioTestDb.CreateAsync(_dir.File("studio.db"));
        await using (var ctx = plain.CreateDbContext()) await ctx.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
        var writes = new UserWrites { Limit = Patience };
        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(DatabaseStatus.Ready);
        var marks = new GalleryMarks(plain, database.Object, writes);
        Task? mark = null;
        bool? wasSaved = null;
        var studio = new StudioTestDb(plain.File, new AtBatch<T>(async batch =>
        {
            if (batch == 1)
            {
                // The batch has the lock and does not end before the mark asks for it.
                mark = Task.Run(() => marks.SetMarkAsync([Marked], true));
                while (writes.Waiting == 0) await Task.Delay(5);
            }
            else if (batch == 2)
            {
                await using var ctx = plain.CreateDbContext();
                wasSaved = await ctx.GalleryMarks.AnyAsync(m => m.FilePath == Marked);
            }
        }));

        var summary = await ImportAsync(studio, Fixture(), writes);

        summary.Outcome.Should().Be(ImportOutcomes.Completed, summary.Error);
        await mark!.WaitAsync(Patience);
        wasSaved.Should().BeTrue("the second batch waited for the user's write");
        writes.Waiting.Should().Be(0);
    }

    [Fact]
    public async Task AWriteThatHangs_HoldsTheImportUpForTheLimitOnly()
    {
        new UserWrites().Limit.Should().Be(TimeSpan.FromSeconds(5));
        var clock = new JumpingClock();
        var writes = new UserWrites(clock);
        using var hangs = writes.Begin();

        var summary = await ImportAsync(await StudioTestDb.CreateAsync(_dir.File("studio.db")), Fixture(), writes);

        (summary.Outcome, summary.Added, summary.GalleryRatings).Should().Be((ImportOutcomes.Completed, 2, 2), summary.Error);
        writes.Waiting.Should().Be(1);

        // Before each of the two batches of models, ratings and marks, and before the look that finds no more ratings.
        clock.Passed.Should().Be(TimeSpan.FromSeconds(7 * 5));
    }

    /// <summary>A clock on which every wait is over at once, and has taken as long as it was asked for.</summary>
    private sealed class JumpingClock : TimeProvider
    {
        private long _ticks;

        public TimeSpan Passed => new(Volatile.Read(ref _ticks));

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Volatile.Read(ref _ticks);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Interlocked.Add(ref _ticks, dueTime.Ticks);
            return System.CreateTimer(callback, state, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }
    }

    [Fact]
    public async Task ACancelDuringTheWait_EndsTheImportAsCancelled()
    {
        using var cts = new CancellationTokenSource();
        var writes = new UserWrites { Limit = TimeSpan.FromHours(1) };
        using var hangs = writes.Begin();
        var studio = await StudioTestDb.CreateAsync(_dir.File("studio.db"));

        var import = ImportAsync(studio, Fixture(), writes, cts.Token);
        while (_progress.Reports.All(r => r.Phase != ImportPhase.ImportingLoras) && !import.IsCompleted) await Task.Delay(5);
        await Task.Delay(50);
        import.IsCompleted.Should().BeFalse("it waits");
        cts.Cancel();

        var summary = await import;
        (summary.Outcome, summary.Added).Should().Be((ImportOutcomes.Cancelled, 0));
    }

    [Fact]
    public async Task WithoutAWriteOfTheUser_NothingWaits()
    {
        var clock = new JumpingClock();
        var writes = new UserWrites(clock);
        using (writes.Begin()) { }

        await writes.LetThemGoFirstAsync(default);

        clock.Passed.Should().Be(TimeSpan.Zero);
        var turn = writes.Begin();
        turn.Dispose();
        turn.Dispose();
        writes.Waiting.Should().Be(0, "one write ends once");
    }
}
