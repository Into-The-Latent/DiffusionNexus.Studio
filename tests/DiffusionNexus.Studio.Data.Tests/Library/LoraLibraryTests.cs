using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Legacy;
using System.Data.Common;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Library;

/// <summary>
/// The library's queries and the missing-files operations, against a temp Studio database seeded through the internal
/// context. Card tests use made-up paths under <c>X:\Fixture\</c> (nothing reads them from disk); the check and the
/// removal use real files in the temp folder.
/// </summary>
public class LoraLibraryTests : IAsyncLifetime
{
    private const string Loras = @"X:\Fixture\Loras";

    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly TempDir _dir = new();
    private StudioTestDb _studio = null!;

    /// <summary>The <c>loraFolders</c> setting the library reads; a test may change it between loads.</summary>
    private IReadOnlyList<FolderSetting>? _folders = [new(Loras, true)];

    public async Task InitializeAsync() => _studio = await StudioTestDb.CreateAsync(_dir.File("studio.db"));

    public Task DisposeAsync()
    {
        _dir.Dispose();
        return Task.CompletedTask;
    }

    private string ThumbnailFolder => _dir.File("thumbnails");

    /// <summary>
    /// The library on the test database. The made-up <c>X:</c> drive is never reachable, whatever this machine has; every
    /// other root (the temp folder's) is checked for real, unless a test passes its own check.
    /// </summary>
    /// <param name="disk">The whole disk seam; when given, <paramref name="rootReachable"/> is not used.</param>
    private LoraLibrary Library(IDbContextFactory<StudioDbContext>? factory = null, Func<string, bool>? rootReachable = null, LibraryDisk? disk = null)
    {
        var settings = new Mock<IStudioSettingsStore>(MockBehavior.Strict);
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new SettingsLoad(
                new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = _folders }), WasReset: false));
        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(DatabaseStatus.Ready);
        return new LoraLibrary(
            factory ?? _studio,
            new StudioDataOptions(_studio.File, ThumbnailFolder),
            settings.Object,
            database.Object,
            disk ?? new LibraryDisk
            {
                RootReachable = rootReachable ?? (root => !root.StartsWith("X:", StringComparison.OrdinalIgnoreCase) && Directory.Exists(root)),
            });
    }

    // ---- Seeding ----

    private static ModelVersion Version(
        string name,
        ModelFile[]? files = null,
        DateTimeOffset? published = null,
        DateTimeOffset? created = null,
        string? baseModel = "SDXL 1.0",
        int? civitaiId = null,
        ModelImage[]? pictures = null,
        string[]? triggers = null,
        string? description = null) => new()
        {
            Name = name,
            Files = [.. files ?? []],
            PublishedAt = published,
            CreatedAt = created ?? T0,
            BaseModelRaw = baseModel,
            CivitaiId = civitaiId,
            Images = [.. pictures ?? []],
            TriggerWords = [.. (triggers ?? []).Select((w, i) => new TriggerWord { Word = w, Order = i })],
            Description = description,
        };

    private static ModelFile LoraFile(string? path, bool valid = true, DateTimeOffset? verifiedAt = null, bool primary = true) => new()
    {
        FileName = path is null ? "no_path.safetensors" : Path.GetFileName(path),
        LocalPath = path,
        IsLocalFileValid = valid,
        LocalFileVerifiedAt = verifiedAt,
        IsPrimary = primary,
    };

    private static ModelImage Picture(
        NsfwLevel rating = NsfwLevel.PG,
        string? url = null,
        int sortOrder = 0,
        string? mediaType = "image",
        int width = 512,
        int height = 768,
        string? thumbnail = null) => new()
        {
            NsfwRating = rating,
            Url = url ?? $"https://image.civitai.com/fixture/{Guid.NewGuid():N}.jpeg",
            SortOrder = sortOrder,
            MediaType = mediaType,
            Width = width,
            Height = height,
            ThumbnailFile = thumbnail,
        };

    private static Model Lora(string name, int? page = null, params ModelVersion[] versions) => new()
    {
        Name = name,
        Type = ModelType.LORA,
        CivitaiModelPageId = page,
        CreatedAt = T0,
        Versions = [.. versions],
    };

    private async Task SeedAsync(params Model[] models)
    {
        await using var ctx = _studio.CreateDbContext();
        ctx.Models.AddRange(models);
        await ctx.SaveChangesAsync();
    }

    private static string In(string folder, string file) => Path.Combine(folder, file);

    // ---- Cards ----

    [Fact]
    public async Task Cards_GroupByPageAndFolder()
    {
        _folders = [new(@"X:\Fixture\Loras\A", true), new(@"X:\Fixture\Loras\B", true)];
        var first = Lora("Page 100 first row", 100, Version("v1", [LoraFile(@"X:\Fixture\Loras\A\one.safetensors")], published: T0));
        var second = Lora("Page 100 second row", 100, Version("v2", [LoraFile(@"X:\Fixture\Loras\A\two.safetensors")], published: T0.AddDays(1)));
        var inB = Lora("Page 100 in B", 100, Version("v3", [LoraFile(@"X:\Fixture\Loras\B\three.safetensors")]));
        var other = Lora("Page 200", 200, Version("v4", [LoraFile(@"X:\Fixture\Loras\A\four.safetensors")]));
        await SeedAsync(first, second, inB, other);

        var cards = await Library().GetCardsAsync();

        cards.Select(c => c.Key).Should().BeEquivalentTo(
            @"page:100|x:\fixture\loras\a", @"page:100|x:\fixture\loras\b", @"page:200|x:\fixture\loras\a");

        var a = cards.Single(c => c.Key == @"page:100|x:\fixture\loras\a");
        a.ModelIds.Should().Equal(first.Id, second.Id);
        a.VersionCount.Should().Be(2);
        a.FolderPath.Should().Be(@"X:\Fixture\Loras\A");
        a.CivitaiPageId.Should().Be(100);
        // The newest version's row names the card.
        a.Name.Should().Be("Page 100 second row");
        a.FileName.Should().Be("two");

        var b = cards.Single(c => c.Key == @"page:100|x:\fixture\loras\b");
        b.ModelIds.Should().Equal(inB.Id);
        b.FilePath.Should().Be(@"X:\Fixture\Loras\B\three.safetensors");
        b.FolderPath.Should().Be(@"X:\Fixture\Loras\B");
    }

    [Fact]
    public async Task Cards_ModelWithoutPage_IsOwnCard()
    {
        var first = Lora("Same name", page: null, Version("v1", [LoraFile(In(Loras, "first.safetensors"))]));
        var second = Lora("Same name", page: null, Version("v1", [LoraFile(In(Loras, "second.safetensors"))]));
        await SeedAsync(first, second);

        var cards = await Library().GetCardsAsync();

        cards.Select(c => c.Key).Should().BeEquivalentTo($@"model:{first.Id}|x:\fixture\loras", $@"model:{second.Id}|x:\fixture\loras");
        cards.Should().OnlyContain(c => c.CivitaiPageId == null && c.ModelIds.Count == 1);

        // Without folders there is no folder part, and still one card per model.
        _folders = null;
        var unfoldered = await Library().GetCardsAsync();
        unfoldered.Select(c => c.Key).Should().BeEquivalentTo($"model:{first.Id}|", $"model:{second.Id}|");
        unfoldered.Should().OnlyContain(c => c.FolderPath == "");
    }

    [Fact]
    public async Task Cards_OnlyLoraFamily()
    {
        ModelType[] types =
        [
            ModelType.LORA, ModelType.LoCon, ModelType.DoRA, ModelType.Unknown,
            ModelType.VAE, ModelType.TextEncoder, ModelType.Checkpoint, ModelType.Controlnet, ModelType.Upscaler,
        ];
        var models = types.Select((t, i) =>
        {
            var model = Lora(t.ToString(), page: 300 + i, Version("v1", [LoraFile(In(Loras, $"{t}.safetensors"))]));
            model.Type = t;
            return model;
        }).ToArray();
        await SeedAsync(models);

        var cards = await Library().GetCardsAsync();

        cards.Select(c => c.Name).Should().BeEquivalentTo("LORA", "LoCon", "DoRA", "Unknown");
    }

    [Fact]
    public async Task Cards_LeaveOutVerifiedMissing_KeepUnverified()
    {
        await SeedAsync(
            Lora("Verified missing", 1, Version("v1", [LoraFile(In(Loras, "gone.safetensors"), valid: false, verifiedAt: T0)])),
            Lora("Never verified", 2, Version("v1", [LoraFile(In(Loras, "unchecked.safetensors"), valid: false, verifiedAt: null)])),
            Lora("Verified there", 3, Version("v1", [LoraFile(In(Loras, "there.safetensors"), valid: true, verifiedAt: T0)])),
            Lora("No path", 4, Version("v1", [LoraFile(null)])),
            Lora("Empty path", 5, Version("v1", [LoraFile("")])));

        var cards = await Library().GetCardsAsync();

        cards.Select(c => c.Name).Should().BeEquivalentTo("Never verified", "Verified there");
    }

    [Fact]
    public async Task Cards_OnlyUnderEnabledFolders_AllWhenNoFolders()
    {
        _folders =
        [
            new(Loras, true),
            new(@"X:\Fixture\Loras\Nested", true),
            new(@"X:\Fixture\Loras\Off", false),
            new(@"X:\Fixture\Disabled", false),
        ];
        await SeedAsync(
            Lora("In Loras", 1, Version("v1", [LoraFile(In(Loras, "a.safetensors"))])),
            Lora("In Nested", 2, Version("v1", [LoraFile(@"X:\Fixture\Loras\Nested\b.safetensors")])),
            Lora("Under Off", 3, Version("v1", [LoraFile(@"X:\Fixture\Loras\Off\c.safetensors")])),
            Lora("In Disabled", 4, Version("v1", [LoraFile(@"X:\Fixture\Disabled\d.safetensors")])),
            Lora("Elsewhere", 5, Version("v1", [LoraFile(@"X:\Fixture\Elsewhere\e.safetensors")])));

        var cards = await Library().GetCardsAsync();

        cards.ToDictionary(c => c.Name, c => c.FolderPath).Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["In Loras"] = Loras,
            // The longest enabled folder wins.
            ["In Nested"] = @"X:\Fixture\Loras\Nested",
            // A disabled folder claims nothing; the enabled folder above it still does.
            ["Under Off"] = Loras,
        });

        _folders = null;
        (await Library().GetCardsAsync()).Should().HaveCount(5);

        _folders = [];
        (await Library().GetCardsAsync()).Should().HaveCount(5);

        _folders = [new(Loras, false)];
        (await Library().GetCardsAsync()).Should().BeEmpty("only disabled folders: nothing is claimed");
    }

    [Fact]
    public async Task Cards_FolderMatchIgnoresCaseAndTrailingSlash()
    {
        _folders = [new(@"X:\Fixture\Models\Lora\", true), new("X:/Fixture/Models", true)];
        await SeedAsync(
            Lora("Other case", 1, Version("v1", [LoraFile(@"x:\fixture\models\lora\x.safetensors")])),
            Lora("Forward slashes", 2, Version("v1", [LoraFile(@"x:\fixture\models\sub\y.safetensors")])),
            Lora("Sibling folder", 3, Version("v1", [LoraFile(@"X:\Fixture\ModelsOld\a.safetensors")])));

        var cards = await Library().GetCardsAsync();

        cards.Select(c => (c.Name, c.FolderPath, c.Key)).Should().BeEquivalentTo(new[]
        {
            ("Other case", @"X:\Fixture\Models\Lora", @"page:1|x:\fixture\models\lora"),
            ("Forward slashes", "X:/Fixture/Models", "page:2|x:/fixture/models"),
        });
    }

    [Fact]
    public async Task Cards_BlankFolderEntriesClaimNothing()
    {
        await SeedAsync(
            Lora("One", 1, Version("v1", [LoraFile(In(Loras, "one.safetensors"))])),
            Lora("Two", 2, Version("v1", [LoraFile(@"X:\Fixture\Elsewhere\two.safetensors")])));

        _folders = [new("", true)];
        (await Library().GetCardsAsync()).Should().BeEmpty("a blank enabled entry is a setting, and it claims nothing");

        _folders = [new("  ", false)];
        (await Library().GetCardsAsync()).Should().BeEmpty();

        _folders = [new("", true), new(Loras, true)];
        (await Library().GetCardsAsync()).Select(c => c.Name).Should().Equal("One");

        _folders = null;
        (await Library().GetCardsAsync()).Should().HaveCount(2);

        _folders = [];
        (await Library().GetCardsAsync()).Should().HaveCount(2);
    }

    [Fact]
    public async Task Cards_DriveRootAndUncFolders()
    {
        _folders = [new(@"Y:\", true), new(@"\\fixture-server\share\loras\", true)];
        await SeedAsync(
            Lora("On the root", 1, Version("v1", [LoraFile(@"y:\deep\a.safetensors")])),
            Lora("On the share", 2, Version("v1", [LoraFile(@"\\FIXTURE-SERVER\share\loras\b.safetensors")])),
            Lora("Share sibling", 3, Version("v1", [LoraFile(@"\\fixture-server\share\lorasold\c.safetensors")])));

        var cards = await Library().GetCardsAsync();

        cards.Select(c => (c.Name, c.FolderPath, c.Key)).Should().BeEquivalentTo(new[]
        {
            // A drive root keeps its separator: "Y:" alone would mean the drive's current folder.
            ("On the root", @"Y:\", @"page:1|y:\"),
            ("On the share", @"\\fixture-server\share\loras", @"page:2|\\fixture-server\share\loras"),
        });
    }

    [Fact]
    public async Task Cards_ReadIsOneSnapshot()
    {
        // WAL, as startup sets it: a reader's snapshot never blocks a writer.
        await using (var ctx = _studio.CreateDbContext())
            await ctx.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");

        var xRated = Picture(NsfwLevel.X);
        await SeedAsync(Lora("X-rated", 1, Version("v1", [LoraFile(In(Loras, "x.safetensors"))], pictures: [xRated])));

        // Between the card rows and their pictures, another connection finds the file gone. A writer that had to wait
        // for the read would fail after one second instead of committing.
        var flip = new BeforePictures(() =>
        {
            using var writer = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = _studio.File,
                Pooling = false,
                DefaultTimeout = 1,
            }.ToString());
            writer.Open();
            using var command = writer.CreateCommand();
            command.CommandText = """UPDATE "ModelFiles" SET "IsLocalFileValid" = 0, "LocalFileVerifiedAt" = 1;""";
            command.ExecuteNonQuery().Should().Be(1);
        });

        var cards = await Library(new StudioTestDb(_studio.File, flip)).GetCardsAsync();

        flip.Flipped.Should().BeTrue();
        // One snapshot: the card as it was, with its picture and verdict. Never a card without its pictures, shown in SFW.
        cards.Should().ContainSingle().Which.Should().Match<LoraCard>(c => c.PictureId == xRated.Id && c.IsNsfw);
        (await Library().GetCardsAsync()).Should().BeEmpty("the next read sees the file gone");
    }

    /// <summary>Runs an action once, right before the first statement that reads pictures.</summary>
    private sealed class BeforePictures(Action action) : DbCommandInterceptor
    {
        public bool Flipped { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (!Flipped && command.CommandText.Contains("FROM \"ModelImages\"", StringComparison.Ordinal))
            {
                action();
                Flipped = true;
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    [Fact]
    public async Task Cards_SharedPath_MostRecentlyVerifiedWins()
    {
        await SeedAsync(
            Lora("Stale row", 1, Version("v1", [LoraFile(In(Loras, "shared.safetensors"), verifiedAt: T0)])),
            Lora("Owner row", 2, Version("v1", [LoraFile(@"x:\fixture\loras\SHARED.safetensors", verifiedAt: T0.AddHours(1))])),
            Lora("Never verified row", 3, Version("v1", [LoraFile(In(Loras, "shared.safetensors"), verifiedAt: null)])));

        var cards = await Library().GetCardsAsync();

        cards.Select(c => c.Name).Should().Equal("Owner row");
    }

    [Fact]
    public async Task Cards_ShownVersion_NewestPublishedThenCreated()
    {
        var published = Lora("By published", 1,
            Version("old", [LoraFile(In(Loras, "old.safetensors"))], published: T0, civitaiId: 11, triggers: ["old"]),
            Version("newest", [LoraFile(In(Loras, "newest.safetensors"))], published: T0.AddDays(30), civitaiId: 12, triggers: ["new", "est"]),
            Version("unpublished", [LoraFile(In(Loras, "unpublished.safetensors"))], published: null, created: T0.AddYears(1), civitaiId: 13),
            // Newer, but not installed: never the shown version.
            Version("not installed", [LoraFile(null)], published: T0.AddYears(2), civitaiId: 14));
        var created = Lora("By created", 2,
            Version("first", [LoraFile(In(Loras, "first.safetensors"))], created: T0, civitaiId: 21),
            Version("later", [LoraFile(In(Loras, "later.safetensors"))], created: T0.AddDays(5), civitaiId: 22));
        await SeedAsync(published, created);

        var cards = await Library().GetCardsAsync();

        var byPublished = cards.Single(c => c.CivitaiPageId == 1);
        (byPublished.CivitaiVersionId, byPublished.PublishedAt, byPublished.FileName, byPublished.VersionCount)
            .Should().Be(((int?)12, (DateTimeOffset?)T0.AddDays(30), "newest", 3));
        byPublished.TriggerWords.Should().Equal("new", "est");

        var byCreated = cards.Single(c => c.CivitaiPageId == 2);
        (byCreated.CivitaiVersionId, byCreated.PublishedAt, byCreated.FilePath)
            .Should().Be(((int?)22, (DateTimeOffset?)null, In(Loras, "later.safetensors")));
    }

    [Fact]
    public async Task Cards_PrimaryFile_InThisFolder_PrimaryFlagThenLowestId()
    {
        _folders = [new(@"X:\Fixture\Loras\A", true), new(@"X:\Fixture\Loras\B", true)];
        await SeedAsync(Lora("Two folders", 1, Version("v1",
        [
            LoraFile(@"X:\Fixture\Loras\A\not_primary.safetensors", primary: false),
            LoraFile(@"X:\Fixture\Loras\A\primary.safetensors", primary: true),
            LoraFile(@"X:\Fixture\Loras\B\first_b.safetensors", primary: false),
            LoraFile(@"X:\Fixture\Loras\B\second_b.safetensors", primary: false),
        ])));

        var cards = await Library().GetCardsAsync();

        cards.ToDictionary(c => c.FolderPath, c => c.FileName).Should().BeEquivalentTo(new Dictionary<string, string>
        {
            [@"X:\Fixture\Loras\A"] = "primary",
            [@"X:\Fixture\Loras\B"] = "first_b",
        });
        cards.Should().OnlyContain(c => c.VersionCount == 1);
    }

    [Fact]
    public async Task Cards_Picture_FollowsPrimaryRule()
    {
        var safeStill = Picture(NsfwLevel.PG, sortOrder: 2, width: 600, height: 300);
        var ruleModel = Lora("Rule", 1, Version("v1", [LoraFile(In(Loras, "rule.safetensors"))], pictures:
        [
            // Sort orders out of row order on purpose: the primary picture follows the row id (the old PrimaryImage).
            safeStill,
            Picture(NsfwLevel.X, sortOrder: 0),
            Picture(NsfwLevel.PG, sortOrder: 1, mediaType: "video"),
        ]));
        var nsfwOnly = Picture(NsfwLevel.R, sortOrder: 1);
        var nsfwModel = Lora("Only NSFW", 2, Version("v1", [LoraFile(In(Loras, "nsfw.safetensors"))], pictures:
        [
            Picture(NsfwLevel.X, sortOrder: 2, mediaType: "video"),
            nsfwOnly,
        ]));
        var noHeight = Picture(NsfwLevel.PG, height: 0);
        var unratedWeb = Picture(NsfwLevel.None);
        // Two safe stills whose sort order is the reverse of their row ids: the lower id wins, as in the old
        // ModelVersion.PrimaryImage, which walks the pictures by id (the one it fetched a thumbnail for), not by SortOrder.
        var earlierRow = Picture(NsfwLevel.PG, sortOrder: 1);
        var orderModel = Lora("Order", 6, Version("v1", [LoraFile(In(Loras, "order.safetensors"))], pictures:
        [
            earlierRow,
            Picture(NsfwLevel.PG, sortOrder: 0),
        ]));
        await SeedAsync(
            orderModel,
            ruleModel,
            nsfwModel,
            Lora("No pictures", 3, Version("v1", [LoraFile(In(Loras, "none.safetensors"))])),
            Lora("No height", 4, Version("v1", [LoraFile(In(Loras, "flat.safetensors"))], pictures: [noHeight])),
            Lora("Unrated web", 5, Version("v1", [LoraFile(In(Loras, "unrated.safetensors"))], civitaiId: 51, pictures: [unratedWeb])));

        var cards = (await Library().GetCardsAsync()).ToDictionary(c => c.Name);

        (cards["Rule"].PictureId, cards["Rule"].PictureAspectRatio, cards["Rule"].IsNsfw).Should().Be(((int?)safeStill.Id, 2.0, false));
        // No safe still: any still, then judged by it.
        (cards["Only NSFW"].PictureId, cards["Only NSFW"].Verdict)
            .Should().Be(((int?)nsfwOnly.Id, new NsfwVerdict(NsfwHideReason.RatedOnCivitai, NsfwLevel.R)));
        (cards["No pictures"].PictureId, cards["No pictures"].PictureAspectRatio, cards["No pictures"].IsNsfw).Should().Be(((int?)null, 1.0, false));
        (cards["No height"].PictureId, cards["No height"].PictureAspectRatio).Should().Be(((int?)noHeight.Id, 1.0));
        // Unrated counts as hidden.
        (cards["Unrated web"].PictureId, cards["Unrated web"].IsNsfw).Should().Be(((int?)unratedWeb.Id, true));
        orderModel.Versions.Single().Images.Select(i => i.Id).Should().BeInAscendingOrder("the sort-0 picture is the later row");
        cards["Order"].PictureId.Should().Be(earlierRow.Id);
    }

    // Owner's decision of 2026-12-11: in SFW mode a visible card shows a safe picture or none, never an NSFW one. The
    // primary picture (NSFW mode's) and the verdict stay as they are.
    [Fact]
    public async Task Cards_SafePicture_IsTheFirstSafeStill_ThenASafeVideo_ThenOtherVersions_ElseNone()
    {
        var safeStill = Picture(NsfwLevel.PG, width: 600, height: 300);
        var safePrimary = Lora("Safe primary", 1, Version("v1", [LoraFile(In(Loras, "safe.safetensors"))], pictures: [safeStill]));

        var nsfwStill = Picture(NsfwLevel.X);
        var safeVideo = Picture(NsfwLevel.PG, mediaType: "video", width: 1000, height: 500);
        var stillBeatsVideo = Lora("NSFW still, safe video", 2, Version("v1", [LoraFile(In(Loras, "video.safetensors"))], pictures:
        [
            nsfwStill,
            safeVideo,
        ]));

        // The shown version has only NSFW pictures; the newest other installed version with a safe one gives it.
        var middle = Picture(NsfwLevel.PG13, width: 300, height: 600);
        var otherVersions = Lora("Other version", 3,
            Version("newest", [LoraFile(In(Loras, "newest.safetensors"))], published: T0.AddDays(30), pictures: [Picture(NsfwLevel.XXX)]),
            Version("middle", [LoraFile(In(Loras, "middle.safetensors"))], published: T0.AddDays(10), pictures: [Picture(NsfwLevel.R), middle]),
            Version("oldest", [LoraFile(In(Loras, "oldest.safetensors"))], published: T0, pictures: [Picture(NsfwLevel.PG)]),
            // Newer than all, but not installed: never asked.
            Version("not installed", [LoraFile(null)], published: T0.AddYears(1), pictures: [Picture(NsfwLevel.PG)]));

        var noneSafe = Lora("None safe", 4,
            Version("v2", [LoraFile(In(Loras, "none2.safetensors"))], published: T0.AddDays(1), pictures: [Picture(NsfwLevel.X), Picture(NsfwLevel.R, mediaType: "video")]),
            Version("v1", [LoraFile(In(Loras, "none1.safetensors"))], published: T0, pictures: [Picture(NsfwLevel.None)]));

        await SeedAsync(safePrimary, stillBeatsVideo, otherVersions, noneSafe,
            Lora("No pictures", 5, Version("v1", [LoraFile(In(Loras, "nopics.safetensors"))])));

        var cards = (await Library().GetCardsAsync()).ToDictionary(c => c.Name);

        // A safe primary is the safe picture too.
        var safe = cards["Safe primary"];
        (safe.SafePictureId, safe.SafePictureVersion, safe.SafePictureAspectRatio)
            .Should().Be((safe.PictureId, safe.PictureVersion, 2.0));
        safe.PictureId.Should().Be(safeStill.Id);

        // NSFW mode keeps the NSFW still; SFW mode shows the safe video's poster.
        var video = cards["NSFW still, safe video"];
        video.PictureId.Should().Be(nsfwStill.Id);
        (video.SafePictureId, video.SafePictureVersion, video.SafePictureAspectRatio)
            .Should().Be(((int?)safeVideo.Id, LoraCards.PictureVersion(null, safeVideo.Url), 2.0));

        var other = cards["Other version"];
        (other.SafePictureId, other.SafePictureAspectRatio).Should().Be(((int?)middle.Id, 0.5));
        other.SafePictureVersion.Should().Be(LoraCards.PictureVersion(null, middle.Url));

        (cards["None safe"].SafePictureId, cards["None safe"].SafePictureVersion, cards["None safe"].SafePictureAspectRatio)
            .Should().Be(((int?)null, (string?)null, 1.0));
        cards["None safe"].PictureId.Should().NotBeNull("NSFW mode still shows the primary picture");
        (cards["No pictures"].SafePictureId, cards["No pictures"].SafePictureVersion, cards["No pictures"].SafePictureAspectRatio)
            .Should().Be(((int?)null, (string?)null, 1.0));
    }

    [Fact]
    public async Task Cards_SafePicture_JudgesEachPictureInItsOwnVersionsContext()
    {
        // In the shown version the unrated local preview sits beside Civitai pictures: it is a copy of that gallery and
        // not known to be safe. In the older, local-only version the same kind of preview is safe.
        var localInCivitaiVersion = Picture(NsfwLevel.None, url: "file:///X:/Fixture/Previews/shown.png");
        var localOnly = Picture(NsfwLevel.None, url: "file:///X:/Fixture/Previews/older.png");
        var mixed = Lora("Mixed context", 1,
            Version("shown", [LoraFile(In(Loras, "shown.safetensors"))], published: T0.AddDays(1), pictures: [localInCivitaiVersion, Picture(NsfwLevel.X)]),
            Version("older", [LoraFile(In(Loras, "older.safetensors"))], published: T0, pictures: [localOnly]));

        // An unrated web picture of a Civitai version counts as NSFW: no safe picture.
        var unratedWeb = Lora("Unrated web", 2, Version("v1", [LoraFile(In(Loras, "unrated.safetensors"))], civitaiId: 21, pictures: [Picture(NsfwLevel.None)]));
        await SeedAsync(mixed, unratedWeb);

        var cards = (await Library().GetCardsAsync()).ToDictionary(c => c.Name);

        cards["Mixed context"].PictureId.Should().Be(localInCivitaiVersion.Id);
        cards["Mixed context"].SafePictureId.Should().Be(localOnly.Id);
        cards["Unrated web"].SafePictureId.Should().BeNull();
    }

    [Fact]
    public async Task Cards_BaseModels_EmptyAndQuestionMarksAreUnknown()
    {
        await SeedAsync(Lora("Mixed", 1,
            Version("a", [LoraFile(In(Loras, "a.safetensors"))], baseModel: "SDXL 1.0"),
            Version("b", [LoraFile(In(Loras, "b.safetensors"))], baseModel: null),
            Version("c", [LoraFile(In(Loras, "c.safetensors"))], baseModel: ""),
            Version("d", [LoraFile(In(Loras, "d.safetensors"))], baseModel: "   "),
            Version("e", [LoraFile(In(Loras, "e.safetensors"))], baseModel: "???"),
            Version("f", [LoraFile(In(Loras, "f.safetensors"))], baseModel: "Pony"),
            Version("g", [LoraFile(In(Loras, "g.safetensors"))], baseModel: "SDXL 1.0"),
            // Not installed: its base model is not the card's.
            Version("h", [LoraFile(null)], baseModel: "Flux.1 D")));

        var card = (await Library().GetCardsAsync()).Single();

        card.BaseModels.Should().Equal("Pony", "SDXL 1.0", "Unknown");
        card.VersionCount.Should().Be(7);
    }

    [Fact]
    public async Task Cards_Verdict_UserRatingFromAnyGroupedModel()
    {
        // Each card's newest version (the shown one) is in its "shown" row; every picture is X-rated, so only the
        // user's rating can make a card safe.
        Model Row(string name, int page, bool? rating, int day) => new()
        {
            Name = name,
            Type = ModelType.LORA,
            CivitaiModelPageId = page,
            CreatedAt = T0,
            UserNsfwRating = rating,
            Versions = [Version(name, [LoraFile(In(Loras, $"{name}.safetensors"))], published: T0.AddDays(day), pictures: [Picture(NsfwLevel.X)])],
        };

        await SeedAsync(
            // 1: the shown row's rating wins over another row's.
            Row("1 other", 1, rating: true, day: 1), Row("1 shown", 1, rating: false, day: 2),
            // 2: the shown row has none: another row's is used.
            Row("2 other", 2, rating: true, day: 1), Row("2 shown", 2, rating: null, day: 2),
            // 3: of several other rows, the one with the lowest model id.
            Row("3 lower id", 3, rating: false, day: 1), Row("3 higher id", 3, rating: true, day: 1), Row("3 shown", 3, rating: null, day: 2),
            // 4: nobody rated it: Civitai's rating decides.
            Row("4 other", 4, rating: null, day: 1), Row("4 shown", 4, rating: null, day: 2));

        var verdicts = (await Library().GetCardsAsync()).ToDictionary(c => c.CivitaiPageId!.Value, c => c.Verdict.Reason);

        verdicts.Should().BeEquivalentTo(new Dictionary<int, NsfwHideReason>
        {
            [1] = NsfwHideReason.None,
            [2] = NsfwHideReason.RatedNsfwByYou,
            [3] = NsfwHideReason.None,
            [4] = NsfwHideReason.RatedOnCivitai,
        });
    }

    [Fact]
    public async Task Cards_Verdict_CreatorFlagAndImagesStepFromShownVersionsRow()
    {
        Model Row(string name, int page, int day, bool creatorFlag, bool imagesChecked, ModelImage picture) => new()
        {
            Name = name,
            Type = ModelType.LORA,
            CivitaiModelPageId = page,
            CreatedAt = T0,
            IsNsfw = creatorFlag,
            SyncState = new ModelSyncState { ImagesCheckedAt = imagesChecked ? T0 : null },
            Versions = [Version(name, [LoraFile(In(Loras, $"{name}.safetensors"))], published: T0.AddDays(day), civitaiId: page * 10 + day, pictures: [picture])],
        };

        await SeedAsync(
            // 1: an older row's creator flag does not hide the card; the shown row is not flagged.
            Row("1 old flagged", 1, day: 1, creatorFlag: true, imagesChecked: true, Picture(NsfwLevel.PG)),
            Row("1 shown", 1, day: 2, creatorFlag: false, imagesChecked: true, Picture(NsfwLevel.PG)),
            // 2: the shown row's flag hides it.
            Row("2 old", 2, day: 1, creatorFlag: false, imagesChecked: true, Picture(NsfwLevel.PG)),
            Row("2 shown flagged", 2, day: 2, creatorFlag: true, imagesChecked: true, Picture(NsfwLevel.PG)),
            // 3: an unrated picture, and the shown row's images step never answered: not rated yet.
            Row("3 old checked", 3, day: 1, creatorFlag: false, imagesChecked: true, Picture(NsfwLevel.None)),
            Row("3 shown unchecked", 3, day: 2, creatorFlag: false, imagesChecked: false, Picture(NsfwLevel.None)),
            // 4: the shown row's images step did answer: there is no rating.
            Row("4 old unchecked", 4, day: 1, creatorFlag: false, imagesChecked: false, Picture(NsfwLevel.None)),
            Row("4 shown checked", 4, day: 2, creatorFlag: false, imagesChecked: true, Picture(NsfwLevel.None)));

        var verdicts = (await Library().GetCardsAsync()).ToDictionary(c => c.CivitaiPageId!.Value, c => c.Verdict.Reason);

        verdicts.Should().BeEquivalentTo(new Dictionary<int, NsfwHideReason>
        {
            [1] = NsfwHideReason.None,
            [2] = NsfwHideReason.FlaggedByCreator,
            [3] = NsfwHideReason.NotRatedYet,
            [4] = NsfwHideReason.NoRating,
        });
    }

    [Fact]
    public async Task Cards_SameKeyAcrossReloads_Equal()
    {
        var model = Lora("Before", 1, Version("v1", [LoraFile(In(Loras, "a.safetensors"))]));
        await SeedAsync(model, Lora("Other", 2, Version("v1", [LoraFile(In(Loras, "b.safetensors"))])));
        var library = Library();

        var first = await library.GetCardsAsync();
        await using (var ctx = _studio.CreateDbContext())
        {
            await ctx.Models.Where(m => m.Id == model.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Name, "After"));
        }
        var second = await library.GetCardsAsync();

        var before = first.Single(c => c.CivitaiPageId == 1);
        var after = second.Single(c => c.CivitaiPageId == 1);
        after.Should().NotBeSameAs(before);
        after.Name.Should().Be("After");
        after.Equals(before).Should().BeTrue();
        after.GetHashCode().Should().Be(before.GetHashCode());
        second.Select(c => c.Key).Should().BeEquivalentTo(first.Select(c => c.Key));
        new HashSet<LoraCard>(first.Concat(second)).Should().HaveCount(2);
        before.Equals(first.Single(c => c.CivitaiPageId == 2)).Should().BeFalse();
    }

    // ---- Detail ----

    [Fact]
    public async Task Detail_HasVersionsFilesPicturesAndPlainDescription()
    {
        var style = new Tag { Name = "Style", NormalizedName = "style" };
        var webPicture = Picture(NsfwLevel.PG, sortOrder: 0, width: 800, height: 400);
        webPicture.Prompt = "a fixture";
        webPicture.NegativePrompt = "no fixture";
        webPicture.GenerationModel = "fixture-model";
        webPicture.Seed = 123456789012L;
        var localBesideWeb = Picture(NsfwLevel.None, url: "file:///X:/Fixture/Previews/beside.png", sortOrder: 1);
        var localOnly = Picture(NsfwLevel.None, url: "file:///X:/Fixture/Previews/alone.png");

        var older = Version("v1 installed", [LoraFile(In(Loras, "v1.safetensors"))], published: T0, pictures: [localOnly], baseModel: "Pony");
        var notInstalled = Version("v2 not installed", [LoraFile(null)], published: T0.AddDays(60), baseModel: "Flux.1 D");
        var newest = Version("v3 installed", [LoraFile(In(Loras, "v3.safetensors"))], published: T0.AddDays(30), pictures: [webPicture, localBesideWeb],
            triggers: ["fix", "ture"]);
        newest.Files.Single().HashSHA256 = "ABCDEF0123456789";
        newest.Files.Single().FileSizeBytes = 1234;
        newest.Files.Add(LoraFile(@"X:\Fixture\Elsewhere\v3_copy.safetensors", primary: false));

        var main = Lora("Main row", 1, newest, notInstalled);
        main.Creator = new Creator { Username = "fixture_artist" };
        main.Description = "<p>Hello<br>World</p><script>alert(1)</script>";
        main.Tags = [new ModelTag { Tag = style }, new ModelTag { Tag = new Tag { Name = "Anime", NormalizedName = "anime" } }];
        var second = Lora("Second row", 1, older);
        second.Description = "<p>Second</p>";
        second.Tags = [new ModelTag { Tag = style }];
        await SeedAsync(main, second);
        var library = Library();
        var card = (await library.GetCardsAsync()).Single();

        var detail = await library.GetDetailAsync(card);

        detail.Should().NotBeNull();
        (detail!.Name, detail.Creator, detail.Type).Should().Be(("Main row", "fixture_artist", "LORA"));
        detail.BaseModels.Should().Equal("Pony", "SDXL 1.0");
        detail.Tags.Should().Equal("Anime", "Style");

        detail.Versions.Select(v => (v.Name, v.IsInstalled)).Should().Equal(
            ("v3 installed", true), ("v1 installed", true), ("v2 not installed", false));

        var v3 = detail.Versions[0];
        v3.Files.Should().Equal(
            new LoraFileDetail("v3.safetensors", 1234, In(Loras, "v3.safetensors"), "abcdef0123"),
            new LoraFileDetail("v3_copy.safetensors", null, @"X:\Fixture\Elsewhere\v3_copy.safetensors", null));
        v3.TriggerWords.Should().Equal("fix", "ture");
        v3.DescriptionText.Should().Be("Hello\nWorld");
        v3.Pictures.Should().Equal(
            new LoraPictureDetail(webPicture.Id, 2.0, false, false, "a fixture", "no fixture", "fixture-model", 123456789012L, 800, 400, UrlToken(webPicture.Url)),
            // An unrated local preview beside Civitai pictures is not known to be safe.
            new LoraPictureDetail(localBesideWeb.Id, 512.0 / 768, true, false, null, null, null, null, 512, 768, UrlToken(localBesideWeb.Url)));

        var v1 = detail.Versions[1];
        v1.DescriptionText.Should().Be("Second");
        // A local preview alone in its version stays shown.
        v1.Pictures.Single().IsNsfw.Should().BeFalse();

        detail.Versions[2].Files.Single().Path.Should().BeNull();
        detail.Versions[2].BaseModel.Should().Be("Flux.1 D");
    }

    [Fact]
    public async Task Detail_UnknownModels_IsNull()
    {
        var card = new LoraCard
        {
            Key = "model:999|",
            ModelIds = [999],
            Name = "Gone",
            BaseModels = [],
            TriggerWords = [],
            FileName = "gone",
            FilePath = @"X:\Fixture\gone.safetensors",
            FolderPath = "",
            Verdict = new NsfwVerdict(NsfwHideReason.NoRating),
        };

        (await Library().GetDetailAsync(card)).Should().BeNull();
    }

    // ---- Pictures ----

    [Fact]
    public async Task PictureSource_ResolvesThumbnailLocalAndWeb()
    {
        var web = Picture(url: "https://image.civitai.com/fixture/web.jpeg", thumbnail: "3f2a.webp");
        var local = Picture(url: "file:///X:/Fixture/Previews/local.png");
        var user = Picture(url: "user-thumbnail://fixture");
        var video = Picture(url: "https://image.civitai.com/fixture/clip.mp4", mediaType: "video");
        var escaping = Picture(url: "user-thumbnail://a", thumbnail: @"..\outside.webp");
        var nested = Picture(url: "user-thumbnail://b", thumbnail: @"sub\inner.webp");
        var badLocal = Picture(url: "file://[not a url");
        await SeedAsync(Lora("Pictures", 1, Version("v1", pictures: [web, local, user, video, escaping, nested, badLocal])));
        var library = Library();

        (await library.GetPictureSourceAsync(web.Id)).Should().Be(
            new PictureSource(Path.Combine(ThumbnailFolder, "3f2a.webp"), null, "https://image.civitai.com/fixture/web.jpeg", false, "3f2a"));
        (await library.GetPictureSourceAsync(local.Id)).Should().Be(new PictureSource(null, @"X:\Fixture\Previews\local.png", null, false, UrlToken(local.Url)));
        (await library.GetPictureSourceAsync(user.Id)).Should().Be(new PictureSource(null, null, null, false, UrlToken(user.Url)));
        (await library.GetPictureSourceAsync(video.Id)).Should().Be(
            new PictureSource(null, null, "https://image.civitai.com/fixture/clip.mp4", true, UrlToken(video.Url)));
        (await library.GetPictureSourceAsync(escaping.Id))!.ThumbnailFilePath.Should().BeNull();
        (await library.GetPictureSourceAsync(nested.Id))!.ThumbnailFilePath.Should().BeNull();
        (await library.GetPictureSourceAsync(badLocal.Id)).Should().Be(new PictureSource(null, null, null, false, UrlToken(badLocal.Url)));
        (await library.GetPictureSourceAsync(987654)).Should().BeNull();
    }

    [Fact]
    public async Task PictureVersion_ThumbnailNameElseUrlHash_StableAndDistinct()
    {
        // The token keeps a URL cached for good from naming another picture once the library was started over.
        var withThumbnail = Picture(url: "https://image.civitai.com/fixture/a.jpeg", thumbnail: "0f8e2a6b9c.webp");
        var urlA = Picture(url: "https://image.civitai.com/fixture/b.jpeg");
        var urlB = Picture(url: "https://image.civitai.com/fixture/c.jpeg");
        await SeedAsync(
            Lora("Thumbnail", 1, Version("v1", [LoraFile(In(Loras, "t.safetensors"))], pictures: [withThumbnail])),
            Lora("Url", 2, Version("v1", [LoraFile(In(Loras, "u.safetensors"))], pictures: [urlA, urlB])),
            Lora("None", 3, Version("v1", [LoraFile(In(Loras, "n.safetensors"))])));
        var library = Library();

        var first = (await library.GetPictureSourceAsync(withThumbnail.Id))!.Version;
        var a = (await library.GetPictureSourceAsync(urlA.Id))!.Version;
        var b = (await library.GetPictureSourceAsync(urlB.Id))!.Version;

        first.Should().Be("0f8e2a6b9c", "a row with a thumbnail file: its name without the extension");
        a.Should().Be(UrlToken(urlA.Url)).And.HaveLength(16);
        b.Should().NotBe(a, "two different URLs");
        (await library.GetPictureSourceAsync(withThumbnail.Id))!.Version.Should().Be(first, "stable across reads");
        (await library.GetPictureSourceAsync(urlA.Id))!.Version.Should().Be(a, "stable across reads");

        // The card and the detail carry the same token as the endpoint's source.
        var cards = (await library.GetCardsAsync()).ToDictionary(c => c.Name);
        (cards["Thumbnail"].PictureId, cards["Thumbnail"].PictureVersion).Should().Be(((int?)withThumbnail.Id, first));
        (cards["Url"].PictureId, cards["Url"].PictureVersion).Should().Be(((int?)urlA.Id, a));
        (cards["None"].PictureId, cards["None"].PictureVersion).Should().Be(((int?)null, (string?)null));
        var detail = await library.GetDetailAsync(cards["Url"]);
        detail!.Versions.Single().Pictures.Select(p => p.Version).Should().Equal(a, b);
    }

    /// <summary>The token of a picture without a thumbnail file: the first 16 hex characters of its URL's SHA-256.</summary>
    private static string UrlToken(string url) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url)))[..16];

    // ---- Missing files ----

    // Was MissingCount_UsesStoredFlags: the pages count the list now (final review E6), so the same rules are pinned on it.
    [Fact]
    public async Task MissingList_UsesStoredFlags()
    {
        // Not restricted to the LoRA folders: a missing file elsewhere is listed too.
        _folders = [new(@"X:\Fixture\Somewhere\Else", true)];
        var vae = Lora("VAE missing", 5, Version("v1", [LoraFile(In(Loras, "vae.safetensors"), valid: false, verifiedAt: T0)]));
        vae.Type = ModelType.VAE;
        await SeedAsync(
            Lora("Missing one", 1, Version("v1", [LoraFile(In(Loras, "one.safetensors"), valid: false, verifiedAt: T0)])),
            Lora("Missing two", 2, Version("v1", [LoraFile(@"X:\Fixture\Other\two.safetensors", valid: false, verifiedAt: T0)])),
            Lora("Never verified", 3, Version("v1", [LoraFile(In(Loras, "unchecked.safetensors"), valid: false, verifiedAt: null)])),
            Lora("There", 4, Version("v1", [LoraFile(In(Loras, "there.safetensors"), valid: true, verifiedAt: T0)])),
            Lora("No path", 6, Version("v1", [LoraFile("", valid: false, verifiedAt: T0)])),
            vae);

        (await Library().GetMissingFilesAsync()).Select(r => r.LoraName).Should().BeEquivalentTo("Missing one", "Missing two");
    }

    [Fact]
    public async Task MissingList_RowsWithTheirOwnVerdict()
    {
        var rated = Lora("Rated SFW", 1, Version("v1", [LoraFile(In(Loras, "rated.safetensors"), valid: false, verifiedAt: T0)], pictures: [Picture(NsfwLevel.XXX)]));
        rated.UserNsfwRating = false;
        // The missing file's own version decides, not the model's newest version.
        var ownVersion = Lora("Own version", 2,
            Version("missing", [LoraFile(@"X:\Fixture\Other\own.safetensors", valid: false, verifiedAt: T0.AddHours(2))], published: T0, pictures: [Picture(NsfwLevel.X)]),
            Version("newest", [LoraFile(In(Loras, "newest.safetensors"))], published: T0.AddDays(9), pictures: [Picture(NsfwLevel.PG)]));
        await SeedAsync(rated, ownVersion);
        int ratedFileId = rated.Versions.Single().Files.Single().Id;
        int ownFileId = ownVersion.Versions.Single(v => v.Name == "missing").Files.Single().Id;

        var rows = await Library().GetMissingFilesAsync();

        // The made-up X: drive is not reachable here (see Library()), so both rows say so.
        rows.Should().BeEquivalentTo(new[]
        {
            new MissingFile(ratedFileId, "Rated SFW", "rated.safetensors", Loras, T0, false, true),
            new MissingFile(ownFileId, "Own version", "own.safetensors", @"X:\Fixture\Other", T0.AddHours(2), true, true),
        });
    }

    [Fact]
    public async Task MissingList_UserRatingFromSamePageRow()
    {
        // Every picture is X-rated: only a user rating can make a row safe.
        Model Row(string name, int? page, bool? rating, bool missing) => new()
        {
            Name = name,
            Type = ModelType.LORA,
            CivitaiModelPageId = page,
            CreatedAt = T0,
            UserNsfwRating = rating,
            Versions = [Version(name, [LoraFile(In(Loras, $"{name}.safetensors"), valid: !missing, verifiedAt: T0)], pictures: [Picture(NsfwLevel.X)])],
        };

        await SeedAsync(
            // 1: the own row has no rating; the page's other row, rated SFW, decides (lowest model id first).
            Row("1 rated sfw", 1, rating: false, missing: false), Row("1 rated nsfw", 1, rating: true, missing: false), Row("1 missing", 1, rating: null, missing: true),
            // 2: the own row's rating wins over the page's.
            Row("2 other", 2, rating: true, missing: false), Row("2 missing", 2, rating: false, missing: true),
            // 3: a model without a page has only its own rating; another page-less model's does not count.
            Row("3 other", null, rating: false, missing: false), Row("3 missing", null, rating: null, missing: true));

        var rows = (await Library(rootReachable: _ => true).GetMissingFilesAsync()).ToDictionary(r => r.LoraName, r => r.IsNsfw);

        rows.Should().BeEquivalentTo(new Dictionary<string, bool>
        {
            ["1 missing"] = false,
            ["2 missing"] = false,
            ["3 missing"] = true,
        });
    }

    [Fact]
    public async Task MissingList_MarksRowsOnUnreachableDrive()
    {
        await SeedAsync(
            Lora("Offline", 1, Version("v1", [LoraFile(@"Q:\Fixture\offline.safetensors", valid: false, verifiedAt: T0)])),
            Lora("Online", 2, Version("v1", [LoraFile(@"R:\Fixture\online.safetensors", valid: false, verifiedAt: T0)])));
        var asked = new List<string>();

        var rows = await Library(rootReachable: root => { asked.Add(root); return root == @"R:\"; }).GetMissingFilesAsync();

        rows.ToDictionary(r => r.LoraName, r => r.OnUnreachableDrive).Should().BeEquivalentTo(new Dictionary<string, bool>
        {
            ["Offline"] = true,
            ["Online"] = false,
        });
        asked.Should().BeEquivalentTo(@"Q:\", @"R:\");
        (await Library(rootReachable: _ => false).GetMissingFilesAsync()).Should().HaveCount(2, "the list reads the stored flags only");
    }

    [Fact]
    public async Task Verify_WritesFlags_FileBackTurnsValid()
    {
        var folder = _dir.File("loras");
        Directory.CreateDirectory(folder);
        var back = In(folder, "back.safetensors");
        await File.WriteAllBytesAsync(back, [1]);
        var gone = In(folder, "gone.safetensors");

        var backModel = Lora("Back", 1, Version("v1", [LoraFile(back, valid: false, verifiedAt: T0)]));
        var goneModel = Lora("Gone", 2, Version("v1", [LoraFile(gone, valid: true, verifiedAt: null)]));
        var vae = Lora("VAE", 3, Version("v1", [LoraFile(In(folder, "vae.safetensors"), valid: true, verifiedAt: null)]));
        vae.Type = ModelType.VAE;
        var noPath = Lora("No path", 4, Version("v1", [LoraFile(null, valid: true, verifiedAt: null)]));
        await SeedAsync(backModel, goneModel, vae, noPath);
        var started = DateTimeOffset.UtcNow.AddSeconds(-1);
        var progress = new RecordingProgress();

        await Library().VerifyFilesAsync(progress);

        await using var ctx = _studio.CreateDbContext();
        var files = await ctx.ModelFiles.AsNoTracking().Include(f => f.ModelVersion).ToDictionaryAsync(f => f.ModelVersion!.ModelId);
        (files[backModel.Id].IsLocalFileValid, files[backModel.Id].LocalFileVerifiedAt > started).Should().Be((true, true));
        (files[goneModel.Id].IsLocalFileValid, files[goneModel.Id].LocalFileVerifiedAt > started).Should().Be((false, true));
        (files[vae.Id].IsLocalFileValid, files[vae.Id].LocalFileVerifiedAt).Should().Be((true, (DateTimeOffset?)null), "only LoRA files are checked");
        (files[noPath.Id].IsLocalFileValid, files[noPath.Id].LocalFileVerifiedAt).Should().Be((true, (DateTimeOffset?)null));
        progress.Reports.Should().Equal((0, 2), (2, 2));

        // The file that came back is a card again.
        _folders = null;
        (await Library().GetCardsAsync()).Select(c => c.Name).Should().Equal("Back");
    }

    [Fact]
    public async Task Verify_InBatches_CancelKeepsWrittenBatches()
    {
        var folder = _dir.File("loras");
        var models = Enumerable.Range(0, 450)
            .Select(i => Lora($"LoRA {i}", null, Version("v1", [LoraFile(In(folder, $"{i}.safetensors"), valid: true, verifiedAt: null)])))
            .ToArray();
        await SeedAsync(models);

        var all = new RecordingProgress();
        await Library().VerifyFilesAsync(all);
        all.Reports.Should().Equal((0, 450), (200, 450), (400, 450), (450, 450));

        // Again, cancelled once the first batch is written.
        await using (var reset = _studio.CreateDbContext())
            await reset.ModelFiles.ExecuteUpdateAsync(s => s.SetProperty(f => f.IsLocalFileValid, true).SetProperty(f => f.LocalFileVerifiedAt, (DateTimeOffset?)null));
        using var cts = new CancellationTokenSource();
        var cancelling = new RecordingProgress(r => { if (r.Done == 200) cts.Cancel(); });

        var act = () => Library().VerifyFilesAsync(cancelling, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        await using var ctx = _studio.CreateDbContext();
        var written = await ctx.ModelFiles.Where(f => f.LocalFileVerifiedAt != null).Select(f => f.Id).ToListAsync();
        var lowest = await ctx.ModelFiles.OrderBy(f => f.Id).Take(200).Select(f => f.Id).ToListAsync();
        written.Should().BeEquivalentTo(lowest);
        (await ctx.ModelFiles.CountAsync(f => !f.IsLocalFileValid)).Should().Be(200);
    }

    // The shared card list reads again after it: whoever changes which cards there are must say so.
    [Fact]
    public async Task CardsChanged_IsRaised_AfterACheck_ACancelledCheck_AndARemoval()
    {
        var gone = Lora("Gone", null, Version("v1", [LoraFile(_dir.File("gone.safetensors"), valid: false, verifiedAt: T0)]));
        await SeedAsync(gone);
        var library = Library();
        var raised = 0;
        library.CardsChanged += () => raised++;

        await library.GetCardsAsync();
        await library.GetMissingFilesAsync();
        raised.Should().Be(0);

        await library.VerifyFilesAsync(null);
        raised.Should().Be(1);

        await library.Invoking(l => l.VerifyFilesAsync(null, new CancellationToken(canceled: true)))
            .Should().ThrowAsync<OperationCanceledException>();
        raised.Should().Be(2);

        var file = (await library.GetMissingFilesAsync()).Single();
        await library.RemoveMissingFilesAsync([file.FileId]);
        raised.Should().Be(3);
    }

    [Fact]
    public async Task Verify_CancelInsideBatch_WritesNothingOfThatBatch()
    {
        var folder = _dir.File("loras");
        await SeedAsync([.. Enumerable.Range(0, 3).Select(i => Lora($"LoRA {i}", null, Version("v1", [LoraFile(In(folder, $"{i}.safetensors"))])))]);
        using var cts = new CancellationTokenSource();

        // The first root check happens at the first file: the cancel lands inside the first batch.
        var act = () => Library(rootReachable: root => { cts.Cancel(); return true; }).VerifyFilesAsync(null, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        await using var ctx = _studio.CreateDbContext();
        (await ctx.ModelFiles.CountAsync(f => f.LocalFileVerifiedAt != null || !f.IsLocalFileValid)).Should().Be(0);
    }

    [Fact]
    public async Task Verify_UnreachableRoot_LeavesFlagsUntouched()
    {
        var online = _dir.File("online-gone.safetensors");
        var validOffline = Lora("Valid offline", 1, Version("v1", [LoraFile(@"Q:\Fixture\valid.safetensors", valid: true, verifiedAt: T0)]));
        var missingOffline = Lora("Missing offline", 2, Version("v1", [LoraFile(@"Q:\Fixture\missing.safetensors", valid: false, verifiedAt: T0.AddHours(1))]));
        var reachable = Lora("Reachable", 3, Version("v1", [LoraFile(online, valid: true, verifiedAt: null)]));
        await SeedAsync(validOffline, missingOffline, reachable);
        var progress = new RecordingProgress();

        await Library(rootReachable: root => !root.StartsWith("Q:", StringComparison.OrdinalIgnoreCase)).VerifyFilesAsync(progress);

        await using var ctx = _studio.CreateDbContext();
        var files = await ctx.ModelFiles.AsNoTracking().Include(f => f.ModelVersion).ToDictionaryAsync(f => f.ModelVersion!.ModelId);
        (files[validOffline.Id].IsLocalFileValid, files[validOffline.Id].LocalFileVerifiedAt).Should().Be((true, (DateTimeOffset?)T0));
        (files[missingOffline.Id].IsLocalFileValid, files[missingOffline.Id].LocalFileVerifiedAt).Should().Be((false, (DateTimeOffset?)T0.AddHours(1)));
        (files[reachable.Id].IsLocalFileValid, files[reachable.Id].LocalFileVerifiedAt is null).Should().Be((false, false));
        progress.Reports.Should().Equal((0, 3), (3, 3));
    }

    [Fact]
    public async Task Remove_CascadesAndDeletesThumbnailFiles()
    {
        Directory.CreateDirectory(ThumbnailFolder);
        foreach (var name in new[] { "v1-a.webp", "v1-b.jpg", "v2.webp", "b.webp" })
            await File.WriteAllBytesAsync(Path.Combine(ThumbnailFolder, name), [1]);
        // A thumbnail name that points out of the cache folder must never be deleted.
        var outside = _dir.File("outside.webp");
        await File.WriteAllBytesAsync(outside, [1]);
        var existing = _dir.File("still-here.safetensors");
        await File.WriteAllBytesAsync(existing, [1]);
        var gone = _dir.File("gone");

        var tag = new Tag { Name = "Style", NormalizedName = "style" };
        var creator = new Creator { Username = "fixture_artist" };

        // A: v1 loses its only file (deleted with its pictures and trigger words); v2 keeps a file, so A stays.
        var v1 = Version("v1", [LoraFile(In(gone, "a1.safetensors"), valid: false, verifiedAt: T0)],
            pictures: [Picture(thumbnail: "v1-a.webp"), Picture(thumbnail: "v1-b.jpg"), Picture(thumbnail: "never-written.webp")], triggers: ["a"]);
        var v2 = Version("v2", [LoraFile(In(gone, "a2.safetensors"), valid: false, verifiedAt: T0), LoraFile(existing)],
            pictures: [Picture(thumbnail: "v2.webp")]);
        var a = Lora("A", 1, v1, v2);
        a.LegacyId = 7;
        // B: loses everything: deleted with its sync state and tag links; its creator and tag stay.
        var b = Lora("B", 2, Version("v1", [LoraFile(In(gone, "b.safetensors"), valid: false, verifiedAt: T0)],
            pictures: [Picture(thumbnail: "b.webp"), Picture(thumbnail: @"..\outside.webp")], triggers: ["b"]));
        b.Creator = creator;
        b.Tags = [new ModelTag { Tag = tag }];
        b.SyncState = new ModelSyncState { ImagesCheckedAt = T0 };
        await SeedAsync(a, b);
        var ids = new[] { v1.Files.Single().Id, v2.Files.First().Id, b.Versions.Single().Files.Single().Id, 999_999 };

        var result = await Library().RemoveMissingFilesAsync(ids);

        result.Should().Be(new RemoveResult(Removed: 3, CameBack: 0, Unreachable: 0));
        await using var ctx = _studio.CreateDbContext();
        (await ctx.Models.Select(m => m.Name).ToListAsync()).Should().Equal("A");
        (await ctx.ModelVersions.Select(v => v.Name).ToListAsync()).Should().Equal("v2");
        (await ctx.ModelFiles.Select(f => f.LocalPath).ToListAsync()).Should().Equal(existing);
        (await ctx.ModelImages.Select(i => i.ThumbnailFile).ToListAsync()).Should().Equal("v2.webp");
        (await ctx.TriggerWords.CountAsync()).Should().Be(0);
        (await ctx.ModelSyncStates.CountAsync()).Should().Be(0);
        (await ctx.ModelTags.CountAsync()).Should().Be(0);
        (await ctx.Creators.CountAsync(), await ctx.Tags.CountAsync()).Should().Be((1, 1));
        // A kept a version, so it is not dismissed; B had no legacy id.
        (await ctx.DismissedLegacyModels.CountAsync()).Should().Be(0);

        Directory.GetFiles(ThumbnailFolder).Select(Path.GetFileName).Should().Equal("v2.webp");
        File.Exists(outside).Should().BeTrue();
        File.Exists(existing).Should().BeTrue();
    }

    [Fact]
    public async Task Remove_SkipsFilesThatCameBack()
    {
        var back = _dir.File("back.safetensors");
        await File.WriteAllBytesAsync(back, [1]);
        var backModel = Lora("Back", 1, Version("v1", [LoraFile(back, valid: false, verifiedAt: T0)]));
        // Flagged valid, but gone now: the check of the moment decides.
        var goneModel = Lora("Gone", 2, Version("v1", [LoraFile(_dir.File("gone.safetensors"), valid: true, verifiedAt: T0)]));
        await SeedAsync(backModel, goneModel);
        var started = DateTimeOffset.UtcNow.AddSeconds(-1);

        var result = await Library().RemoveMissingFilesAsync([backModel.Versions.Single().Files.Single().Id, goneModel.Versions.Single().Files.Single().Id]);

        result.Should().Be(new RemoveResult(Removed: 1, CameBack: 1, Unreachable: 0));
        await using var ctx = _studio.CreateDbContext();
        var file = await ctx.ModelFiles.SingleAsync();
        (file.LocalPath, file.IsLocalFileValid, file.LocalFileVerifiedAt > started).Should().Be((back, true, true));
        (await ctx.Models.Select(m => m.Name).ToListAsync()).Should().Equal("Back");
        File.Exists(back).Should().BeTrue();
    }

    [Fact]
    public async Task Remove_FullModel_IsDismissed()
    {
        var gone = _dir.File("gone");
        var source = LegacyFixture.Create(_dir.File("old"), b =>
        {
            var removed = b.AddModel("Removed by the cleanup", civitaiId: 10);
            b.AddFile(b.AddVersion(removed, civitaiId: 20), localPath: In(gone, "removed.safetensors"), isLocalFileValid: false, localFileVerifiedAt: T0);
            var kept = b.AddModel("Kept", civitaiId: 11);
            b.AddFile(b.AddVersion(kept, civitaiId: 21), localPath: In(Loras, "kept.safetensors"));
        });
        var importSettings = new Mock<IStudioSettingsStore>();
        importSettings.Setup(s => s.SaveImportedIfAbsentAsync(It.IsAny<ImportedSettings>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        Task<ImportRunSummary> ImportAsync() =>
            new LegacyImporter(_studio, new StudioDataOptions(_studio.File, ThumbnailFolder), importSettings.Object) { TempRoot = _dir.File("snapshots") }
                .RunAsync(source, new Progress<ImportProgress>(), () => { }, () => { }, CancellationToken.None);
        (await ImportAsync()).Added.Should().Be(2);
        var library = Library();
        int removedLegacyId;
        await using (var ctx = _studio.CreateDbContext())
        {
            removedLegacyId = (await ctx.Models.SingleAsync(m => m.Name == "Removed by the cleanup")).LegacyId!.Value;
            // Already dismissed once before: the removal must not add it twice.
            ctx.DismissedLegacyModels.Add(new DismissedLegacyModel { LegacyId = 4242, DismissedAt = T0 });
            var row = Lora("Studio row of 4242", 50, Version("v1", [LoraFile(In(gone, "4242.safetensors"), valid: false, verifiedAt: T0)]));
            row.LegacyId = 4242;
            ctx.Models.Add(row);
            await ctx.SaveChangesAsync();
        }

        var missing = await library.GetMissingFilesAsync();
        var result = await library.RemoveMissingFilesAsync([.. missing.Select(m => m.FileId)]);

        result.Should().Be(new RemoveResult(Removed: 2, CameBack: 0, Unreachable: 0));
        await using (var ctx = _studio.CreateDbContext())
        {
            (await ctx.DismissedLegacyModels.Select(d => d.LegacyId).ToListAsync()).Should().BeEquivalentTo(new[] { removedLegacyId, 4242 });
            (await ctx.DismissedLegacyModels.SingleAsync(d => d.LegacyId == removedLegacyId)).DismissedAt.Should().BeAfter(T0);
        }

        var again = await ImportAsync();

        (again.Outcome, again.Added, again.Skipped).Should().Be(("Completed", 0, 2));
        await using (var ctx = _studio.CreateDbContext())
            (await ctx.Models.Select(m => m.Name).ToListAsync()).Should().Equal("Kept");
    }

    [Fact]
    public async Task Remove_UnreachableRoot_RemovesNothing()
    {
        Directory.CreateDirectory(ThumbnailFolder);
        await File.WriteAllBytesAsync(Path.Combine(ThumbnailFolder, "offline.webp"), [1]);
        var offline = Lora("Offline", 1, Version("v1", [LoraFile(@"Q:\Fixture\offline.safetensors", valid: false, verifiedAt: T0)],
            pictures: [Picture(thumbnail: "offline.webp")]));
        offline.LegacyId = 31;
        var gone = Lora("Gone", 2, Version("v1", [LoraFile(_dir.File("gone.safetensors"), valid: false, verifiedAt: T0)]));
        await SeedAsync(offline, gone);

        var result = await Library(rootReachable: root => !root.StartsWith("Q:", StringComparison.OrdinalIgnoreCase))
            .RemoveMissingFilesAsync([offline.Versions.Single().Files.Single().Id, gone.Versions.Single().Files.Single().Id]);

        result.Should().Be(new RemoveResult(Removed: 1, CameBack: 0, Unreachable: 1));
        await using var ctx = _studio.CreateDbContext();
        (await ctx.Models.Select(m => m.Name).ToListAsync()).Should().Equal("Offline");
        var file = await ctx.ModelFiles.SingleAsync();
        (file.IsLocalFileValid, file.LocalFileVerifiedAt).Should().Be((false, (DateTimeOffset?)T0), "an unknown file keeps its flags");
        (await ctx.DismissedLegacyModels.CountAsync()).Should().Be(0);
        File.Exists(Path.Combine(ThumbnailFolder, "offline.webp")).Should().BeTrue();
    }

    [Fact]
    public async Task BrokenLink_FilesUnderIt_AreUnreachable_NeverFlaggedOrRemoved()
    {
        // X:\Linked is a junction to a drive that is offline: the folder is there, nothing under it is.
        const string linked = @"X:\Linked";
        var disk = new LibraryDisk
        {
            RootReachable = _ => true,
            FileExists = _ => false,
            DirectoryExists = dir => dir is @"X:\" or linked or @"X:\Plain",
            IsBrokenLink = dir => dir == linked,
        };
        var wasValid = Lora("Was valid", 1, Version("v1", [LoraFile(@"X:\Linked\sub\valid.safetensors", valid: true, verifiedAt: T0)]));
        // Flagged missing by an earlier check, before the drive behind the link went offline.
        var flagged = Lora("Flagged before", 2, Version("v1", [LoraFile(@"X:\Linked\sub\flagged.safetensors", valid: false, verifiedAt: T0)]));
        flagged.LegacyId = 41;
        // The control: a plain folder that is there, without the file.
        var plain = Lora("Plain gone", 3, Version("v1", [LoraFile(@"X:\Plain\gone.safetensors", valid: true, verifiedAt: null)]));
        await SeedAsync(wasValid, flagged, plain);
        var library = Library(disk: disk);

        await library.VerifyFilesAsync(null);

        await using (var ctx = _studio.CreateDbContext())
        {
            var files = await ctx.ModelFiles.AsNoTracking().Include(f => f.ModelVersion).ToDictionaryAsync(f => f.ModelVersion!.ModelId);
            (files[wasValid.Id].IsLocalFileValid, files[wasValid.Id].LocalFileVerifiedAt).Should().Be((true, (DateTimeOffset?)T0), "a file behind a broken link is unknown");
            (files[flagged.Id].IsLocalFileValid, files[flagged.Id].LocalFileVerifiedAt).Should().Be((false, (DateTimeOffset?)T0));
            (files[plain.Id].IsLocalFileValid, files[plain.Id].LocalFileVerifiedAt is null).Should().Be((false, false));
        }

        var rows = await library.GetMissingFilesAsync();
        rows.ToDictionary(r => r.LoraName, r => r.OnUnreachableDrive).Should().BeEquivalentTo(new Dictionary<string, bool>
        {
            ["Flagged before"] = true,
            ["Plain gone"] = false,
        });

        var result = await library.RemoveMissingFilesAsync([.. rows.Select(r => r.FileId)]);

        result.Should().Be(new RemoveResult(Removed: 1, CameBack: 0, Unreachable: 1));
        await using (var ctx = _studio.CreateDbContext())
        {
            (await ctx.Models.Select(m => m.Name).ToListAsync()).Should().BeEquivalentTo("Was valid", "Flagged before");
            (await ctx.DismissedLegacyModels.CountAsync()).Should().Be(0);
        }
    }

    [JunctionFact]
    public async Task BrokenLink_RealJunctionWhoseTargetIsGone_IsUnreachable()
    {
        var target = _dir.File("target");
        Directory.CreateDirectory(Path.Combine(target, "sub"));
        await File.WriteAllBytesAsync(Path.Combine(target, "sub", "a.safetensors"), [1]);
        var link = _dir.File("link");
        JunctionFactAttribute.Create(link, target).Should().BeTrue();
        var model = Lora("Behind a junction", 1, Version("v1", [LoraFile(Path.Combine(link, "sub", "a.safetensors"), valid: true, verifiedAt: null)]));
        model.LegacyId = 51;
        await SeedAsync(model);
        var library = Library();

        // The junction stays, its target goes: Directory.Exists says true for the link, false for anything under it.
        Directory.Delete(target, recursive: true);
        await library.VerifyFilesAsync(null);

        await using (var ctx = _studio.CreateDbContext())
        {
            var file = await ctx.ModelFiles.SingleAsync();
            (file.IsLocalFileValid, file.LocalFileVerifiedAt).Should().Be((true, (DateTimeOffset?)null), "the check leaves it alone");
            // As an earlier check would have left it, before the target went.
            await ctx.ModelFiles.ExecuteUpdateAsync(s => s.SetProperty(f => f.IsLocalFileValid, false).SetProperty(f => f.LocalFileVerifiedAt, (DateTimeOffset?)T0));
        }

        var row = (await library.GetMissingFilesAsync()).Single();
        row.OnUnreachableDrive.Should().BeTrue();
        (await library.RemoveMissingFilesAsync([row.FileId])).Should().Be(new RemoveResult(Removed: 0, CameBack: 0, Unreachable: 1));
        await using (var ctx = _studio.CreateDbContext())
            (await ctx.Models.CountAsync(), await ctx.DismissedLegacyModels.CountAsync()).Should().Be((1, 0));
    }

    [Fact]
    public async Task Remove_RootDropsOutDuringTheCheck_RemovesNothing()
    {
        // Both files are gone from a folder that is there; the drive drops out between the file checks and the delete.
        var gone = Lora("Gone", 1, Version("v1",
            [LoraFile(_dir.File("a.safetensors"), valid: false, verifiedAt: T0), LoraFile(_dir.File("b.safetensors"), valid: false, verifiedAt: T0, primary: false)]));
        gone.LegacyId = 61;
        await SeedAsync(gone);
        var asks = 0;

        var result = await Library(rootReachable: _ => Interlocked.Increment(ref asks) == 1)
            .RemoveMissingFilesAsync([.. gone.Versions.Single().Files.Select(f => f.Id)]);

        result.Should().Be(new RemoveResult(Removed: 0, CameBack: 0, Unreachable: 2));
        asks.Should().Be(2, "the root is asked once, and once more, uncached, before anything is deleted");
        await using var ctx = _studio.CreateDbContext();
        (await ctx.ModelFiles.CountAsync(), await ctx.Models.CountAsync(), await ctx.DismissedLegacyModels.CountAsync()).Should().Be((2, 1, 0));
    }

    [Fact]
    public async Task Verify_RootDropsOutDuringTheCheck_LeavesFlags()
    {
        var gone = Lora("Gone", 1, Version("v1", [LoraFile(_dir.File("a.safetensors"), valid: true, verifiedAt: null)]));
        await SeedAsync(gone);
        var asks = 0;

        await Library(rootReachable: _ => Interlocked.Increment(ref asks) == 1).VerifyFilesAsync(null);

        asks.Should().Be(2);
        await using var ctx = _studio.CreateDbContext();
        var file = await ctx.ModelFiles.SingleAsync();
        (file.IsLocalFileValid, file.LocalFileVerifiedAt).Should().Be((true, (DateTimeOffset?)null), "unknown, not missing");
    }

    [Fact]
    public async Task Remove_CountsRowsActuallyDeleted()
    {
        var gone = Lora("Gone", 1, Version("v1", [LoraFile(_dir.File("gone.safetensors"), valid: false, verifiedAt: T0)]));
        await SeedAsync(gone);
        var fileId = gone.Versions.Single().Files.Single().Id;

        // Another removal deletes the row after this one read it, before its transaction starts.
        var other = new BeforeTransaction(() =>
        {
            using var writer = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _studio.File, Pooling = false }.ToString());
            writer.Open();
            using var command = writer.CreateCommand();
            command.CommandText = $"""DELETE FROM "ModelFiles" WHERE "Id" = {fileId};""";
            command.ExecuteNonQuery().Should().Be(1);
        });

        var result = await Library(new StudioTestDb(_studio.File, other)).RemoveMissingFilesAsync([fileId]);

        result.Should().Be(new RemoveResult(Removed: 0, CameBack: 0, Unreachable: 0), "the other removal deleted the row");
    }

    /// <summary>Runs an action once, right before the first transaction starts.</summary>
    private sealed class BeforeTransaction(Action action) : DbTransactionInterceptor
    {
        private bool _done;

        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
        {
            if (!_done)
            {
                _done = true;
                action();
            }

            return base.TransactionStartingAsync(connection, eventData, result, cancellationToken);
        }
    }

    /// <summary>Records reports at once, on the reporting thread (<see cref="Progress{T}"/> would post them later).</summary>
    private sealed class RecordingProgress(Action<(int Done, int Total)>? onReport = null) : IProgress<(int Done, int Total)>
    {
        private readonly List<(int Done, int Total)> _reports = [];

        public IReadOnlyList<(int Done, int Total)> Reports => _reports;

        public void Report((int Done, int Total) value)
        {
            _reports.Add(value);
            onReport?.Invoke(value);
        }
    }
}
