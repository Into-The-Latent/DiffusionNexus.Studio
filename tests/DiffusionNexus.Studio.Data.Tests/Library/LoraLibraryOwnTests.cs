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
        return new LoraLibrary(_studio, new StudioDataOptions(_studio.File, _dir.File("thumbnails")), settings.Object, database.Object, new LibraryDisk { RootReachable = _ => false });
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

    [Fact]
    public async Task TheSameFileAgain_ChangesNothing()
    {
        var library = Library();
        await library.AddOwnAsync(Made());

        await library.AddOwnAsync(Made("ROBOT.safetensors", version: "again", picture: "other.jpg"));

        (await ReadAsync(async ctx => (await ctx.Models.CountAsync(), await ctx.ModelVersions.CountAsync(), await ctx.ModelFiles.CountAsync(), await ctx.ModelImages.CountAsync()))).Should().Be((1, 1, 1, 1));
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
