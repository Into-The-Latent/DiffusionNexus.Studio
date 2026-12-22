using System.Runtime.Versioning;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery;

/// <summary>The one list of the gallery's files (#74): when it reads, what it says, and that nothing new changes nothing.</summary>
[SupportedOSPlatform("windows")]
public sealed class GalleryListTests : IDisposable
{
    private readonly GalleryFixture _fixture = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly GalleryFolderChanges _folders = new();
    private readonly GalleryList _list;

    public GalleryListTests()
    {
        _settings.Settings = GalleryFixture.SettingsWith(_fixture.Root);
        _list = new GalleryList(_settings, _folders);
    }

    public void Dispose() => _fixture.Dispose();

    private static IEnumerable<string> Names(GalleryListState state) => state.Files.Select(f => f.Media.Name);

    [Fact]
    public async Task TheFirstLook_ReadsTheFoldersOfTheSettings()
    {
        _fixture.Picture("old.png", minutes: 1);
        _fixture.Picture(@"sub\new.png", minutes: 3);
        _fixture.Video("clip.mp4", minutes: 2);
        _list.Current.Status.Should().Be(GalleryStatus.NotRead, "nothing was asked for yet");
        _list.IsReading.Should().BeFalse();

        var state = await _list.RefreshAsync();

        state.Should().BeSameAs(_list.Current);
        (state.Status, state.Pictures, state.Videos, state.Error).Should().Be((GalleryStatus.Ready, 2, 1, null));
        Names(state).Should().Equal("new.png", "clip.mp4", "old.png");
        state.NotReachable.Should().BeEmpty();
        _list.IsReading.Should().BeFalse();
    }

    [Fact]
    public async Task FoldersWithoutAPicture_AreReady()
    {
        var state = await _list.RefreshAsync();

        (state.Status, state.Files.Count).Should().Be((GalleryStatus.Ready, 0));
    }

    [Fact]
    public async Task OnlyFoldersThatAreSwitchedOn_AreRead_InTheirOrder()
    {
        _fixture.Picture(@"a\a.png");
        _fixture.Picture(@"b\b.png");
        var (a, b) = (Path.Combine(_fixture.Root, "a"), Path.Combine(_fixture.Root, "b"));
        IReadOnlyList<string>? asked = null;
        var list = new GalleryList(_settings, _folders, paths =>
        {
            asked = paths;
            return GalleryFiles.Read(paths);
        });
        _settings.Settings = GalleryFixture.SettingsWith([new FolderSetting(b, true), new(a, false), new("", true), new(_fixture.Root, true)]);

        await list.RefreshAsync();

        asked.Should().Equal(b, _fixture.Root);
    }

    public static TheoryData<IReadOnlyList<FolderSetting>?> NoFolders => new() { null, Array.Empty<FolderSetting>(), new FolderSetting[] { new(@"E:\x", false), new(" ", true) } };

    [Theory]
    [MemberData(nameof(NoFolders))]
    public async Task WithoutAFolderThatIsSwitchedOn_SaysSo(IReadOnlyList<FolderSetting>? folders)
    {
        _settings.Settings = GalleryFixture.SettingsWith(folders);

        var state = await _list.RefreshAsync();

        (state.Status, state.Files.Count, state.NotReachable.Count, state.Error).Should().Be((GalleryStatus.NoFolders, 0, 0, null));
    }

    [Fact]
    public async Task WhenNoFolderIsThere_SaysSo_AndNamesThem()
    {
        var (a, b) = (_fixture.PathOf("gone"), _fixture.PathOf("away"));
        _settings.Settings = GalleryFixture.SettingsWith(a, b);

        var state = await _list.RefreshAsync();

        (state.Status, state.Files.Count, state.Error).Should().Be((GalleryStatus.NoneReachable, 0, null));
        state.NotReachable.Should().Equal(a, b);
    }

    [Fact]
    public async Task WhenOneFolderIsNotThere_TheOthersAreShown()
    {
        _fixture.Picture("a.png");
        _settings.Settings = GalleryFixture.SettingsWith(_fixture.PathOf("gone"), _fixture.Root);

        var state = await _list.RefreshAsync();

        state.Status.Should().Be(GalleryStatus.Ready);
        Names(state).Should().Equal("a.png");
        state.NotReachable.Should().Equal(_fixture.PathOf("gone"));
    }

