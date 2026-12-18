using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Library;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;
using static DiffusionNexus.Studio.Electron.Tests.Support.LoraFixtures;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Library;

/// <summary>The LoRAs of the search: the shared cards, by the LoRA Viewer's own match rule.</summary>
public class LoraSearchSourceTests
{
    private readonly FakeLoraLibrary _library = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly LoraCardList _cards;
    private readonly LoraSearchSource _source;

    public LoraSearchSourceTests()
    {
        _cards = new LoraCardList(_library, new FakeLegacyImportService(), _database, new DiffusionNexus.Studio.Core.Settings.LoraFolderChanges(), read => read());
        _source = new LoraSearchSource(_cards, _database);
    }

    private static IReadOnlyList<string> Titles(SearchAnswer answer) => [.. answer.Entries.Select(e => e.Title)];

    [Fact]
    public void Loras_AreFoundByNameTriggerWordAndFileName_NamesFirst()
    {
        _library.Cards =
        [
            Card(1, "Abby", triggerWords: ["neon moss"]),
            Card(2, "Neon Zebra"),
            Card(3, "Bright Neon"),
            Card(4, "Desert"),
        ];
        _source.Prepare();

        Titles(_source.Find("NEON", ContentMode.Nsfw)).Should().Equal("Bright Neon", "Neon Zebra", "Abby");
        Titles(_source.Find(_library.Cards[3].FileName, ContentMode.Nsfw)).Should().Equal("Desert");
    }

    [Fact]
    public void ALora_LeadsToTheViewer_WithItsKey_AndItsVerdict()
    {
        _library.Cards = [Card(1, "Neon", nsfw: true)];
        _source.Prepare();

        var entry = _source.Find("neon", ContentMode.Sfw).Entries.Single();

        entry.Href.Should().Be("lora-viewer");
        entry.ItemKey.Should().Be(_library.Cards[0].Key);
        entry.IsNsfw.Should().BeTrue("the index hides it, the source only says what it is");
        (_source.Kind, _source.HomeHref, _source.HasPictures).Should().Be((SearchKind.Loras, "lora-viewer", true));
    }

    [Fact]
    public void ThePicture_IsTheOneTheCardShowsInTheMode()
    {
        _library.Cards =
        [
            Card(1, "Neon A", pictureId: 10, primaryIsSafe: false, safePictureId: 11),
            Card(2, "Neon B", pictureId: 20, primaryIsSafe: false),
            Card(3, "Neon C"),
        ];
        _source.Prepare();

        _source.Find("neon", ContentMode.Nsfw).Entries.Select(e => e.Picture).Should().Equal(
            new ViewerPicture(LibraryImageUrls.Thumb(10, FixtureVersion), null), new ViewerPicture(LibraryImageUrls.Thumb(20, FixtureVersion), null), null);
        _source.Find("neon", ContentMode.Sfw).Entries.Select(e => e.Picture).Should().Equal(
            new ViewerPicture(LibraryImageUrls.Thumb(11, FixtureVersion), null), null, null);
    }

    [Theory]
    [InlineData(DatabaseStatus.NotInitialized)]
    [InlineData(DatabaseStatus.Opening)]
    public void Loras_WhileTheLibraryOpens_SaysSo(DatabaseStatus status)
    {
        _database.Status = status;
        _source.Prepare();

        _source.Find("neon", ContentMode.Nsfw).Should().BeEquivalentTo(new SearchAnswer([], "Opening your library…"));
    }

    [Fact]
    public void Loras_BeforeTheFirstRead_SayLoading()
    {
        _library.Gate = new TaskCompletionSource().Task;
        _source.Prepare();

        _source.Find("neon", ContentMode.Nsfw).Message.Should().Be("Loading LoRAs…");
    }

    [Fact]
    public void Loras_AFailedRead_SaysWhy_AndTheNextFocusTriesAgain()
    {
        _library.Cards = [Card(1, "Neon")];
        _library.CardsError = new InvalidOperationException("database is locked");
        _source.Prepare();
        _source.Find("neon", ContentMode.Nsfw).Message.Should().Be("LoRAs cannot be searched: database is locked");

        _library.CardsError = null;
        _source.Prepare();

        Titles(_source.Find("neon", ContentMode.Nsfw)).Should().Equal("Neon");
    }

    [Fact]
    public void Loras_OfAnUnavailableLibrary_SayWhy()
    {
        _database.Status = DatabaseStatus.Unavailable;
        _database.Error = "disk I/O error";

        _source.Find("neon", ContentMode.Nsfw).Message.Should().Be("LoRAs cannot be searched: disk I/O error");
    }

    [Fact]
    public void Prepare_ReadsTheCardsOnce()
    {
        _library.CardReads.Should().Be(0);

        _source.Prepare();
        _source.Prepare();

        _library.CardReads.Should().Be(1);
    }

    [Fact]
    public void Changed_FollowsTheListAndTheDatabase()
    {
        var changes = 0;
        _source.Changed += () => changes++;

        _database.RaiseChanged();
        changes.Should().Be(1);

        _source.Prepare();
        changes.Should().BeGreaterThan(1);
    }

    [Fact]
    public void OldCards_AreStillSearched_WhileANewReadRuns()
    {
        _library.Cards = [Card(1, "Neon")];
        _source.Prepare();
        _library.Gate = new TaskCompletionSource().Task;

        _library.RaiseCardsChanged();

        Titles(_source.Find("neon", ContentMode.Nsfw)).Should().Equal("Neon");
    }
}
