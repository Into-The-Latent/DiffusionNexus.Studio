using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Library;

/// <summary>A LoRA the user has made himself (<see cref="ILoraLibrary.AddOwnAsync"/>): no page on Civitai knows it. Paths are made up: nothing here reads the disk.</summary>
public class LoraLibraryOwnTests : IAsyncLifetime
{
    private const string Loras = @"X:\Fixture\Loras";

    private readonly TempDir _dir = new();
    private StudioTestDb _studio = null!;
    private DatabaseStatus _status = DatabaseStatus.Ready;
    private readonly UserWrites _writes = new();

    public async Task InitializeAsync() => _studio = await StudioTestDb.CreateAsync(_dir.File("studio.db"));

    public Task DisposeAsync()
    {
        _dir.Dispose();
        return Task.CompletedTask;
    }

    private LoraLibrary Library()
    {
        var settings = new Mock<IStudioSettingsStore>(MockBehavior.Strict);
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new SettingsLoad(new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [new(Loras, true)] }), WasReset: false));
        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(() => _status);
        return new LoraLibrary(_studio, new StudioDataOptions(_studio.File, _dir.File("thumbnails")), settings.Object, database.Object, new LibraryDisk { RootReachable = _ => false }, _writes);
    }

    private static OwnLora Made(string file = "robot.safetensors", string name = "Robot", string version = "Step 2,500", string? picture = "robot.preview.jpg", bool isNsfw = false, string sha256 = "AB12") => new(
        name, version, "Flux.1 D", ["rob0t"], [new OwnLoraFile(Path.Combine(Loras, file), sha256, 1234)],
        picture is null ? null : new OwnLoraPicture(Path.Combine(Loras, picture), 832, 1216), isNsfw);

    private async Task<T> ReadAsync<T>(Func<StudioDbContext, Task<T>> read)
    {
        await using var ctx = _studio.CreateDbContext();
        return await read(ctx);
    }

    [Fact]
    public async Task ItIsACardLikeAnyOther()
    {
        var library = Library();
        var raised = 0;
        library.CardsChanged += () => raised++;

        await library.AddOwnAsync(Made(picture: "100% süß #1.jpg"));

        var card = (await library.GetCardsAsync()).Should().ContainSingle().Subject;
        (card.Name, card.FilePath, card.CivitaiPageId, card.CivitaiVersionId).Should().Be(("Robot", Path.Combine(Loras, "robot.safetensors"), null, null));
        card.BaseModels.Should().Equal("Flux.1 D");
        card.TriggerWords.Should().Equal("rob0t");
        card.Verdict.IsHidden.Should().BeFalse();
        card.SafePictureId.Should().Be(card.PictureId).And.NotBeNull();
        card.PictureAspectRatio.Should().BeApproximately(832 / 1216.0, 0.001);
        (await library.GetPictureSourceAsync(card.PictureId!.Value))!.LocalFilePath.Should().Be(Path.Combine(Loras, "100% süß #1.jpg"));
        (await library.GetInstalledAsync()).Sha256.Should().Equal("ab12");
        raised.Should().Be(1);

        // No sync may write over what nobody but the user knows.
        var file = await ReadAsync(ctx => ctx.ModelFiles.Include(f => f.ModelVersion).ThenInclude(v => v!.Model).SingleAsync());
        (file.HashSHA256, file.FileSizeBytes, file.IsPrimary, file.IsLocalFileValid, file.Format).Should().Be(("ab12", 1234, true, true, FileFormat.SafeTensor));
        (file.ModelVersion!.IsUserEdited, file.ModelVersion.Model!.IsUserEdited, file.ModelVersion.Model.Source, file.ModelVersion.Model.Type).Should().Be((true, true, DataSource.Manual, ModelType.LORA));
    }

    [Fact]
    public async Task WhatWasMadeFromNsfwPictures_IsNsfw_AndSoIsItsPicture()
    {
        var library = Library();

        await library.AddOwnAsync(Made(isNsfw: true));

        var card = (await library.GetCardsAsync()).Single();
        card.Verdict.IsHidden.Should().BeTrue();
        card.SafePictureId.Should().BeNull();
        card.PictureId.Should().NotBeNull();
    }

    [Fact]
    public async Task WithoutAPicture_ItIsShownWithoutOne()
    {
        var library = Library();

        await library.AddOwnAsync(Made(picture: null));

        var card = (await library.GetCardsAsync()).Single();
        (card.PictureId, card.Verdict.IsHidden).Should().Be((null, false));
    }

    // Two steps of one training are compared with each other: one card, two versions.
    [Fact]
    public async Task AnotherOneOfTheSameName_IsItsNextVersion()
    {
        var library = Library();
        await library.AddOwnAsync(Made());

        await library.AddOwnAsync(Made("robot_2.safetensors", version: "Step 3,000", sha256: "cd"));

        var card = (await library.GetCardsAsync()).Should().ContainSingle().Subject;
        (card.VersionCount, card.FilePath).Should().Be((2, Path.Combine(Loras, "robot_2.safetensors")));
        (await library.GetDetailAsync(card))!.Versions.Select(v => v.Name).Should().BeEquivalentTo("Step 2,500", "Step 3,000");
    }

    // One NSFW version makes the LoRA so, whichever came first.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ANsfwVersion_StaysOne(bool first, bool second)
    {
        var library = Library();
        await library.AddOwnAsync(Made(isNsfw: first));
        await library.AddOwnAsync(Made("robot_2.safetensors", isNsfw: second, sha256: "cd"));

        (await library.GetCardsAsync()).Single().Verdict.IsHidden.Should().BeTrue();
    }

    // A page of Civitai's may have the same name.
    [Fact]
    public async Task ALoraOfCivitais_WithTheSameName_StaysApart()
    {
        await using (var ctx = _studio.CreateDbContext())
        {
            ctx.Models.Add(new Model
            {
                CivitaiId = 7, CivitaiModelPageId = 7, Name = "Robot", Type = ModelType.LORA, Source = DataSource.CivitaiApi,
                Versions = [new ModelVersion { CivitaiId = 8, Name = "v1", Files = [new ModelFile { FileName = "x", LocalPath = Path.Combine(Loras, "x.safetensors"), IsLocalFileValid = true }] }]
            });
            await ctx.SaveChangesAsync();
        }

        var library = Library();
        await library.AddOwnAsync(Made());

        (await library.GetCardsAsync()).Should().HaveCount(2);
    }

    private Task<(int Models, int Versions, int Files, int Pictures)> CountsAsync() =>
        ReadAsync(async ctx => (await ctx.Models.CountAsync(), await ctx.ModelVersions.CountAsync(), await ctx.ModelFiles.CountAsync(), await ctx.ModelImages.CountAsync()));

    private async Task AddRowAsync(Model model)
    {
        await using var ctx = _studio.CreateDbContext();
        ctx.Models.Add(model);
        await ctx.SaveChangesAsync();
    }

    private static Model Theirs(int? civitaiId, string? sha256, string file = "robot.safetensors", string name = "Somebody's") => new()
    {
        CivitaiId = civitaiId, CivitaiModelPageId = civitaiId, Name = name, Type = ModelType.LORA, Source = civitaiId is null ? DataSource.LocalFile : DataSource.CivitaiApi,
        Versions = [new ModelVersion { CivitaiId = civitaiId + 1, Name = "v1", BaseModelRaw = "Pony", Files = [new ModelFile { FileName = file, LocalPath = Path.Combine(Loras, file), HashSHA256 = sha256, IsLocalFileValid = true }] }]
    };

    // The same step once more, with a better trigger word or another test picture.
    [Fact]
    public async Task TheSameFileAgain_IsTheSameVersion_AsItIsNow()
    {
        var library = Library();
        await library.AddOwnAsync(Made());

        await library.AddOwnAsync(Made("ROBOT.safetensors", name: "ROBOT", version: "again", picture: "other.jpg") with { TriggerWords = ["r2"], BaseModel = "SDXL 1.0" });

        (await CountsAsync()).Should().Be((1, 1, 1, 1));
        var card = (await library.GetCardsAsync()).Single();
        card.TriggerWords.Should().Equal("r2");
        card.BaseModels.Should().Equal("SDXL 1.0");
        (await library.GetDetailAsync(card))!.Versions.Single().Name.Should().Be("again");
        (await library.GetPictureSourceAsync(card.PictureId!.Value))!.LocalFilePath.Should().EndWith("other.jpg");
    }

    // The old file was deleted on the disk, the training made again: another LoRA has its name now.
    [Fact]
    public async Task AnotherFileOfThatName_IsJudgedByWhatItIsNow()
    {
        var library = Library();
        await library.AddOwnAsync(Made());

        await library.AddOwnAsync(Made(picture: null, isNsfw: true, sha256: "cd"));

        (await CountsAsync()).Should().Be((1, 1, 1, 0), "the old picture shows the old LoRA");
        (await library.GetCardsAsync()).Single().Verdict.IsHidden.Should().BeTrue();
        (await library.GetInstalledAsync()).Sha256.Should().Equal("cd");
    }

    [Fact]
    public async Task TheSameFileWithoutAPicture_KeepsTheOneItHas()
    {
        var library = Library();
        await library.AddOwnAsync(Made());

        await library.AddOwnAsync(Made(picture: null));

        (await library.GetCardsAsync()).Single().PictureId.Should().NotBeNull();
    }

    // Its file was deleted, and the user's own LoRA came to its place.
    [Theory]
    [InlineData(7, "ee")]
    [InlineData(7, null)]
    [InlineData(null, "ee")]
    public async Task ThePlaceOfAnotherLora_DoesNotMakeItThatOne(int? civitaiId, string? sha256)
    {
        await AddRowAsync(Theirs(civitaiId, sha256));
        var library = Library();

        await library.AddOwnAsync(Made());

        var card = (await library.GetCardsAsync()).Should().ContainSingle().Subject;
        (card.Name, card.CivitaiPageId).Should().Be(("Robot", null));
        card.TriggerWords.Should().Equal("rob0t");
        var theirs = await ReadAsync(ctx => ctx.ModelFiles.Include(f => f.ModelVersion).ThenInclude(v => v!.Model).SingleAsync(f => f.ModelVersion!.Name == "v1"));
        (theirs.LocalPath, theirs.IsLocalFileValid, theirs.ModelVersion!.Model!.Name).Should().Be((null, false, "Somebody's"));
    }

    // The very same bytes, or a file that is only known by its place: that is the LoRA that is there already.
    [Theory]
    [InlineData(7, "AB12")]
    [InlineData(null, "ab12")]
    [InlineData(null, null)]
    public async Task AFileTheLibraryHasAlready_StaysWhatItIs(int? civitaiId, string? sha256)
    {
        await AddRowAsync(Theirs(civitaiId, sha256));
        var library = Library();

        await library.AddOwnAsync(Made(isNsfw: true));

        var card = (await library.GetCardsAsync()).Should().ContainSingle().Subject;
        (card.Name, card.Verdict.IsHidden).Should().Be(("Somebody's", true));
        (await library.GetInstalledAsync()).Sha256.Should().Equal("ab12");
    }

    // Review round 2: the file it was known by is gone, and nobody ever read it.
    [Fact]
    public async Task ANewFile_InThePlaceOfOneThatWasNeverRead_IsAnotherLora()
    {
        await AddRowAsync(Theirs(null, null));
        var library = Library();

        await library.AddOwnAsync(Made() with { Files = [Made().Files[0] with { IsNew = true }] });

        (await library.GetCardsAsync()).Should().ContainSingle().Which.Name.Should().Be("Robot");
    }

    // The place and the name are the same, and it is still not the user's own.
    [Theory]
    [InlineData(7, "ee")]
    [InlineData(null, "ee")]
    public async Task ThePlaceOfAnotherLora_WithTheSameName_DoesNotMakeItThatOne(int? civitaiId, string? sha256)
    {
        await AddRowAsync(Theirs(civitaiId, sha256, name: "Robot"));
        var library = Library();

        await library.AddOwnAsync(Made());

        var card = (await library.GetCardsAsync()).Should().ContainSingle().Subject;
        (card.CivitaiPageId, card.TriggerWords.Single()).Should().Be((null, "rob0t"));
        (await CountsAsync()).Models.Should().Be(2);
    }

    // The user's own, of another name.
    [Fact]
    public async Task ThePlaceOfAnotherOwnLora_DoesNotMakeItThatOne()
    {
        var library = Library();
        await library.AddOwnAsync(Made(name: "Old"));

        await library.AddOwnAsync(Made(sha256: "cd"));

        (await library.GetCardsAsync()).Should().ContainSingle().Which.Name.Should().Be("Robot");
    }

    // Two windows of two Studios. In one, the service lets one through at a time.
    [Fact]
    public async Task ManyAtOnce_AreOneLora()
    {
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() => Library().AddOwnAsync(Made($"r{i}.safetensors", version: $"Step {i}", sha256: $"a{i}")))));

        (await CountsAsync()).Should().Be((1, 8, 8, 8));
    }

    // One that was found on the disk by its file alone is nobody's work.
    [Fact]
    public async Task ALoraFromTheDisk_WithTheSameName_StaysApart()
    {
        await AddRowAsync(Theirs(null, "ee", file: "x.safetensors", name: "Robot"));
        var library = Library();

        await library.AddOwnAsync(Made());

        (await library.GetCardsAsync()).Should().HaveCount(2);
    }

    [Fact]
    public async Task TheName_IsTheSameInLettersOfAnySize()
    {
        var library = Library();
        await library.AddOwnAsync(Made(name: "Über Robot"));

        await library.AddOwnAsync(Made("r2.safetensors", name: "über robot", version: "Step 3,000", sha256: "cd"));

        (await library.GetCardsAsync()).Should().ContainSingle();
    }

    // An import takes the database's lock again and again.
    [Fact]
    public async Task AnImport_LetsItGoFirst()
    {
        var waiting = 0;
        await using var first = _studio.CreateDbContext();
        await using var transaction = await first.Database.BeginTransactionAsync();
        var add = Task.Run(() => Library().AddOwnAsync(Made()));
        while (_writes.Waiting == 0 && !add.IsCompleted) await Task.Delay(5);
        waiting = _writes.Waiting;
        await transaction.RollbackAsync();
        await add;

        (waiting, _writes.Waiting).Should().Be((1, 0));
    }

    // It was deleted on the disk, found missing, and is there again now.
    [Fact]
    public async Task AFileThatWasMissing_IsThereAgain()
    {
        var library = Library();
        await library.AddOwnAsync(Made());
        await using (var ctx = _studio.CreateDbContext())
            await ctx.ModelFiles.ExecuteUpdateAsync(s => s.SetProperty(f => f.IsLocalFileValid, false));
        (await library.GetCardsAsync()).Should().BeEmpty();

        await library.AddOwnAsync(Made(sha256: "EF"));

        (await library.GetCardsAsync()).Should().ContainSingle();
        (await CountsAsync()).Versions.Should().Be(1);
        (await library.GetInstalledAsync()).Sha256.Should().Equal("ef");
    }

    // Wan 2.2: high and low noise.
    [Fact]
    public async Task TwoFiles_AreOneVersion()
    {
        var library = Library();

        await library.AddOwnAsync(Made() with { Files = [new(Path.Combine(Loras, "r_high_noise.safetensors"), "01", 1), new(Path.Combine(Loras, "r_low_noise.safetensors"), "02", 2)] });

        var card = (await library.GetCardsAsync()).Should().ContainSingle().Subject;
        (await library.GetDetailAsync(card))!.Versions.Single().Files.Select(f => f.Name).Should().Equal("r_high_noise.safetensors", "r_low_noise.safetensors");
        (await ReadAsync(ctx => ctx.ModelFiles.CountAsync(f => f.IsPrimary))).Should().Be(1);
    }

    // The low half was deleted, and its row with it.
    [Fact]
    public async Task ThePairAgain_BringsBackTheHalfThatWasGone()
    {
        var library = Library();
        OwnLoraFile[] pair = [new(Path.Combine(Loras, "r_high_noise.safetensors"), "01", 1), new(Path.Combine(Loras, "r_low_noise.safetensors"), "02", 2)];
        await library.AddOwnAsync(Made() with { Files = pair });
        await using (var ctx = _studio.CreateDbContext()) await ctx.ModelFiles.Where(f => f.HashSHA256 == "02").ExecuteDeleteAsync();

        await library.AddOwnAsync(Made() with { Files = pair });

        (await CountsAsync()).Should().Be((1, 1, 2, 1));
    }

    [Fact]
    public async Task WhileTheLibraryIsNotOpen_NothingIsWritten()
    {
        var library = Library();
        _status = DatabaseStatus.Opening;

        await library.Invoking(l => l.AddOwnAsync(Made())).Should().ThrowAsync<LibraryNotOpenException>();

        (await ReadAsync(ctx => ctx.Models.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task WithoutAFile_ItIsRefused() => await Library().Invoking(l => l.AddOwnAsync(Made() with { Files = [] })).Should().ThrowAsync<ArgumentException>();
}
