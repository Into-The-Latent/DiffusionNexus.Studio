using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery;

/// <summary>The Gallery's state in one window (#74): the items that stay while their files do, their sizes, the layout.</summary>
public sealed class GallerySessionTests : IDisposable
{
    private readonly GalleryFixture _fixture = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly GalleryList _list;
    private readonly GallerySession _session;

    public GallerySessionTests()
    {
        _settings.Settings = GalleryFixture.SettingsWith(_fixture.Root);
        _list = new GalleryList(_settings, new GalleryFolderChanges());
        _session = NewSession(_list);
    }

    public void Dispose()
    {
        _session.Dispose();
        _fixture.Dispose();
    }

    private GallerySession NewSession(IGalleryList list) => new(list, _settings, new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews));

    private IEnumerable<string> Titles => _session.View!.Items.Select(i => i.Title);

    [Fact]
    public async Task TheFirstVisit_ReadsTheLayoutAndTheFiles_Once()
    {
        _fixture.Picture("a.png");
        _settings.Settings = _settings.Settings with { GalleryLayout = GalleryLayout.Grid };
        _session.View.Should().BeNull();
        _settings.LoadCalls.Should().Be(0, "a session that nobody started reads nothing");

        await _session.StartAsync();
        var reads = _settings.LoadCalls;
        await _session.StartAsync();

        _session.Layout.Should().Be(GalleryLayout.Grid);
        Titles.Should().Equal("a.png");
        _settings.LoadCalls.Should().Be(reads);
    }

    [Fact]
    public async Task AListThatWasReadAlready_IsNotReadAgain()
    {
        _fixture.Picture("a.png");
        await _list.RefreshAsync();
        var state = _list.Current;
        _fixture.Picture("b.png");

        await _session.StartAsync();

        _session.View!.State.Should().BeSameAs(state);
    }

    [Fact]
    public async Task AFileThatIsTheSame_KeepsItsItem_AlsoWhenOthersCameAndWent()
    {
        var a = _fixture.Picture("a.png", minutes: 1);
        _fixture.Picture("b.png", minutes: 2);
        var c = _fixture.Picture("c.png", minutes: 3);
        await _session.StartAsync();
        var before = _session.View!;
        var items = before.Items.ToDictionary(i => i.Title);

        await _session.RefreshAsync();
        _session.View.Should().BeSameAs(before, "nothing is new");

        _fixture.Picture("d.png", minutes: 4);
        File.Delete(c);
        File.WriteAllText(a, "another content");
        await _session.RefreshAsync();

        Titles.Should().Equal("d.png", "b.png", "a.png");
        _session.View!.Items[1].Should().BeSameAs(items["b.png"]);
        _session.View.Items[2].Should().NotBeSameAs(items["a.png"], "that file is another one now");
    }

    [Fact]
    public async Task AVideoWhosePreviewCame_GetsANewItem()
    {
        _fixture.Video("clip.mp4");
        await _session.StartAsync();
        var before = _session.View!.Items[0];

        _fixture.Picture(@".thumbnails\clip_thumb.webp", width: 30, height: 10);
        await _session.RefreshAsync();

        _session.View!.Items.Should().ContainSingle().Which.Should().NotBeSameAs(before);
    }

    // ---------- sizes ----------

    [Fact]
    public async Task TheSizes_AreReadWhenAsked_NeverBefore()
    {
        _fixture.Picture("wide.png", minutes: 5, width: 30, height: 10);
        _fixture.Picture("high.png", minutes: 4, width: 10, height: 20);
        _fixture.Video("plain.mp4", minutes: 3);
        _fixture.Video("clip.mp4", minutes: 2);
        _fixture.Picture(@".thumbnails\clip_thumb.webp", width: 40, height: 10);
        File.WriteAllText(_fixture.Picture("broken.png", minutes: 1), "no picture");
        await _session.StartAsync();
        var items = _session.View!.Items;

        items.Should().OnlyContain(i => !i.SizeKnown);
        items.Select(i => i.AspectRatio).Should().Equal(1, 1, 16.0 / 9, 16.0 / 9, 1);
        items.Should().OnlyContain(i => !i.SizeKnown, "asking for the ratio reads nothing");

        await _session.PrepareAsync(items);

        items.Should().OnlyContain(i => i.SizeKnown);
        items.Select(i => i.AspectRatio).Should().Equal(3, 0.5, 16.0 / 9, 4, 1);
    }

    [Fact]
    public async Task AKnownSize_IsNotReadAgain()
    {
        var path = _fixture.Picture("a.png", width: 30, height: 10);
        await _session.StartAsync();
        var item = _session.View!.Items[0];
        await _session.PrepareAsync([item]);

        File.Delete(path);
        await _session.PrepareAsync([item]);

        item.AspectRatio.Should().Be(3);
    }

    // ---------- what the viewer shows ----------

    [Fact]
    public async Task ThePicture_HasAnAddress_AVideoTheWindowCannotPlayHasNone()
    {
        _fixture.Picture("a.png", minutes: 3);
        _fixture.Video("b.mp4", minutes: 2);
        _fixture.Video("c.avi", minutes: 1);
        await _session.StartAsync();

        var pictures = _session.View!.Items.Select(i => i.Picture).ToList();

        pictures[0].Url.Should().StartWith("datasets-media/").And.EndWith("?size=full");
        pictures[1].Url.Should().NotBeNull();
        pictures[2].Url.Should().BeNull();
        pictures.Select(p => p.IsVideo).Should().Equal(false, true, true);
    }

    // ---------- the layout ----------

    [Fact]
    public async Task TheLayout_IsSaved_AndAFailedSaveKeepsTheChoice()
    {
        await _session.StartAsync();

        await _session.SetLayoutAsync(GalleryLayout.Grid);
        await _session.SetLayoutAsync(GalleryLayout.Grid);
        _settings.SavedLayouts.Should().Equal(GalleryLayout.Grid);
        _session.LayoutProblem.Should().BeNull();

        _settings.SaveError = new IOException("The disk is full.");
        await _session.SetLayoutAsync(GalleryLayout.Showcase);
        (_session.Layout, _session.LayoutProblem).Should().Be((GalleryLayout.Showcase, "The disk is full."));

        _settings.SaveError = null;
        await _session.SetLayoutAsync(GalleryLayout.Grid);
        _session.LayoutProblem.Should().BeNull();
    }

    [Fact]
    public async Task ALayoutChosenBeforeTheSettingsWereRead_Counts()
    {
        _settings.LoadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var start = _session.StartAsync();

        await _session.SetLayoutAsync(GalleryLayout.Grid);
        _settings.Settings = _settings.Settings with { GalleryLayout = GalleryLayout.Showcase };
        _settings.LoadGate.SetResult();
        await start;

        _session.Layout.Should().Be(GalleryLayout.Grid);
    }

    [Fact]
    public async Task ASessionWhoseWindowWent_IsSilent()
    {
        await _session.StartAsync();
        var heard = 0;
        _session.Changed += () => heard++;

        _session.Dispose();
        _fixture.Picture("a.png");
        await _list.RefreshAsync();

        heard.Should().Be(0);
        _session.View!.Items.Should().BeEmpty();
    }
}
