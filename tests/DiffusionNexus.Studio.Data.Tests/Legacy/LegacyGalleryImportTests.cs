using System.Security.Cryptography;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Legacy;

/// <summary>What the import brings over for the Gallery (#75): the old tagger's ratings and tags, and the old app's marks.</summary>
public class LegacyGalleryImportTests : IDisposable
{
    private const string A = @"X:\Fixture\Gallery\a.png";
    private const string B = @"X:\Fixture\Gallery\b.png";
    private const string C = @"X:\Fixture\Gallery\c.png";

    // Seven digits, as the old app wrote them: a rating belongs to its file only when the time comes over whole.
    private static readonly DateTime Written = new DateTime(2026, 11, 5, 23, 20, 30, DateTimeKind.Utc).AddTicks(1234567);

    private readonly TempDir _dir = new();
    private readonly LegacyImporterTests.RecordingProgress _progress = new();
    private int _changed;

    public void Dispose() => _dir.Dispose();

    private string Fixture(Action<LegacyFixtureBuilder> seed) => LegacyFixture.Create(_dir.File("old"), seed);

    private Task<StudioTestDb> StudioAsync(params IInterceptor[] interceptors) => StudioTestDb.CreateAsync(_dir.File("studio.db"), interceptors);

    private Task<ImportRunSummary> ImportAsync(StudioTestDb studio, string source, int batchSize = 1000, Action? changed = null, CancellationToken ct = default)
    {
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.SaveImportedIfAbsentAsync(It.IsAny<ImportedSettings>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var importer = new LegacyImporter(studio, new StudioDataOptions(studio.File, _dir.File("thumbnails")), settings.Object)
        {
            TempRoot = _dir.File("snapshots"),
            GalleryBatchSize = batchSize,
        };
        return importer.RunAsync(source, _progress, () => { }, () =>
        {
            _changed++;
            changed?.Invoke();
        }, ct);
    }

    private static GalleryMarks MarksOf(StudioTestDb studio)
    {
        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(DatabaseStatus.Ready);
        return new GalleryMarks(studio, database.Object, new UserWrites());
    }

    [Fact]
    public async Task RatingsTagsAndMarks_ComeOver()
    {
        var path = Fixture(b =>
        {
            var (dog, outdoor) = (b.AddGalleryTag("dog"), b.AddGalleryTag("outdoor"));
            b.AddGalleryRating(A, "explicit", 0.75, 1234, Written, tags: [(dog, 0.5), (outdoor, 0.875)]);
            b.AddGalleryRating(B, "general", tags: [(dog, 0.25)]);
            b.AddGalleryRating(C, "sensitive");
            b.AddGalleryOverride(B, isNsfw: true);
            b.AddGalleryOverride(@"X:\Fixture\Gallery\never rated.png", isNsfw: false);
        });
        var studio = await StudioAsync();

        var summary = await ImportAsync(studio, path);

        (summary.Outcome, summary.GalleryRatings).Should().Be((ImportOutcomes.Completed, 3), summary.Error);
        var marks = MarksOf(studio);
        var known = await marks.GetAsync();
        known.Checks.Keys.Should().BeEquivalentTo(A, B, C);
        known.Checks[A].Should().Be(new GalleryCheck("explicit", 0.75, 1234, Written, null));
        known.Checks.Values.Should().OnlyContain(c => c.IsStill == null, "the old app never asked whether a picture moves (#101)");
        known.Marks.Should().BeEquivalentTo(new Dictionary<string, bool> { [B] = true, [@"X:\Fixture\Gallery\never rated.png"] = false });
        (await marks.GetTagsAsync(A)).Should().Equal(new GalleryTag("outdoor", 0.875), new GalleryTag("dog", 0.5));
        (await marks.GetTagsAsync(B)).Should().Equal(new GalleryTag("dog", 0.25));
        (await marks.GetTagsAsync(C)).Should().BeEmpty();

        await using var ctx = studio.CreateDbContext();
        (await ctx.LegacyImports.SingleAsync()).GalleryChecks.Should().Be(3);
        (await ctx.GalleryChecks.Select(c => c.Source).Distinct().SingleAsync()).Should().Be("DiffusionNexus");
        (await ctx.GalleryChecks.Select(c => c.CheckedAt).Distinct().SingleAsync()).Should().Be(LegacyFixtureBuilder.DefaultDate.ToUniversalTime());
    }

    [Fact]
    public async Task ASecondRun_AddsNothing_AndWhatIsNewLater()
    {
        var path = Fixture(b =>
        {
            b.AddGalleryRating(A, tags: [(b.AddGalleryTag("dog"), 0.5)]);
            b.AddGalleryOverride(A, true);
        });
        var studio = await StudioAsync();
        await ImportAsync(studio, path);

        (await ImportAsync(studio, path)).Should().BeEquivalentTo(new { Outcome = ImportOutcomes.Completed, GalleryRatings = 0 });

        using (var old = LegacyFixture.Open(path))
        {
            LegacyFixture.Execute(old, $"INSERT INTO ImageMediaTagIndexes SELECT 5, CreatedAt, FileLastWriteTimeUtc, '{B}', 1, IndexedAtUtc, 0, 'explicit', 0.5, NULL FROM ImageMediaTagIndexes;");
            LegacyFixture.Execute(old, "INSERT INTO ImageMediaTagAssignments VALUES (5, 1, 0.75);");
        }

        (await ImportAsync(studio, path)).GalleryRatings.Should().Be(1);
        var marks = MarksOf(studio);
        (await marks.GetAsync()).Checks.Keys.Should().BeEquivalentTo(A, B);
        (await marks.GetTagsAsync(B)).Should().Equal(new GalleryTag("dog", 0.75));
        await using var ctx = studio.CreateDbContext();
        (await ctx.GalleryTags.CountAsync()).Should().Be(1, "the word of the first run is used again");
    }

    // Looked at once, whatever is imported again (#101).
    [Fact]
    public async Task ASecondRun_LeavesWhetherAPictureIsStillAsItIs()
    {
        var path = Fixture(b =>
        {
            b.AddGalleryRating(A, "general", 0.75, 1234, Written);
            b.AddGalleryRating(B, "general", 0.75, 1234, Written);
            b.AddGalleryRating(C, "general", 0.75, 1234, Written);
        });
        var studio = await StudioAsync();
        await ImportAsync(studio, path);
        var marks = MarksOf(studio);
        await marks.SetStillAsync([new StillFound(A, 1234, Written, true), new StillFound(B, 1234, Written, false)]);

        await ImportAsync(studio, path);

        var known = await marks.GetAsync();
        (known.Checks[A].IsStill, known.Checks[B].IsStill, known.Checks[C].IsStill).Should().Be((true, false, null));
    }

    // Studio's own tagger may run at the same time (#82) and has the same vocabulary: the words the import knew at its start are not all there are.
    [Fact]
    public async Task AWordStudiosTaggerAddsWhileTheImportRuns_StopsNothing()
    {
        var path = Fixture(b =>
        {
            b.AddGalleryRating(A, "general");
            b.AddGalleryRating(B, "general", tags: [(b.AddGalleryTag("dog"), 0.75)]);
        });
        var studio = await StudioAsync();
        var marks = MarksOf(studio);

        var run = await ImportAsync(studio, path, batchSize: 1, changed: () =>
        {
            if (_changed == 1)
                marks.SaveChecksAsync([new PictureCheck(C, 1, Written, new PictureTags("general", 1, [new GalleryTag("dog", 0.5)]))]).GetAwaiter().GetResult();
        });

        run.Should().BeEquivalentTo(new { Outcome = ImportOutcomes.Completed, GalleryRatings = 2 });
        (await marks.GetTagsAsync(B)).Should().Equal(new GalleryTag("dog", 0.75));
        (await marks.GetTagsAsync(C)).Should().Equal(new GalleryTag("dog", 0.5));
    }

    [Fact]
    public async Task WhatStudioHas_IsNotReplaced_InAnyCase()
    {
        const string umlaut = @"X:\Fixture\Küste\grün.png";
        var path = Fixture(b =>
        {
            b.AddGalleryRating(umlaut.ToUpperInvariant(), "general");
            b.AddGalleryRating(umlaut, "sensitive"); // to the old app's NOCASE two files, to Windows one
            b.AddGalleryRating(A, "general");
            b.AddGalleryOverride(umlaut.ToUpperInvariant(), isNsfw: false);
            b.AddGalleryOverride(A, isNsfw: false);
            b.AddGalleryOverride(B, isNsfw: false);
        });
        var studio = await StudioAsync();
        var marks = MarksOf(studio);
        await marks.SetMarkAsync([umlaut, A], true);
        await ImportAsync(studio, path);

        var known = await marks.GetAsync();

        known.Marks.Should().BeEquivalentTo(new Dictionary<string, bool> { [umlaut] = true, [A] = true, [B] = false }, "the user's word in Studio stays");
        known.Checks.Should().HaveCount(2);
        known.Checks[umlaut].RatingLabel.Should().Be("general");

        await using (var ctx = studio.CreateDbContext())
            await ctx.GalleryChecks.ExecuteUpdateAsync(c => c.SetProperty(x => x.RatingLabel, "explicit"));
        (await ImportAsync(studio, path)).GalleryRatings.Should().Be(0);
        (await marks.GetAsync()).Checks.Values.Should().OnlyContain(c => c.RatingLabel == "explicit");
    }

    // The old app got its tagger late: a database from before is no error.
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task AnOldDatabaseWithoutTheTables_IsNotTooOld(bool onlyOverrides, int ratings)
    {
        var path = Fixture(b =>
        {
            b.AddModel();
            b.AddGalleryRating();
            b.DropGalleryTables(onlyOverrides);
        });
        (await LegacyProber.ProbeAsync(path, default)).Outcome.Should().Be(LegacyProbeOutcome.Found);
        var studio = await StudioAsync();

        var summary = await ImportAsync(studio, path);

        (summary.Outcome, summary.Added, summary.GalleryRatings).Should().Be((ImportOutcomes.Completed, 1, ratings), summary.Error);
        _progress.Reports.Any(r => r.Phase == ImportPhase.ImportingGalleryRatings).Should().Be(ratings > 0);
    }

    [Fact]
    public async Task TheOldFile_StaysByteForByte()
    {
        var path = Fixture(b =>
        {
            b.AddGalleryRating(A, tags: [(b.AddGalleryTag(), 0.5)]);
            b.AddGalleryOverride(A, true);
        });
        var before = SHA256.HashData(File.ReadAllBytes(path));

        (await ImportAsync(await StudioAsync(), path)).Outcome.Should().Be(ImportOutcomes.Completed);

        SHA256.HashData(File.ReadAllBytes(path)).Should().Equal(before);
        Directory.GetFiles(Path.GetDirectoryName(path)!).Should().Equal(path);
    }

    [Fact]
    public async Task Batches_ReportWhatIsDone_AndAnnounceWhatTheySaved()
    {
        var path = Fixture(b =>
        {
            for (var i = 0; i < 5; i++) b.AddGalleryRating();
            for (var i = 0; i < 3; i++) b.AddGalleryOverride($@"X:\Fixture\Gallery\{i}.png", true);
        });
        var studio = await StudioAsync();

        await ImportAsync(studio, path, batchSize: 2);

        _progress.Reports.Where(r => r.Phase == ImportPhase.ImportingGalleryRatings).Should().Equal(
            new[] { 0, 2, 4, 5 }.Select(done => new ImportProgress(ImportPhase.ImportingGalleryRatings, done, 5, null)));
        _changed.Should().Be(3 + 2 + 1, "three batches of ratings, two of marks, the end");

        _changed = 0;
        await ImportAsync(studio, path, batchSize: 2);
        _changed.Should().Be(1, "nothing new: only the end");
    }

    [Fact]
    public async Task ACancelBetweenBatches_KeepsWhatWasSaved()
    {
        var path = Fixture(b =>
        {
            for (var i = 0; i < 5; i++) b.AddGalleryRating();
            b.AddGalleryOverride(A, true);
        });
        var studio = await StudioAsync();
        using var cts = new CancellationTokenSource();

        var summary = await ImportAsync(studio, path, batchSize: 2, changed: cts.Cancel, ct: cts.Token);

        (summary.Outcome, summary.GalleryRatings).Should().Be((ImportOutcomes.Cancelled, 2));
        var known = await MarksOf(studio).GetAsync();
        (known.Checks.Count, known.Marks.Count).Should().Be((2, 0));

        (await ImportAsync(studio, path)).GalleryRatings.Should().Be(3, "the next run brings the rest");
    }

    [Fact]
    public async Task ABatchThatFails_LeavesNothingOfItself_AndEndsTheRunFailed()
    {
        var path = Fixture(b =>
        {
            b.AddGalleryRating(A, tags: [(b.AddGalleryTag("dog"), 0.5)]);
            b.AddGalleryRating(B, tags: [(b.AddGalleryTag("cat"), 0.5)]);
        });
        var studio = await StudioAsync(new BreakSaveOf(GalleryPathKeyOf(B)));

        var summary = await ImportAsync(studio, path, batchSize: 1);

        (summary.Outcome, summary.Error, summary.GalleryRatings).Should().Be((ImportOutcomes.Failed, "Fixture: the disk is full.", 1));
        await using var ctx = studio.CreateDbContext();
        (await ctx.GalleryChecks.Select(c => c.FilePath).ToListAsync()).Should().Equal(A);
        (await ctx.GalleryTags.Select(t => t.Name).ToListAsync()).Should().Equal("dog");
        (await ctx.LegacyImports.SingleAsync()).GalleryChecks.Should().Be(1);
    }

    private static string GalleryPathKeyOf(string path) => DiffusionNexus.Studio.Data.Store.Entities.GalleryPathKey.Of(path);

    private sealed class BreakSaveOf(string pathKey) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<DiffusionNexus.Studio.Data.Store.Entities.GalleryFileCheck>().Any(e => e.Entity.PathKey == pathKey)
                ? throw new IOException("Fixture: the disk is full.")
                : base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    [Fact]
    public async Task ARatingWithATimeThatIsNoDate_IsLeftOut()
    {
        var path = Fixture(b =>
        {
            b.AddGalleryRating(A);
            b.AddGalleryRating(B);
            b.Execute($"UPDATE ImageMediaTagIndexes SET FileLastWriteTimeUtc = 'soon' WHERE FilePath = '{B}';");
        });
        var studio = await StudioAsync();

        (await ImportAsync(studio, path)).GalleryRatings.Should().Be(1);

        (await MarksOf(studio).GetAsync()).Checks.Keys.Should().Equal(A);
    }
}
