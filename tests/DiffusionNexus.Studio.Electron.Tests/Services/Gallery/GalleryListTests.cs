using System.Runtime.Versioning;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Logging;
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
    private readonly FixtureBin _bin = new();
    private readonly FakeGalleryMarks _marks = new();
    private readonly GalleryList _list;
    private readonly DiffusionNexus.Studio.Tests.Support.TestLog _log = new();

    public GalleryListTests()
    {
        _settings.Settings = GalleryFixture.SettingsWith(_fixture.Root);
        _list = new GalleryList(_settings, _folders, _bin, _marks, _log.For<GalleryList>());
    }

    public void Dispose() => _fixture.Dispose();

    // ---------- the log (#99) ----------

    [Fact]
    public async Task Log_ALook_SaysWhatItFound_AndTheFoldersAreADetail()
    {
        _fixture.Picture("secret name.png");
        _fixture.Video("clip.mp4");
        var away = Path.Combine(_fixture.Root, "not there");
        _settings.Settings = GalleryFixture.SettingsWith([new FolderSetting(_fixture.Root, true), new(away, true)]);

        await _list.RefreshAsync();

        _log.Line("Looking at the gallery folders: started").Level.Should().Be(LineLevel.Debug);
        var line = _log.Line("Looking at the gallery folders: done in * (1 picture, 1 video, 1 folder not read)");
        line.Level.Should().Be(LineLevel.Info);
        line.Detail.Should().Contain(_fixture.Root).And.Contain($"Not read: {away}");
        _log.NoMessageHolds("secret", "clip", "not there");
    }

    [Fact]
    public async Task Log_ALookThatFails_HasTheReasonAsDetail()
    {
        var list = new GalleryList(_settings, _folders, _bin, _marks, _ => throw new IOException(@"X:\secret name broke"), logger: _log.For<GalleryList>());

        await list.RefreshAsync();

        _log.Line("Looking at the gallery folders: failed after *").Should().Match<LogLine>(
            l => l.Level == LineLevel.Error && l.Detail!.Contains("secret name broke") && l.Detail.Contains("IOException"));
        _log.NoMessageHolds("secret");
    }

    // ---------- the log: the folders that could not be read (#107) ----------

    /// <summary>A list whose looks find what the test says.</summary>
    private GalleryList Finding(Func<GalleryRead> read) => new(_settings, _folders, _bin, _marks, _ => read(), logger: _log.For<GalleryList>());

    private static GalleryRead Unread(int inside, params string[] folders) => new([], 0, 0, folders, inside, []);

    private IEnumerable<LogLine> Warnings => _log.Log.Lines.Where(l => l.Level == LineLevel.Warning);

    private const string AllReadText = "Every gallery folder that is switched on can be read now.";

    [Fact]
    public async Task FoldersThatCannotBeRead_AreAWarning_WithTheirPathsAsDetail()
    {
        await Finding(() => Unread(0, @"X:\secret one", @"X:\secret two")).RefreshAsync();

        var line = _log.Line("2 gallery folders could not be read.");
        line.Level.Should().Be(LineLevel.Warning);
        line.Detail.Should().Be(string.Join('\n', @"X:\secret one", @"X:\secret two"));
        _log.NoMessageHolds("secret");
    }

    [Fact]
    public async Task OneFolder_IsSaidInTheSingular()
    {
        await Finding(() => Unread(0, @"X:\one")).RefreshAsync();

        Warnings.Should().ContainSingle().Which.Message.Should().Be("1 gallery folder could not be read.");
    }

    [Fact]
    public async Task FoldersInside_AreTheSecondSentence()
    {
        await Finding(() => Unread(2, @"X:\one")).RefreshAsync();
        await Finding(() => Unread(1)).RefreshAsync();

        Warnings.Select(l => (l.Message, l.Detail)).Should().Equal(
            ("1 gallery folder could not be read. 2 folders inside the gallery folders could not be read.", @"X:\one"),
            ("1 folder inside the gallery folders could not be read.", null));
    }

    // Every focus of the window is a look: a warning each would fill the console.
    [Fact]
    public async Task TheSameFolders_AreSaidOnce()
    {
        var list = Finding(() => Unread(1, @"X:\one", @"X:\two"));

        for (var i = 0; i < 3; i++) await list.RefreshAsync();

        Warnings.Should().ContainSingle();
    }

    [Fact]
    public async Task AnotherOrderOrCase_IsTheSame()
    {
        var read = Unread(0, @"X:\one", @"X:\two");
        var list = Finding(() => read);
        await list.RefreshAsync();

        read = Unread(0, @"X:\TWO", @"X:\ONE");
        await list.RefreshAsync();

        Warnings.Should().ContainSingle();
    }

    [Fact]
    public async Task AChange_IsSaidAgain()
    {
        var read = Unread(0, @"X:\one");
        var list = Finding(() => read);
        await list.RefreshAsync();

        read = Unread(0, @"X:\one", @"X:\two");
        await list.RefreshAsync();
        read = Unread(1, @"X:\one", @"X:\two");
        await list.RefreshAsync();

        Warnings.Select(l => l.Message).Should().Equal(
            "1 gallery folder could not be read.",
            "2 gallery folders could not be read.",
            "2 gallery folders could not be read. 1 folder inside the gallery folders could not be read.");
    }

    // Review round 1: a test of the number alone let a look that compares only the numbers pass.
    [Fact]
    public async Task AnotherFolder_OfTheSameNumber_IsSaid()
    {
        var read = Unread(0, @"X:\one");
        var list = Finding(() => read);
        await list.RefreshAsync();

        read = Unread(0, @"X:\two");
        await list.RefreshAsync();

        Warnings.Select(l => l.Detail).Should().Equal(@"X:\one", @"X:\two");
    }

    // Review round 1: whoever removes dead folders one by one would see the footer's count climb with every step that makes it better.
    [Fact]
    public async Task FewerThanBefore_IsNoNewWarning_AndWhatComesBackIsOne()
    {
        var read = Unread(2, @"X:\one", @"X:\two");
        var list = Finding(() => read);
        await list.RefreshAsync();

        read = Unread(2, @"X:\one");
        await list.RefreshAsync();
        read = Unread(1, @"X:\one");
        await list.RefreshAsync();
        Warnings.Should().ContainSingle("fewer folders, then fewer inside");
        _log.Messages.Should().NotContain(AllReadText);

        read = Unread(1, @"X:\one", @"X:\two");
        await list.RefreshAsync();
        read = Unread(2, @"X:\one", @"X:\two");
        await list.RefreshAsync();

        Warnings.Select(l => l.Message).Should().Equal(
            "2 gallery folders could not be read. 2 folders inside the gallery folders could not be read.",
            "2 gallery folders could not be read. 1 folder inside the gallery folders could not be read.",
            "2 gallery folders could not be read. 2 folders inside the gallery folders could not be read.");
    }

    [Fact]
    public async Task AFailedLook_SaysNothingAndForgetsNothing()
    {
        var isBroken = false;
        var list = Finding(() => isBroken ? throw new IOException("The disk is asleep.") : Unread(0, @"X:\one"));
        await list.RefreshAsync();

        isBroken = true;
        (await list.RefreshAsync()).Error.Should().NotBeNull();
        isBroken = false;
        await list.RefreshAsync();

        Warnings.Should().ContainSingle();
        _log.Messages.Should().NotContain(AllReadText);
    }

    // Review round 1: the look also fails after the folders were listed, when a favorites file cannot be read.
    [Fact]
    public async Task ALookWhoseFavoritesFail_SaysNothingAndForgetsNothing()
    {
        var read = Unread(0, @"X:\one");
        var list = new GalleryList(_settings, _folders, _bin, _marks, _ => read,
            readFavorites: _ => throw new IOException("The disk is asleep."), logger: _log.For<GalleryList>());
        await list.RefreshAsync();

        read = new GalleryRead([], 0, 0, [@"X:\one", @"X:\two"], 0, [new GalleryFavoriteList(@"X:\three", 1, DateTime.UtcNow)]);
        (await list.RefreshAsync()).Error.Should().NotBeNull();
        read = Unread(0, @"X:\one");
        await list.RefreshAsync();

        Warnings.Should().ContainSingle();
        _log.Messages.Should().NotContain(AllReadText);
    }

    [Fact]
    public async Task WhenNothingIsUnreadableAnyMore_OneInfoSaysSo()
    {
        var read = Unread(0);
        var list = Finding(() => read);
        await list.RefreshAsync();
        _log.Messages.Should().NotContain(AllReadText, "nothing was said before");

        read = Unread(0, @"X:\one");
        await list.RefreshAsync();
        read = Unread(0);
        await list.RefreshAsync();
        await list.RefreshAsync();

        _log.Line(AllReadText).Should().Match<LogLine>(l => l.Level == LineLevel.Info && l.Detail == null);
        Warnings.Should().ContainSingle();
    }

    [Fact]
    public async Task WithNoFolderSet_NothingIsSaid_AndTheNextOneIsWarnedAfresh()
    {
        var list = Finding(() => Unread(0, @"X:\one"));
        await list.RefreshAsync();

        _settings.Settings = GalleryFixture.SettingsWith();
        (await list.RefreshAsync()).Status.Should().Be(GalleryStatus.NoFolders);
        _settings.Settings = GalleryFixture.SettingsWith(_fixture.Root);
        await list.RefreshAsync();

        Warnings.Select(l => l.Message).Should().Equal("1 gallery folder could not be read.", "1 gallery folder could not be read.");
        _log.Messages.Should().NotContain(AllReadText);
    }

    [Fact]
    public async Task ManyFolders_KeepTheirNumber_AndNoPathInTheMessage()
    {
        await Finding(() => Unread(0, [.. Enumerable.Range(1, 60).Select(i => $@"X:\secret {i}")])).RefreshAsync();

        _log.Line("60 gallery folders could not be read.").Detail.Should().Contain(@"X:\secret 50").And.EndWith("… and 10 more");
        _log.NoMessageHolds("secret");
    }

    // The reason of each refusal was thrown away before.
    [Fact]
    public async Task Log_ADeletion_CountsAndSaysWhyEachWasRefused()
    {
        var (a, b, c, d) = (_fixture.Picture("a.png"), _fixture.Picture("b.png"), _fixture.Picture("c.png"), _fixture.Picture("d.png"));
        _bin.Refused.Add("b.png");
        _bin.Broken.Add("c.png");
        await _list.RefreshAsync();
        File.Delete(d);
        Directory.CreateDirectory(d);

        await _list.DeleteAsync([a, b, c, d]);

        _log.Line("Moving files to the Recycle Bin: started").Detail.Should().Contain(a);
        var line = _log.Line("Moving files to the Recycle Bin: done in * (4 asked, 1 taken, 3 refused)");
        line.Level.Should().Be(LineLevel.Warning);
        line.Detail.Should().Be($"{b}: the Recycle Bin did not take it\n{c}: The bridge is gone.\n{d}: a folder has this name now");
        _log.NoMessageHolds("a.png", "b.png", "c.png");
    }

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
        var list = new GalleryList(_settings, _folders, _bin, _marks, paths =>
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
        var list = new GalleryList(_settings, _folders, _bin, _marks, _ => new GalleryRead([], 0, 0, [], notRead, []));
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
        var list = new GalleryList(_settings, _folders, _bin, _marks, paths =>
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
        var list = new GalleryList(_settings, _folders, _bin, _marks, paths =>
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
        var list = new GalleryList(store, _folders, _bin, _marks);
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

    // ---------- the favorites (#77) ----------

    /// <summary>What another program writes into a folder's list; each time another moment.</summary>
    private void WriteFavorites(string folder, string json)
    {
        var path = Path.Combine(_fixture.Root, folder, GalleryFavorites.FileName);
        File.WriteAllText(path, json);
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, 1, 0, 0, ++_writes, DateTimeKind.Utc));
    }

    private int _writes;

    private IReadOnlySet<string> OnTheDisk(string folder = "") => GalleryFavorites.Load(Path.Combine(_fixture.Root, folder)).Names;

    [Fact]
    public async Task AStar_IsInTheFile_AndInCurrent_AndHeardOf()
    {
        var a = _fixture.Picture("a.png");
        var b = _fixture.Picture(@"sub\b.png");
        _fixture.Picture(@"sub\c.png");
        await _list.RefreshAsync();
        var files = _list.Current.Files;
        var heard = new List<IEnumerable<string>>();
        _list.Changed += () => heard.Add(_list.Current.Favorites);

        await _list.SetFavoritesAsync([a, b], true);

        _list.Current.Favorites.Should().BeEquivalentTo(a, b);
        _list.Current.Favorites.Contains(a.ToUpperInvariant()).Should().BeTrue();
        _list.Current.Files.Should().BeSameAs(files);
        heard.Should().ContainSingle().Which.Should().BeEquivalentTo([a, b]);
        (OnTheDisk().Single(), OnTheDisk("sub").Single()).Should().Be(("a.png", "b.png"));

        await _list.SetFavoritesAsync([b], false);
        _list.Current.Favorites.Should().BeEquivalentTo(a);
        (await _list.RefreshAsync()).Favorites.Should().BeEquivalentTo(a);
    }

    [Fact]
    public async Task AnotherProgramsStars_ShowAtTheNextLook_AndAnUnchangedFileIsReadOnce()
    {
        var a = _fixture.Picture(@"one\a.png");
        var b = _fixture.Picture(@"two\b.png");
        WriteFavorites("one", """["a.png"]""");
        WriteFavorites("two", "damaged");
        var read = new List<string>();
        var list = new GalleryList(_settings, _folders, _bin, _marks, paths => GalleryFiles.Read(paths), folder =>
        {
            read.Add(Path.GetFileName(folder));
            return GalleryFavorites.Load(folder);
        });

        (await list.RefreshAsync()).Favorites.Should().BeEquivalentTo(a);
        await list.RefreshAsync();
        read.Should().BeEquivalentTo("one", "two");

        read.Clear();
        WriteFavorites("two", """["b.png"]""");
        (await list.RefreshAsync()).Favorites.Should().BeEquivalentTo(a, b);
        read.Should().Equal("two");

        read.Clear();
        File.Delete(Path.Combine(_fixture.Root, "one", GalleryFavorites.FileName));
        (await list.RefreshAsync()).Favorites.Should().BeEquivalentTo(b);
        await list.RefreshAsync();
        read.Should().BeEmpty();
    }

    // The look listed the folder when its favorites were others: it must not bring them back.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALookThatBeganBeforeAStarWasSaved_TakesNothingBack(bool hadAList)
    {
        var a = _fixture.Picture("a.png");
        var b = _fixture.Picture("b.png");
        if (hadAList) WriteFavorites("", """["b.png"]""");
        using var hold = new SemaphoreSlim(0);
        using var listed = new SemaphoreSlim(0);
        var list = new GalleryList(_settings, _folders, _bin, _marks, paths =>
        {
            var read = GalleryFiles.Read(paths);
            listed.Release();
            hold.Wait();
            return read;
        });
        var first = list.RefreshAsync();
        await listed.WaitAsync();
        hold.Release();
        await first;

        // A star, during a look that has listed the folder already.
        var look = list.RefreshAsync();
        await listed.WaitAsync();
        await list.SetFavoritesAsync([a], true);
        string[] expected = hadAList ? [a, b] : [a];
        list.Current.Favorites.Should().BeEquivalentTo(expected);
        var seen = new List<int>();
        list.Changed += () => seen.Add(list.Current.Favorites.Count);
        hold.Release();
        (await look).Favorites.Should().BeEquivalentTo(expected);

        // The same with stars taken back, down to the file that goes.
        look = list.RefreshAsync();
        await listed.WaitAsync();
        await list.SetFavoritesAsync([a, b], false);
        list.Current.Favorites.Should().BeEmpty();
        hold.Release();
        (await look).Favorites.Should().BeEmpty();
        seen.Should().NotContain(c => c != expected.Length && c != 0);

        hold.Release();
        (await list.RefreshAsync()).Favorites.Should().BeEmpty();
    }

    // Between the save and the end of the look the old app took the star back: the file is right, whoever wrote it.
    [Fact]
    public async Task AStarThatAnotherProgramTookBack_IsGoneWithTheNextLook()
    {
        var a = _fixture.Picture("a.png");
        await _list.RefreshAsync();
        await _list.SetFavoritesAsync([a], true);

        File.Delete(Path.Combine(_fixture.Root, GalleryFavorites.FileName));

        (await _list.RefreshAsync()).Favorites.Should().BeEmpty();
    }

    [Fact]
    public async Task WhenOneFolderFails_TheOthersAreSavedAndShown_AndItIsSaid()
    {
        var a = _fixture.Picture(@"held\a.png");
        var b = _fixture.Picture(@"free\b.png");
        var c = _fixture.Picture(@"held too\c.png");
        WriteFavorites("held", "[]");
        WriteFavorites("held too", "[]");
        await _list.RefreshAsync();
        var heard = new System.Collections.Concurrent.ConcurrentQueue<int>();
        _list.Changed += () => heard.Enqueue(_list.Current.Favorites.Count);

        using (Hold("held"))
        {
            var one = () => _list.SetFavoritesAsync([a, b], true);
            (await one.Should().ThrowAsync<GalleryFileException>()).WithMessage("The favorites could not be saved: *being used by another process*");
            _list.Current.Favorites.Should().BeEquivalentTo(b);
            heard.First().Should().Be(1);

            using var second = Hold("held too");
            var two = () => _list.SetFavoritesAsync([c, a, b], false);
            (await two.Should().ThrowAsync<GalleryFileException>())
                .WithMessage("The favorites of 2 folders could not be saved. The first reason: *held too*being used by another process*");
            _list.Current.Favorites.Should().BeEmpty();
        }

        (OnTheDisk("held").Count, OnTheDisk("free").Count).Should().Be((0, 0));
    }

    private FileStream Hold(string folder) =>
        new(Path.Combine(_fixture.Root, folder, GalleryFavorites.FileName), FileMode.Open, FileAccess.Read, FileShare.None);

    [Fact]
    public async Task AFileThatIsInUseAtALook_KeepsWhatWasKnown_AndIsReadOnceItIsFree()
    {
        var a = _fixture.Picture(@"sub\a.png");
        var b = _fixture.Picture(@"sub\b.png");
        WriteFavorites("sub", """["a.png"]""");
        await _list.RefreshAsync();
        WriteFavorites("sub", """["b.png"]""");

        using (Hold("sub"))
        {
            (await _list.RefreshAsync()).Favorites.Should().BeEquivalentTo(a);
            (await _list.RefreshAsync()).Favorites.Should().BeEquivalentTo(a);
        }

        (await _list.RefreshAsync()).Favorites.Should().BeEquivalentTo(b);
    }

    [Fact]
    public async Task TheSameStars_AreTheSameState_AnotherOneIsNot()
    {
        var a = _fixture.Picture("a.png");
        var b = _fixture.Picture("b.png");
        WriteFavorites("", """["a.png"]""");
        await _list.RefreshAsync();
        var before = _list.Current;
        var heard = 0;
        _list.Changed += () => heard++;

        WriteFavorites("", """["A.PNG", "a.png"]""");
        (await _list.RefreshAsync()).Should().BeSameAs(before);
        heard = 0;
        await _list.SetFavoritesAsync([a], true);
        await _list.SetFavoritesAsync([b], false);
        (heard, ReferenceEquals(_list.Current, before)).Should().Be((0, true));

        WriteFavorites("", """["b.png"]""");
        (await _list.RefreshAsync()).Should().NotBeSameAs(before);
        _list.Current.Favorites.Should().BeEquivalentTo(b);
    }

    [Fact]
    public async Task ALookThatFails_KeepsTheStars_AlsoOneSavedMeanwhile()
    {
        var a = _fixture.Picture("a.png");
        var b = _fixture.Picture("b.png");
        await _list.RefreshAsync();
        await _list.SetFavoritesAsync([a], true);

        _settings.LoadError = new IOException("The disk is asleep.");
        var state = await _list.RefreshAsync();
        (state.Error, state.Favorites.Single()).Should().Be(("The disk is asleep.", a));

        await _list.SetFavoritesAsync([b], true);
        (_list.Current.Error, _list.Current.Favorites.Count).Should().Be(("The disk is asleep.", 2));
    }

    // Review round 1: only the test above failed for it, whose star had just been saved.
    [Fact]
    public async Task ALookThatFails_KeepsTheStarsOfTheDisk()
    {
        var a = _fixture.Picture("a.png");
        WriteFavorites("", """["a.png"]""");
        await _list.RefreshAsync();

        _settings.LoadError = new IOException("The disk is asleep.");
        var state = await _list.RefreshAsync();

        (state.Error, state.Favorites.Single()).Should().Be(("The disk is asleep.", a));
    }

    // The look read the old list, and the star is saved before the look is done: whoever is second waits for the first.
    [Fact]
    public async Task ASave_WaitsWhileALookReadsTheLists()
    {
        var a = _fixture.Picture("a.png");
        var b = _fixture.Picture("b.png");
        WriteFavorites("", """["b.png"]""");
        using var hold = new SemaphoreSlim(0);
        using var read = new SemaphoreSlim(0);
        var list = new GalleryList(_settings, _folders, _bin, _marks, paths => GalleryFiles.Read(paths), folder =>
        {
            var loaded = GalleryFavorites.Load(folder);
            read.Release();
            hold.Wait();
            return loaded;
        });

        var look = list.RefreshAsync();
        await read.WaitAsync();
        var save = Task.Run(() => list.SetFavoritesAsync([a], true));
        await Task.WhenAny(save, Task.Delay(300));
        save.IsCompleted.Should().BeFalse("the look has not replaced the state yet");
        hold.Release();
        await Task.WhenAll(look, save);

        list.Current.Favorites.Should().BeEquivalentTo(a, b);
    }

    // Review round 1: with another list of files the window filtered, sorted and grouped everything again for one star.
    [Fact]
    public async Task AStarOfAnotherProgram_KeepsTheListOfFiles()
    {
        var a = _fixture.Picture("a.png");
        _fixture.Picture("b.png");
        await _list.RefreshAsync();
        var files = _list.Current.Files;

        WriteFavorites("", """["a.png"]""");
        await _list.RefreshAsync();

        _list.Current.Favorites.Should().BeEquivalentTo(a);
        _list.Current.Files.Should().BeSameAs(files);
    }

    // Review round 1: a selected file that was deleted meanwhile blocked its folder until somebody pressed Refresh.
    [Fact]
    public async Task ASaveThatFails_LooksAtTheFoldersAgain_WithoutWaitingForIt()
    {
        var a = _fixture.Picture("a.png");
        var gone = _fixture.Picture("gone.png");
        var looks = 0;
        using var hold = new SemaphoreSlim(1);
        var list = new GalleryList(_settings, _folders, _bin, _marks, paths =>
        {
            hold.Wait();
            Interlocked.Increment(ref looks);
            return GalleryFiles.Read(paths);
        });
        await list.RefreshAsync();
        File.Delete(gone);

        var save = () => list.SetFavoritesAsync([a, gone], true);
        await save.Should().ThrowAsync<GalleryFileException>();

        Names(list.Current).Should().BeEquivalentTo("a.png", "gone.png");
        hold.Release();
        await Wait.Until(() => Names(list.Current).SequenceEqual(["a.png"]) && !list.IsReading, "the look after the failed save");
        hold.Release();
        await list.SetFavoritesAsync([a], true);
        await Task.Delay(50);
        looks.Should().Be(2, "a save that worked needs none");
    }

    [Fact]
    public async Task ACancelledSave_WritesNothing()
    {
        var a = _fixture.Picture("a.png");
        await _list.RefreshAsync();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        var save = () => _list.SetFavoritesAsync([a], true, cancelled.Token);

        await save.Should().ThrowAsync<OperationCanceledException>();
        (_list.Current.Favorites.Count, OnTheDisk().Count).Should().Be((0, 0));
    }

    // ---------- deleting (#79) ----------

    /// <summary>A list whose looks have seen the folders, and wait before they say so.</summary>
    private sealed class HeldLooks(GalleryListTests test) : IDisposable
    {
        private readonly SemaphoreSlim _hold = new(0);
        private readonly SemaphoreSlim _listed = new(0);

        public GalleryList List { get; private set; } = null!;

        public async Task<HeldLooks> StartedAsync()
        {
            List = new GalleryList(test._settings, test._folders, test._bin, test._marks, paths =>
            {
                var read = GalleryFiles.Read(paths);
                _listed.Release();
                _hold.Wait();
                return read;
            });
            _hold.Release();
            await List.RefreshAsync();
            await _listed.WaitAsync();
            return this;
        }

        /// <summary>A look that has seen the folders, and is not done.</summary>
        public async Task<Task<GalleryListState>> BeginAsync()
        {
            var look = List.RefreshAsync();
            await _listed.WaitAsync();
            return look;
        }

        public void LetGo(int looks = 1) => _hold.Release(looks);

        public void Dispose() => _hold.Release(100);
    }

    [Fact]
    public async Task WhatWasMoved_LeavesAtOnce_WithOneWord_AndWhatWasRefusedStaysAndIsReturned()
    {
        var a = _fixture.Picture("a.png", minutes: 4);
        var held = _fixture.Picture(@"sub\held.png", minutes: 3);
        var clip = _fixture.Video("clip.mp4", minutes: 2);
        var stays = _fixture.Picture("stays.png", minutes: 1);
        _bin.Refused.Add("held.png");
        using var looks = await new HeldLooks(this).StartedAsync();
        var list = looks.List;
        var heard = new List<(bool IsReading, int Files, int Pictures, int Videos)>();
        list.Changed += () => heard.Add((list.IsReading, list.Current.Files.Count, list.Current.Pictures, list.Current.Videos));
        var done = new Reports();

        var left = await list.DeleteAsync([a, held, clip], done);

        left.Should().Equal(held);
        _bin.Taken.Should().Equal(a, clip);
        Names(list.Current).Should().Equal("held.png", "stays.png");
        (list.Current.Status, File.Exists(held), File.Exists(stays)).Should().Be((GalleryStatus.Ready, true, true));
        done.Values.Should().Equal(1, 2, 3);
        await Wait.Until(() => heard.Count > 1, "the look that begins");
        heard.Should().Equal((false, 2, 2, 0), (true, 2, 2, 0));
    }

    private sealed class Reports : IProgress<int>
    {
        public List<int> Values { get; } = [];

        public Action<int>? OnReport { get; set; }

        public void Report(int value)
        {
            Values.Add(value);
            OnReport?.Invoke(value);
        }
    }

    [Fact]
    public async Task ADeletionThatIsStopped_KeepsWhatItMoved_AndTouchesNothingMore()
    {
        var paths = Enumerable.Range(0, 5).Select(i => _fixture.Picture($"{i}.png", minutes: 9 - i)).ToList();
        _bin.Refused.Add("0.png");
        await _list.RefreshAsync();
        using var stop = new CancellationTokenSource();
        var done = new Reports { OnReport = n => { if (n == 2) stop.Cancel(); } };

        var left = await _list.DeleteAsync(paths, done, ct: stop.Token);

        left.Should().Equal([paths[0]], "the others were not tried");
        _bin.Asked.Should().Equal(paths[..2]);
        Names(_list.Current).Should().Equal("0.png", "2.png", "3.png", "4.png");
        paths[2..].Should().OnlyContain(p => File.Exists(p));

        _bin.Asked.Clear();
        (await _list.DeleteAsync(paths, null, ct: stop.Token)).Should().BeEmpty();
        _bin.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task OnlyAListedFile_IsGivenToTheBin_AndNeverAFolder()
    {
        var a = _fixture.Picture("a.png", minutes: 2);
        var turned = _fixture.Picture("turned.png", minutes: 1);
        await _list.RefreshAsync();
        var late = _fixture.Picture("late.png");
        var other = _fixture.PathOf("other.png");
        File.WriteAllText(other, "mine");
        File.Delete(turned);
        Directory.CreateDirectory(turned);
        File.WriteAllText(Path.Combine(turned, "inside.txt"), "mine");

        var left = await _list.DeleteAsync([other, late, _fixture.Root, turned, a.ToUpperInvariant(), a]);

        left.Should().Equal(turned);
        _bin.Asked.Should().ContainSingle().Which.Should().BeEquivalentTo(a);
        new[] { other, late, Path.Combine(turned, "inside.txt") }.Should().OnlyContain(p => File.Exists(p));
    }

    // A long deletion outlives a look: the file has left the gallery, so it is not Studio's to delete any more.
    [Fact]
    public async Task AFileThatLeavesTheListMeanwhile_IsNotGivenToTheBin()
    {
        var a = _fixture.Picture(@"one\a.png");
        var b = _fixture.Picture(@"two\b.png");
        await _list.RefreshAsync();
        _bin.Gate = new SemaphoreSlim(0);

        var delete = _list.DeleteAsync([a, b]);
        _settings.Settings = GalleryFixture.SettingsWith(Path.GetDirectoryName(a)!);
        await _list.RefreshAsync();
        _bin.Gate.Release(2);

        (await delete).Should().BeEmpty();
        _bin.Asked.Should().Equal(a);
        File.Exists(b).Should().BeTrue();
    }

    [Fact]
    public async Task ALookThatBeganBeforeADeletion_BringsNothingBack()
    {
        var a = _fixture.Picture("a.png", minutes: 2);
        _fixture.Picture("b.png", minutes: 1);
        using var looks = await new HeldLooks(this).StartedAsync();
        var list = looks.List;

        var look = await looks.BeginAsync();
        await list.DeleteAsync([a]);
        Names(list.Current).Should().Equal("b.png");
        var seen = new List<string>();
        list.Changed += () => seen.AddRange(Names(list.Current));

        // Another file of that name is another file: the look that begins after the deletion shows it.
        _fixture.Picture("a.png", minutes: 3);
        looks.LetGo();
        var state = await look;

        Names(state).Should().Equal("b.png");
        (state.Pictures, state.Videos).Should().Be((1, 0));
        seen.Should().NotContain("a.png");

        looks.LetGo();
        await Wait.Until(() => Names(list.Current).SequenceEqual(["a.png", "b.png"]), "the look after it");
    }

    [Fact]
    public async Task TheStarAndTheMark_GoWithTheFile_AndOnlyTheirs()
    {
        var a = _fixture.Picture("a.png");
        var b = _fixture.Picture("b.png");
        WriteFavorites("", """["a.png", "b.png"]""");
        _marks.Mark(a, true);
        _marks.Mark(b, true);
        _bin.Refused.Add("b.png");
        await _list.RefreshAsync();

        await _list.DeleteAsync([a, b]);

        OnTheDisk().Should().BeEquivalentTo("b.png");
        _list.Current.Favorites.Should().BeEquivalentTo(b);
        _marks.Saved.Should().HaveCount(1);
        _marks.Saved[0].IsNsfw.Should().BeNull();
        _marks.Saved[0].Paths.Should().Equal(a);
        (await _marks.GetAsync()).Marks.Keys.Should().Equal(b);
        (await _list.RefreshAsync()).Favorites.Should().BeEquivalentTo(b);
    }

    [Fact]
    public async Task AStarOrAMarkThatCannotBeTakenBack_DoesNotFailTheDeletion()
    {
        var a = _fixture.Picture("a.png", minutes: 1);
        _fixture.Picture("b.png");
        WriteFavorites("", """["a.png"]""");
        _marks.Mark(a, true);
        _marks.SaveError = new InvalidOperationException("The library is not open.");
        await _list.RefreshAsync();

        using (Hold(""))
            (await _list.DeleteAsync([a])).Should().BeEmpty();

        Names(_list.Current).Should().Equal("b.png");
        _marks.SavesStarted.Should().Be(1);
        (_list.Current.Error, File.Exists(a)).Should().Be((null, false));
    }

    // Not open, or not readable: which files have a mark is not known, and they are moved all the same.
    [Fact]
    public async Task ALibraryThatCannotBeAsked_DoesNotFailTheDeletion()
    {
        var a = _fixture.Picture("a.png");
        _marks.Mark(a, true);
        _marks.ReadError = new InvalidOperationException("The library is not open.");
        await _list.RefreshAsync();

        (await _list.DeleteAsync([a])).Should().BeEmpty();

        _list.Current.Files.Should().BeEmpty();
        _marks.SavesStarted.Should().Be(0);
    }

    // Review round 1: the clean-up came at the end of the run and took the new file's star and mark. Until then it wore the old file's.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANewFileOfTheName_DuringALongDeletion_HasItsOwnStarAndMark_AndNotTheOldOnes(bool isStarredAndMarked)
    {
        var a = _fixture.Picture("a.png", minutes: 2);
        var b = _fixture.Picture("b.png", minutes: 1);
        if (!isStarredAndMarked)
        {
            WriteFavorites("", """["a.png"]""");
            _marks.Mark(a, true);
        }

        await _list.RefreshAsync();
        _bin.Gate = new SemaphoreSlim(1);
        var delete = Task.Run(() => _list.DeleteAsync([a, b]));
        await Wait.Until(() => _bin.Asked.Count == 2, "the second file");
        _fixture.Picture("a.png", minutes: 5);
        await _list.RefreshAsync();
        (Names(_list.Current).Contains("a.png"), _list.Current.Favorites.Count, (await _marks.GetAsync()).Marks.Count).Should().Be((true, 0, 0));
        if (isStarredAndMarked)
        {
            await _list.SetFavoritesAsync([a], true);
            await _marks.SetMarkAsync([a], true);
        }

        _bin.Gate.Release();
        await delete;

        Names(_list.Current).Should().Equal("a.png");
        await _list.RefreshAsync();
        var one = isStarredAndMarked ? 1 : 0;
        (_list.Current.Favorites.Count, OnTheDisk().Count, (await _marks.GetAsync()).Marks.Count).Should().Be((one, one, one));
    }

    // No clean-up is on its way any more when the deletion reports.
    [Fact]
    public async Task AMarkSetRightAfterADeletion_ForANewFileOfTheName_Stays()
    {
        var a = _fixture.Picture("a.png");
        _marks.Mark(a, true);
        await _list.RefreshAsync();
        var gate = new TaskCompletionSource();
        _marks.SaveGate = gate.Task;

        var delete = Task.Run(() => _list.DeleteAsync([a]));
        await Wait.Until(() => _marks.SavesStarted == 1, "the clean-up");
        await Task.Delay(50);
        delete.IsCompleted.Should().BeFalse();
        Names(_list.Current).Should().BeEmpty("without its mark it would count as a file nobody has checked");
        gate.SetResult();
        await delete;
        _fixture.Picture("a.png");
        await _marks.SetMarkAsync([a], false);
        await Task.Delay(50);

        (await _marks.GetAsync()).Marks.Should().ContainSingle().Which.Value.Should().BeFalse();
    }

    [Fact]
    public async Task ALongDeletion_AsksTheLibraryOnce_AndWritesOnlyForWhatHasAStarOrAMark()
    {
        var paths = Enumerable.Range(0, 300).Select(i => _fixture.Picture($"{i:000}.png", minutes: i)).ToList();
        WriteFavorites("", """["000.png", "050.png", "100.png", "150.png", "200.png"]""");
        foreach (var i in new[] { 25, 75, 100, 125, 299 }) _marks.Mark(paths[i], i % 2 == 0);
        var stars = 0;
        var list = new GalleryList(_settings, _folders, _bin, _marks, folders => GalleryFiles.Read(folders), null, (folder, names, favorite) =>
        {
            stars++;
            return GalleryFavorites.Set(folder, names, favorite);
        });
        await list.RefreshAsync();
        var heard = 0;
        list.Changed += () => { if (!list.IsReading) heard++; };
        var reads = _marks.Reads;

        (await list.DeleteAsync(paths)).Should().BeEmpty();

        (_marks.Reads - reads, _marks.Saved.Count, stars).Should().Be((1, 5, 5));
        _marks.Saved.Should().OnlyContain(s => s.IsNsfw == null && s.Paths.Length == 1);
        (list.Current.Files.Count, list.Current.Favorites.Count, OnTheDisk().Count, (await _marks.GetAsync()).Marks.Count).Should().Be((0, 0, 0, 0));
        heard.Should().BeGreaterThan(0);
    }

    // As a star that is saved: whoever replaces the state waits for the look that reads the lists.
    [Fact]
    public async Task ADeletion_WaitsWhileALookReadsTheLists()
    {
        var a = _fixture.Picture("a.png");
        _fixture.Picture("b.png");
        WriteFavorites("", """["b.png"]""");
        using var hold = new SemaphoreSlim(1);
        using var read = new SemaphoreSlim(0);
        var list = new GalleryList(_settings, _folders, _bin, _marks, paths => GalleryFiles.Read(paths), folder =>
        {
            var loaded = GalleryFavorites.Load(folder);
            read.Release();
            hold.Wait();
            return loaded;
        });
        await list.RefreshAsync();
        await read.WaitAsync();
        WriteFavorites("", """["b.png", "x.png"]""");

        var look = list.RefreshAsync();
        await read.WaitAsync();
        var delete = Task.Run(() => list.DeleteAsync([a]));
        await Wait.Until(() => _bin.Taken.Count == 1, "the bin");
        await Task.WhenAny(delete, Task.Delay(300));
        (delete.IsCompleted, list.Current.Files.Count).Should().Be((false, 2), "the look has not replaced the state yet");
        hold.Release(10);
        await Task.WhenAll(look, delete);

        Names(list.Current).Should().Equal("b.png");
    }

    [Fact]
    public async Task AFileThatIsGoneAlready_IsNotSaidToBeStillThere_AndTheLookTakesItOut()
    {
        var a = _fixture.Picture("a.png", minutes: 1);
        _fixture.Picture("b.png");
        await _list.RefreshAsync();
        File.Delete(a);

        (await _list.DeleteAsync([a])).Should().BeEmpty();

        await Wait.Until(() => Names(_list.Current).SequenceEqual(["b.png"]), "the look after it");
    }

    // An unplugged drive: nobody knows whether the file is there, and it is still listed.
    [Fact]
    public async Task AFileWhoseFolderIsAway_CouldNotBeMoved()
    {
        var a = _fixture.Picture(@"sub\a.png");
        await _list.RefreshAsync();
        Directory.Delete(Path.GetDirectoryName(a)!, recursive: true);

        (await _list.DeleteAsync([a])).Should().Equal(a);
    }

    [Fact]
    public async Task ABinThatFails_IsOneThatRefuses_AndTheOthersStillGo()
    {
        var a = _fixture.Picture("a.png", minutes: 2);
        var b = _fixture.Picture("b.png", minutes: 1);
        _bin.Broken.Add("a.png");
        await _list.RefreshAsync();

        (await _list.DeleteAsync([a, b])).Should().Equal(a);

        Names(_list.Current).Should().Equal("a.png");
    }
}
