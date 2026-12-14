using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets;

/// <summary>The real datasets in the header's search.</summary>
public sealed class DatasetSearchSourceTests : IDisposable
{
    private readonly DatasetFixture _fixture = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly DatasetList _list;
    private readonly DatasetMediaKeys _keys = new();
    private readonly DatasetSearchSource _source;

    public DatasetSearchSourceTests()
    {
        _settings.Settings = _fixture.StudioSettings();
        _list = new DatasetList(new DatasetReader(), _settings);
        _source = new DatasetSearchSource(_list, _keys);
    }

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task Find_NameMatchesFirst_ThenDescriptions()
    {
        _fixture.Picture(@"Alpha\V1\1.png");
        _fixture.Settings("Alpha", """{ "VersionDescriptions": { "1": "neon signs" } }""");
        _fixture.Picture(@"Neon City\V1\1.png");
        _fixture.Picture(@"Other\V1\1.png");
        await _list.RefreshAsync();

        var answer = _source.Find("neon", ContentMode.Sfw);

        answer.Entries.Select(e => e.Title).Should().Equal("Neon City", "Alpha");
        answer.Entries.Should().OnlyContain(e => !e.IsNsfw && e.Picture!.Url!.StartsWith("datasets-media/"));
        (_source.Kind, _source.HomeHref, _source.HasPictures).Should().Be((SearchKind.Datasets, "datasets", true));
    }

    // Review Focus 2.
    [Fact]
    public async Task Find_TheAddressSurvivesSpecialCharacters()
    {
        _fixture.Picture(@"100% #1 & more\V1\1.png");
        await _list.RefreshAsync();

        _source.Find("#1", ContentMode.Sfw).Entries.Single().Href.Should().Be("datasets/100%25%20%231%20%26%20more");
    }

    [Fact]
    public async Task Find_HiddenVersions_ShowNeitherTheirPictureNorTheirWords()
    {
        _fixture.Picture(@"Mixed\V1\1.png");
        _fixture.Picture(@"Mixed\V2\2.png");
        _fixture.Settings("Mixed", """{ "VersionDescriptions": { "2": "spicy" }, "VersionNsfwFlags": { "2": true } }""");
        _fixture.Picture(@"Hidden\V1\1.png");
        _fixture.Settings("Hidden", """{ "VersionNsfwFlags": { "1": true } }""");
        await _list.RefreshAsync();

        var first = _keys.Url(_fixture.Read("Mixed").Versions[0].Cover!, MediaSize.Thumb);
        _source.Find("mixed", ContentMode.Sfw).Entries.Single().Picture!.Url.Should().Be(first);
        _source.Find("mixed", ContentMode.Nsfw).Entries.Single().Picture!.Url.Should().NotBe(first);
        _source.Find("spicy", ContentMode.Sfw).Entries.Should().BeEmpty();
        _source.Find("spicy", ContentMode.Nsfw).Entries.Should().ContainSingle();

        var hidden = _source.Find("hidden", ContentMode.Sfw).Entries.Single();
        (hidden.IsNsfw, hidden.Picture).Should().Be((true, null));
    }

    [Fact]
    public async Task Find_BeforeAndWithoutTheDatasets_SaysWhy()
    {
        _source.Find("a", ContentMode.Sfw).Message.Should().Be("Loading datasets…");

        Directory.Delete(_fixture.Root, recursive: true);
        await _list.RefreshAsync();
        _source.Find("a", ContentMode.Sfw).Message.Should().Contain("cannot be found");

        _settings.Settings = new DiffusionNexus.Studio.Core.Settings.StudioSettings(DiffusionNexus.Studio.Core.Settings.UpdateChannel.Stable);
        await _list.RefreshAsync();
        _source.Find("a", ContentMode.Sfw).Should().Match<SearchAnswer>(a => a.Message == null && a.Entries.Count == 0, "without a dataset folder there is nothing to explain");
    }

    [Fact]
    public async Task Prepare_ReadsTheDatasets_AndSaysWhenTheyAreThere()
    {
        _fixture.Picture(@"Alpha\V1\1.png");
        var changed = new TaskCompletionSource();
        _source.Changed += () => changed.TrySetResult();

        _source.Prepare();
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        _source.Find("alpha", ContentMode.Sfw).Entries.Should().ContainSingle();
    }
}
