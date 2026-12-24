using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Library;

/// <summary>The gallery's ratings, tags and marks (#75), against a temp Studio database. The paths are made up: nothing reads them.</summary>
public class GalleryMarksTests : IAsyncLifetime
{
    private const string A = @"X:\Fixture\Bilder\a.png";
    private const string B = @"X:\Fixture\Bilder\b.png";

    private static readonly DateTime Written = new DateTime(2026, 11, 5, 10, 20, 30, DateTimeKind.Utc).AddTicks(1234567);

    private readonly TempDir _dir = new();
    private StudioTestDb _studio = null!;
    private DatabaseStatus _status = DatabaseStatus.Ready;
    private readonly UserWrites _writes = new();
    private GalleryMarks _marks = null!;
    private int _raised;

    public async Task InitializeAsync()
    {
        _studio = await StudioTestDb.CreateAsync(_dir.File("studio.db"));
        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(() => _status);
        database.SetupGet(d => d.Error).Returns("the file is locked");
        _marks = new GalleryMarks(_studio, database.Object, _writes);
        _marks.Changed += () => _raised++;
    }

    public Task DisposeAsync()
    {
        _dir.Dispose();
        return Task.CompletedTask;
    }

    private async Task SeedAsync(params GalleryFileCheck[] checks)
    {
        await using var ctx = _studio.CreateDbContext();
        ctx.GalleryChecks.AddRange(checks);
        await ctx.SaveChangesAsync();
    }

    private static GalleryFileCheck Check(string path, string label, params (GalleryTagName Tag, double Confidence)[] tags) => new()
    {
        PathKey = GalleryPathKey.Of(path),
        FilePath = path,
        FileSize = 1234,
        FileLastWriteUtcTicks = Written.Ticks,
        RatingLabel = label,
        RatingScore = 0.75,
        CheckedAt = DateTimeOffset.UtcNow,
        Source = GalleryFileCheck.FromTheOldApp,
        Tags = [.. tags.Select(t => new GalleryFileCheckTag { Tag = t.Tag, Confidence = t.Confidence })],
    };

    private async Task<IReadOnlyDictionary<string, bool>> MarksAsync() => (await _marks.GetAsync()).Marks;

    // ---------- reading ----------

    [Fact]
    public async Task AnEmptyLibrary_KnowsNothing()
    {
        var known = await _marks.GetAsync();

        known.Checks.Should().BeEmpty();
        known.Marks.Should().BeEmpty();
        (await _marks.GetTagsAsync(A)).Should().BeEmpty();
    }

