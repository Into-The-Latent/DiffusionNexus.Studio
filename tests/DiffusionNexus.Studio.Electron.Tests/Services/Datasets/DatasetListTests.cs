using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets;

/// <summary>The one list of datasets the overview and the search both read.</summary>
public sealed class DatasetListTests : IDisposable
{
    private readonly DatasetFixture _fixture = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly DatasetList _list;

    public DatasetListTests()
    {
        _settings.Settings = _fixture.StudioSettings();
        _list = new DatasetList(new DatasetReader(), _settings);
    }

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task Refresh_ReadsTheFolderOfTheSettings()
    {
        _fixture.Picture(@"b\V1\1.png");
        _fixture.Picture(@"a\V1\1.png");
        _list.Current.Datasets.Should().BeNull("nothing was asked for yet");

        var state = await _list.RefreshAsync();

        state.Should().BeSameAs(_list.Current);
        (state.Root, state.RootFound, state.Error).Should().Be((_fixture.Root, true, null));
        state.Datasets!.Select(d => d.Name).Should().Equal("a", "b");
        state.Categories.Should().Equal("Character", "Style", "Concept");
    }

    [Fact]
    public async Task Categories_AreTheImportedOnes()
    {
        _settings.Settings = _fixture.StudioSettings("Poses", "Places");

        (await _list.RefreshAsync()).Categories.Should().Equal("Poses", "Places");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task WithoutAFolder_SaysSo(string? path)
    {
        var settings = _fixture.StudioSettings();
        _settings.Settings = settings with { Imported = settings.Imported with { DatasetStoragePath = path } };

        var state = await _list.RefreshAsync();

        (state.Root, state.RootFound, state.Datasets, state.Error).Should().Be((null, false, null, null));
    }

    [Fact]
    public async Task AFolderThatIsNotThere_IsNoError_AndForgetsTheDatasets()
    {
        _fixture.Picture(@"a\V1\1.png");
        await _list.RefreshAsync();
        Directory.Delete(_fixture.Root, recursive: true);

        var state = await _list.RefreshAsync();

        (state.Root, state.RootFound, state.Datasets, state.Error).Should().Be((_fixture.Root, false, null, null));
    }

    [Fact]
    public async Task Changed_OnlyWhenSomethingIsDifferent()
    {
        _fixture.Picture(@"a\V1\1.png");
        await _list.RefreshAsync();
        var before = _list.Current;
        var changes = 0;
        _list.Changed += () => changes++;

        await _list.RefreshAsync();
        changes.Should().Be(0);
        _list.Current.Should().BeSameAs(before);

        _fixture.Write(@"a\V1\1.txt", "words");
        await _list.RefreshAsync();
        changes.Should().Be(1);
        _list.Current.Datasets![0].Versions[0].Captioned.Should().Be(1);
    }

    // A refresh that was asked for after a change must see the change, also while another one is already reading.
    [Fact]
    public async Task ManyAtOnce_EachSeesWhatWasThereWhenItAsked()
    {
        await Task.WhenAll(Enumerable.Range(0, 30).Select(i => Task.Run(async () =>
        {
            _fixture.Picture($@"set{i}\V1\1.png");
            (await _list.RefreshAsync()).Datasets!.Select(d => d.Name).Should().Contain($"set{i}");
        })));

        _settings.LoadCalls.Should().BeLessThan(31);
    }

    [Fact]
    public async Task AListenerThatThrows_DoesNotStopTheOthers()
    {
        _fixture.Picture(@"a\V1\1.png");
        var heard = false;
        _list.Changed += () => throw new InvalidOperationException();
        _list.Changed += () => heard = true;

        await _list.RefreshAsync();

        heard.Should().BeTrue();
    }
}