    // Review round 1: "no pictures yet" was said of a folder that may not be read.
    [Fact]
    public async Task AFolderThatMayNotBeRead_IsNotEmpty()
    {
        _fixture.Picture(@"locked\a.png");
        _fixture.Picture("b.png");
        await _list.RefreshAsync();
        var locked = Path.Combine(_fixture.Root, "locked");
        using var denied = DeniedFolder.Create(locked);
        if (denied is null) return;

        var state = await _list.RefreshAsync();
        (state.Status, state.Pictures, state.FoldersNotRead).Should().Be((GalleryStatus.Ready, 1, 1));

        _settings.Settings = GalleryFixture.SettingsWith(locked);
        state = await _list.RefreshAsync();
        (state.Status, state.Files.Count, state.FoldersNotRead).Should().Be((GalleryStatus.NoneReachable, 0, 0));
        state.NotReachable.Should().Equal(locked);
    }

    // Nothing else tells an empty folder that cannot be read any more from one that is empty.
    [Fact]
    public async Task OnlyTheNumberOfFoldersNotRead_IsANewStateToo()
    {
        var notRead = 0;
        var list = new GalleryList(_settings, _folders, _ => new GalleryRead([], 0, 0, [], notRead, []));
        await list.RefreshAsync();

        notRead = 2;

        (await list.RefreshAsync()).FoldersNotRead.Should().Be(2);
    }

    // Review round 3: the page said "No gallery folder is set." for as long as the first folder was read.
    [Fact]
    public async Task OtherFoldersThanBefore_AreNotKnown_UntilTheyAreRead()
    {
        using var hold = new SemaphoreSlim(1);
        using var began = new SemaphoreSlim(0);
        var list = new GalleryList(_settings, _folders, paths =>
        {
            began.Release();
            hold.Wait();
            hold.Release();
            return GalleryFiles.Read(paths);
        });
        var (a, b) = (Directory.CreateDirectory(_fixture.PathOf("a")).FullName, Directory.CreateDirectory(_fixture.PathOf("b")).FullName);

        // What the list says while a look over these folders runs, and after it.
        async Task<(GalleryStatus During, GalleryStatus After)> Look(params string[] folders)
        {
            _settings.Settings = GalleryFixture.SettingsWith(folders);
            await hold.WaitAsync();
            var look = list.RefreshAsync();
            await began.WaitAsync();
            var during = list.Current.Status;
            hold.Release();
            return (during, (await look).Status);
        }

        _settings.Settings = GalleryFixture.SettingsWith();
        (await list.RefreshAsync()).Status.Should().Be(GalleryStatus.NoFolders);

        (await Look(a)).Should().Be((GalleryStatus.NotRead, GalleryStatus.Ready));
        (await Look(a)).Should().Be((GalleryStatus.Ready, GalleryStatus.Ready), "these folders are known");
        (await Look(a, b)).Should().Be((GalleryStatus.NotRead, GalleryStatus.Ready));
        (await Look(b.ToUpperInvariant() + "/", a)).Should().Be((GalleryStatus.Ready, GalleryStatus.Ready), "the same ones, spelled differently");
        (await Look(_fixture.PathOf("gone"))).Should().Be((GalleryStatus.NotRead, GalleryStatus.NoneReachable));
        (await Look(_fixture.PathOf("gone"))).Should().Be((GalleryStatus.NoneReachable, GalleryStatus.NoneReachable));

        _fixture.Picture("a.png");
        await Look(_fixture.Root);
        (await Look(a)).During.Should().Be(GalleryStatus.Ready, "files stay while other folders are read");
    }

    [Fact]
    public async Task ALookThatFindsNothingNew_KeepsTheInstance_AndOnlySaysThatItLooks()
    {
        _fixture.Picture("a.png");
        await _list.RefreshAsync();
        var before = _list.Current;
        var heard = new List<(bool Reading, bool Same)>();
        _list.Changed += () => heard.Add((_list.IsReading, ReferenceEquals(_list.Current, before)));

        await _list.RefreshAsync();

        _list.Current.Should().BeSameAs(before);
        heard.Should().Equal((true, true), (false, true));
    }

    [Fact]
    public async Task ANewFile_MakesANewState()
    {
        _fixture.Picture("a.png", minutes: 1);
        await _list.RefreshAsync();
        var before = _list.Current;
        var heard = new List<(bool Reading, int Files)>();
        _list.Changed += () => heard.Add((_list.IsReading, _list.Current.Files.Count));

        _fixture.Picture("b.png", minutes: 2);
        await _list.RefreshAsync();

        _list.Current.Should().NotBeSameAs(before);
        Names(_list.Current).Should().Equal("b.png", "a.png");
        heard.Should().Equal((true, 1), (false, 2));
    }

