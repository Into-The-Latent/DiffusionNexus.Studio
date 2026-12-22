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
        known.Checks[A.ToLowerInvariant()].Should().Be(new GalleryCheck("explicit", 0.75, 1234, Written));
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

    // ---------- the library is not open ----------

    [Theory]
    [InlineData(DatabaseStatus.NotInitialized, "Studio's library is still opening.")]
    [InlineData(DatabaseStatus.Opening, "Studio's library is still opening.")]
    [InlineData(DatabaseStatus.Unavailable, "Studio's library could not be opened: the file is locked")]
    public async Task WhileTheLibraryIsNotReady_EveryCallSaysSo(DatabaseStatus status, string message)
    {
        _status = status;

        foreach (var call in new Func<Task>[] { () => _marks.GetAsync(), () => _marks.SetMarkAsync([A], true), () => _marks.GetTagsAsync(A) })
            (await call.Should().ThrowAsync<LibraryNotOpenException>()).Which.Message.Should().Be(message);

        _status = DatabaseStatus.Ready;
        (await MarksAsync()).Should().BeEmpty();
        _raised.Should().Be(0);
    }
}