    [Fact]
    public async Task ARating_ComesBackWithTheFileItWasMadeOf_InAnyCase()
    {
        await SeedAsync(Check(A, "explicit"));

        var known = await _marks.GetAsync();

        known.Checks.Should().ContainSingle();
        known.Checks[A.ToLowerInvariant()].Should().Be(new GalleryCheck("explicit", 0.75, 1234, Written, null));
        known.Checks[A].FileLastWriteUtc.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public async Task TheTags_ComeStrongestFirst_OfThatFileOnly()
    {
        var (outdoor, dog, cat) = (new GalleryTagName { Name = "outdoor" }, new GalleryTagName { Name = "dog" }, new GalleryTagName { Name = "cat" });
        await SeedAsync(Check(A, "general", (dog, 0.4), (outdoor, 0.9), (cat, 0.4)), Check(B, "general", (dog, 0.8)));

        (await _marks.GetTagsAsync(A.ToUpperInvariant()))
            .Should().Equal(new GalleryTag("outdoor", 0.9), new GalleryTag("cat", 0.4), new GalleryTag("dog", 0.4));
        (await _marks.GetTagsAsync(B)).Should().Equal(new GalleryTag("dog", 0.8));
        (await _marks.GetTagsAsync(@"X:\Fixture\Bilder\c.png")).Should().BeEmpty();
    }

    [Fact]
    public async Task ACheckThatGoes_TakesItsTagsWithIt_NotTheWords()
    {
        await SeedAsync(Check(A, "general", (new GalleryTagName { Name = "dog" }, 0.4)));
        await using (var ctx = _studio.CreateDbContext())
            await ctx.GalleryChecks.ExecuteDeleteAsync();

        await using var read = _studio.CreateDbContext();
        (await read.GalleryCheckTags.CountAsync(), await read.GalleryTags.CountAsync()).Should().Be((0, 1));
    }

    // ---------- the tags of all files (#83) ----------

    /// <summary>What was read, in words: "a.png: cat dog".</summary>
    private static IEnumerable<string> Words(GalleryTagsRead read) =>
        read.Files.Select(f => $"{Path.GetFileName(f.Path)}: {string.Join(' ', f.TagIds.Select(id => read.Names[id]).Order(StringComparer.Ordinal))}");

    [Fact]
    public async Task TheTagsOfAllFiles_ComeInOneRead_AlsoOfAFileWithoutAny()
    {
        const string c = @"X:\Fixture\Bilder\c.png";
        await _marks.SaveChecksAsync([Found(A, "general", ("dog", 0.9), ("cat", 0.5)), Found(B, "general"), Found(c, "general", ("bird", 0.6), ("dog", 0.4))]);

        var read = await _marks.GetTagsAfterAsync(0);

        read.Files.Select(f => f.Path).Should().Equal(A, B, c);
        Words(read).Should().Equal("a.png: cat dog", "b.png: ", "c.png: bird dog");
        read.Files.Should().OnlyContain(f => f.TagIds.SequenceEqual(f.TagIds.Order()), "whoever looks a tag up counts on it");
        read.Names.Values.Should().BeEquivalentTo("dog", "cat", "bird");
    }

    // By them whoever reads knows which rating the tags are of (review round 1).
    [Fact]
    public async Task EachFilesTags_ComeWithTheSizeAndTheTimeOfTheirRating()
    {
        await SeedAsync(Check(A, "general", (new GalleryTagName { Name = "dog" }, 0.4)));
        await _marks.SaveChecksAsync([Found(B, "general", ("dog", 0.9))]);

        var read = await _marks.GetTagsAfterAsync(0);

        read.Files.Select(f => (f.Path, f.FileSize, f.FileLastWriteUtc)).Should().Equal((A, 1234L, Written), (B, 4321L, Written.AddDays(1)));
        read.Files.Should().OnlyContain(f => f.FileLastWriteUtc.Kind == DateTimeKind.Utc);
        var known = await _marks.GetAsync();
        (read.Files[0].AreOf(known.Checks[A]), read.Files[1].AreOf(known.Checks[B]), read.Files[0].AreOf(known.Checks[B])).Should().Be((true, true, false));
    }

    [Fact]
    public async Task OnlyWhatIsNew_IsReadAfterTheFirstTime_AndAFileThatWasCheckedAgainIsNew()
    {
        (await _marks.GetTagsAfterAsync(0)).Should().BeEquivalentTo(new GalleryTagsRead([], new Dictionary<int, string>(), 0));
        await _marks.SaveChecksAsync([Found(A, "general", ("dog", 0.9)), Found(B, "general", ("cat", 0.9))]);
        var first = await _marks.GetTagsAfterAsync(0);

        var nothing = await _marks.GetTagsAfterAsync(first.LastCheckId);
        (nothing.Files.Count, nothing.LastCheckId).Should().Be((0, first.LastCheckId));

        // The newest one is taken out and put in again: its old number must not come back.
        await _marks.SaveChecksAsync([Found(B.ToUpperInvariant(), "general", ("fox", 0.9), ("dog", 0.8))]);
        var second = await _marks.GetTagsAfterAsync(first.LastCheckId);

        second.LastCheckId.Should().BeGreaterThan(first.LastCheckId);
        second.Files.Should().ContainSingle().Which.Path.Should().Be(B.ToUpperInvariant());
        second.Files[0].TagIds.Select(id => second.Names[id]).Should().BeEquivalentTo("dog", "fox");
        Words(await _marks.GetTagsAfterAsync(0)).Should().Equal("a.png: dog", "B.PNG: dog fox");
    }

    // A batch that is saved between its statements would give a rating without its tags, or a tag without its name.
    [Fact]
    public async Task ABatchThatIsSavedDuringTheRead_IsNotInIt_AndComesWithTheNextOne()
    {
        await _marks.SaveChecksAsync([Found(A, "general", ("dog", 0.9))]);
        var isSaved = false;
        var slow = new StudioTestDb(_studio.File, new AfterAQuery(async () =>
        {
            if (isSaved) return;
            isSaved = true;
            await _marks.SaveChecksAsync([Found(A, "general", ("cat", 0.9)), Found(B, "general", ("fox", 0.9))]);
        }));
        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(DatabaseStatus.Ready);

        var read = await new GalleryMarks(slow, database.Object, _writes).GetTagsAfterAsync(0);

        isSaved.Should().BeTrue();
        Words(read).Should().Equal("a.png: dog");
        Words(await _marks.GetTagsAfterAsync(read.LastCheckId)).Should().Equal("a.png: cat", "b.png: fox");
    }

    private sealed class AfterAQuery(Func<Task> action) : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public override async ValueTask<System.Data.Common.DbDataReader> ReaderExecutedAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandExecutedEventData eventData, System.Data.Common.DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            // The snapshot begins with the first row.
            await action();
            return result;
        }
    }

    // ---------- marking ----------

    [Fact]
    public async Task AMark_IsSet_Changed_AndTakenBack()
    {
        await _marks.SetMarkAsync([A, B], true);
        (await MarksAsync()).Should().BeEquivalentTo(new Dictionary<string, bool> { [A] = true, [B] = true });

        await _marks.SetMarkAsync([A], false);
        (await MarksAsync()).Should().BeEquivalentTo(new Dictionary<string, bool> { [A] = false, [B] = true });

        await _marks.SetMarkAsync([A], null);
        (await MarksAsync()).Should().BeEquivalentTo(new Dictionary<string, bool> { [B] = true });
        _raised.Should().Be(3);
    }

    [Fact]
    public async Task ACallThatChangesNothing_IsSilent()
    {
        await _marks.SetMarkAsync([], true);
        await _marks.SetMarkAsync([A], null);
        _raised.Should().Be(0);

        await _marks.SetMarkAsync([A], true);
        await _marks.SetMarkAsync([A], true);
        _raised.Should().Be(1);

        await _marks.SetMarkAsync([A, B], true);
        _raised.Should().Be(2, "one of the two is new");
    }

    // SQLite's NOCASE folds only ASCII: two spellings of an umlaut would be two files.
    [Theory]
    [InlineData(@"X:\Fixture\Bilder\a.png", @"x:\fixture\BILDER\A.PNG")]
    [InlineData(@"X:\Fixture\Küste\grün.png", @"X:\FIXTURE\KÜSTE\GRÜN.PNG")]
    public async Task PathsThatDifferOnlyInCase_AreOneFile(string path, string other)
    {
        await _marks.SetMarkAsync([path, other], true);
        (await MarksAsync()).Should().ContainSingle().Which.Key.Should().Be(path);
        (await MarksAsync())[other].Should().BeTrue();

        await _marks.SetMarkAsync([other], false);
        (await MarksAsync()).Should().ContainSingle().Which.Value.Should().BeFalse();

        await _marks.SetMarkAsync([other], null);
        (await MarksAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task ThirtyThousandFiles_AreMarkedInSeconds()
    {
        string[] paths = [.. Enumerable.Range(0, 30_000).Select(i => $@"X:\Fixture\Gallery\{i / 100}\picture-{i}.png")];
        var watch = System.Diagnostics.Stopwatch.StartNew();

        await _marks.SetMarkAsync(paths, true);
        await _marks.SetMarkAsync(paths, false);
        (await MarksAsync()).Should().HaveCount(30_000).And.OnlyContain(m => !m.Value);
        await _marks.SetMarkAsync(paths, null);

        (await MarksAsync()).Should().BeEmpty();
        _raised.Should().Be(3);
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(60), "three changes of all of them, on a busy PC");
    }

    [Fact]
    public async Task AListenerThatThrows_StopsNobody()
    {
        _marks.Changed += () => throw new InvalidOperationException("Fixture: a page that went away.");
        var after = 0;
        _marks.Changed += () => after++;

        await _marks.SetMarkAsync([A], true);

        (_raised, after).Should().Be((1, 1));
    }

    [Fact]
    public async Task ACancelledCall_ChangesNothing()
    {
        var mark = () => _marks.SetMarkAsync([A], true, new CancellationToken(canceled: true));

        await mark.Should().ThrowAsync<OperationCanceledException>();
        (await MarksAsync()).Should().BeEmpty();
        _raised.Should().Be(0);
    }

    // An import waits while this is above zero: one that stayed up would hold up every batch from then on.
    [Fact]
    public async Task AMark_SaysThatItWaits_UntilItEnded_AlsoWhenItFailed()
    {
        var seen = new List<int>();
        var breaking = new StudioTestDb(_studio.File, new OnSave(() =>
        {
            seen.Add(_writes.Waiting);
            throw new IOException("Fixture: the disk is full.");
        }));
        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(DatabaseStatus.Ready);
        var marks = new GalleryMarks(breaking, database.Object, _writes);

        await ((Func<Task>)(() => marks.SetMarkAsync([A], true))).Should().ThrowAsync<IOException>();
        (seen.Single(), _writes.Waiting).Should().Be((1, 0));

        await _marks.SetMarkAsync([A], true);
        await _marks.SetMarkAsync([A], true);
        _writes.Waiting.Should().Be(0, "nor after one that changed nothing");
    }

    private sealed class OnSave(Action action) : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            action();
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    // ---------- Studio's own tagger (#82) ----------

    private static PictureCheck Found(string path, string label, params (string Name, double Confidence)[] tags) =>
        new(path, 4321, Written.AddDays(1), new PictureTags(label, 0.6, [.. tags.Select(t => new GalleryTag(t.Name, t.Confidence))]));

    [Fact]
    public async Task ACheck_IsSavedWithItsTags_AsStudios()
    {
        await _marks.SaveChecksAsync([Found(A, "general", ("dog", 0.9), ("outdoor", 0.5)), Found(B, "explicit", ("dog", 0.4))]);

        var known = await _marks.GetAsync();
        known.Checks[A].Should().Be(new GalleryCheck("general", 0.6, 4321, Written.AddDays(1), true));
        known.Checks[B].RatingLabel.Should().Be("explicit");
        (await _marks.GetTagsAsync(A)).Should().Equal(new GalleryTag("dog", 0.9), new GalleryTag("outdoor", 0.5));
        (await _marks.GetTagsAsync(B)).Should().Equal(new GalleryTag("dog", 0.4));
        _raised.Should().Be(1, "once per batch");

        await using var ctx = _studio.CreateDbContext();
        (await ctx.GalleryChecks.Select(c => c.Source).Distinct().SingleAsync()).Should().Be("Studio");
        (await ctx.GalleryTags.CountAsync()).Should().Be(2, "a word is there once");
    }

    [Theory]
    [InlineData(@"X:\Fixture\Bilder\a.png", @"x:\fixture\BILDER\A.PNG")]
    [InlineData(@"X:\Fixture\Küste\grün.png", @"X:\FIXTURE\KÜSTE\GRÜN.PNG")]
    public async Task ANewCheck_TakesTheOldOnesPlace_InAnyCase(string path, string other)
    {
        await SeedAsync(Check(path, "general", (new GalleryTagName { Name = "dog" }, 0.4), (new GalleryTagName { Name = "cat" }, 0.4)), Check(B, "general"));

        await _marks.SaveChecksAsync([Found(other, "explicit", ("dog", 0.8))]);

        var known = await _marks.GetAsync();
        known.Checks.Should().HaveCount(2);
        known.Checks[path].Should().Be(new GalleryCheck("explicit", 0.6, 4321, Written.AddDays(1), true));
        known.Checks[B].RatingLabel.Should().Be("general", "it was not asked for");
        (await _marks.GetTagsAsync(path)).Should().Equal([new GalleryTag("dog", 0.8)], "the old tags are gone");
    }

    [Fact]
    public async Task TheUsersMarks_StayAsTheyAre()
    {
        await _marks.SetMarkAsync([A], false);

        await _marks.SaveChecksAsync([Found(A, "explicit"), Found(B, "explicit")]);

        (await MarksAsync()).Should().BeEquivalentTo(new Dictionary<string, bool> { [A] = false });
    }

    [Fact]
    public async Task APathThatIsInABatchTwice_AndATagThatIsInACheckTwice_AreSavedOnce()
    {
        await _marks.SaveChecksAsync([Found(A, "general"), Found(A.ToUpperInvariant(), "explicit", ("dog", 0.8), ("dog", 0.4))]);

        (await _marks.GetAsync()).Checks.Should().ContainSingle().Which.Value.RatingLabel.Should().Be("explicit", "the last one counts");
        (await _marks.GetTagsAsync(A)).Should().Equal(new GalleryTag("dog", 0.8));
    }

    [Fact]
    public async Task ThatThereIsNothingToSave_IsNoNews()
    {
        await _marks.SaveChecksAsync([]);

        _raised.Should().Be(0);
    }

    // SQLite tells it by the unique name. The word is put in on the same connection, right before the save: another one would wait for the lock.
    [Fact]
    public async Task AWordAnotherWriterAddedMeanwhile_IsReadAgain_AndTheBatchIsSaved()
    {
        var marks = RacedBy(tries: 1, out var tried);

        await marks.SaveChecksAsync([Found(A, "general", ("dog", 0.9))]);

        tried().Should().Be(2, "it was tried once more");
        (await _marks.GetTagsAsync(A)).Should().Equal(new GalleryTag("dog", 0.9));
        _writes.Waiting.Should().Be(0);
    }

    [Fact]
    public async Task AWordThatIsInTheWayTwice_IsTheCallersError_AndTheOldCheckStays()
    {
        await SeedAsync(Check(A, "sensitive", (new GalleryTagName { Name = "cat" }, 0.4)));
        var marks = RacedBy(tries: 9, out var tried);
        var raised = 0;
        marks.Changed += () => raised++;

        await ((Func<Task>)(() => marks.SaveChecksAsync([Found(A, "general", ("dog", 0.9))]))).Should().ThrowAsync<DbUpdateException>();

        (tried(), raised, _writes.Waiting).Should().Be((2, 0, 0));
        (await _marks.GetAsync()).Checks[A].RatingLabel.Should().Be("sensitive", "all of a batch or nothing");
        (await _marks.GetTagsAsync(A)).Should().Equal(new GalleryTag("cat", 0.4));
    }

    private GalleryMarks RacedBy(int tries, out Func<int> tried)
    {
        var count = 0;
        tried = () => count;
        var raced = new StudioTestDb(_studio.File, new BeforeSave(async context =>
        {
            if (++count <= tries) await context.Database.ExecuteSqlRawAsync("INSERT INTO GalleryTags (Name) VALUES ('dog')");
        }));
        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(DatabaseStatus.Ready);
        return new GalleryMarks(raced, database.Object, _writes);
    }

    private sealed class BeforeSave(Func<DbContext, Task> action) : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            await action(eventData.Context!);
            return result;
        }
    }

    [Fact]
    public async Task ACancelledBatch_SavesNothing()
    {
        await ((Func<Task>)(() => _marks.SaveChecksAsync([Found(A, "general")], new CancellationToken(canceled: true)))).Should().ThrowAsync<OperationCanceledException>();

        (await _marks.GetAsync()).Checks.Should().BeEmpty();
        (_raised, _writes.Waiting).Should().Be((0, 0));
    }

    // The mark's own click is waited for by the user, the batch by nobody.
    [Fact]
    public async Task AMarkThatWaits_GoesBeforeABatch()
    {
        var writes = new UserWrites { Limit = TimeSpan.FromMinutes(5) };
        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(DatabaseStatus.Ready);
        var turn = writes.Begin();
        var save = new GalleryMarks(_studio, database.Object, writes).SaveChecksAsync([Found(A, "general")]);

        save.IsCompleted.Should().BeFalse();
        writes.Waiting.Should().Be(1, "the batch has not asked for the lock");

        turn.Dispose();
        await save;
        (await _marks.GetAsync()).Checks.Should().ContainSingle();
    }

    // ---------- which rated pictures are still (#101) ----------

    /// <summary>What was found for the file as <see cref="Check"/> has it.</summary>
    private static StillFound Still(string path, bool isStill = true) => new(path, 1234, Written, isStill);

    private async Task<bool?> IsStillAsync(string path) => (await _marks.GetAsync()).Checks[path].IsStill;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhetherAPictureIsStill_IsNotedOnItsRating_InAnyCase(bool isStill)
    {
        const string umlaut = @"X:\Fixture\Küste\grün.png";
        await SeedAsync(Check(A, "general"), Check(B, "general"), Check(umlaut, "general"));
        (await IsStillAsync(A)).Should().BeNull("nobody has looked");

        await _marks.SetStillAsync([Still(A.ToLowerInvariant(), isStill), Still(umlaut.ToUpperInvariant(), isStill)]);

        (await IsStillAsync(A), await IsStillAsync(B), await IsStillAsync(umlaut)).Should().Be((isStill, null, isStill));
        (await _marks.GetAsync()).Checks[A].Should().Be(new GalleryCheck("general", 0.75, 1234, Written, isStill), "nothing else is changed");
        (_raised, _writes.Waiting).Should().Be((1, 0), "once for all of them");
    }

    // What was found is of one file: a picture that was saved over and rated again is another.
    [Theory]
    [InlineData(1, 0)]
    [InlineData(-1, 0)]
    [InlineData(0, 1)]
    [InlineData(0, -1)]
    public async Task WhatWasFoundOfAnotherFile_IsNotNoted(long bytes, long ticks)
    {
        await SeedAsync(Check(A, "general"));

        await _marks.SetStillAsync([new StillFound(A, 1234 + bytes, Written.AddTicks(ticks), true)]);

        (await IsStillAsync(A)).Should().BeNull();
        _raised.Should().Be(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatIsNotedAlready_Stays_AndIsNoNews(bool isStill)
    {
        await SeedAsync(Check(A, "general"));
        await _marks.SetStillAsync([Still(A, isStill)]);

        await _marks.SetStillAsync([Still(A, !isStill)]);
        await _marks.SetStillAsync([Still(A, isStill)]);

        (await IsStillAsync(A)).Should().Be(isStill);
        _raised.Should().Be(1);
    }

    [Fact]
    public async Task APathWithoutARating_GetsNone_AndIsNoNews()
    {
        await SeedAsync(Check(A, "general"));

        await _marks.SetStillAsync([]);
        await _marks.SetStillAsync([Still(B)]);
        _raised.Should().Be(0);

        await _marks.SetStillAsync([Still(B), Still(A)]);
        (await _marks.GetAsync()).Checks.Keys.Should().Equal(A);
        ((await IsStillAsync(A)), _raised).Should().Be((true, 1), "the other one is noted all the same");
    }

    // Asked for in several questions, saved in one transaction.
    [Fact]
    public async Task MorePathsThanOneQuestionTakes_AreNotedAtOnce()
    {
        string[] paths = [.. Enumerable.Range(0, 1234).Select(i => $@"X:\Fixture\Gallery\picture-{i}.png")];
        await SeedAsync([.. paths.Select(p => Check(p, "general"))]);

        await _marks.SetStillAsync([.. paths.Select((p, i) => Still(p, i % 2 == 0))]);

        var known = await _marks.GetAsync();
        paths.Select(p => known.Checks[p].IsStill).Should().Equal(paths.Select((_, i) => (bool?)(i % 2 == 0)));
        _raised.Should().Be(1);
    }

    // The filter by tags reads what is new by the rating's number (#83): a row that was taken out and put in again would be read again.
    [Fact]
    public async Task TheRatingsNumber_ItsTagsAndTheMarks_StayAsTheyAre()
    {
        await SeedAsync(Check(A, "general", (new GalleryTagName { Name = "dog" }, 0.4)), Check(B, "general"));
        await _marks.SetMarkAsync([A], true);
        var before = await _marks.GetTagsAfterAsync(0);

        await _marks.SetStillAsync([Still(A), Still(B, false)]);

        (await _marks.GetTagsAfterAsync(before.LastCheckId)).Files.Should().BeEmpty();
        (await _marks.GetTagsAfterAsync(0)).Should().BeEquivalentTo(before);
        (await _marks.GetTagsAsync(A)).Should().Equal(new GalleryTag("dog", 0.4));
        (await MarksAsync()).Should().BeEquivalentTo(new Dictionary<string, bool> { [A] = true });
    }

    // The tagger is shown still pictures only: a new rating needs no look.
    [Fact]
    public async Task ACheckOfStudiosTagger_IsOfAStillPicture_WhateverWasNotedBefore()
    {
        await SeedAsync(Check(A, "general"), Check(B, "general"));
        await _marks.SetStillAsync([Still(A, false)]);

        await _marks.SaveChecksAsync([Found(A, "general"), Found(B, "explicit")]);

        (await IsStillAsync(A), await IsStillAsync(B)).Should().Be((true, true));
    }

    // Review round 1: whoever only has to know whether anything is left to look at.
    [Fact]
    public async Task WhatNobodyHasLookedAt_IsTwoNumbers()
    {
        (await _marks.GetNotLookedAtAsync()).Should().Be(new RatingsNotLookedAt(0, 0), "there is no rating");
        await SeedAsync(Check(A, "general"));
        await SeedAsync(Check(B, "explicit"));
        await SeedAsync(Check(@"X:\Fixture\Bilder\c.png", "general"));
        int[] ids;
        await using (var ctx = _studio.CreateDbContext())
            ids = await ctx.GalleryChecks.OrderBy(c => c.Id).Select(c => c.Id).ToArrayAsync();
        (await _marks.GetNotLookedAtAsync()).Should().Be(new RatingsNotLookedAt(3, ids[2]));

        // Looked at, still or not, and replaced by the tagger's: each is one less.
        await _marks.SetStillAsync([Still(A, false)]);
        (await _marks.GetNotLookedAtAsync()).Should().Be(new RatingsNotLookedAt(2, ids[2]));
        await _marks.SaveChecksAsync([Found(@"X:\Fixture\Bilder\c.png", "general")]);
        (await _marks.GetNotLookedAtAsync()).Should().Be(new RatingsNotLookedAt(1, ids[1]));
        await _marks.SetStillAsync([Still(B)]);
        (await _marks.GetNotLookedAtAsync()).Should().Be(new RatingsNotLookedAt(0, 0));

        // As the import brings one: its number was never there before.
        await SeedAsync(Check(@"X:\Fixture\Bilder\d.png", "general"));
        var now = await _marks.GetNotLookedAtAsync();
        (now.Count, now.LastCheckId > ids[2]).Should().Be((1, true));
    }

    // Counted in the database: reading the ratings to count them is what it is there to save.
    [Fact]
    public async Task ThatQuestion_IsOneStatement_WithOneRow()
    {
        await SeedAsync(Check(A, "general"), Check(B, "general"));
        var statements = new List<string>();
        var watched = new StudioTestDb(_studio.File, new OnRead(statements.Add));
        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(DatabaseStatus.Ready);

        (await new GalleryMarks(watched, database.Object, _writes).GetNotLookedAtAsync()).Count.Should().Be(2);

        statements.Should().ContainSingle().Which.Should().ContainAll("COUNT(*)", "MAX(").And.NotContain("FilePath");
    }

    private sealed class OnRead(Action<string> statement) : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            statement(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task ACancelledNote_ChangesNothing()
    {
        await SeedAsync(Check(A, "general"));

        await ((Func<Task>)(() => _marks.SetStillAsync([Still(A)], new CancellationToken(canceled: true)))).Should().ThrowAsync<OperationCanceledException>();

        (await IsStillAsync(A)).Should().BeNull();
        (_raised, _writes.Waiting).Should().Be((0, 0));
    }

    // An import that runs leaves a gap for it, as for a mark.
    [Fact]
    public async Task WhatWasFound_SaysThatItWaits_UntilItEnded()
    {
        await SeedAsync(Check(A, "general"));
        var seen = new List<int>();
        var watched = new StudioTestDb(_studio.File, new OnSave(() => seen.Add(_writes.Waiting)));
        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(DatabaseStatus.Ready);

        await new GalleryMarks(watched, database.Object, _writes).SetStillAsync([Still(A)]);

        (seen.Single(), _writes.Waiting).Should().Be((1, 0));
    }

    [Fact]
    public async Task AMarkThatWaits_GoesBeforeWhatWasFound()
    {
        await SeedAsync(Check(A, "general"));
        var writes = new UserWrites { Limit = TimeSpan.FromMinutes(5) };
        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(DatabaseStatus.Ready);
        var turn = writes.Begin();
        var save = new GalleryMarks(_studio, database.Object, writes).SetStillAsync([Still(A)]);

        save.IsCompleted.Should().BeFalse();
        writes.Waiting.Should().Be(1, "it has not asked for the lock");

        turn.Dispose();
        await save;
        (await IsStillAsync(A)).Should().BeTrue();
    }

    // ---------- the library is not open ----------

    [Theory]
    [InlineData(DatabaseStatus.NotInitialized, "Studio's library is still opening.")]
    [InlineData(DatabaseStatus.Opening, "Studio's library is still opening.")]
    [InlineData(DatabaseStatus.Unavailable, "Studio's library could not be opened: the file is locked")]
    public async Task WhileTheLibraryIsNotReady_EveryCallSaysSo(DatabaseStatus status, string message)
    {
        _status = status;

        foreach (var call in new Func<Task>[] { () => _marks.GetAsync(), () => _marks.SetMarkAsync([A], true), () => _marks.GetTagsAsync(A), () => _marks.GetTagsAfterAsync(0), () => _marks.SaveChecksAsync([Found(A, "general")]), () => _marks.SetStillAsync([Still(A)]), () => _marks.GetNotLookedAtAsync() })
            (await call.Should().ThrowAsync<LibraryNotOpenException>()).Which.Message.Should().Be(message);

        _status = DatabaseStatus.Ready;
        (await MarksAsync()).Should().BeEmpty();
        _raised.Should().Be(0);
    }
}