    // A refresh that was asked for after a change must see the change, also while another one is already reading.
    [Fact]
    public async Task CallsDuringALook_ShareTheNextOne()
    {
        using var hold = new SemaphoreSlim(0);
        using var began = new SemaphoreSlim(0);
        var looks = 0;
        var list = new GalleryList(_settings, _folders, paths =>
        {
            Interlocked.Increment(ref looks);
            began.Release();
            hold.Wait();
            return GalleryFiles.Read(paths);
        });

        var first = list.RefreshAsync();
        await began.WaitAsync();
        list.IsReading.Should().BeTrue();
        _fixture.Picture("a.png");
        var second = list.RefreshAsync();
        var third = list.RefreshAsync();
        hold.Release(2);

        await first;
        Names(await second).Should().Equal("a.png");
        (await third).Should().BeSameAs(await second);
        looks.Should().Be(2);
        list.IsReading.Should().BeFalse();
    }

    [Fact]
    public async Task AChangeOfTheFolders_ReadsOnlyOnceTheListWasWanted()
    {
        _fixture.Picture(@"a\a.png");
        _fixture.Picture(@"b\b.png");
        _settings.Settings = GalleryFixture.SettingsWith(Path.Combine(_fixture.Root, "a"));

        _folders.Raise();
        await Task.Delay(50);
        _settings.LoadCalls.Should().Be(0, "nobody opened the Gallery yet");
        _list.IsReading.Should().BeFalse();

        await _list.RefreshAsync();
        Names(_list.Current).Should().Equal("a.png");
        _settings.Settings = GalleryFixture.SettingsWith(Path.Combine(_fixture.Root, "b"));
        _folders.Raise();

        await Wait.Until(() => Names(_list.Current).SequenceEqual(["b.png"]), "the look after the folders changed");
    }

    [Fact]
    public async Task ALookThatFails_SaysWhy_AndKeepsTheFiles()
    {
        _fixture.Picture("a.png");
        await _list.RefreshAsync();
        var files = _list.Current.Files;

        _settings.LoadError = new IOException("The disk is asleep.");
        var state = await _list.RefreshAsync();

        (state.Status, state.Pictures, state.Error).Should().Be((GalleryStatus.Ready, 1, "The disk is asleep."));
        state.Files.Should().BeSameAs(files);

        _settings.LoadError = null;
        (await _list.RefreshAsync()).Error.Should().BeNull();
    }

    [Fact]
    public async Task AFirstLookThatFails_KnowsNothing()
    {
        _settings.LoadError = new IOException("The disk is asleep.");

        var state = await _list.RefreshAsync();

        (state.Status, state.Error).Should().Be((GalleryStatus.NotRead, "The disk is asleep."));
    }

    // The settings store answers with an empty file for one it cannot read: that is not "no folder is set".
    [Fact]
    public async Task ASettingsFileThatCannotBeRead_IsAnError_NotNoFolders()
    {
        _fixture.Picture("a.png");
        var file = _fixture.PathOf("settings.json");
        var store = new JsonStudioSettingsStore(file);
        await store.EditGalleryFoldersAsync(_ => [new FolderSetting(_fixture.Root, true)]);
        var list = new GalleryList(store, _folders);
        await list.RefreshAsync();

        File.WriteAllText(file, "{");
        var state = await list.RefreshAsync();

        (state.Status, state.Files.Count).Should().Be((GalleryStatus.Ready, 1));
        state.Error.Should().Contain("could not be read");
    }

    [Fact]
    public async Task AListenerThatThrows_DoesNotStopTheOthers()
    {
        var heard = false;
        _list.Changed += () => throw new InvalidOperationException();
        _list.Changed += () => heard = true;

        await _list.RefreshAsync();

        heard.Should().BeTrue();
    }

    [Fact]
    public async Task AWaitThatIsCancelled_LeavesTheLookToTheOthers()
    {
        _fixture.Picture("a.png");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        var wait = () => _list.RefreshAsync(cancelled.Token);

        await wait.Should().ThrowAsync<OperationCanceledException>();
        await Wait.Until(() => _list.Current.Files.Count == 1, "the look itself");
    }
}
