using System.Runtime.Versioning;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Components.Grid;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Components.Pages.Gallery;
using DiffusionNexus.Studio.Electron.Components.Viewer;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Gallery;

/// <summary>The Gallery page (#74) on real folders in the temp folder.</summary>
[SupportedOSPlatform("windows")]
public class GalleryPageTests : BunitContext
{
    private readonly GalleryFixture _fixture = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly FakeGalleryMarks _marks = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly GalleryList _list;
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));

    // When set, a look at the folders waits for it.
    private ManualResetEventSlim? _hold;

    public GalleryPageTests()
    {
        _settings.Settings = GalleryFixture.SettingsWith(_fixture.Root);
        _list = new GalleryList(_settings, new GalleryFolderChanges(), paths =>
        {
            _hold?.Wait(TimeSpan.FromSeconds(10));
            return GalleryFiles.Read(paths);
        });

        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IGalleryList>(_list);
        Services.AddSingleton<IStudioSettingsStore>(_settings);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton<IGalleryMarks>(_marks);
        Services.AddSingleton<IStudioDatabase>(_database);
        Services.AddSingleton(new DatasetMediaKeys());
        Services.AddSingleton(new DatasetPreviews(_fixture.Previews));
        Services.AddScoped<GallerySession>();
        Services.AddScoped<WindowFocus>();
        Services.AddScoped<DockedViewerHost>();
        Services.AddSingleton(new ViewerSessions(_clock));
        Services.AddSingleton<IViewerWindowHost>(new NullViewerWindowHost());
        Services.AddSingleton<IClipboard>(new NullClipboard());
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    protected override void Dispose(bool disposing)
    {
        _hold?.Set();
        base.Dispose(disposing);
        _fixture.Dispose();
    }

    // As MainLayout does: the header outlet (the count, the layout switch, Refresh) and the page.
    private IRenderedComponent<IComponent> RenderPage() => Render(b =>
    {
        b.OpenComponent<SectionOutlet>(0);
        b.AddAttribute(1, nameof(SectionOutlet.SectionName), MainLayout.HeaderSection);
        b.CloseComponent();
        b.OpenComponent<GalleryPage>(2);
        b.CloseComponent();
    });

    private IRenderedComponent<IComponent> RenderWithTiles(int tiles)
    {
        var cut = RenderPage();
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(tiles));
        return cut;
    }

    // A look reads the disk on the thread pool, which other test projects keep busy at the same time: bunit's own second was too
    // short for it.
    private static void Eventually<T>(IRenderedComponent<T> cut, Action assertion) where T : IComponent =>
        cut.WaitForAssertion(assertion, TimeSpan.FromSeconds(10));

    /// <summary>
    /// Clicks and waits for what the click does: the page may still be drawing the end of a look, and the click then runs after it.
    /// </summary>
    private static void SelectTile(IRenderedComponent<IComponent> cut, int tile, int selected, bool ctrl = false)
    {
        cut.FindAll(".sgrid-tile")[tile].Click(new MouseEventArgs { CtrlKey = ctrl });
        Eventually(cut, () => cut.Find(".sbar-count").TextContent.Should().Be($"{selected} selected"));
    }

    private static void ChooseLayout(IRenderedComponent<IComponent> cut, string label)
    {
        LayoutButton(cut, label).Click();
        Eventually(cut, () => cut.Find(".sgrid").ClassList.Should().Contain("sgrid-" + label.ToLowerInvariant()));
    }

    private GallerySession Session => Services.GetRequiredService<GallerySession>();

    private DockedViewerHost Docked => Services.GetRequiredService<DockedViewerHost>();

    private static IEnumerable<string?> Names(IRenderedComponent<IComponent> cut) => cut.FindAll(".sgrid-tile").Select(t => t.GetAttribute("aria-label"));

    private static AngleSharp.Dom.IElement LayoutButton(IRenderedComponent<IComponent> cut, string label) =>
        cut.FindAll(".seg button").Single(b => b.TextContent == label);

    private Task Refreshed(IRenderedComponent<IComponent> cut) => cut.InvokeAsync(() => _list.RefreshAsync());

    // ---------- what it says ----------

    [Fact]
    public void BeforeTheFirstLook_ItWaits_WithoutACount()
    {
        _hold = new ManualResetEventSlim();
        _fixture.Picture("a.png");

        var cut = RenderPage();

        cut.Find(".ga-waiting").TextContent.Should().Be("Reading your gallery");
        cut.FindAll(".ga-count").Should().BeEmpty();
        _hold.Set();
        Eventually(cut, () => cut.FindAll(".ga-waiting").Should().BeEmpty());
        Eventually(cut, () => cut.Find(".ga-count").TextContent.Should().Be("1 picture"));
    }

    [Fact]
    public void WithoutAGalleryFolder_ItSaysSo_AndOpensTheSettings()
    {
        _settings.Settings = GalleryFixture.SettingsWith();

        var cut = RenderPage();

        Eventually(cut, () => cut.Find(".ga-empty").TextContent.Should().Be("No gallery folder is set. Open Settings"));
        cut.FindAll(".ga-count").Should().BeEmpty();
        cut.Find(".ga-settings").Click();
        Eventually(cut, () => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/settings"));
    }

    [Fact]
    public void WhenNoFolderIsThere_ItSaysSo()
    {
        _settings.Settings = GalleryFixture.SettingsWith(_fixture.PathOf("gone"));

        var cut = RenderPage();

        Eventually(cut, () => cut.Find(".ga-empty").TextContent.Should().Be("None of your gallery folders can be read right now. Open Settings"));
        cut.FindAll(".ga-missing").Should().BeEmpty("the line says it already");
    }

    // Review round 2: every focus starts a look, and the text and its button left the page for as long as it ran. A click that also
    // brought the window to the front was lost.
    [Theory]
    [InlineData(GalleryStatus.NoFolders, "No gallery folder is set. Open Settings")]
    [InlineData(GalleryStatus.NoneReachable, "None of your gallery folders can be read right now. Open Settings")]
    [InlineData(GalleryStatus.Ready, "No pictures or videos in your gallery folders yet.")]
    public async Task WhatIsKnown_StaysOnThePage_WhileItLooksAgain(GalleryStatus status, string text)
    {
        if (status == GalleryStatus.NoFolders) _settings.Settings = GalleryFixture.SettingsWith();
        if (status == GalleryStatus.NoneReachable) _settings.Settings = GalleryFixture.SettingsWith(_fixture.PathOf("gone"));
        var cut = RenderPage();
        Eventually(cut, () => cut.Find(".ga-empty").TextContent.Should().Be(text));
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());

        _settings.LoadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await cut.InvokeAsync(() => Services.GetRequiredService<WindowFocus>().RaiseReturned());
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeTrue("a look runs"));

        cut.FindAll(".ga-waiting").Should().BeEmpty();
        cut.Find(".ga-empty").TextContent.Should().Be(text);
        if (status != GalleryStatus.Ready)
        {
            cut.Find(".ga-settings").Click();
            Eventually(cut, () => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/settings"));
        }

        _settings.LoadGate.SetResult();
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        cut.Find(".ga-empty").TextContent.Should().Be(text);
    }

    // Review round 3: it said "No gallery folder is set." for as long as the first folder was read.
    [Fact]
    public async Task TheFirstFolder_IsReadUnderTheWaitingLine()
    {
        _settings.Settings = GalleryFixture.SettingsWith();
        var cut = RenderPage();
        Eventually(cut, () => cut.Find(".ga-empty").TextContent.Should().StartWith("No gallery folder is set."));

        _fixture.Picture("a.png");
        _settings.Settings = GalleryFixture.SettingsWith(_fixture.Root);
        _hold = new ManualResetEventSlim();
        var look = cut.InvokeAsync(() => _list.RefreshAsync());

        Eventually(cut, () => cut.Find(".ga-waiting").TextContent.Should().Be("Reading your gallery"));
        cut.FindAll(".ga-empty").Should().BeEmpty();
        _hold.Set();
        await look;
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(1));
    }

    // Review round 2: "yet" was said under a note that folders could not be read.
    [Fact]
    public async Task WithoutAPicture_WhereFoldersCouldNotBeRead_ItSaysWhatItKnows()
    {
        var gone = _fixture.PathOf("gone");
        _settings.Settings = GalleryFixture.SettingsWith(_fixture.Root, gone);
        var cut = RenderPage();
        Eventually(cut, () => cut.Find(".ga-empty").TextContent.Should().Be("No pictures or videos in the folders that could be read."));
        cut.Find(".ga-missing").TextContent.Should().EndWith(gone);

        _settings.Settings = GalleryFixture.SettingsWith(_fixture.Root);
        await Refreshed(cut);
        Eventually(cut, () => cut.Find(".ga-empty").TextContent.Should().Be("No pictures or videos in your gallery folders yet."));

        _fixture.Picture(@"locked\a.png");
        using var denied = DeniedFolder.Create(Path.Combine(_fixture.Root, "locked"));
        if (denied is null) return;
        await Refreshed(cut);
        Eventually(cut, () => cut.Find(".ga-empty").TextContent.Should().Be("No pictures or videos in the folders that could be read."));
        cut.FindAll(".ga-not-read").Should().HaveCount(1);
    }

    [Fact]
    public void WithoutAPicture_ItSaysSo()
    {
        var cut = RenderPage();

        Eventually(cut, () => cut.Find(".ga-empty").TextContent.Should().Be("No pictures or videos in your gallery folders yet."));
        cut.FindAll(".sbar").Should().BeEmpty();
    }

    [Theory]
    [InlineData(1, 0, "1 picture")]
    [InlineData(0, 1, "1 video")]
    [InlineData(2, 1, "2 pictures · 1 video")]
    [InlineData(12480, 310, "12,480 pictures · 310 videos")]
    [InlineData(0, 0, "")]
    public void TheCount_NamesBothKinds(int pictures, int videos, string text) =>
        GalleryPage.CountText(pictures, videos).Should().Be(text);

    // Review round 1 of #75: "not checked yet" promised a check that never comes for a video.
    [Theory]
    [InlineData(1400, 2, "1,400 pictures and 2 videos are not checked for NSFW.")]
    [InlineData(1, 1, "1 picture and 1 video are not checked for NSFW.")]
    [InlineData(1, 0, "1 picture is not checked for NSFW.")]
    [InlineData(0, 1, "1 video is not checked for NSFW.")]
    [InlineData(0, 2300, "2,300 videos are not checked for NSFW.")]
    [InlineData(0, 0, null)]
    public void WhatIsNotChecked_NamesBothKinds(int pictures, int videos, string? text) => GalleryPage.NotCheckedText(pictures, videos).Should().Be(text);

    [Fact]
    public void AMissingFolder_IsNamedAboveTheOthersPictures()
    {
        _fixture.Picture("a.png");
        var (one, two) = (_fixture.PathOf("one"), _fixture.PathOf("two"));
        _settings.Settings = GalleryFixture.SettingsWith(one, _fixture.Root);
        var cut = RenderWithTiles(1);
        cut.Find(".ga-missing").TextContent.Should().Be($"1 of your gallery folders could not be read right now: {one}");

        _settings.Settings = GalleryFixture.SettingsWith(one, _fixture.Root, two);
        cut.Find(".ga-refresh").Click();

        Eventually(cut, () => cut.Find(".ga-missing").TextContent.Should().Be($"2 of your gallery folders could not be read right now: {one}, {two}"));
    }

    [Fact]
    public async Task FoldersThatMayNotBeRead_AreSaid_NeverEmpty()
    {
        _fixture.Picture("a.png");
        _fixture.Picture(@"one\b.png");
        _fixture.Picture(@"two\c.png");
        var (one, two) = (Path.Combine(_fixture.Root, "one"), Path.Combine(_fixture.Root, "two"));
        using var first = DeniedFolder.Create(one);
        if (first is null) return;
        var cut = RenderWithTiles(2);
        cut.Find(".ga-not-read").TextContent.Should().Be("1 folder inside your gallery folders could not be read, so its pictures are missing here.");
        cut.Find(".ga-count").TextContent.Should().Be("2 pictures");

        using var second = DeniedFolder.Create(two);
        await Refreshed(cut);
        Eventually(cut, () => cut.Find(".ga-not-read").TextContent.Should().Be(
            "2 folders inside your gallery folders could not be read, so their pictures are missing here."));

        _settings.Settings = GalleryFixture.SettingsWith(one, _fixture.Root);
        await Refreshed(cut);
        Eventually(cut, () => cut.Find(".ga-missing").TextContent.Should().Be($"1 of your gallery folders could not be read right now: {one}"));
        cut.Find(".ga-not-read").TextContent.Should().StartWith("1 folder ");

        _settings.Settings = GalleryFixture.SettingsWith(one);
        await Refreshed(cut);
        Eventually(cut, () => cut.Find(".ga-empty").TextContent.Should().Be("None of your gallery folders can be read right now. Open Settings"));
    }

    [Fact]
    public async Task ALookThatFails_SaysWhy_AndKeepsTheTiles()
    {
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);

        _settings.LoadError = new IOException("The disk is asleep.");
        await Refreshed(cut);

        Eventually(cut, () => cut.Find(".ga-error").TextContent.Should().Be("The disk is asleep."));
        cut.Find(".ga-error").GetAttribute("role").Should().Be("alert");
        cut.FindAll(".sgrid-tile").Should().HaveCount(1);
    }

    [Fact]
    public void AFirstLookThatFails_IsNoEndlessWait()
    {
        _settings.LoadError = new IOException("The disk is asleep.");
        var cut = RenderPage();
        Eventually(cut, () => cut.Find(".ga-error").TextContent.Should().Be("The disk is asleep."));
        cut.FindAll(".ga-waiting").Should().BeEmpty();

        _fixture.Picture("a.png");
        _settings.LoadError = null;
        cut.Find(".ga-refresh").Click();

        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(1));
        Eventually(cut, () => cut.FindAll(".ga-error").Should().BeEmpty());
    }

    // ---------- SFW mode and the marks (#75) ----------

    /// <summary>Five files, newest first: explicit, questionable, sensitive, a picture nobody rated, a video.</summary>
    private void FiveFiles()
    {
        _marks.Rate(_fixture.Picture("explicit.png", minutes: 5), "explicit");
        _marks.Rate(_fixture.Picture("questionable.png", minutes: 4), "questionable");
        _marks.Rate(_fixture.Picture("sensitive.png", minutes: 3), "sensitive");
        _fixture.Picture("new.png", minutes: 2);
        _fixture.Video("clip.mp4", minutes: 1);
    }

    private static IEnumerable<string?> Badged(IRenderedComponent<IComponent> cut) =>
        cut.FindAll(".sgrid-tile").Where(t => t.QuerySelector(".chip.nsfw") is not null).Select(t => t.GetAttribute("aria-label"));

    private static string? Note(IRenderedComponent<IComponent> cut, string selector) => cut.FindAll(selector).SingleOrDefault()?.TextContent;

    private Task Switch(IRenderedComponent<IComponent> cut, ContentMode mode) => cut.InvokeAsync(() => _mode.SetModeAsync(mode));

    private void MarkSelectionAs(IRenderedComponent<IComponent> cut, string label)
    {
        cut.Find(".sbar .dest-btn").Click();
        Eventually(cut, () => cut.FindAll(".dest-item").Should().HaveCount(3));
        cut.FindAll(".dest-item").Single(b => b.TextContent == label).Click();
    }

    [Fact]
    public void SfwMode_HidesTheNsfwOnes_AndEveryNumberAgrees()
    {
        FiveFiles();
        _mode.Mode = ContentMode.Sfw;

        var cut = RenderWithTiles(3);

        Names(cut).Should().Equal("sensitive.png", "new.png", "clip.mp4");
        Note(cut, ".hidden-note").Should().Be("2 hidden by SFW mode");
        Note(cut, ".ga-count").Should().Be("2 pictures · 1 video");
        Note(cut, ".sbar-all").Should().Be("Select all 3");
        Note(cut, ".ga-unchecked").Should().Be("1 picture and 1 video are not checked for NSFW.");
        cut.Markup.Should().NotContain("explicit").And.NotContain("questionable");
        cut.Find(".sbar-all").Click();
        Eventually(cut, () => Note(cut, ".sbar-count").Should().Be("3 selected"));
    }

    [Fact]
    public void NsfwMode_ShowsThem_WithABadge()
    {
        FiveFiles();

        var cut = RenderWithTiles(5);

        Eventually(cut, () => Badged(cut).Should().Equal("explicit.png", "questionable.png"));
        cut.Find(".chip.nsfw").TextContent.Should().Be("NSFW");
        Note(cut, ".ga-count").Should().Be("4 pictures · 1 video");
        Note(cut, ".sbar-all").Should().Be("Select all 5");
        Note(cut, ".hidden-note").Should().BeNull();
        Note(cut, ".ga-unchecked").Should().Be("1 picture and 1 video are not checked for NSFW.", "in both modes");
    }

    [Fact]
    public async Task ASwitchOfTheMode_ReadsNothing_AndWhatItHidesLeavesTheSelection()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Badged(cut).Should().HaveCount(2));
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        SelectTile(cut, 0, 1);
        SelectTile(cut, 2, 2, ctrl: true);
        var (reads, loads) = (_marks.Reads, _settings.LoadCalls);

        await Switch(cut, ContentMode.Sfw);

        Eventually(cut, () => Names(cut).Should().Equal("sensitive.png", "new.png", "clip.mp4"));
        Eventually(cut, () => Note(cut, ".sbar-count").Should().Be("1 selected"));
        Session.Selection.SelectedInOrder.Select(i => i.Title).Should().Equal("sensitive.png");
        await Switch(cut, ContentMode.Nsfw);
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(5));
        Session.Selection.Count.Should().Be(1, "what was hidden does not come back selected");
        (_marks.Reads, _settings.LoadCalls).Should().Be((reads, loads));
    }

    [Fact]
    public async Task ASwitchOfTheMode_MovesTheViewerOn_AndSaysWhy()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Badged(cut).Should().HaveCount(2));
        cut.FindAll(".sgrid-tile")[1].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());

        await Switch(cut, ContentMode.Sfw);

        Eventually(cut, () => Docked.Session!.HiddenNote.Should().Be("questionable.png is hidden by SFW mode"));
        Docked.Session!.Items.Select(i => i.Title).Should().Equal("sensitive.png", "new.png", "clip.mp4");
        Docked.Session.Current!.Title.Should().Be("new.png", "what has its place now");
    }

    [Fact]
    public async Task WhenSfwModeHidesEverything_ItSaysSo_WithoutAGrid()
    {
        _marks.Rate(_fixture.Picture("a.png"), "explicit");
        var cut = RenderWithTiles(1);
        Eventually(cut, () => Badged(cut).Should().HaveCount(1));
        SelectTile(cut, 0, 1);
        cut.Find(".sgrid-tile").DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));

        await Switch(cut, ContentMode.Sfw);

        Eventually(cut, () => Note(cut, ".ga-empty").Should().Be("Nothing else to show in SFW mode."));
        Note(cut, ".hidden-note").Should().Be("1 hidden by SFW mode");
        cut.FindAll(".sgrid, .sbar, .ga-count, .ga-unchecked").Should().BeEmpty();
        Eventually(cut, () => (Session.Selection.Count, Session.Selection.Total).Should().Be((0, 0)));
        Eventually(viewer, () => viewer.Find(".viewer-empty").TextContent.Should().Be("Nothing to show in SFW mode"));

        await Switch(cut, ContentMode.Nsfw);
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(1));
    }

    [Fact]
    public async Task WhileTheLibraryOpens_SfwModeWaits_AndThenFollowsByItself()
    {
        FiveFiles();
        _database.Status = DatabaseStatus.Opening;
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();

        Eventually(cut, () => Note(cut, ".ga-opening").Should().Be("Opening your library"));
        cut.FindAll(".sgrid, .sbar, .ga-count, .hidden-note, .ga-unchecked, .ga-no-marks").Should().BeEmpty();
        cut.Markup.Should().NotContain("datasets-media");

        // On the opening's own thread.
        await Task.Run(() => _database.SetStatus(DatabaseStatus.Ready));

        Eventually(cut, () => Names(cut).Should().Equal("sensitive.png", "new.png", "clip.mp4"));
        Note(cut, ".hidden-note").Should().Be("2 hidden by SFW mode");
        cut.FindAll(".ga-opening").Should().BeEmpty();
    }

    [Fact]
    public async Task WhileTheLibraryOpens_NsfwModeShowsTheFiles_AndSaysWhatIsMissing()
    {
        FiveFiles();
        _database.Status = DatabaseStatus.Opening;
        var cut = RenderWithTiles(5);
        Note(cut, ".ga-no-marks").Should().Be("Studio's library is still opening: NSFW marks are not shown yet.");
        Badged(cut).Should().BeEmpty();
        cut.FindAll(".ga-unchecked").Should().BeEmpty("nobody knows how many");
        cut.FindAll(".sgrid-tile")[0].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());

        await Switch(cut, ContentMode.Sfw);
        Eventually(cut, () => cut.FindAll(".ga-opening").Should().HaveCount(1));
        Eventually(cut, () => Docked.Session!.Current.Should().BeNull());
        Docked.Session!.EmptyText.Should().BeNull("the viewer's own sentence for SFW mode is right");
        await Switch(cut, ContentMode.Nsfw);
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(5));

        await Task.Run(() => _database.SetStatus(DatabaseStatus.Ready));
        Eventually(cut, () => Badged(cut).Should().Equal("explicit.png", "questionable.png"));
        cut.FindAll(".ga-no-marks").Should().BeEmpty();
    }

    [Fact]
    public async Task WithoutTheLibrary_SfwModeShowsNoPicture_AndSaysWhy()
    {
        FiveFiles();
        (_database.Status, _database.Error) = (DatabaseStatus.Unavailable, "the file is locked");
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();

        Eventually(cut, () => Note(cut, ".ga-no-library").Should().Be(
            "Studio's library could not be opened, so SFW mode cannot tell which pictures are NSFW: the file is locked"));
        cut.FindAll(".sgrid, .sbar, .ga-count, .ga-waiting").Should().BeEmpty();
        cut.Markup.Should().NotContain("datasets-media");

        await Switch(cut, ContentMode.Nsfw);
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(5));
        Note(cut, ".ga-no-marks").Should().Be("Studio's library could not be opened, so NSFW marks are not shown: the file is locked");
    }

    // Review round 1: it said "not open" of a library that is open.
    [Fact]
    public async Task ALibraryThatCannotBeRead_IsNotSaidToBeClosed()
    {
        FiveFiles();
        _marks.ReadError = new IOException("The disk is asleep.");
        Session.RetryWait = (_, _) => Task.CompletedTask;
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Note(cut, ".ga-no-marks").Should().Be("Studio's library could not be read, so NSFW marks are not shown: The disk is asleep."));
        SelectTile(cut, 0, 1);
        cut.Find(".sbar .dest-btn").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".sbar .dest-btn").GetAttribute("title").Should().Be("Studio's library could not be read.");
        cut.FindAll(".sgrid-tile")[0].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!)).Find(".vc-verdict").TextContent.Should().Be("Studio's library could not be read.");

        await Switch(cut, ContentMode.Sfw);
        Eventually(cut, () => Note(cut, ".ga-no-library").Should().Be(
            "Studio's library could not be read, so SFW mode cannot tell which pictures are NSFW: The disk is asleep."));

        _marks.ReadError = null;
        cut.Find(".ga-refresh").Click();
        Eventually(cut, () => Names(cut).Should().Equal("sensitive.png", "new.png", "clip.mp4"));
    }

    [Fact]
    public void WithoutAReason_TheSentenceEnds()
    {
        _fixture.Picture("a.png");
        _database.Status = DatabaseStatus.Unavailable;

        var cut = RenderWithTiles(1);
        Note(cut, ".ga-no-marks").Should().Be("Studio's library could not be opened, so NSFW marks are not shown.");
        cut.Find(".sbar .dest-btn").GetAttribute("title").Should().Be("Studio's library could not be opened.");
    }

    [Fact]
    public async Task WhileTheLibraryIsNotOpen_TheViewerSaysSo_AndMarksNothing()
    {
        FiveFiles();
        _database.Status = DatabaseStatus.Opening;
        var cut = RenderWithTiles(5);
        cut.FindAll(".sgrid-tile")[0].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));
        viewer.Find(".vc-verdict").TextContent.Should().Be("Studio's library is still opening.");
        viewer.FindAll(".vc-mark button").Should().OnlyContain(b => b.HasAttribute("disabled"));

        await Task.Run(() => _database.SetStatus(DatabaseStatus.Ready));

        Eventually(viewer, () => viewer.Find(".vc-verdict").TextContent.Should().Be("NSFW · the tagger says explicit"));
        viewer.FindAll(".vc-mark button").Should().OnlyContain(b => !b.HasAttribute("disabled"));
    }

    [Fact]
    public async Task AnImportBatch_IsFollowed_WithoutALookAtTheFolders_AndDrawsOnlyWhatIsNew()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Badged(cut).Should().HaveCount(2));
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        await cut.InvokeAsync(() => { });
        var tiles = cut.FindComponents<GalleryTile>();
        var renders = tiles.Select(t => t.RenderCount).ToList();
        var (loads, reads) = (_settings.LoadCalls, _marks.Reads);

        // Nothing new.
        await Task.Run(_marks.RaiseChanged);
        await Wait.Until(() => _marks.Reads == reads + 1, "the read");
        await Task.Delay(50);
        await cut.InvokeAsync(() => { });
        tiles.Select(t => t.RenderCount).Should().Equal(renders);

        _marks.Rate(Path.Combine(_fixture.Root, "new.png"), "explicit");
        await Task.Run(_marks.RaiseChanged);

        Eventually(cut, () => Badged(cut).Should().Equal("explicit.png", "questionable.png", "new.png"));
        Note(cut, ".ga-unchecked").Should().Be("1 video is not checked for NSFW.");
        Eventually(cut, () => tiles.Select(t => t.RenderCount).Should().Equal(renders[0], renders[1], renders[2], renders[3] + 1, renders[4]));
        _settings.LoadCalls.Should().Be(loads, "no look at the folders");
    }

    [Fact]
    public async Task APictureThatWasSavedOver_IsNotCheckedAnyMore()
    {
        var path = _fixture.Picture("a.png");
        _marks.Rate(path, "explicit");
        var cut = RenderWithTiles(1);
        Eventually(cut, () => Badged(cut).Should().HaveCount(1));
        cut.FindAll(".ga-unchecked").Should().BeEmpty();

        _fixture.Picture("a.png", width: 30, height: 10);
        await Refreshed(cut);

        Eventually(cut, () => Badged(cut).Should().BeEmpty());
        Note(cut, ".ga-unchecked").Should().Be("1 picture is not checked for NSFW.");
    }

    [Fact]
    public void MarkAs_IsOffWhileNothingIsSelected()
    {
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);
        cut.Find(".sbar .dest-btn").TextContent.Should().Be("Mark as… ▾");
        cut.Find(".sbar .dest-btn").HasAttribute("disabled").Should().BeTrue();

        SelectTile(cut, 0, 1);

        cut.Find(".sbar .dest-btn").HasAttribute("disabled").Should().BeFalse();
    }

    // Nothing could be saved: the viewer's buttons are off then too.
    [Fact]
    public async Task MarkAs_IsOffWhileTheLibraryIsNotOpen_AndSaysWhy()
    {
        FiveFiles();
        _database.Status = DatabaseStatus.Opening;
        var cut = RenderWithTiles(5);
        SelectTile(cut, 0, 1);
        cut.Find(".sbar .dest-btn").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".sbar .dest-btn").GetAttribute("title").Should().Be("Studio's library is still opening.");

        await Task.Run(() => _database.SetStatus(DatabaseStatus.Ready));

        Eventually(cut, () => cut.Find(".sbar .dest-btn").HasAttribute("disabled").Should().BeFalse());
        cut.Find(".sbar .dest-btn").HasAttribute("title").Should().BeFalse();
    }

    [Fact]
    public async Task InSfwMode_WhatIsMarkedNsfw_Goes()
    {
        FiveFiles();
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderWithTiles(3);
        SelectTile(cut, 0, 1);
        SelectTile(cut, 2, 2, ctrl: true);

        MarkSelectionAs(cut, "NSFW");

        Eventually(cut, () => Names(cut).Should().Equal("new.png"));
        _marks.Saved.Should().ContainSingle();
        _marks.Saved[0].Paths.Select(Path.GetFileName).Should().Equal("sensitive.png", "clip.mp4");
        Note(cut, ".hidden-note").Should().Be("4 hidden by SFW mode");
        Eventually(cut, () => Note(cut, ".sbar-count").Should().Be("Nothing selected"));

        await Switch(cut, ContentMode.Nsfw);
        Eventually(cut, () => Badged(cut).Should().Equal("explicit.png", "questionable.png", "sensitive.png", "clip.mp4"));
    }

    [Fact]
    public void SafeAndAsTheTaggerSays_FromTheBar()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Badged(cut).Should().HaveCount(2));
        SelectTile(cut, 0, 1);

        MarkSelectionAs(cut, "Safe");
        Eventually(cut, () => Badged(cut).Should().Equal("questionable.png"));
        Note(cut, ".sbar-count").Should().Be("1 selected", "NSFW mode shows it all the same");

        MarkSelectionAs(cut, "As the tagger says");
        Eventually(cut, () => Badged(cut).Should().Equal("explicit.png", "questionable.png"));
        _marks.Saved.Select(s => s.IsNsfw).Should().Equal(false, null);
    }

    [Fact]
    public void AMarkThatCannotBeSaved_IsSaid_AndChangesNothing()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Badged(cut).Should().HaveCount(2));
        SelectTile(cut, 2, 1);
        _marks.SaveError = new IOException("The disk is full.");

        MarkSelectionAs(cut, "NSFW");

        Eventually(cut, () => Note(cut, ".ga-mark-problem").Should().Be("The mark could not be saved: The disk is full."));
        cut.Find(".ga-mark-problem").GetAttribute("role").Should().Be("alert");
        Badged(cut).Should().Equal("explicit.png", "questionable.png");

        _marks.SaveError = null;
        MarkSelectionAs(cut, "NSFW");
        Eventually(cut, () => cut.FindAll(".ga-mark-problem").Should().BeEmpty());
        Eventually(cut, () => Badged(cut).Should().HaveCount(3));
    }

    [Fact]
    public async Task TheViewer_SaysWhatCounts_ShowsTheTags_AndMarks()
    {
        FiveFiles();
        _marks.Tags[Path.Combine(_fixture.Root, "explicit.png")] = [new GalleryTag("outdoor", 0.9), new GalleryTag("dog", 0.4)];
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Badged(cut).Should().HaveCount(2));
        cut.FindAll(".sgrid-tile")[0].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));

        viewer.Find(".vc-verdict").TextContent.Should().Be("NSFW · the tagger says explicit");
        Eventually(viewer, () => viewer.FindAll(".vc-tags .chip").Select(c => c.TextContent).Should().Equal("outdoor", "dog"));

        viewer.FindAll(".vc-mark .seg button").Single(b => b.TextContent == "Safe").Click();
        Eventually(viewer, () => viewer.Find(".vc-verdict").TextContent.Should().Be("Safe · your mark"));
        Eventually(cut, () => Badged(cut).Should().Equal("questionable.png"));
        _marks.Saved.Should().ContainSingle().Which.IsNsfw.Should().BeFalse();

        await viewer.InvokeAsync(Docked.Session!.Next);
        Eventually(viewer, () => viewer.Find(".vc-verdict").TextContent.Should().Be("NSFW · the tagger says questionable"));
        Eventually(viewer, () => viewer.FindAll(".vc-no-tags").Should().HaveCount(1));
    }

    [Fact]
    public void InSfwMode_APictureMarkedNsfwInTheViewer_IsHiddenAtOnce()
    {
        FiveFiles();
        _mode.Mode = ContentMode.Sfw;

        // Review round 1: an import holds the write lock for seconds. Nothing below waits for the save.
        _marks.SaveGate = new TaskCompletionSource().Task;
        var cut = RenderWithTiles(3);
        cut.FindAll(".sgrid-tile")[0].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));

        viewer.FindAll(".vc-mark .seg button").Single(b => b.TextContent == "NSFW").Click();

        Eventually(cut, () => Names(cut).Should().Equal("new.png", "clip.mp4"));
        Eventually(viewer, () => viewer.Find(".viewer-title").TextContent.Should().Be("new.png"));
        viewer.Find(".viewer-note").TextContent.Should().Be("sensitive.png is hidden by SFW mode");
        Eventually(cut, () => Session.Selection.SelectedInOrder.Select(i => i.Title).Should().Equal("new.png"));

        // The second click of a double-click: it lands on the next picture, which nobody has looked at yet.
        _clock.Advance(TimeSpan.FromMilliseconds(100));
        viewer.FindAll(".vc-mark .seg button").Single(b => b.TextContent == "NSFW").Click();
        (Docked.Session!.Current!.Title, Names(cut).Count(), _marks.SavesStarted).Should().Be(("new.png", 2, 1));

        _clock.Advance(TimeSpan.FromMilliseconds(400));
        viewer.FindAll(".vc-mark .seg button").Single(b => b.TextContent == "NSFW").Click();
        Eventually(cut, () => Names(cut).Should().Equal("clip.mp4"));
    }

    // Review round 1: a read that knew nothing of the mark put the old line back, and the picture's size was waited for.
    [Fact]
    public async Task TheViewersLine_IsNewAtOnce_AndStays()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Badged(cut).Should().HaveCount(2));
        cut.FindAll(".sgrid-tile")[2].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));
        await Task.Delay(100); // whatever opening it still asks for
        var (read, save, reads) = (new TaskCompletionSource(), new TaskCompletionSource(), _marks.Reads);
        (_marks.ReadGate, _marks.SaveGate) = (read.Task, save.Task);
        _marks.RaiseChanged();
        await Wait.Until(() => _marks.Reads == reads + 1, "a read that knows nothing of the mark");
        var lines = new List<string>();
        viewer.OnMarkupUpdated += (_, _) => lines.Add(viewer.Find(".vc-verdict").TextContent);

        viewer.FindAll(".vc-mark .seg button").Single(b => b.TextContent == "NSFW").Click();

        viewer.Find(".vc-verdict").TextContent.Should().Be("NSFW · your mark");
        Eventually(cut, () => Badged(cut).Should().HaveCount(3));
        await Task.Run(save.SetResult);
        await Wait.Until(() => _marks.Saved.Count == 1, "the save");
        await Task.Run(read.SetResult);
        await Wait.Until(() => _marks.Reads == reads + 2, "the read the save asked for");
        await Task.Delay(50);
        lines.Should().OnlyContain(l => l == "NSFW · your mark").And.NotBeEmpty();
        Badged(cut).Should().HaveCount(3);
    }

    // As an undocked viewer asks: on its own thread, so nothing but the page's answer draws it again.
    [Fact]
    public async Task TheViewersLine_WaitsForNoFile()
    {
        FiveFiles();
        var read = Session.SizeOf;
        Session.SizeOf = media => media.Name == "new.png" ? new PictureSize(null, false) : read(media);
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Badged(cut).Should().HaveCount(2));
        cut.FindAll(".sgrid-tile")[2].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));
        await Task.Delay(100); // whatever opening it still asks for
        using var held = new ManualResetEventSlim();
        Session.SizeOf = _ =>
        {
            held.Wait(TimeSpan.FromSeconds(10));
            return new PictureSize(null, false);
        };

        await Task.Run(() => Docked.Session!.RequestMark(Docked.Session.Current!, true));

        viewer.WaitForAssertion(() => viewer.Find(".vc-verdict").TextContent.Should().Be("NSFW · your mark"), TimeSpan.FromSeconds(3));
        held.Set();
    }

    [Fact]
    public async Task AMarkAskedForInAViewerThatWasClosed_ChangesNothing()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Badged(cut).Should().HaveCount(2));
        cut.FindAll(".sgrid-tile")[2].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var (session, item) = (Docked.Session!, Session.View!.Items[2]);

        session.Close();
        session.RequestMark(item, true);
        await Task.Delay(50);

        _marks.SavesStarted.Should().Be(0);
        item.Verdict.IsNsfw.Should().BeFalse();
        Badged(cut).Should().HaveCount(2);
    }

    [Fact]
    public void AMarkOfTheViewer_ThatCannotBeSaved_IsSaidThere_AndTakenBack()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Badged(cut).Should().HaveCount(2));
        cut.FindAll(".sgrid-tile")[2].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));
        _marks.SaveError = new IOException("The disk is full.");

        viewer.FindAll(".vc-mark .seg button").Single(b => b.TextContent == "NSFW").Click();

        Eventually(viewer, () => viewer.Find(".viewer-note").TextContent.Should().Be("The mark could not be saved: The disk is full."));
        Eventually(viewer, () => viewer.Find(".vc-verdict").TextContent.Should().Be("Safe · the tagger says sensitive"));
        viewer.FindAll(".vc-take-back").Should().BeEmpty();
        Eventually(cut, () => Badged(cut).Should().Equal("explicit.png", "questionable.png"));
    }

    // ---------- the tiles ----------

    [Fact]
    public void TheTiles_AreNewestFirst_WithSmallPictures()
    {
        _fixture.Picture("old.png", minutes: 1);
        _fixture.Picture(@"sub\new.png", minutes: 3, width: 30, height: 10);
        _fixture.Video("clip.mp4", minutes: 2);

        var cut = RenderWithTiles(3);

        Names(cut).Should().Equal("new.png", "clip.mp4", "old.png");
        cut.FindAll(".ga-name").Select(n => n.TextContent).Should().Equal("new.png", "clip.mp4", "old.png");
        cut.FindAll(".sgrid-tile")[0].QuerySelector("img")!.GetAttribute("src").Should().StartWith("datasets-media/").And.EndWith("?size=thumb");
        cut.FindAll(".sgrid-tile")[0].GetAttribute("style").Should().Contain("width:540px", "Showcase keeps the picture's proportions, read before it is drawn");
        cut.FindAll(".sgrid-tile")[1].QuerySelector(".ds-video-mark")!.TextContent.Should().Be("▶ video");
    }

    [Fact]
    public void ALongGallery_DrawsOnlyWhatIsNearTheView()
    {
        for (var i = 0; i < 300; i++) _fixture.Video($"v{i:000}.mp4", minutes: i);

        var cut = RenderWithTiles(240);

        cut.FindAll(".sgrid-block").Should().HaveCount(3);
        cut.Find(".sbar-all").TextContent.Should().Be("Select all 300");
        cut.Find(".ga-count").TextContent.Should().Be("300 videos");
    }

    [Fact]
    public async Task ALookThatFindsNothingNew_KeepsTheTiles_AndTheSelection()
    {
        _fixture.Picture("a.png", minutes: 1);
        _fixture.Picture("b.png", minutes: 2);
        var cut = RenderWithTiles(2);
        SelectTile(cut, 1, 1);
        await Refreshed(cut);
        await cut.InvokeAsync(() => { });
        var tiles = cut.FindComponents<GalleryTile>().Select(t => t.Instance).ToList();
        var renders = cut.FindComponents<GalleryTile>().Select(t => t.RenderCount).ToList();

        await Refreshed(cut);
        await cut.InvokeAsync(() => { });

        cut.FindComponents<GalleryTile>().Select(t => t.Instance).Should().Equal(tiles);
        cut.FindComponents<GalleryTile>().Select(t => t.RenderCount).Should().Equal(renders, "no tile is drawn again");
        cut.Find(".sbar-count").TextContent.Should().Be("1 selected");
        cut.FindAll(".sgrid-tile")[1].ClassList.Should().Contain("sel");
    }

    [Fact]
    public void ANewFile_IsFirst_AndADeletedOneLeavesTheSelection()
    {
        var a = _fixture.Picture("a.png", minutes: 1);
        _fixture.Picture("b.png", minutes: 2);
        var cut = RenderWithTiles(2);
        SelectTile(cut, 0, 1);
        SelectTile(cut, 1, 2, ctrl: true);

        _fixture.Picture("c.png", minutes: 3);
        File.Delete(a);
        cut.Find(".ga-refresh").Click();

        Eventually(cut, () => Names(cut).Should().Equal("c.png", "b.png"));
        Eventually(cut, () => cut.Find(".sbar-count").TextContent.Should().Be("1 selected"));
    }

    [Fact]
    public async Task WhenTheLastFileGoes_TheSelectionAndTheViewerGoToo()
    {
        var path = _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);
        cut.Find(".sgrid-tile").DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());

        File.Delete(path);
        await Refreshed(cut);

        Eventually(cut, () => cut.Find(".ga-empty").TextContent.Should().StartWith("No pictures or videos"));
        Eventually(cut, () => (Session.Selection.Count, Session.Selection.Total, Docked.Session!.Current).Should().Be((0, 0, null)));
    }

    // ---------- looking again ----------

    [Fact]
    public void Refresh_IsOffWhileItLooks()
    {
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());

        _hold = new ManualResetEventSlim();
        _fixture.Picture("b.png", minutes: 1);
        cut.Find(".ga-refresh").Click();

        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeTrue());
        cut.FindAll(".sgrid-tile").Should().HaveCount(1, "what it knows stays");
        _hold.Set();
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(2));
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
    }

    // Review round 2: three times, for nothing new.
    [Fact]
    public async Task BackInTheWindow_WithNothingNew_TheGridIsDrawnTwiceAtMost_AndNoTile()
    {
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);
        await Refreshed(cut);
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        await cut.InvokeAsync(() => { });
        var (grid, tile) = (cut.FindComponent<SelectableGrid<GalleryItem>>(), cut.FindComponent<GalleryTile>());
        var (gridRenders, tileRenders, looks) = (grid.RenderCount, tile.RenderCount, _settings.LoadCalls);

        await cut.InvokeAsync(() => Services.GetRequiredService<WindowFocus>().RaiseReturned());
        await Wait.Until(() => _settings.LoadCalls == looks + 1 && !_list.IsReading, "the look");
        await Refreshed(cut);
        await cut.InvokeAsync(() => { });

        // Two looks: the focus's, and one more so that nothing of the first is still on its way.
        (grid.RenderCount - gridRenders).Should().BeInRange(1, 4);
        tile.RenderCount.Should().Be(tileRenders);
    }

    [Fact]
    public async Task BackInTheWindow_ItLooksAgain()
    {
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);

        _fixture.Picture("b.png", minutes: 1);
        await cut.InvokeAsync(() => Services.GetRequiredService<WindowFocus>().RaiseReturned());

        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(2));
    }

    [Fact]
    public async Task OpenedAgain_ItShowsWhatItKnew_AndLooksAgain()
    {
        _fixture.Picture("a.png");
        var first = RenderWithTiles(1);
        SelectTile(first, 0, 1);
        await DisposeComponentsAsync();
        _fixture.Picture("b.png", minutes: 1);
        _hold = new ManualResetEventSlim();

        var cut = RenderPage();

        cut.FindAll(".ga-waiting").Should().BeEmpty();
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(1));
        cut.Find(".sbar-count").TextContent.Should().Be("1 selected");
        _hold.Set();
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(2));
    }

    [Fact]
    public async Task APageThatWent_IsNotTouchedAnyMore()
    {
        _fixture.Picture("a.png");
        RenderWithTiles(1);
        await DisposeComponentsAsync();

        _mode.Listeners.Should().Be(0);
        _fixture.Picture("b.png");
        var after = () =>
        {
            Services.GetRequiredService<WindowFocus>().RaiseReturned();
            return _list.RefreshAsync();
        };
        await after.Should().NotThrowAsync();
    }

    [Fact]
    public async Task TheStaticPrerender_ReadsNothing()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        _fixture.Picture("a.png");

        var cut = RenderPage();
        await Task.Delay(50);

        cut.Find(".ga-waiting").TextContent.Should().Be("Reading your gallery");
        _settings.LoadCalls.Should().Be(0);
        _list.Current.Status.Should().Be(GalleryStatus.NotRead);
        cut.FindAll(".ga-refresh, .seg").Should().BeEmpty();
    }

    // ---------- the layout ----------

    [Fact]
    public async Task TheLayout_IsRemembered()
    {
        _fixture.Picture("a.png", width: 30, height: 10);
        var cut = RenderWithTiles(1);
        cut.Find(".sgrid").ClassList.Should().Contain("sgrid-showcase");
        LayoutButton(cut, "Showcase").ClassList.Should().Contain("on");
        SelectTile(cut, 0, 1);

        ChooseLayout(cut, "Grid");

        LayoutButton(cut, "Grid").ClassList.Should().Contain("on");
        cut.Find(".sbar-count").TextContent.Should().Be("1 selected");
        _settings.SavedLayouts.Should().Equal(GalleryLayout.Grid);

        await DisposeComponentsAsync();
        RenderWithTiles(1).Find(".sgrid").ClassList.Should().Contain("sgrid-grid");
    }

    [Fact]
    public void ALayoutThatCannotBeSaved_IsUsedAllTheSame()
    {
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);
        _settings.SaveError = new IOException("The disk is full.");

        ChooseLayout(cut, "Grid");

        Eventually(cut, () => cut.Find(".ga-layout-problem").TextContent.Should().Be("The layout could not be saved: The disk is full."));
    }

    // Review round 1: the sizes were first read in Showcase, so its tiles were drawn square and jumped.
    [Fact]
    public void TheSizes_AreReadInBothLayouts_SoASwitchHasNothingToRead()
    {
        _fixture.Picture("a.png", width: 30, height: 10);
        _settings.Settings = _settings.Settings with { GalleryLayout = GalleryLayout.Grid };
        var cut = RenderWithTiles(1);
        Session.View!.Items.Should().OnlyContain(i => i.SizeKnown);
        Session.SizeOf = _ => throw new InvalidOperationException("Nothing is left to read.");

        LayoutButton(cut, "Showcase").Click();
        Eventually(cut, () => cut.Find(".sgrid").ClassList.Should().Contain("sgrid-showcase"));

        cut.Find(".sgrid-tile").GetAttribute("style").Should().Contain("width:540px");
    }

    [Fact]
    public void TheGridKeepsItsPlace_PerLayout()
    {
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);

        ChooseLayout(cut, "Grid");
        SelectTile(cut, 0, 1);

        Eventually(cut, () => JSInterop.Invocations["dnShell.keepScroll"].Select(i => (i.Arguments[1], i.Arguments[2]))
            .Should().Equal(("gallery", "Showcase"), ("gallery", "Grid")));
    }

    // ---------- the viewer ----------

    [Fact]
    public async Task ADoubleClick_OpensTheViewer_WithTheFile_AndNothingToSendItTo()
    {
        _fixture.Picture("a.png", minutes: 1, width: 10, height: 20);
        _fixture.Picture("b.png", minutes: 2, width: 30, height: 10);
        _settings.Settings = _settings.Settings with { GalleryLayout = GalleryLayout.Grid };
        var cut = RenderWithTiles(2);

        cut.FindAll(".sgrid-tile")[0].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());

        var session = Docked.Session!;
        session.Current!.Title.Should().Be("b.png");
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, session));
        var style = viewer.Find(".viewer-pic").GetAttribute("style");
        style.Should().Contain("aspect-ratio:3;", "its proportions were read before the viewer opened").And.Contain("?size=full");
        viewer.FindAll(".dest-btn").Should().BeEmpty();
        viewer.FindAll(".viewer-delete, .fav-toggle").Should().BeEmpty();

        // The neighbour's proportions are there for the next step, and the grid follows.
        await viewer.InvokeAsync(session.Next);
        Eventually(cut, () => cut.FindAll(".sgrid-tile")[1].ClassList.Should().Contain("sel"));
        Eventually(viewer, () => viewer.Find(".viewer-pic").GetAttribute("style").Should().Contain("aspect-ratio:0.5;"));
    }

    [Fact]
    public async Task APictureThatWentWhileItWasOpen_IsSaidToBeGone()
    {
        _fixture.Picture("a.png", minutes: 1);
        var path = _fixture.Picture("b.png", minutes: 2);
        var cut = RenderWithTiles(2);
        cut.FindAll(".sgrid-tile")[0].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());

        File.Delete(path);
        await Refreshed(cut);

        Eventually(cut, () => Docked.Session!.Current!.Title.Should().Be("a.png"));
        Docked.Session!.HiddenNote.Should().Be("b.png is no longer in your gallery folders");
    }

    // Review round 2: nobody knows whether it is gone.
    [Fact]
    public async Task APictureWhoseFolderCannotBeRead_IsNotSaidToBeGone()
    {
        _fixture.Picture("a.png", minutes: 1);
        _fixture.Picture(@"away\b.png", minutes: 2);
        var cut = RenderWithTiles(2);
        cut.FindAll(".sgrid-tile")[0].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        using var denied = DeniedFolder.Create(Path.Combine(_fixture.Root, "away"));
        if (denied is null) return;

        await Refreshed(cut);

        Eventually(cut, () => Docked.Session!.Current!.Title.Should().Be("a.png"));
        Docked.Session!.HiddenNote.Should().Be("b.png is not shown any more: some gallery folders could not be read right now.");
    }

    // Review round 2 of #74: the file is gone, so SFW mode is not why the viewer is empty.
    [Theory]
    [InlineData(ContentMode.Sfw)]
    [InlineData(ContentMode.Nsfw)]
    public async Task AnEmptiedGallery_IsNotBlamedOnSfwMode(ContentMode mode)
    {
        _mode.Mode = mode;
        var path = _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);
        cut.Find(".sgrid-tile").DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));

        File.Delete(path);
        await Refreshed(cut);

        Eventually(viewer, () => viewer.Find(".viewer-empty").TextContent.Should().Be("There is nothing to show any more."));
    }

    // Review round 3: the files may well be there.
    [Fact]
    public async Task AGalleryThatCannotBeRead_IsNotSaidToBeGoneInTheViewer()
    {
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);
        cut.Find(".sgrid-tile").DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));

        _settings.Settings = GalleryFixture.SettingsWith(_fixture.PathOf("gone"));
        await Refreshed(cut);

        Eventually(viewer, () => viewer.Find(".viewer-empty").TextContent.Should().Be(
            "There is nothing to show right now: some gallery folders could not be read."));
    }

    // Review round 3: a step to a picture that stays locked is drawn once.
    [Fact]
    public async Task AStepToAPictureThatStaysLocked_IsDrawnOnce()
    {
        _fixture.Picture("a.png", minutes: 2);
        using var locked = new FileStream(_fixture.Picture("b.png", minutes: 1), FileMode.Open, FileAccess.Read, FileShare.None);
        var cut = RenderWithTiles(2);
        cut.FindAll(".sgrid-tile")[0].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var session = Docked.Session!;
        await Task.Delay(100);
        var draws = 0;
        session.Changed += () => Interlocked.Increment(ref draws);

        session.Next();
        await Task.Delay(200);
        var drawn = Volatile.Read(ref draws);

        // The page goes while the file is still locked, so a rule that broke fails this test and does not run on.
        await DisposeComponentsAsync();
        drawn.Should().Be(1);
    }

    // Review round 3: opening it again draws nothing, so it must not count as drawn with what is known by then.
    [Fact]
    public async Task ThePictureThatIsOpen_OpenedAgain_GetsItsProportions()
    {
        _fixture.Picture("a.png");
        var free = false;
        Session.SizeOf = _ => Volatile.Read(ref free) ? new PictureSize((30, 10), true) : new PictureSize(null, false);
        var cut = RenderWithTiles(1);
        cut.Find(".sgrid-tile").DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));
        await Task.Delay(100); // whatever opening it still asks for
        viewer.Find(".viewer-pic").GetAttribute("style").Should().Contain("aspect-ratio:1;");

        Volatile.Write(ref free, true);
        cut.Find(".sgrid-tile").DoubleClick();

        Eventually(viewer, () => viewer.Find(".viewer-pic").GetAttribute("style").Should().Contain("aspect-ratio:3;"));
    }

    // Review round 3: the end of a look waited for the size of the open picture, which had changed.
    [Fact]
    public async Task TheEndOfALook_IsDrawn_BeforeTheOpenPictureIsMeasured()
    {
        _fixture.Picture("a.png", minutes: 1);
        var cut = RenderWithTiles(1);
        cut.Find(".sgrid-tile").DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        using var measured = new ManualResetEventSlim();
        Session.SizeOf = _ =>
        {
            measured.Wait(TimeSpan.FromSeconds(10));
            return new PictureSize((3, 1), true);
        };

        _fixture.Picture("a.png", minutes: 1, width: 30, height: 10);
        _fixture.Picture("b.png", minutes: 2);
        await _list.RefreshAsync();

        cut.WaitForAssertion(() => cut.Find(".ga-count").TextContent.Should().Be("2 pictures"), TimeSpan.FromSeconds(5));
        measured.Set();
    }

    // A picture that cannot be measured is drawn as it is: asking for it forever would draw the viewer forever.
    [Fact]
    public async Task APictureThatStaysLocked_DoesNotKeepTheViewerBusy()
    {
        var path = _fixture.Picture("a.png", width: 30, height: 10);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var cut = RenderWithTiles(1);
            cut.Find(".sgrid-tile").DoubleClick();
            Eventually(cut, () => Docked.Session.Should().NotBeNull());
            var draws = 0;
            Docked.Session!.Changed += () => Interlocked.Increment(ref draws);

            Docked.Session.Refresh();
            await Task.Delay(200);

            draws.Should().Be(1);
        }

        // Free again: the next look at it has its proportions.
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));
        Docked.Session!.Refresh();
        Eventually(viewer, () => viewer.Find(".viewer-pic").GetAttribute("style").Should().Contain("aspect-ratio:3;"));
    }

    // Review round 1: the viewer jumped to another picture, and the selection lost it. The grid may have read the new size before
    // the viewer is looked at: it has to draw the new file all the same.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APictureThatIsChangedWhileItIsOpen_StaysOpenAndSelected(bool isMeasuredAlready)
    {
        if (isMeasuredAlready) Session.Changed += () => Session.View!.Items.ToList().ForEach(i => i.ReadSize(Session.SizeOf));
        _fixture.Picture("a.png", minutes: 1);
        _fixture.Picture("b.png", minutes: 2, width: 10, height: 20);
        _fixture.Picture("c.png", minutes: 3);
        var cut = RenderWithTiles(3);
        cut.FindAll(".sgrid-tile")[1].DoubleClick();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));
        var tile = cut.FindAll(".sgrid-tile")[1].QuerySelector("img")!.GetAttribute("src");
        var shown = viewer.Find(".viewer-pic").GetAttribute("style");
        Eventually(cut, () => cut.Find(".sbar-count").TextContent.Should().Be("1 selected"));

        _fixture.Picture("b.png", minutes: 2, width: 30, height: 10);
        await Refreshed(cut);

        Eventually(cut, () => cut.FindAll(".sgrid-tile")[1].QuerySelector("img")!.GetAttribute("src").Should().NotBe(tile));
        Eventually(cut, () => cut.FindAll(".sgrid-tile")[1].GetAttribute("style").Should().Contain("width:540px"));
        Eventually(viewer, () => viewer.Find(".viewer-pic").GetAttribute("style").Should().Contain("aspect-ratio:3;").And.NotBe(shown));
        Docked.Session!.Current!.Title.Should().Be("b.png");
        Docked.Session.HiddenNote.Should().BeNull();
        Session.Selection.SelectedInOrder.Select(i => i.Title).Should().Equal("b.png");
        cut.FindAll(".sgrid-tile")[1].ClassList.Should().Contain("sel");
    }
}
