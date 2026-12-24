using System.Collections.Concurrent;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Legacy;

/// <summary>
/// The singleton the pages share: one run at a time on a background thread, its state, its events. Tests wait on
/// the service's own events, never on a clock.
/// </summary>
public class LegacyImportServiceTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    /// <summary>The default old database the service falls back to; a temp path, never the real one.</summary>
    private string DefaultSource => _dir.File("default-old.db");

    private readonly DiffusionNexus.Studio.Tests.Support.TestLog _log = new();

    private sealed record Harness(LegacyImportService Service, StudioTestDb Studio, Mock<IStudioSettingsStore> Settings);

    private async Task<Harness> ServiceAsync(
        string? legacyPath,
        int batchSize = 100,
        DatabaseStatus status = DatabaseStatus.Ready,
        bool migrate = true,
        Action? galleryChanged = null)
    {
        var studio = migrate ? await StudioTestDb.CreateAsync(_dir.File("studio.db")) : new StudioTestDb(_dir.File("studio.db"));

        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SettingsLoad(new StudioSettings(UpdateChannel.Stable, LegacyDatabasePath: legacyPath), WasReset: false));
        settings.Setup(s => s.SaveImportedIfAbsentAsync(It.IsAny<ImportedSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(status);
        database.SetupGet(d => d.Error).Returns(status == DatabaseStatus.Ready ? null : "Fixture: the library is broken.");

        var service = new LegacyImportService(
            studio, new StudioDataOptions(studio.File, _dir.File("thumbnails"), DefaultSource), settings.Object, database.Object, batchSize, galleryChanged,
            logger: _log.For<LegacyImportService>());
        return new Harness(service, studio, settings);
    }

    private string Fixture(Action<LegacyFixtureBuilder> seed) => LegacyFixture.Create(_dir.File("old"), seed);

    private static bool Ended(ImportProgress p) => p.Phase is ImportPhase.Completed or ImportPhase.Failed or ImportPhase.Cancelled;

    /// <summary>
    /// Completes with the first state that matches, looking at <see cref="ILegacyImportService.Current"/> at once and
    /// on every <see cref="ILegacyImportService.Changed"/>. The timeout only keeps a broken test from hanging.
    /// </summary>
    private static async Task<ImportProgress> WhenAsync(ILegacyImportService service, Func<ImportProgress, bool> predicate)
    {
        var reached = new TaskCompletionSource<ImportProgress>(TaskCreationOptions.RunContinuationsAsynchronously);

        void Check()
        {
            var current = service.Current;
            if (predicate(current))
                reached.TrySetResult(current);
        }

        service.Changed += Check;
        try
        {
            Check();
            return await reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
        }
        finally
        {
            service.Changed -= Check;
        }
    }

    private static async Task<int> RowsAsync(StudioTestDb studio)
    {
        await using var ctx = studio.CreateDbContext();
        return await ctx.LegacyImports.CountAsync();
    }

    private static async Task<LegacyImport> SingleRowAsync(StudioTestDb studio)
    {
        await using var ctx = studio.CreateDbContext();
        return await ctx.LegacyImports.AsNoTracking().SingleAsync();
    }

    /// <summary>
    /// Holds the run's own settings read (the one with the run's token) until it is cancelled; a read without a token
    /// answers at once. The returned task completes when the run is waiting in it.
    /// </summary>
    private static TaskCompletionSource GateTheSettingsLoad(Harness harness, string legacyPath)
    {
        var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource<SettingsLoad>(TaskCreationOptions.RunContinuationsAsynchronously);
        var load = new SettingsLoad(new StudioSettings(UpdateChannel.Stable, LegacyDatabasePath: legacyPath), WasReset: false);
        harness.Settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken ct) =>
            {
                if (!ct.CanBeCanceled)
                    return Task.FromResult(load);

                reading.TrySetResult();
                return never.Task.WaitAsync(ct);
            });
        return reading;
    }

    private static void GateTheSettingsSave(Harness harness, Task<IReadOnlyList<string>> gate) =>
        harness.Settings.Setup(s => s.SaveImportedIfAbsentAsync(It.IsAny<ImportedSettings>(), It.IsAny<CancellationToken>()))
            .Returns((ImportedSettings _, CancellationToken ct) => gate.WaitAsync(ct));

    // ---------- the log (#99) ----------

    [Fact]
    public async Task Log_ARun_SaysEachPhaseWithItsCounts()
    {
        var harness = await ServiceAsync(Fixture(b => { b.AddModel(); b.AddModel(); }));

        harness.Service.Start();
        (await WhenAsync(harness.Service, Ended)).Phase.Should().Be(ImportPhase.Completed);

        var start = _log.Line("The import from the old app: started");
        (start.Level, start.Source).Should().Be((LineLevel.Info, "LegacyImportService"));
        start.Detail.Should().Contain(_dir.Path);
        _log.Line("Copying the old database: done in * (2 models in it)");
        _log.Line("Bringing over the settings: done in * (0 new)");
        _log.Line("Bringing over the models: done in * (2 models added, 0 skipped, *");
        _log.Line("Bringing over the gallery's ratings and marks: done in * (0 ratings)");
        _log.Line("The import from the old app: done in * (2 models added, 0 skipped, *").Level.Should().Be(LineLevel.Info);
        _log.NoMessageHolds(".db");
    }

    [Fact]
    public async Task Log_AFailedRun_SaysWhereAndOnlyOnce()
    {
        var harness = await ServiceAsync(Path.Combine(_dir.Path, "secret name.db"));

        harness.Service.Start();
        (await WhenAsync(harness.Service, Ended)).Phase.Should().Be(ImportPhase.Failed);

        var line = _log.Line("The import from the old app: failed after * (while copying the old database; 0 models added, *");
        line.Detail.Should().Contain("secret name.db").And.Contain("FileNotFoundException");
        _log.Log.Errors.Should().Be(1);
        _log.NoMessageHolds("secret");
    }

    [Fact]
    public async Task Log_ACancelledRun_IsNoError()
    {
        var harness = await ServiceAsync(Fixture(b => b.AddModel()));
        GateTheSettingsSave(harness, new TaskCompletionSource<IReadOnlyList<string>>().Task);
        harness.Service.Start();
        await WhenAsync(harness.Service, p => p.Phase == ImportPhase.ImportingSettings);

        harness.Service.Cancel();
        (await WhenAsync(harness.Service, Ended)).Phase.Should().Be(ImportPhase.Cancelled);

        _log.Line("The import from the old app: stopped after * (while bringing over the settings; *").Level.Should().Be(LineLevel.Info);
        _log.Log.Errors.Should().Be(0);
    }

    [Fact]
    public async Task Log_ARunThatCannotStart_SaysWhy()
    {
        var harness = await ServiceAsync(Fixture(b => b.AddModel()), status: DatabaseStatus.Opening);
        harness.Service.Start();
        await WhenAsync(harness.Service, Ended);

        _log.Line("The import from the old app did not start: the library is still opening.").Level.Should().Be(LineLevel.Warning);
    }

    [Fact]
    public async Task Start_WhileRunning_IsIgnored()
    {
        var harness = await ServiceAsync(Fixture(b => b.AddModel()));
        var service = harness.Service;
        var gate = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        GateTheSettingsSave(harness, gate.Task);
        var phases = new ConcurrentQueue<ImportPhase>();
        service.Changed += () => phases.Enqueue(service.Current.Phase);

        service.Start();
        await WhenAsync(service, p => p.Phase == ImportPhase.ImportingSettings);
        Parallel.For(0, 8, _ => service.Start());
        service.Current.Phase.Should().Be(ImportPhase.ImportingSettings);
        gate.SetResult([]);

        (await WhenAsync(service, Ended)).Phase.Should().Be(ImportPhase.Completed);
        phases.Count(p => p == ImportPhase.CopyingDatabase).Should().Be(1, "only one run started");
        harness.Settings.Verify(s => s.SaveImportedIfAbsentAsync(It.IsAny<ImportedSettings>(), It.IsAny<CancellationToken>()), Times.Once);
        (await RowsAsync(harness.Studio)).Should().Be(1);
    }

    [Fact]
    public async Task Start_FromManyThreadsAtOnce_StartsOneRun()
    {
        var harness = await ServiceAsync(Fixture(b => b.AddModel()));
        var gate = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        GateTheSettingsSave(harness, gate.Task);

        Parallel.For(0, 16, _ => harness.Service.Start());
        await WhenAsync(harness.Service, p => p.Phase == ImportPhase.ImportingSettings);
        gate.SetResult([]);

        (await WhenAsync(harness.Service, Ended)).Phase.Should().Be(ImportPhase.Completed);
        (await RowsAsync(harness.Studio)).Should().Be(1);
    }

    [Fact]
    public async Task Start_AfterARun_StartsAFreshOne()
    {
        var harness = await ServiceAsync(Fixture(b => b.AddModel()));

        harness.Service.Start();
        (await WhenAsync(harness.Service, Ended)).Phase.Should().Be(ImportPhase.Completed);
        harness.Service.Start();
        (await WhenAsync(harness.Service, Ended)).Phase.Should().Be(ImportPhase.Completed);

        (await RowsAsync(harness.Studio)).Should().Be(2);
        (await harness.Service.GetLastRunAsync()).Should().BeEquivalentTo(new { Added = 0, Skipped = 1, Outcome = "Completed" });
    }

    [Fact]
    public async Task Progress_RaisesChanged()
    {
        var harness = await ServiceAsync(Fixture(b =>
        {
            for (var i = 0; i < 3; i++)
                b.AddModel();
        }), batchSize: 1);
        var service = harness.Service;
        var states = new ConcurrentQueue<ImportProgress>();
        // Completed by the handler that records the end state, so the wait never returns between the end state's write
        // and the Changed that records it.
        var recordedEnd = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Changed += () =>
        {
            var current = service.Current;
            states.Enqueue(current);
            if (Ended(current))
                recordedEnd.TrySetResult();
        };
        service.Current.Should().Be(new ImportProgress(ImportPhase.Idle, 0, 0, null));

        service.Start();
        await recordedEnd.Task.WaitAsync(TimeSpan.FromSeconds(60));

        states.Should().Equal(
            new ImportProgress(ImportPhase.CopyingDatabase, 0, 0, null),
            new ImportProgress(ImportPhase.ImportingSettings, 0, 3, null),
            new ImportProgress(ImportPhase.ImportingLoras, 0, 3, null),
            new ImportProgress(ImportPhase.ImportingLoras, 1, 3, null),
            new ImportProgress(ImportPhase.ImportingLoras, 2, 3, null),
            new ImportProgress(ImportPhase.ImportingLoras, 3, 3, null),
            new ImportProgress(ImportPhase.Completed, 3, 3, null));
    }

    [Fact]
    public async Task Batch_RaisesBatchCommitted()
    {
        var harness = await ServiceAsync(Fixture(b =>
        {
            for (var i = 0; i < 3; i++)
                b.AddModel();
        }), batchSize: 2);
        var service = harness.Service;
        var modelsAtSignal = new ConcurrentQueue<int>();
        service.BatchCommitted += () => throw new InvalidOperationException("A page's handler broke.");
        service.BatchCommitted += () =>
        {
            using var ctx = harness.Studio.CreateDbContext();
            modelsAtSignal.Enqueue(ctx.Models.Count());
        };
        service.Changed += () => throw new InvalidOperationException("Another page's handler broke.");

        service.Start();
        var end = await WhenAsync(service, Ended);

        end.Phase.Should().Be(ImportPhase.Completed, "a subscriber's exception must not stop the import");
        modelsAtSignal.Should().Equal([2, 3], "each signal comes after its batch is committed");
    }

    [Fact]
    public async Task Failure_EndsInFailedWithMessage()
    {
        var garbage = _dir.File("garbage.db");
        await File.WriteAllTextAsync(garbage, "This is not a database at all, only some made-up text for the fixture.");
        var harness = await ServiceAsync(garbage);

        harness.Service.Start();
        var end = await WhenAsync(harness.Service, Ended);

        end.Phase.Should().Be(ImportPhase.Failed);
        end.Message.Should().Contain("not a database");
        (await harness.Service.GetLastRunAsync()).Should().BeEquivalentTo(new { Outcome = "Failed", Error = end.Message });
    }

    [Fact]
    public async Task LibraryNotReady_EndsInFailed_AndLogsTheRunWhereItCan()
    {
        // Not ready by its status; the file itself can be written, so the run's row is there.
        var source = Fixture(b => b.AddModel());
        var harness = await ServiceAsync(source, status: DatabaseStatus.Unavailable);

        harness.Service.Start();
        var end = await WhenAsync(harness.Service, Ended);

        (end.Phase, end.Message).Should().Be((ImportPhase.Failed, "Studio's library could not be opened: Fixture: the library is broken."));
        (await SingleRowAsync(harness.Studio)).Should().BeEquivalentTo(new { Outcome = ImportOutcomes.Failed, Error = end.Message, SourcePath = source, Added = 0 });
        (await harness.Service.GetLastRunAsync()).Should().BeNull("there is no library to read a run from");
    }

    // Owner's decision of 2026-12-11: the library opens in the background, so a start can come while it opens.
    [Theory]
    [InlineData(DatabaseStatus.NotInitialized)]
    [InlineData(DatabaseStatus.Opening)]
    public async Task LibraryStillOpening_EndsInFailed_SayingSo_AndTouchesNoFile(DatabaseStatus status)
    {
        // Not created yet, as before the opening's first step: the run must not create it by writing its row (review of
        // the owner's decisions, point 3). The file may as well be mid-backup or mid-migration.
        var harness = await ServiceAsync(Fixture(b => b.AddModel()), status: status, migrate: false);

        harness.Service.Start();
        var end = await WhenAsync(harness.Service, Ended);

        (end.Phase, end.Message).Should().Be((ImportPhase.Failed, "Studio's library is still opening."));
        File.Exists(harness.Studio.File).Should().BeFalse("no row is written while the library opens");
    }

    [Fact]
    public async Task LibraryNotReady_RowCannotBeWritten_KeepsTheLibrarysMessage()
    {
        var harness = await ServiceAsync(Fixture(b => b.AddModel()), status: DatabaseStatus.Unavailable, migrate: false);

        harness.Service.Start();
        var end = await WhenAsync(harness.Service, Ended);

        (end.Phase, end.Message).Should().Be((ImportPhase.Failed, "Studio's library could not be opened: Fixture: the library is broken."));
    }

    [Fact]
    public async Task CancelBeforeTheImporterStarts_LogsACancelledRun()
    {
        var source = Fixture(b => b.AddModel());
        var harness = await ServiceAsync(source);
        var reading = GateTheSettingsLoad(harness, source);

        harness.Service.Start();
        await reading.Task.WaitAsync(TimeSpan.FromSeconds(60));
        harness.Service.Cancel();
        var end = await WhenAsync(harness.Service, Ended);

        end.Phase.Should().Be(ImportPhase.Cancelled);
        // The path is read again without the run's token: the cancel does not cost the row its source.
        (await SingleRowAsync(harness.Studio)).Should().BeEquivalentTo(new { Outcome = ImportOutcomes.Cancelled, Error = (string?)null, SourcePath = source, Added = 0 });
    }

    [Fact]
    public async Task SettingsLoadFails_LogsAFailedRunWithoutASource()
    {
        var harness = await ServiceAsync(null);
        harness.Settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("The fixture settings cannot be read."));

        harness.Service.Start();
        var end = await WhenAsync(harness.Service, Ended);

        (end.Phase, end.Message).Should().Be((ImportPhase.Failed, "The fixture settings cannot be read."));
        (await SingleRowAsync(harness.Studio)).Should().BeEquivalentTo(new { Outcome = ImportOutcomes.Failed, Error = end.Message, SourcePath = "", Added = 0 });
    }

    [Fact]
    public async Task CancelBeforeTheImporterStarts_RowCannotBeWritten_EndsInFailed()
    {
        var source = Fixture(b => b.AddModel());
        var harness = await ServiceAsync(source, migrate: false);
        var reading = GateTheSettingsLoad(harness, source);

        harness.Service.Start();
        await reading.Task.WaitAsync(TimeSpan.FromSeconds(60));
        harness.Service.Cancel();
        var end = await WhenAsync(harness.Service, Ended);

        end.Phase.Should().Be(ImportPhase.Failed, "a cancelled run that could not be logged failed");
        end.Message.Should().Contain("no such table");
    }

    [Fact]
    public async Task CancelDuringTheImport_RowCannotBeWritten_EndsInFailed()
    {
        // Ready by its status, but never migrated: the importer's own row cannot be written after the cancel.
        var harness = await ServiceAsync(Fixture(b => b.AddModel()), migrate: false);
        var gate = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        GateTheSettingsSave(harness, gate.Task);

        harness.Service.Start();
        await WhenAsync(harness.Service, p => p.Phase == ImportPhase.ImportingSettings);
        harness.Service.Cancel();
        var end = await WhenAsync(harness.Service, Ended);

        end.Phase.Should().Be(ImportPhase.Failed);
        end.Message.Should().Contain("no such table");
    }

    [Fact]
    public async Task LogRowFailure_EndsInFailed()
    {
        // Ready by its status, but never migrated: the run fails, and so does writing its row.
        var harness = await ServiceAsync(Fixture(b => b.AddModel()), migrate: false);

        harness.Service.Start();
        var end = await WhenAsync(harness.Service, Ended);

        end.Phase.Should().Be(ImportPhase.Failed);
        end.Message.Should().Contain("no such table");
    }

    [Fact]
    public async Task Cancel_EndsInCancelled_AndKeepsTheModels()
    {
        var harness = await ServiceAsync(Fixture(b =>
        {
            b.AddModel();
            b.AddModel();
        }), batchSize: 1);
        var service = harness.Service;
        service.Cancel();

        // Cancelled once the first batch is saved: the token is set before the next batch starts.
        service.BatchCommitted += service.Cancel;
        service.Start();
        var end = await WhenAsync(service, Ended);
        service.Cancel();

        (end.Phase, end.Done, end.Total).Should().Be((ImportPhase.Cancelled, 1, 2));
        (await service.GetLastRunAsync()).Should().BeEquivalentTo(new { Outcome = "Cancelled", Added = 1 });
    }

    [Fact]
    public async Task TheGallerysRatings_AreAPhaseOfTheRun_AndAreAnnounced()
    {
        var heard = 0;
        var harness = await ServiceAsync(Fixture(b =>
        {
            b.AddModel();
            b.AddGalleryRating();
            b.AddGalleryRating();
        }), galleryChanged: () => Interlocked.Increment(ref heard));
        var states = new ConcurrentQueue<ImportProgress>();
        harness.Service.Changed += () => states.Enqueue(harness.Service.Current);

        harness.Service.Start();
        await WhenAsync(harness.Service, Ended);

        states.Where(s => s.Phase == ImportPhase.ImportingGalleryRatings).Should().Equal(
            new ImportProgress(ImportPhase.ImportingGalleryRatings, 0, 2, null), new ImportProgress(ImportPhase.ImportingGalleryRatings, 2, 2, null));
        heard.Should().Be(2, "the batch and the end of the step");
        (await harness.Service.GetLastRunAsync())!.GalleryRatings.Should().Be(2);
    }

    [Fact]
    public async Task ResolveSourcePath_PrefersSetting()
    {
        var harness = await ServiceAsync(@"X:\Fixture\Picked\Diffusion_Nexus-core.db");

        (await harness.Service.ResolveSourcePathAsync()).Should().Be(@"X:\Fixture\Picked\Diffusion_Nexus-core.db");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ResolveSourcePath_BlankSetting_UsesTheDefault(string? setting)
    {
        var harness = await ServiceAsync(setting);

        (await harness.Service.ResolveSourcePathAsync()).Should().Be(DefaultSource);
    }

    [Fact]
    public async Task Probe_LooksAtTheResolvedPath()
    {
        var path = Fixture(b =>
        {
            b.AddModel();
            b.AddModel();
        });
        var harness = await ServiceAsync(path);

        (await harness.Service.ProbeAsync()).Should().Be(new LegacyProbe(LegacyProbeOutcome.Found, path, 2, 0, null));
    }

    [Fact]
    public async Task GetLastRun_ReturnsTheNewestRow()
    {
        var harness = await ServiceAsync(null);
        (await harness.Service.GetLastRunAsync()).Should().BeNull();
        var started = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        await using (var ctx = harness.Studio.CreateDbContext())
        {
            ctx.LegacyImports.Add(new LegacyImport { StartedAt = started, SourcePath = @"X:\Fixture\old.db", Outcome = "Failed", Error = "fixture" });
            ctx.LegacyImports.Add(new LegacyImport
            {
                StartedAt = started.AddHours(1),
                FinishedAt = started.AddHours(2),
                SourcePath = @"X:\Fixture\old.db",
                Added = 5,
                Skipped = 6,
                Pictures = 7,
                Thumbnails = 8,
                GalleryChecks = 9,
                Outcome = "Completed",
                SettingsWritten = "loraFolders,civitaiApiKeyProtected",
            });
            await ctx.SaveChangesAsync();
        }

        var last = await harness.Service.GetLastRunAsync();

        last.Should().BeEquivalentTo(new ImportRunSummary(
            started.AddHours(1), started.AddHours(2), @"X:\Fixture\old.db", 5, 6, 7, 8, "Completed", null,
            ["loraFolders", "civitaiApiKeyProtected"], 9));
    }
}
