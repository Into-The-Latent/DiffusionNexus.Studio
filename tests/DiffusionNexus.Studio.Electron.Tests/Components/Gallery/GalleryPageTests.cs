using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Downloads.Recipes;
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
public partial class GalleryPageTests : BunitContext
{
    private readonly GalleryFixture _fixture = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly FakeGalleryMarks _marks = new();
    private readonly FixtureBin _bin = new();
    private readonly FakeDesktopShell _shell = new();
    private readonly FakeClipboard _clipboard = new();
    private readonly FakeFileDrag _drag = new();
    private readonly FakePictureChecks _checks = new();

    // When set, the picture of a drag waits for it.
    private TaskCompletionSource<string?>? _dragPreview;

    private readonly FakeStudioDatabase _database = new();
    private readonly GalleryList _list;
    private readonly LateFailures _saves;

    // 22 December 2026, noon, wherever the tests run.
    private readonly ManualClock _clock = new(new DateTimeOffset(new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Local)));

    // When set, a look at the folders waits for it.
    private ManualResetEventSlim? _hold;

    // When set, the save of a star waits for it. A locked file is no such hold: the save gives up after a quarter of a second (#124).
    private ManualResetEventSlim? _starHold;

    public GalleryPageTests()
    {
        _settings.Settings = GalleryFixture.SettingsWith(_fixture.Root);
        _list = new GalleryList(_settings, new GalleryFolderChanges(), _bin, _marks, paths =>
        {
            _hold?.Wait(PatientWaits.Hold);
            return GalleryFiles.Read(paths);
        }, setFavorites: (folder, names, favorite) =>
        {
            _starHold?.Wait(PatientWaits.Hold);
            return GalleryFavorites.Set(folder, names, favorite);
        });

        JSInterop.Mode = JSRuntimeMode.Loose;
        _saves = new LateFailures(_list);
        Services.AddSingleton<IGalleryList>(_saves);
        Services.AddSingleton<IStudioSettingsStore>(_settings);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton<IGalleryMarks>(_marks);
        Services.AddSingleton<IStudioDatabase>(_database);
        Services.AddSingleton<IGalleryTagIndex, GalleryTagIndex>();
        Services.AddSingleton<Electron.Services.Gallery.Tagging.IStillLook>(new FakeStillLook());
        Services.AddSingleton(new DatasetMediaKeys());
        Services.AddSingleton(new DatasetPreviews(_fixture.Previews));
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddScoped<GallerySession>();
        Services.AddScoped<PageSearch>();
        Services.AddScoped<WindowFocus>();
        Services.AddScoped<DockedViewerHost>();
        Services.AddSingleton(new ViewerSessions(_clock));
        Services.AddSingleton<IViewerWindowHost>(new NullViewerWindowHost());
        Services.AddSingleton<IClipboard>(_clipboard);
        Services.AddSingleton<IFileDrag>(_drag);
        Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<DiffusionNexus.Studio.Electron.Components.Pages.Gallery.GalleryPage>>(
            _pageLog.For<DiffusionNexus.Studio.Electron.Components.Pages.Gallery.GalleryPage>());
        Services.AddSingleton(sp => new DragPicture(m => _dragPreview?.Task ?? sp.GetRequiredService<DatasetPreviews>().GetAsync(m), _clock));
        Services.AddSingleton<IDesktopShell>(_shell);
        Services.AddSingleton<Electron.Services.Gallery.Tagging.IPictureChecks>(_checks);

        // For the search box of the window's header, in the one test that draws it.
        Services.AddSingleton(new SearchIndex([]));
        Services.AddScoped<Electron.Services.Downloads.DownloadPrompt>();
        // For "Add to dataset…" (#80): nobody asks for them before.
        Services.AddSingleton<IRecycleBin>(_bin);
        Services.AddSingleton<DatasetReader>();
        Services.AddSingleton<DatasetEditor>();
        Services.AddSingleton(sp => new DatasetImport(sp.GetRequiredService<DatasetEditor>(), _fixture.PathOf("import")));
        Services.AddSingleton<IDatasetList, DatasetList>();
        // For "Send To…" (#113).
        Services.AddScoped<Electron.Services.Comparing.ComparerSession>();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    protected override void Dispose(bool disposing)
    {
        _hold?.Set();
        _starHold?.Set();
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
        cut.WaitForAssertion(assertion, PatientWaits.Guard);

    /// <summary>
    /// Clicks and waits for what the click does: the page may still be drawing the end of a look, and the click then runs after it.
    /// </summary>
    private static void SelectTile(IRenderedComponent<IComponent> cut, int tile, int selected, bool ctrl = false)
    {
        Do(cut, () => cut.FindAll(".sgrid-tile")[tile].Click(new MouseEventArgs { CtrlKey = ctrl }));
        Eventually(cut, () => cut.Find(".sbar-count").TextContent.Should().Be($"{selected} selected"));
    }

    private static void ChooseLayout(IRenderedComponent<IComponent> cut, string label)
    {
        Do(cut, () => LayoutButton(cut, label).Click());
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
        Press(cut, ".ga-settings");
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
            Press(cut, ".ga-settings");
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
        cut.Find(".ga-missing").TextContent.Should().Be(MissingText(1));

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

    // #89. The numbers are those of NSFW mode, also when only some of them are blurred.
    [Theory]
    [InlineData(1400, 2, 1402, "1,400 pictures and 2 videos are not checked for NSFW, so SFW mode blurs them.", "Show them")]
    [InlineData(1400, 2, 1401, "1,400 pictures and 2 videos are not checked for NSFW. SFW mode blurs 1,401 of them.", "Show them")]
    [InlineData(1, 1, 1, "1 picture and 1 video are not checked for NSFW. SFW mode blurs 1 of them.", "Show them")]
    [InlineData(1400, 2, 0, "1,400 pictures and 2 videos are not checked for NSFW. You chose to see them.", "Blur them again")]
    [InlineData(1, 0, 1, "1 picture is not checked for NSFW, so SFW mode blurs it.", "Show it")]
    [InlineData(0, 1, 0, "1 video is not checked for NSFW. You chose to see it.", "Blur it again")]
    [InlineData(0, 0, 0, null, null)]
    public void WhatIsNotChecked_SaysInSfwModeHowManyAreBlurred(int pictures, int videos, int blurred, string? text, string? button)
    {
        GalleryPage.NotCheckedText(pictures, videos, blurred).Should().Be(text);
        if (button is not null) GalleryPage.BlurButtonText(pictures + videos, blurred > 0).Should().Be(button);
    }

    /// <summary>The whole note: its sentence and its button.</summary>
    private static string MissingText(int folders) => $"{folders} of your gallery folders could not be read right now. Gallery folders…";

    // #107: with 13 folders the paths took five lines, and pushed the pictures down. The Console has them.
    [Theory]
    [InlineData(ContentMode.Nsfw)]
    [InlineData(ContentMode.Sfw)]
    public void MissingFolders_AreCountedAboveTheOthersPictures_NeverNamed(ContentMode mode)
    {
        _mode.Mode = mode;
        _fixture.Picture("a.png");
        var (one, two) = (_fixture.PathOf("one"), _fixture.PathOf("two"));
        _settings.Settings = GalleryFixture.SettingsWith(one, _fixture.Root);
        var cut = RenderWithTiles(1);
        cut.Find(".ga-missing").TextContent.Should().Be(MissingText(1));
        cut.Markup.Should().NotContain(one);

        _settings.Settings = GalleryFixture.SettingsWith(one, _fixture.Root, two);
        Press(cut, ".ga-refresh");

        Eventually(cut, () => cut.Find(".ga-missing").TextContent.Should().Be(MissingText(2)));
        cut.Markup.Should().NotContainAny(one, two);

        var many = Enumerable.Range(1, 13).Select(i => _fixture.PathOf($"gone {i}")).ToList();
        _settings.Settings = GalleryFixture.SettingsWith([_fixture.Root, .. many]);
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        Press(cut, ".ga-refresh");

        Eventually(cut, () => cut.Find(".ga-missing").TextContent.Should().Be(MissingText(13)));
        cut.Markup.Should().NotContainAny(many);
    }

    [Fact]
    public void TheNotesButton_OpensTheGalleryFoldersInSettings()
    {
        _fixture.Picture("a.png");
        _settings.Settings = GalleryFixture.SettingsWith(_fixture.PathOf("gone"), _fixture.Root);
        var cut = RenderWithTiles(1);
        var button = cut.Find(".ga-missing .ga-folders");
        (button.LocalName, button.GetAttribute("type")).Should().Be(("button", "button"));

        Press(cut, ".ga-folders");

        Eventually(cut, () => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/settings#gf-heading"));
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
        Eventually(cut, () => cut.Find(".ga-missing").TextContent.Should().Be(MissingText(1)));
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
        Press(cut, ".ga-refresh");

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
        Press(cut, ".sbar .dest-btn");
        Eventually(cut, () => cut.FindAll(".dest-item").Should().HaveCount(3));
        Do(cut, () => cut.FindAll(".dest-item").Single(b => b.TextContent == label).Click());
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
        UncheckedLine(cut).Should().Be(("1 picture and 1 video are not checked for NSFW, so SFW mode blurs them.", "ga-unblur-all", "Show them"));
        cut.Markup.Should().NotContain("explicit").And.NotContain("questionable");
        Press(cut, ".sbar-all");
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
        UncheckedLine(cut).Should().Be(("1 picture and 1 video are not checked for NSFW.", null, null), "in both modes");
    }

    // ---------- blurred in SFW mode, because nobody has checked it (#89) ----------

    /// <summary>The line that counts the unchecked files, and the button in it.</summary>
    private static (string? Text, string? Button, string? Label) UncheckedLine(IRenderedComponent<IComponent> cut)
    {
        if (cut.FindAll(".ga-unchecked").SingleOrDefault() is not { } line) return (null, null, null);

        var button = line.QuerySelectorAll("button").SingleOrDefault();
        button?.GetAttribute("type").Should().Be("button");
        return (line.FirstChild!.TextContent.Trim(), button?.ClassName, button?.TextContent);
    }

    /// <summary>The tiles drawn blurred, each with the words and the button that say so; no other tile has any of the three.</summary>
    private static IEnumerable<string?> BlurredTiles(IRenderedComponent<IComponent> cut)
    {
        var tiles = cut.FindAll(".sgrid-tile").ToList();
        foreach (var tile in tiles)
        {
            var isBlurred = tile.QuerySelector(".ga-tile")!.ClassList.Contains("ga-blur");
            (tile.QuerySelectorAll(".ga-show").Length, tile.QuerySelectorAll(".ga-not-checked").Length).Should().Be(isBlurred ? (1, 1) : (0, 0));
        }

        return tiles.Where(t => t.QuerySelector(".ga-blur") is not null).Select(t => t.GetAttribute("aria-label"));
    }

    private static void ClickShow(IRenderedComponent<IComponent> cut, string title) => cut.InvokeAsync(() =>
        cut.FindAll(".sgrid-tile").Single(t => t.GetAttribute("aria-label") == title).QuerySelector(".ga-show")!.Click()).GetAwaiter().GetResult();

    private IRenderedComponent<IComponent> RenderFiveInSfwMode()
    {
        FiveFiles();
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderWithTiles(3);
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());

        // Nobody clicks a tile in the moment it comes.
        _clock.Advance(TimeSpan.FromSeconds(1));
        return cut;
    }

    [Fact]
    public void InSfwMode_ATileNobodyHasChecked_IsBlurred_SaysSo_AndHasAButton()
    {
        var cut = RenderFiveInSfwMode();

        BlurredTiles(cut).Should().Equal("new.png", "clip.mp4");
        var tile = cut.FindAll(".sgrid-tile").Single(t => t.GetAttribute("aria-label") == "new.png");
        tile.QuerySelector(".ga-not-checked")!.TextContent.Should().Be("Not checked");
        var button = tile.QuerySelector(".ga-show")!;
        (button.TagName, button.GetAttribute("type"), button.TextContent, button.GetAttribute("aria-label"), button.GetAttribute("title"))
            .Should().Be(("BUTTON", "button", "Show", "Show new.png", "Blurred in SFW mode: nobody has checked this picture for NSFW yet."));
        button.Closest(".tile-tool").Should().NotBeNull("a double-click on it opens nothing either");
        tile.QuerySelector(".ga-name")!.TextContent.Should().Be("new.png");
        tile.QuerySelector(".ga-star").Should().NotBeNull();
        tile.QuerySelector("img")!.GetAttribute("draggable").Should().Be("false", "a drag picture is the sharp one");
        cut.FindAll(".ga-show")[1].GetAttribute("title").Should().Be("Blurred in SFW mode: nobody has checked this video for NSFW yet.");
        cut.FindAll("video[autoplay], video[controls]").Should().BeEmpty();
    }

    // The markup of a checked picture's tile, as it was before #89.
    [Fact]
    public void ATileThatIsNotBlurred_IsAsItWas()
    {
        var cut = RenderFiveInSfwMode();

        var tile = cut.Find(".ga-tile");
        (tile.ClassName, tile.GetAttribute("title")).Should().Be(("ga-tile", "sensitive.png"));
        tile.Children.Select(c => c.ClassName!.Trim()).Should().Equal("ds-thumb", "ga-name", "tile-tool");
        tile.QuerySelector(".tile-tool")!.Children.Select(c => c.ClassName).Should().Equal("ga-star");
    }

    // Review round 1 of #89: the button switched the whole gallery, and its sentence counts the shown files.
    [Theory]
    [InlineData("search", 1)]
    [InlineData("favorites", 1)]
    [InlineData("videos", 1)]
    [InlineData("days", 2)]
    public async Task TheButtonBesideTheNumber_IsAboutTheShownFiles_AndNoOthers(string narrowedBy, int unchecked_)
    {
        _marks.Rate(_fixture.Created(_fixture.Picture("safe.png"), "2026-12-22 08:00"), "general");
        _fixture.Created(_fixture.Picture("today1.png"), "2026-12-22 10:00");
        _fixture.Created(_fixture.Picture("today2.png"), "2026-12-22 09:00");
        _fixture.Created(_fixture.Picture("old.png"), "2026-12-01 09:00");
        _fixture.Created(_fixture.Video("clip.mp4"), "2026-12-02 09:00");
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderWithTiles(5);
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("old.png")], true));
        var all = Session.Choices;

        await cut.InvokeAsync(() => narrowedBy switch
        {
            "search" => Session.SearchAsync("today2"),
            "favorites" => Session.ChooseAsync(all with { FavoritesOnly = true }),
            "videos" => Session.ChooseAsync(all with { Kinds = GalleryKinds.Videos }),
            _ => Session.ChooseAsync(all with { Date = GalleryDateRange.Last10Days })
        });
        Eventually(cut, () => BlurredTiles(cut).Should().HaveCount(unchecked_));
        var shown = BlurredTiles(cut).ToList();
        _clock.Advance(TimeSpan.FromSeconds(1));
        Press(cut, ".ga-unblur-all");
        Eventually(cut, () => BlurredTiles(cut).Should().BeEmpty());
        UncheckedLine(cut).Label.Should().Be(unchecked_ == 1 ? "Blur it again" : "Blur them again");

        async Task ShowEverything()
        {
            await cut.InvokeAsync(() => Task.WhenAll(Session.SearchAsync(""), Session.ChooseAsync(all)));
            Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(5));
        }

        await ShowEverything();
        BlurredTiles(cut).Should().BeEquivalentTo(((string?[])["today1.png", "today2.png", "old.png", "clip.mp4"]).Except(shown));
        UncheckedLine(cut).Text.Should().Be($"3 pictures and 1 video are not checked for NSFW. SFW mode blurs {4 - unchecked_} of them.");

        // The rest too, and then the narrowed ones alone are blurred again.
        _clock.Advance(TimeSpan.FromSeconds(1));
        Press(cut, ".ga-unblur-all");
        Eventually(cut, () => BlurredTiles(cut).Should().BeEmpty());
        await cut.InvokeAsync(() => Session.SearchAsync("today1"));
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(1));
        _clock.Advance(TimeSpan.FromSeconds(1));
        Press(cut, ".ga-blur-again");
        Eventually(cut, () => BlurredTiles(cut).Should().Equal("today1.png"));
        await ShowEverything();
        BlurredTiles(cut).Should().Equal("today1.png");
        UncheckedLine(cut).Text.Should().Be("3 pictures and 1 video are not checked for NSFW. SFW mode blurs 1 of them.");
    }

    // The list has moved on, and the page has not drawn it yet: the button is about the files its line counted.
    [Fact]
    public async Task AFileThatComesBetweenTheLineAndTheClick_StaysBlurred()
    {
        var cut = RenderFiveInSfwMode();

        await cut.InvokeAsync(() =>
        {
            _fixture.Picture("newest.png", minutes: 9);
            Task.Run(() => _list.RefreshAsync()).GetAwaiter().GetResult();
            Session.View!.Shown.Should().HaveCount(4);
            cut.FindAll(".sgrid-tile").Should().HaveCount(3, "the page waits for this thread");
            Press(cut, ".ga-unblur-all");
        });

        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(4));
        BlurredTiles(cut).Should().Equal("newest.png");
    }

    [Fact]
    public async Task AFileThatComesAfterShowThem_IsBlurred()
    {
        var cut = RenderFiveInSfwMode();
        Press(cut, ".ga-unblur-all");
        Eventually(cut, () => BlurredTiles(cut).Should().BeEmpty());

        _fixture.Picture("newest.png", minutes: 9);
        await Refreshed(cut);

        Eventually(cut, () => BlurredTiles(cut).Should().Equal("newest.png"));
        UncheckedLine(cut).Should().Be(("2 pictures and 1 video are not checked for NSFW. SFW mode blurs 1 of them.", "ga-unblur-all", "Show them"));
    }

    // A star changes nothing about the line: a mutation that lost the number said "You chose to see them".
    [Fact]
    public void AStar_LeavesTheLineAsItIs()
    {
        var cut = RenderFiveInSfwMode();
        var line = UncheckedLine(cut);

        ClickStar(cut, "new.png");

        Eventually(cut, () => Starred(cut).Should().Equal("new.png"));
        UncheckedLine(cut).Should().Be(line);
        BlurredTiles(cut).Should().Equal("new.png", "clip.mp4");
    }

    // The classes blur nothing by themselves. The tiles' blur follows the drawn tile, the viewer's its stage: a fixed one leaves a big
    // picture readable.
    [Fact]
    public void TheBlur_IsInTheStyleSheet_AndNothingTakesItAway()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DiffusionNexus.Studio.slnx"))) root = Path.GetDirectoryName(root)!;
        var css = Regex.Replace(File.ReadAllText(Path.Combine(root, "src", "DiffusionNexus.Studio.Electron", "wwwroot", "app.css")), @"/\*.*?\*/", "", RegexOptions.Singleline);
        var rules = Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}")
            .SelectMany(m => m.Groups[1].Value.Split(',').Select(s => (Selector: Regex.Replace(s.Trim(), @"\s+", " "), Body: m.Groups[2].Value))).ToList();
        string Rule(string selector) => string.Concat(rules.Where(r => r.Selector == selector).Select(r => r.Body));

        foreach (var picture in new[] { ".ga-blur .ds-thumb img", ".ga-blur .ds-thumb video" })
        {
            Rule(picture).Should().Contain("filter: blur(16cqh)").And.Contain("transform: scale(1.25)").And.Contain("-webkit-user-drag: none");
        }

        Rule(".ga-blur").Should().Contain("container-type: size", "cqh is of the tile");
        Rule(".ga-cover").Should().Contain("inset: 0").And.Contain("pointer-events: none", "a click on the words is one on the tile");
        Rule(".ga-not-checked").Should().NotContain("pointer-events");
        Rule(".ga-show").Should().Contain("pointer-events: auto");
        Rule(".ds-thumb").Should().Contain("overflow: hidden", "it clips the enlarged picture");
        Rule(".viewer-pic.viewer-blur").Should().Contain("filter: blur(max(48px, 13cqmin))");
        Rule(".viewer-stage:has(> .viewer-blur)").Should().Contain("overflow: hidden");
        rules.Select(r => r.Selector).Where(s => s.Contains("-blur", StringComparison.Ordinal) && Regex.IsMatch(s, ":(hover|focus|active)"))
            .Should().OnlyContain(s => s.StartsWith(".ga-blur-again", StringComparison.Ordinal), "that is the button beside the number");
    }

    [Fact]
    public async Task NsfwMode_BlursNothing_AndBackItIsBlurredAgain()
    {
        var cut = RenderFiveInSfwMode();

        await Switch(cut, ContentMode.Nsfw);
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(5));
        BlurredTiles(cut).Should().BeEmpty();
        UncheckedLine(cut).Should().Be(("1 picture and 1 video are not checked for NSFW.", null, null));

        await Switch(cut, ContentMode.Sfw);
        Eventually(cut, () => BlurredTiles(cut).Should().Equal("new.png", "clip.mp4"));
    }

    [Fact]
    public async Task Show_UnblursThatTile_AndNeitherSelectsNorOpensIt_NorDrawsAnother()
    {
        var cut = RenderFiveInSfwMode();
        SelectTile(cut, 0, 1);
        var others = cut.FindComponents<GalleryTile>().Where(t => t.Instance.Item.Title != "new.png").ToList();
        var renders = others.Select(t => t.RenderCount).ToList();
        var arrangements = Session.Arrangements;

        ClickShow(cut, "new.png");

        Eventually(cut, () => BlurredTiles(cut).Should().Equal("clip.mp4"));
        others.Select(t => t.RenderCount).Should().Equal(renders);
        Session.Arrangements.Should().Be(arrangements);
        Session.Selection.SelectedInOrder.Select(i => i.Title).Should().Equal("sensitive.png");
        Docked.Session.Should().BeNull();
        UncheckedLine(cut).Should().Be(("1 picture and 1 video are not checked for NSFW. SFW mode blurs 1 of them.", "ga-unblur-all", "Show them"));

        // The button had the keyboard focus, and is gone.
        await Wait.Until(() => JSInterop.Invocations["dnShell.focusIfNone"].Count > 0, "the focus");

        ClickShow(cut, "clip.mp4");
        Eventually(cut, () => BlurredTiles(cut).Should().BeEmpty());
        UncheckedLine(cut).Should().Be(("1 picture and 1 video are not checked for NSFW. You chose to see them.", "ga-blur-again", "Blur them again"));
    }

    [Fact]
    public async Task TheButtonBesideTheNumber_ShowsThemAll_AndBlursThemAgain()
    {
        var cut = RenderFiveInSfwMode();

        Press(cut, ".ga-unblur-all");
        Eventually(cut, () => BlurredTiles(cut).Should().BeEmpty());
        UncheckedLine(cut).Should().Be(("1 picture and 1 video are not checked for NSFW. You chose to see them.", "ga-blur-again", "Blur them again"));

        // The other button stands where this one was: the second click of a double-click.
        _clock.Advance(TimeSpan.FromMilliseconds(390));
        Press(cut, ".ga-blur-again");
        await Task.Delay(50);
        BlurredTiles(cut).Should().BeEmpty();

        _clock.Advance(TimeSpan.FromMilliseconds(20));
        Press(cut, ".ga-blur-again");
        Eventually(cut, () => BlurredTiles(cut).Should().Equal("new.png", "clip.mp4"));
        UncheckedLine(cut).Button.Should().Be("ga-unblur-all");
        cut.FindAll(".sgrid-tile").Should().HaveCount(3);
        Note(cut, ".ga-count").Should().Be("2 pictures · 1 video", "a blurred picture is a shown one");
    }

    // Review round 1 of #89: the button is gone by the second click of a double-click, which selected the tile and opened it.
    [Fact]
    public async Task ADoubleClickOnShow_NeitherSelectsNorOpensTheTile()
    {
        var cut = RenderFiveInSfwMode();
        var tile = () => cut.FindAll(".sgrid-tile").Single(t => t.GetAttribute("aria-label") == "new.png");
        ClickShow(cut, "new.png");
        Eventually(cut, () => BlurredTiles(cut).Should().Equal("clip.mp4"));

        _clock.Advance(TimeSpan.FromMilliseconds(390));
        await cut.InvokeAsync(() => tile().Click());
        await cut.InvokeAsync(() => tile().DoubleClick());
        await Task.Delay(50);
        (Session.Selection.Count, Docked.Session).Should().Be((0, null));

        // Another tile may be clicked at once, and this one a moment later.
        SelectTile(cut, 0, 1);
        Session.Selection.SelectedInOrder.Select(i => i.Title).Should().Equal("sensitive.png");
        _clock.Advance(TimeSpan.FromMilliseconds(20));
        await cut.InvokeAsync(() => tile().DoubleClick());
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        Docked.Session!.Current!.Title.Should().Be("new.png");
    }

    // As the star's (review round 1 of #77): a new picture moved the tiles while the mouse was on its way.
    [Fact]
    public async Task Show_RightAfterAnotherTileSlidIn_IsNotTaken()
    {
        var cut = RenderFiveInSfwMode();
        _fixture.Picture("newest.png", minutes: 9);
        await Refreshed(cut);
        Eventually(cut, () => BlurredTiles(cut).Should().Equal("newest.png", "new.png", "clip.mp4"));

        _clock.Advance(TimeSpan.FromMilliseconds(390));
        ClickShow(cut, "newest.png");
        await Task.Delay(50);
        BlurredTiles(cut).Should().HaveCount(3);

        _clock.Advance(TimeSpan.FromMilliseconds(20));
        ClickShow(cut, "newest.png");
        Eventually(cut, () => BlurredTiles(cut).Should().Equal("new.png", "clip.mp4"));
    }

    [Fact]
    public void ALongGalleryNobodyHasChecked_DrawsOnlyWhatIsNearTheView_AndUnblursAll()
    {
        for (var i = 0; i < 300; i++) _fixture.Picture($"p{i:000}.png", minutes: i);
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().NotBeEmpty());
        var drawn = cut.FindAll(".sgrid-tile").Count;
        drawn.Should().BeLessThan(300);
        BlurredTiles(cut).Should().HaveCount(drawn);
        UncheckedLine(cut).Text.Should().Be("300 pictures are not checked for NSFW, so SFW mode blurs them.");

        Press(cut, ".ga-unblur-all");

        Eventually(cut, () => BlurredTiles(cut).Should().BeEmpty());
        cut.FindAll(".sgrid-tile").Should().HaveCount(drawn);
        Session.View!.Blurred.Should().Be(0);
    }

    [Fact]
    public void SafeFromTheBar_EndsTheBlur_AndNsfwHidesThePicture()
    {
        var cut = RenderFiveInSfwMode();
        SelectTile(cut, 1, 1);

        MarkSelectionAs(cut, "Safe");
        Eventually(cut, () => BlurredTiles(cut).Should().Equal("clip.mp4"));
        Eventually(cut, () => UncheckedLine(cut).Text.Should().Be("1 video is not checked for NSFW, so SFW mode blurs it."));

        SelectTile(cut, 2, 1);
        MarkSelectionAs(cut, "NSFW");
        Eventually(cut, () => Names(cut).Should().Equal("sensitive.png", "new.png"));
        UncheckedLine(cut).Text.Should().BeNull();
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
        Do(cut, () => cut.FindAll(".sgrid-tile")[1].DoubleClick());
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
        Do(cut, () => cut.Find(".sgrid-tile").DoubleClick());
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
        Do(cut, () => cut.FindAll(".sgrid-tile")[0].DoubleClick());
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
        Do(cut, () => cut.FindAll(".sgrid-tile")[0].DoubleClick());
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!)).Find(".vc-verdict").TextContent.Should().Be("Studio's library could not be read.");

        await Switch(cut, ContentMode.Sfw);
        Eventually(cut, () => Note(cut, ".ga-no-library").Should().Be(
            "Studio's library could not be read, so SFW mode cannot tell which pictures are NSFW: The disk is asleep."));

        _marks.ReadError = null;
        Press(cut, ".ga-refresh");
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
        Do(cut, () => cut.FindAll(".sgrid-tile")[0].DoubleClick());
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
        await Wait.Until(() => _marks.Saved.Count == 1, "the save: the tiles do not wait for it");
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
        Do(cut, () => cut.FindAll(".sgrid-tile")[0].DoubleClick());
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));

        viewer.Find(".vc-verdict").TextContent.Should().Be("NSFW · the tagger says explicit");
        Eventually(viewer, () => viewer.FindAll(".vc-tags .chip").Select(c => c.TextContent).Should().Equal("outdoor", "dog"));

        Do(viewer, () => viewer.FindAll(".vc-mark .seg button").Single(b => b.TextContent == "Safe").Click());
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
        Do(cut, () => cut.FindAll(".sgrid-tile")[0].DoubleClick());
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));

        Do(viewer, () => viewer.FindAll(".vc-mark .seg button").Single(b => b.TextContent == "NSFW").Click());

        Eventually(cut, () => Names(cut).Should().Equal("new.png", "clip.mp4"));
        Eventually(viewer, () => viewer.Find(".viewer-title").TextContent.Should().Be("new.png"));
        viewer.Find(".viewer-note").TextContent.Should().Be("sensitive.png is hidden by SFW mode");
        Eventually(cut, () => Session.Selection.SelectedInOrder.Select(i => i.Title).Should().Equal("new.png"));

        // The second click of a double-click: it lands on the next picture, which nobody has looked at yet.
        _clock.Advance(TimeSpan.FromMilliseconds(100));
        Do(viewer, () => viewer.FindAll(".vc-mark .seg button").Single(b => b.TextContent == "NSFW").Click());
        (Docked.Session!.Current!.Title, Names(cut).Count(), _marks.SavesStarted).Should().Be(("new.png", 2, 1));

        _clock.Advance(TimeSpan.FromMilliseconds(400));
        Do(viewer, () => viewer.FindAll(".vc-mark .seg button").Single(b => b.TextContent == "NSFW").Click());
        Eventually(cut, () => Names(cut).Should().Equal("clip.mp4"));
    }

    // Review round 1: a read that knew nothing of the mark put the old line back, and the picture's size was waited for.
    [Fact]
    public async Task TheViewersLine_IsNewAtOnce_AndStays()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Badged(cut).Should().HaveCount(2));
        Do(cut, () => cut.FindAll(".sgrid-tile")[2].DoubleClick());
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));
        await Task.Delay(100); // whatever opening it still asks for
        var (read, save, reads) = (new TaskCompletionSource(), new TaskCompletionSource(), _marks.Reads);
        (_marks.ReadGate, _marks.SaveGate) = (read.Task, save.Task);
        _marks.RaiseChanged();
        await Wait.Until(() => _marks.Reads == reads + 1, "a read that knows nothing of the mark");
        var lines = new List<string>();
        viewer.OnMarkupUpdated += (_, _) => lines.Add(viewer.Find(".vc-verdict").TextContent);

        Do(viewer, () => viewer.FindAll(".vc-mark .seg button").Single(b => b.TextContent == "NSFW").Click());

        viewer.Find(".vc-verdict").TextContent.Should().Be("NSFW · your mark");
        Eventually(cut, () => Badged(cut).Should().HaveCount(3));
        await Task.Run(save.SetResult);
        await Wait.Until(() => _marks.Saved.Count == 1, "the save");
        await Task.Run(read.SetResult);
        // One more when the read begins between the save and the session's hearing of its end (seen in a full test run).
        await Wait.Until(() => _marks.Reads >= reads + 2, "the read the save asked for");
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
        Do(cut, () => cut.FindAll(".sgrid-tile")[2].DoubleClick());
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));
        await Task.Delay(100); // whatever opening it still asks for
        using var held = new ManualResetEventSlim();
        Session.SizeOf = _ =>
        {
            held.Wait(PatientWaits.Hold);
            return new PictureSize(null, false);
        };

        try
        {
            await Task.Run(() => Docked.Session!.RequestMark(Docked.Session.Current!, true));

            Eventually(viewer, () => viewer.Find(".vc-verdict").TextContent.Should().Be("NSFW · your mark"));
        }
        finally
        {
            held.Set();
        }
    }

    [Fact]
    public async Task AMarkAskedForInAViewerThatWasClosed_ChangesNothing()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Badged(cut).Should().HaveCount(2));
        Do(cut, () => cut.FindAll(".sgrid-tile")[2].DoubleClick());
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
        Do(cut, () => cut.FindAll(".sgrid-tile")[2].DoubleClick());
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));
        _marks.SaveError = new IOException("The disk is full.");

        Do(viewer, () => viewer.FindAll(".vc-mark .seg button").Single(b => b.TextContent == "NSFW").Click());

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
        Press(cut, ".ga-refresh");

        Eventually(cut, () => Names(cut).Should().Equal("c.png", "b.png"));
        Eventually(cut, () => cut.Find(".sbar-count").TextContent.Should().Be("1 selected"));
    }

    [Fact]
    public async Task WhenTheLastFileGoes_TheSelectionAndTheViewerGoToo()
    {
        var path = _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);
        Do(cut, () => cut.Find(".sgrid-tile").DoubleClick());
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
        Press(cut, ".ga-refresh");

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

    // #84: the wall is worked out for the grid's width, which the script says; here the test does.
    [Fact]
    public async Task Masonry_IsTheThirdLayout_AndIsRememberedToo()
    {
        _fixture.Picture("a.png", minutes: 1, width: 10, height: 20);
        _fixture.Picture("b.png", minutes: 2, width: 30, height: 10);
        var cut = RenderWithTiles(2);
        cut.FindAll(".seg button").Select(b => b.TextContent).Should().Equal("Showcase", "Grid", "Masonry");
        SelectTile(cut, 0, 1);

        ChooseLayout(cut, "Masonry");

        cut.FindAll(".seg button").Select(b => b.ClassList.Contains("on")).Should().Equal(false, false, true);
        cut.Find(".sgrid").ClassList.Should().Contain("sgrid-masonry");
        cut.Find(".sbar-count").TextContent.Should().Be("1 selected");
        _settings.SavedLayouts.Should().Equal(GalleryLayout.Masonry);
        await SayWidthAsync(cut);
        cut.FindAll(".sgrid-tile").Select(t => t.GetAttribute("style")).Should().Equal(
            "left:0px;top:0px;width:368px;height:123px", "left:376px;top:0px;width:180px;height:360px");
        cut.FindAll(".sgrid-tile")[0].ClassList.Should().Contain("sel");

        await DisposeComponentsAsync();
        var again = RenderPage();
        Eventually(again, () => again.Find(".sgrid").ClassList.Should().Contain("sgrid-masonry"));
        await SayWidthAsync(again);
        again.FindAll(".sgrid-tile").Should().HaveCount(2);
    }

    // The grid starts anew for exactly what sends it to its top: another layout or sort does, another tile size does not.
    [Fact]
    public void TheGrid_StartsAnew_WithTheIdentityItsPlaceIsKeptBy()
    {
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);
        string? StartsAnew() => cut.FindComponent<SelectableGrid<GalleryItem>>().Instance.StartsAnew;
        object? Kept() => JSInterop.Invocations["dnShell.keepScroll"].Last().Arguments[2];
        Eventually(cut, () => StartsAnew().Should().Be("Showcase NewestFirst AllTime None All True False ").And.Be((string?)Kept()));

        ChooseLayout(cut, "Masonry");
        Eventually(cut, () => StartsAnew().Should().Be("Masonry NewestFirst AllTime None All True False ").And.Be((string?)Kept()));

        Do(cut, () => cut.Find(".ga-sort").Change("NameAToZ"));
        Eventually(cut, () => StartsAnew().Should().Be("Masonry NameAToZ AllTime None All True False ").And.Be((string?)Kept()));

        Do(cut, () => cut.Find(".ga-size").Input("240"));
        Eventually(cut, () => cut.Find(".sgrid").GetAttribute("style").Should().Contain("240px"));
        StartsAnew().Should().Be("Masonry NameAToZ AllTime None All True False ");
    }

    // Three columns of the slider's 180 px.
    private static Task SayWidthAsync(IRenderedComponent<IComponent> cut)
    {
        var grid = cut.FindComponent<SelectableGrid<GalleryItem>>();
        return grid.InvokeAsync(() => grid.Instance.NearAsync(grid.Instance.Cut, 0, 0, 0, 556));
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

        Do(cut, () => LayoutButton(cut, "Showcase").Click());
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
            .Should().Equal(("gallery", "Showcase NewestFirst AllTime None All True False "), ("gallery", "Grid NewestFirst AllTime None All True False ")));
    }

    // ---------- the favorites (#77) ----------

    private GalleryItem Item(string title) => Session.View!.Items.Single(i => i.Title == title);

    private static IEnumerable<string?> Starred(IRenderedComponent<IComponent> cut) =>
        cut.FindAll(".sgrid-tile").Where(t => t.QuerySelector(".ga-star")!.TextContent == "★").Select(t => t.GetAttribute("aria-label"));

    private static void ClickStar(IRenderedComponent<IComponent> cut, string title) => cut.InvokeAsync(() =>
        cut.FindAll(".sgrid-tile").Single(t => t.GetAttribute("aria-label") == title).QuerySelector(".ga-star")!.Click()).GetAwaiter().GetResult();

    private string FavoritesFile => Path.Combine(_fixture.Root, GalleryFavorites.FileName);

    [Fact]
    public void AClickOnATilesStar_SavesIt_AndNeitherSelectsNorOpensTheTile()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        SelectTile(cut, 4, 1);
        Starred(cut).Should().BeEmpty();
        cut.FindAll(".ga-star").Select(s => s.GetAttribute("aria-label")).Should().Equal(Names(cut).Select(n => $"Favorite {n}"));
        var star = cut.Find(".ga-star");
        (star.TagName, star.GetAttribute("type"), star.TextContent, star.GetAttribute("title"), star.GetAttribute("aria-pressed"))
            .Should().Be(("BUTTON", "button", "☆", "Favorite", "false"));

        ClickStar(cut, "new.png");

        Eventually(cut, () => Starred(cut).Should().Equal("new.png"));
        star = cut.FindAll(".ga-star").Single(s => s.TextContent == "★");
        (star.GetAttribute("title"), star.GetAttribute("aria-label"), star.GetAttribute("aria-pressed"))
            .Should().Be(("Remove from favorites", "Remove new.png from favorites", "true"));
        GalleryFavorites.Load(_fixture.Root).Names.Should().Equal("new.png");
        cut.Find(".sbar-count").TextContent.Should().Be("1 selected");
        cut.FindAll(".sgrid-tile")[4].ClassList.Should().Contain("sel");
        star.ParentElement!.ClassList.Should().Contain("tile-tool", "a double-click on it opens nothing either");
        Docked.Session.Should().BeNull();

        ClickStar(cut, "new.png");
        Eventually(cut, () => Starred(cut).Should().BeEmpty());
        File.Exists(FavoritesFile).Should().BeFalse();
    }

    [Fact]
    public void AStar_DrawsNoOtherTile()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Badged(cut).Should().HaveCount(2));
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        var others = cut.FindComponents<GalleryTile>().Where(t => t.Instance.Item.Title != "new.png").ToList();
        var renders = others.Select(t => t.RenderCount).ToList();

        ClickStar(cut, "new.png");

        Eventually(cut, () => Starred(cut).Should().Equal("new.png"));
        others.Select(t => t.RenderCount).Should().Equal(renders);
    }

    // "★ Favorite" unless every selected one has a star.
    [Fact]
    public void TheBarsButton_StarsAMixedSelection_AndUnstarsOneThatIsAllStarred()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        cut.Find(".sbar .fav-toggle").HasAttribute("disabled").Should().BeTrue();
        Note(cut, ".sbar .fav-toggle").Should().Be("★ Favorite");
        ClickStar(cut, "new.png");
        Eventually(cut, () => Starred(cut).Should().Equal("new.png"));
        SelectTile(cut, 0, 1);
        SelectTile(cut, Names(cut).ToList().IndexOf("new.png"), 2, ctrl: true);
        Note(cut, ".sbar .fav-toggle").Should().Be("★ Favorite");

        Press(cut, ".sbar .fav-toggle");
        Eventually(cut, () => Starred(cut).Should().Equal(Names(cut).First(), "new.png"));
        Eventually(cut, () => Note(cut, ".sbar .fav-toggle").Should().Be("★ Unfavorite"));

        Press(cut, ".sbar .fav-toggle");
        Eventually(cut, () => Starred(cut).Should().BeEmpty());
        Eventually(cut, () => Note(cut, ".sbar .fav-toggle").Should().Be("★ Favorite"));
        cut.Find(".sbar-count").TextContent.Should().Be("2 selected");
    }

    [Fact]
    public async Task SelectFavorites_ReplacesTheSelection_WithTheShownOnes()
    {
        var cut = RenderEight();
        Note(cut, ".ga-select-favorites").Should().Be("Select favorites");
        cut.Find(".ga-select-favorites").HasAttribute("disabled").Should().BeTrue();
        SelectTile(cut, 0, 1);

        ClickStar(cut, "old.png");
        Eventually(cut, () => Note(cut, ".ga-select-favorites").Should().Be("Select 1 favorite"));
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("night.png"), Item("clip.mp4")], true));
        Eventually(cut, () => Note(cut, ".ga-select-favorites").Should().Be("Select 3 favorites"));
        Press(cut, ".ga-select-favorites");
        Eventually(cut, () => Note(cut, ".sbar-count").Should().Be("3 selected"));
        Session.Selection.SelectedInOrder.Select(i => i.Title).Should().Equal("night.png", "old.png", "clip.mp4");

        // It follows SFW mode and the filters.
        await Switch(cut, ContentMode.Sfw);
        Eventually(cut, () => Note(cut, ".ga-select-favorites").Should().Be("Select 2 favorites"));
        Choose(cut, "ga-kinds", "Videos");
        Eventually(cut, () => Note(cut, ".ga-select-favorites").Should().Be("Select 1 favorite"));
        GalleryWords.SelectFavoritesText(12345).Should().Be("Select 12,345 favorites");
    }

    [Theory]
    [InlineData(ContentMode.Nsfw, 3, 5, null)]
    [InlineData(ContentMode.Sfw, 2, 4, "2 hidden by SFW mode")]
    public async Task FavoritesOnly_EveryNumberAgrees(ContentMode mode, int shown, int hidden, string? bySfw)
    {
        var cut = RenderEight();
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("today.png"), Item("night.png"), Item("clip.mp4")], true));
        await Switch(cut, mode);

        Choose(cut, "ga-favorites-only", true);

        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(shown));
        Note(cut, ".ga-filtered").Should().Be($"Your filters hide {hidden}: {hidden} without a star. Show all");
        Note(cut, ".hidden-note").Should().Be(bySfw);
        Note(cut, ".sbar-all").Should().Be($"Select all {shown}");
        Note(cut, ".ga-select-favorites").Should().Be($"Select {shown} favorites");
        NumbersIn(Note(cut, ".ga-count")).Sum().Should().Be(shown);
    }

    [Fact]
    public void FavoritesOnly_WithNone_SaysSo_AndShowAllTakesItBack()
    {
        var cut = RenderEight();

        Choose(cut, "ga-favorites-only", true);

        Eventually(cut, () => Note(cut, ".ga-no-match").Should().Be("Nothing matches your filters."));
        Note(cut, ".ga-filtered").Should().Be("Your filters hide 8: 8 without a star. Show all");
        Press(cut, ".ga-show-all");
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(8));
        cut.Find(".ga-favorites-only").HasAttribute("checked").Should().BeFalse();
    }

    [Fact]
    public async Task WithFavoritesOnly_AFileThatIsUnstarred_LeavesTheTilesAndTheSelection()
    {
        var cut = RenderEight();
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("today.png"), Item("old.png"), Item("clip.mp4")], true));
        Choose(cut, "ga-favorites-only", true);
        Eventually(cut, () => Names(cut).Should().Equal("today.png", "old.png", "clip.mp4"));
        SelectTile(cut, 0, 1);
        SelectTile(cut, 1, 2, ctrl: true);
        _clock.Advance(TimeSpan.FromMilliseconds(400));

        ClickStar(cut, "old.png");

        Eventually(cut, () => Names(cut).Should().Equal("today.png", "clip.mp4"));
        Eventually(cut, () => Note(cut, ".sbar-count").Should().Be("1 selected"));
        Session.Selection.SelectedInOrder.Select(i => i.Title).Should().Equal("today.png");
        Eventually(cut, () => Note(cut, ".ga-filtered").Should().Be("Your filters hide 6: 6 without a star. Show all"));
    }

    [Fact]
    public void AStarThatCannotBeSaved_IsSaid_AndShowsNone()
    {
        FiveFiles();
        File.WriteAllText(FavoritesFile, """["other.png"]""");
        var cut = RenderWithTiles(5);
        using (new FileStream(FavoritesFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            ClickStar(cut, "new.png");
            Eventually(cut, () => Note(cut, ".ga-favorite-problem").Should().StartWith("The favorites could not be saved: ").And.Contain("another process"));
        }

        cut.Find(".ga-favorite-problem").GetAttribute("role").Should().Be("alert");
        Starred(cut).Should().BeEmpty();
        File.ReadAllText(FavoritesFile).Should().Be("""["other.png"]""");
        ClickStar(cut, "new.png");
        Eventually(cut, () => Starred(cut).Should().Equal("new.png"));
        cut.FindAll(".ga-favorite-problem").Should().BeEmpty();
    }

    // Review round 1: a picture that SFW mode hides was named by why its star failed.
    [Fact]
    public async Task WhyAStarFailed_NamesNoHiddenFile_InSfwMode()
    {
        var cut = RenderEight();
        File.Delete(Item("night.png").Key); // rated explicit
        ClickStar(cut, "night.png");
        Eventually(cut, () => Note(cut, ".ga-favorite-problem").Should().Contain("night.png"));

        await Switch(cut, ContentMode.Sfw);

        Eventually(cut, () => Names(cut).Should().NotContain("night.png"));
        Note(cut, ".ga-favorite-problem").Should().Be("Some favorites could not be saved.");
        await Refreshed(cut);
        cut.Markup.Should().NotContain("night.png");
    }

    [Fact]
    public async Task WhyAStarFailed_NamesNoFolderOfAHiddenFile_InSfwMode()
    {
        EightFiles();
        _marks.Rate(_fixture.Picture(@"secret folder\x.png"), "explicit");
        var list = Path.Combine(_fixture.Root, "secret folder", GalleryFavorites.FileName);
        File.WriteAllText(list, "[]");
        var cut = RenderWithTiles(9);
        Eventually(cut, () => Session.View!.Knowledge.IsKnown.Should().BeTrue());
        using var held = new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.None);
        ClickStar(cut, "x.png");
        Eventually(cut, () => Note(cut, ".ga-favorite-problem").Should().Contain("secret folder"));

        await Switch(cut, ContentMode.Sfw);

        Eventually(cut, () => Names(cut).Should().NotContain("x.png"));
        cut.Markup.Should().NotContain("secret folder");
    }

    // Review round 1: every further click failed for the same file.
    [Fact]
    public void AGoneFileInTheSelection_LeavesItAfterTheFailedClick_AndTheNextOneWorks()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        File.Delete(Item("new.png").Key);
        Press(cut, ".sbar-all");

        Press(cut, ".sbar .fav-toggle");
        Eventually(cut, () => Note(cut, ".ga-favorite-problem").Should().Contain("new.png"));
        Eventually(cut, () => Note(cut, ".sbar-count").Should().Be("4 selected"));

        Press(cut, ".sbar .fav-toggle");
        Eventually(cut, () => Starred(cut).Should().HaveCount(4));
        cut.FindAll(".ga-favorite-problem").Should().BeEmpty();
    }

    // Review round 1: the second click of a double-click took the star of the picture that slid under the mouse.
    [Fact]
    public async Task WithFavoritesOnly_AClickRightAfterAnotherTileSlidIn_IsNotTaken()
    {
        var cut = RenderEight();
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("today.png"), Item("old.png"), Item("first.png")], true));
        Choose(cut, "ga-favorites-only", true);
        Eventually(cut, () => Names(cut).Should().Equal("today.png", "old.png", "first.png"));
        ClickStar(cut, "today.png");
        await Task.Delay(50);
        Names(cut).Should().HaveCount(3, "nobody has looked at these tiles yet");
        _clock.Advance(TimeSpan.FromMilliseconds(400));

        ClickStar(cut, "today.png");
        Eventually(cut, () => Names(cut).Should().Equal("old.png", "first.png"));
        _clock.Advance(TimeSpan.FromMilliseconds(200));
        ClickStar(cut, "old.png");
        await Task.Delay(50);
        Names(cut).Should().Equal("old.png", "first.png");
        GalleryFavorites.Load(_fixture.Root).Names.Should().BeEquivalentTo("old.png", "first.png");

        _clock.Advance(TimeSpan.FromMilliseconds(190));
        ClickStar(cut, "old.png");
        await Task.Delay(50);
        Names(cut).Should().Equal(["old.png", "first.png"], "390 ms");

        _clock.Advance(TimeSpan.FromMilliseconds(20));
        ClickStar(cut, "old.png");
        Eventually(cut, () => Names(cut).Should().Equal("first.png"));
    }

    // The rule is about another list. Stars that change none may be clicked as fast as anybody can.
    [Fact]
    public void QuickClicksOnManyStars_AreAllTaken()
    {
        for (var i = 0; i < 20; i++) _fixture.Picture($"p{i:00}.png", minutes: i);
        var cut = RenderWithTiles(20);

        for (var i = 0; i < 20; i++) ClickStar(cut, $"p{i:00}.png");

        Eventually(cut, () => Starred(cut).Should().HaveCount(20));
    }

    // Review round 2: a viewer that was opened while the star was still being saved lost its keys to the grid behind it.
    [Fact]
    public async Task WhenAStarsOwnTileLeaves_TheGridTakesNoFocusFromSomethingElse()
    {
        var cut = RenderEight();
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("today.png"), Item("old.png")], true));
        Choose(cut, "ga-favorites-only", true);
        Eventually(cut, () => Names(cut).Should().Equal("today.png", "old.png"));
        _clock.Advance(TimeSpan.FromMilliseconds(400));
        _starHold = new ManualResetEventSlim();
        ClickStar(cut, "today.png");
        OpenViewer(cut, "old.png");
        _starHold.Set();

        Eventually(cut, () => Names(cut).Should().Equal("old.png"));
        await Wait.Until(() => JSInterop.Invocations["dnShell.focusIfNone"].Count == 1, "the question whether anything has the focus");
        await Task.Delay(50);

        var grid = cut.FindComponent<SelectableGrid<GalleryItem>>().Instance.Element.Id;
        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Select(i => ((ElementReference)i.Arguments[0]!).Id).Should().NotContain(grid);
    }

    // Review round 1: the focus went with the star's button, and Ctrl+A and Esc no longer reached the grid. Round 2: only when
    // nothing else has it by then, which the script alone can tell.
    [Fact]
    public async Task WhenAStarsOwnTileLeaves_TheGridTakesTheFocus()
    {
        var cut = RenderEight();
        IEnumerable<string?> Focused() => JSInterop.Invocations["dnShell.focusIfNone"].Select(i => ((ElementReference)i.Arguments[0]!).Id);
        ClickStar(cut, "today.png");
        Eventually(cut, () => Starred(cut).Should().Equal("today.png"));
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("old.png")], true));
        await Task.Delay(50);
        Focused().Should().BeEmpty("the tile and its star stay");

        Choose(cut, "ga-favorites-only", true);
        Eventually(cut, () => Names(cut).Should().Equal("today.png", "old.png"));
        _clock.Advance(TimeSpan.FromMilliseconds(400));
        ClickStar(cut, "today.png");

        // The call comes after the last render, which "Eventually" waits for.
        await Wait.Until(() => Focused().Any(), "the focus");
        Focused().Should().Equal(cut.FindComponent<SelectableGrid<GalleryItem>>().Instance.Element.Id);
        Names(cut).Should().Equal("old.png");
    }

    private IRenderedComponent<ImageViewer> OpenViewer(IRenderedComponent<IComponent> cut, string title)
    {
        cut.InvokeAsync(() => cut.FindAll(".sgrid-tile").Single(t => t.GetAttribute("aria-label") == title).DoubleClick()).GetAwaiter().GetResult();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        return Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));
    }

    /// <summary>
    /// Finds and clicks in one go. The page is drawn again when a look ends or the library answers, the viewer when a picture's tags or
    /// generation data arrive: between a Find and its Click that takes the button's handler away (review round 2 of #78: 9 of 80 runs under
    /// load; review round 1 of #79: 1 of 100).
    /// </summary>
    private static void Do<T>(IRenderedComponent<T> cut, Action act) where T : IComponent => cut.InvokeAsync(act).GetAwaiter().GetResult();

    private static void PressS(IRenderedComponent<ImageViewer> viewer) => Do(viewer, () => viewer.Find(".viewer").KeyDown(new KeyboardEventArgs { Key = "s" }));

    // ---------- the viewer's note, and SFW mode (review round 2) ----------

    /// <summary>A switch to SFW mode, and whatever is still on its way after it.</summary>
    private async Task SwitchToSfw(IRenderedComponent<IComponent> cut)
    {
        await Switch(cut, ContentMode.Sfw);
        await Task.Delay(200);
        await cut.InvokeAsync(() => { });
    }

    // The list of shown files is the same before and after the switch: nothing told the viewer.
    [Fact]
    public async Task WhyAPictureLeftTheViewer_NamesNoHiddenOne_InSfwMode_AlsoWhenTheListStaysTheSame()
    {
        var cut = RenderEight();
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("today.png"), Item("night.png"), Item("old.png")], true));
        Choose(cut, "ga-favorites-only", true);
        Eventually(cut, () => Names(cut).Should().Equal("today.png", "night.png", "old.png"));
        var viewer = OpenViewer(cut, "night.png");
        PressS(viewer);
        Eventually(viewer, () => Docked.Session!.HiddenNote.Should().Be("night.png is hidden by your filters."));
        var shown = Session.View!.Shown;

        await SwitchToSfw(cut);

        Session.View!.Shown.Should().BeSameAs(shown);
        viewer.Find(".viewer-title").TextContent.Should().Be("old.png");
        viewer.Markup.Should().NotContain("night.png");
    }

    [Fact]
    public async Task WhyAStarFailed_LeavesTheViewer_InSfwMode_AlsoWhenTheUserMovedOn()
    {
        EightFiles();
        _marks.Rate(_fixture.Created(_fixture.Picture(@"secret folder\x.png"), "2026-12-21 22:00"), "explicit");
        var list = Path.Combine(_fixture.Root, "secret folder", GalleryFavorites.FileName);
        File.WriteAllText(list, """["x.png"]""");
        var cut = RenderWithTiles(9);
        Eventually(cut, () => Session.View!.Knowledge.IsKnown.Should().BeTrue());
        var viewer = OpenViewer(cut, "x.png");
        using var held = new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        _starHold = new ManualResetEventSlim(); // the failure comes after the user has moved on
        PressS(viewer);
        Do(viewer, () => viewer.Find(".viewer").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" }));
        _starHold.Set();
        Eventually(viewer, () => viewer.Find(".viewer-note").TextContent.Should().Contain("secret folder"));
        viewer.Find(".viewer-title").TextContent.Should().Be("portrait.png");

        await SwitchToSfw(cut);

        viewer.Find(".viewer-title").TextContent.Should().Be("portrait.png");
        viewer.Markup.Should().NotContain("secret folder");
    }

    [Fact]
    public async Task ThatAPictureIsGone_IsNotSaidInSfwMode_OfAHiddenOne()
    {
        var cut = RenderEight();
        var viewer = OpenViewer(cut, "night.png");
        File.Delete(Item("night.png").Key);
        PressS(viewer); // it fails, and the look after it finds the file gone
        Eventually(viewer, () => viewer.Find(".viewer-title").TextContent.Should().NotBe("night.png"));

        await SwitchToSfw(cut);

        viewer.Markup.Should().NotContain("night.png");
    }

    /// <summary>The real list. With a gate, a save that fails says so only when that opens; the look it started runs meanwhile.</summary>
    private sealed class LateFailures(IGalleryList inner) : IGalleryList
    {
        public TaskCompletionSource? Gate { get; set; }

        public GalleryListState Current => inner.Current;

        public bool IsReading => inner.IsReading;

        public event Action? Changed
        {
            add => inner.Changed += value;
            remove => inner.Changed -= value;
        }

        public Task<GalleryListState> RefreshAsync(CancellationToken ct = default) => inner.RefreshAsync(ct);

        public async Task SetFavoritesAsync(IReadOnlyCollection<string> paths, bool favorite, CancellationToken ct = default)
        {
            try
            {
                await inner.SetFavoritesAsync(paths, favorite, ct);
            }
            catch (GalleryFileException) when (Gate is not null)
            {
                await Gate.Task;
                throw;
            }
        }

        public Task<IReadOnlyList<string>> DeleteAsync(IReadOnlyList<string> paths, IProgress<int>? done = null, Action<string, bool>? toBin = null, CancellationToken ct = default) =>
            inner.DeleteAsync(paths, done, toBin, ct);
    }

    // The look after the failure empties the viewer, and only then the viewer is told why the star failed.
    [Fact]
    public async Task WhyTheStarOfTheOnlyPictureFailed_IsNotSaidInAnEmptyViewer()
    {
        var gate = _saves.Gate = new TaskCompletionSource();
        _marks.Rate(_fixture.Picture("night.png"), "explicit");
        var cut = RenderWithTiles(1);
        Eventually(cut, () => Session.View!.Knowledge.IsKnown.Should().BeTrue());
        var viewer = OpenViewer(cut, "night.png");
        File.Delete(Item("night.png").Key);
        PressS(viewer);
        Eventually(viewer, () => viewer.FindAll(".viewer-empty").Should().NotBeEmpty());
        Session.FavoriteProblem.Should().BeNull("nobody was told yet");

        await Task.Run(gate.SetResult);

        Eventually(cut, () => Note(cut, ".ga-favorite-problem").Should().Contain("night.png"));
        await Task.Delay(50);
        await cut.InvokeAsync(() => { });
        Docked.Session!.HiddenNote.Should().BeNull();
        await SwitchToSfw(cut);
        viewer.Markup.Should().NotContain("night.png");
    }

    // Review round 3: the picture was on the page again, and the viewer still said that it is hidden.
    [Fact]
    public async Task WhyAPictureLeftTheViewer_GoesWhenItIsBack_AfterASwitch()
    {
        var cut = RenderEight();
        OpenViewer(cut, "night.png");
        await SwitchToSfw(cut);
        Docked.Session!.HiddenNote.Should().Be("night.png is hidden by SFW mode");

        await Switch(cut, ContentMode.Nsfw);

        Eventually(cut, () => Names(cut).Should().Contain("night.png"));
        await Wait.Until(() => Docked.Session!.HiddenNote is null, "the note to go");
    }

    [Fact]
    public async Task WhyAPictureLeftTheViewer_GoesWhenItIsBack_AfterShowAll()
    {
        var cut = RenderEight();
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("night.png"), Item("old.png")], true));
        Choose(cut, "ga-favorites-only", true);
        Eventually(cut, () => Names(cut).Should().Equal("night.png", "old.png"));
        var viewer = OpenViewer(cut, "night.png");
        PressS(viewer);
        Eventually(viewer, () => Docked.Session!.HiddenNote.Should().Be("night.png is hidden by your filters."));

        Press(cut, ".ga-show-all");

        Eventually(cut, () => Names(cut).Should().Contain("night.png"));
        await Wait.Until(() => Docked.Session!.HiddenNote is null, "the note to go");
    }

    // Review round 3: the switch of another window lands between the viewer's new list and the page's note of its mode.
    [Fact]
    public async Task ASwitchWhileTheListIsHandedOver_StillTakesTheNote()
    {
        var cut = RenderEight();
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("night.png"), Item("old.png")], true));
        Choose(cut, "ga-favorites-only", true);
        Eventually(cut, () => Names(cut).Should().Equal("night.png", "old.png"));
        var viewer = OpenViewer(cut, "night.png");
        var session = Docked.Session!;
        string? said = null;
        session.Changed += () =>
        {
            if (session.HiddenNote is not { } note || said is not null) return;

            said = note;
            Task.Run(() => _mode.SetModeAsync(ContentMode.Sfw)).Wait(); // another window's thread
        };

        PressS(viewer);

        await Wait.Until(() => said is not null && _mode.Mode == ContentMode.Sfw, "the switch");
        said.Should().Be("night.png is hidden by your filters.");
        await Wait.Until(() => session.HiddenNote is null, "the note to go");
        await cut.InvokeAsync(() => { });
        viewer.WaitForAssertion(() => viewer.Markup.Should().NotContain("night.png"));
    }

    // The mark hides the picture at once and brings it back when it fails: it is listed again by the time the sentence comes.
    [Fact]
    public void AMarkThatCannotBeSaved_IsSaidInTheViewer_AlsoInSfwMode()
    {
        FiveFiles();
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderWithTiles(3);
        var viewer = OpenViewer(cut, "new.png");
        _marks.SaveError = new IOException("The disk is full.");

        Do(viewer, () => viewer.FindAll(".vc-mark .seg button").Single(b => b.TextContent == "NSFW").Click());

        Eventually(viewer, () => Docked.Session!.HiddenNote.Should().Be("The mark could not be saved: The disk is full."));
    }

    [Fact]
    public void TheViewer_StarsAndUnstars_WithItsButtonAndS()
    {
        var cut = RenderEight();
        var viewer = OpenViewer(cut, "today.png");
        viewer.Find(".fav-toggle").TextContent.Should().Be("★ Favorite");

        PressS(viewer);
        Eventually(viewer, () => viewer.Find(".fav-toggle").TextContent.Should().Be("★ Unfavorite"));
        Eventually(cut, () => Starred(cut).Should().Equal("today.png"));
        GalleryFavorites.Load(_fixture.Root).Names.Should().Equal("today.png");

        Do(viewer, () => viewer.Find(".fav-toggle").Click());
        Eventually(viewer, () => viewer.Find(".fav-toggle").TextContent.Should().Be("★ Favorite"));
        Eventually(cut, () => Starred(cut).Should().BeEmpty());
    }

    [Fact]
    public async Task WithFavoritesOnly_TheViewerMovesOn_AndASecondPressRightAfterItIsNotForTheNextOne()
    {
        var cut = RenderEight();
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("today.png"), Item("old.png"), Item("first.png")], true));
        Choose(cut, "ga-favorites-only", true);
        Eventually(cut, () => Names(cut).Should().Equal("today.png", "old.png", "first.png"));
        var viewer = OpenViewer(cut, "today.png");

        PressS(viewer);
        Eventually(viewer, () => viewer.Find(".viewer-title").TextContent.Should().Be("old.png"));
        viewer.Find(".viewer-note").TextContent.Should().Be("today.png is hidden by your filters.");
        _clock.Advance(TimeSpan.FromMilliseconds(100));
        PressS(viewer);
        await Task.Delay(50);
        Names(cut).Should().Equal("old.png", "first.png");

        _clock.Advance(TimeSpan.FromMilliseconds(400));
        PressS(viewer);
        Eventually(cut, () => Names(cut).Should().Equal("first.png"));
        _clock.Advance(TimeSpan.FromMilliseconds(500));
        Eventually(viewer, () => viewer.Find(".viewer-title").TextContent.Should().Be("first.png"));
        PressS(viewer);
        Eventually(viewer, () => viewer.Find(".viewer-empty").TextContent.Should().Be("Nothing matches your filters."));
    }

    // Review round 1: S held for a second took the stars of four pictures.
    [Fact]
    public async Task WithFavoritesOnly_SHeldInTheViewer_TakesOneStar()
    {
        var cut = RenderEight();
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("today.png"), Item("old.png"), Item("first.png")], true));
        Choose(cut, "ga-favorites-only", true);
        Eventually(cut, () => Names(cut).Should().Equal("today.png", "old.png", "first.png"));
        var viewer = OpenViewer(cut, "today.png");
        PressS(viewer);
        Eventually(viewer, () => viewer.Find(".viewer-title").TextContent.Should().Be("old.png"));

        for (var i = 0; i < 20; i++)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(33));
            Do(viewer, () => viewer.Find(".viewer").KeyDown(new KeyboardEventArgs { Key = "s", Repeat = true }));
            await Task.Delay(10);
        }

        await Task.Delay(50);
        Names(cut).Should().Equal("old.png", "first.png");
    }

    [Fact]
    public void AStarOfTheViewer_ThatCannotBeSaved_IsSaidThere()
    {
        EightFiles();
        File.WriteAllText(FavoritesFile, "[]");
        var cut = RenderWithTiles(8);
        var viewer = OpenViewer(cut, "today.png");
        using var held = new FileStream(FavoritesFile, FileMode.Open, FileAccess.Read, FileShare.None);

        PressS(viewer);

        Eventually(viewer, () => viewer.Find(".viewer-note").TextContent.Should().StartWith("The favorites could not be saved: "));
        viewer.Find(".fav-toggle").TextContent.Should().Be("★ Favorite");
    }

    // ---------- the toolbar and the search (#76) ----------

    /// <summary>Eight files; today is 22 December 2026. Newest first: today, night (NSFW), portrait, old video, old, older, clip, first.</summary>
    private void EightFiles()
    {
        _fixture.Created(_fixture.Picture("today.png"), "2026-12-22 08:00");
        _marks.Rate(_fixture.Created(_fixture.Picture("night.png"), "2026-12-21 23:00"), "explicit");
        _fixture.Created(_fixture.Picture(@"portraits\portrait.png"), "2026-12-21 10:00");
        _fixture.Created(_fixture.Video("old video.mp4"), "2026-11-01 10:00");
        _fixture.Created(_fixture.Picture("old.png"), "2026-10-31 10:00");
        _marks.Rate(_fixture.Created(_fixture.Picture(@"portraits\older.png"), "2026-01-01 00:00"), "questionable");
        _fixture.Created(_fixture.Video(@"portraits\clip.mp4"), "2025-06-01 10:00");
        _fixture.Created(_fixture.Picture("first.png"), "2024-06-01 10:00");
    }

    private IRenderedComponent<IComponent> RenderEight(ContentMode mode = ContentMode.Nsfw)
    {
        EightFiles();
        _mode.Mode = mode;
        var cut = RenderWithTiles(mode == ContentMode.Sfw ? 6 : 8);
        Eventually(cut, () => Session.View!.Knowledge.IsKnown.Should().BeTrue());
        return cut;
    }

    // On the page's dispatcher: it is drawn again from other threads, and an element found before that has no handler any more.
    private static void Choose(IRenderedComponent<IComponent> cut, string control, object value) =>
        cut.InvokeAsync(() => cut.Find($".ga-tools .{control}").Change(value)).GetAwaiter().GetResult();

    private static void Press(IRenderedComponent<IComponent> cut, string button) =>
        cut.InvokeAsync(() => cut.Find(button).Click()).GetAwaiter().GetResult();

    private static void Slide(IRenderedComponent<IComponent> cut, int size) =>
        cut.InvokeAsync(() => cut.Find(".ga-tools .ga-size").Input(size.ToString())).GetAwaiter().GetResult();

    /// <summary>What shell.js does in the browser: it finds every group near the view. A group is a block of its own.</summary>
    private static Task DrawAll(IRenderedComponent<IComponent> cut) =>
        cut.InvokeAsync(() =>
        {
            var grid = cut.FindComponent<SelectableGrid<GalleryItem>>().Instance;
            return grid.NearAsync(grid.Cut, 0, 99, 20);
        });

    private PageSearch Search => Services.GetRequiredService<PageSearch>();

    private Task Type(IRenderedComponent<IComponent> cut, string text) => cut.InvokeAsync(() => Search.SetText(text));

    private static IEnumerable<string> Headings(IRenderedComponent<IComponent> cut) => cut.FindAll(".sgrid-heading").Select(h => h.TextContent);

    private static string? Value(IRenderedComponent<IComponent> cut, string control) => cut.Find($".ga-tools .{control}").GetAttribute("value");

    [Fact]
    public async Task EachControl_ChangesTheGrid_AndSaves_AndIsBackInANewWindow()
    {
        var cut = RenderEight();
        (Value(cut, "ga-sort"), Value(cut, "ga-date"), Value(cut, "ga-group"), Value(cut, "ga-kinds"), Value(cut, "ga-size"))
            .Should().Be(("NewestFirst", "AllTime", "None", "All", "180"));
        cut.Find(".ga-sub-folders").HasAttribute("checked").Should().BeTrue();
        cut.FindAll(".ga-filtered, .sgrid-heading").Should().BeEmpty();

        Choose(cut, "ga-sort", "NameZToA");
        Eventually(cut, () => Names(cut).First().Should().Be("today.png"));
        Eventually(cut, () => Names(cut).Last().Should().Be("clip.mp4"));
        Choose(cut, "ga-date", "ThisYear");
        Eventually(cut, () => Names(cut).Should().Equal("today.png", "portrait.png", "older.png", "old.png", "old video.mp4", "night.png"));
        Choose(cut, "ga-kinds", "Pictures");
        Eventually(cut, () => Names(cut).Should().Equal("today.png", "portrait.png", "older.png", "old.png", "night.png"));
        Choose(cut, "ga-sub-folders", false);
        Eventually(cut, () => Names(cut).Should().Equal("today.png", "old.png", "night.png"));
        Choose(cut, "ga-group", "Month");
        Eventually(cut, () => Headings(cut).Should().Equal("December 2026 · 2", "October 2026 · 1"));
        Slide(cut, 240);
        Eventually(cut, () => cut.Find(".sgrid-tile").GetAttribute("style").Should().Contain("height:240px"));
        cut.Find(".ga-size-text").TextContent.Should().Be("240 px");
        _settings.SavedGalleryViews.Should().HaveCount(5, "the slider is still held");
        Choose(cut, "ga-size", "240");

        var all = new GalleryViewSetting(GallerySort.NameZToA, GalleryDateRange.ThisYear, GalleryGrouping.Month, GalleryKinds.Pictures, false, false, 240);
        Eventually(cut, () => _settings.SavedGalleryViews.Should().HaveCount(6));
        _settings.Settings.GalleryView.Should().Be(all);

        // The page opened again, and then another window: a session of its own.
        await DisposeComponentsAsync();
        Eventually(RenderWithTiles(3), () => Session.Choices.Should().Be(all));
        using var other = new GallerySession(
            _list, _settings, new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews), _marks, Services.GetRequiredService<IGalleryTagIndex>(), new FakeStillLook(), _database, _mode, _clock);
        await other.StartAsync();
        other.Choices.Should().Be(all);
        other.View!.Shown.Select(i => i.Title).Should().Equal("today.png", "night.png", "old.png");
    }

    [Fact]
    public void TheSavedChoices_AreWhatTheToolbarShows_FromTheFirstTileOn()
    {
        EightFiles();
        _settings.Settings = _settings.Settings with
        {
            GalleryView = new GalleryViewSetting(GallerySort.OldestFirst, GalleryDateRange.Last6Months, GalleryGrouping.Folder, GalleryKinds.All, true, false, 300)
        };

        var cut = RenderWithTiles(5);

        (Value(cut, "ga-sort"), Value(cut, "ga-date"), Value(cut, "ga-group"), Value(cut, "ga-size")).Should().Be(("OldestFirst", "Last6Months", "Folder", "300"));
        Names(cut).Should().Equal("old.png", "old video.mp4", "night.png", "today.png", "portrait.png");
        Headings(cut).Should().Equal("gallery · 4", @"gallery\portraits · 1");
    }

    [Fact]
    public void AChoiceThatCannotBeSaved_IsUsedAllTheSame_AndSaid()
    {
        var cut = RenderEight();
        _settings.SaveError = new IOException("The disk is full.");

        Choose(cut, "ga-kinds", "Videos");

        Eventually(cut, () => Note(cut, ".ga-view-problem").Should().Be("The view could not be saved: The disk is full."));
        Eventually(cut, () => Names(cut).Should().Equal("old video.mp4", "clip.mp4"));
        _settings.SaveError = null;
        Choose(cut, "ga-kinds", "All");
        Eventually(cut, () => Note(cut, ".ga-view-problem").Should().BeNull());
    }

    // What the user can read on the page: header, "Select all N", the SFW note and the filter line are all eight files, always.
    [Theory]
    [InlineData(ContentMode.Nsfw, "AllTime", "All", true, "", 8, null)]
    [InlineData(ContentMode.Sfw, "AllTime", "All", true, "", 6, null)]
    [InlineData(ContentMode.Nsfw, "Last30Days", "All", true, "", 3, "Your filters hide 5: 5 older than Last 30 days.")]
    [InlineData(ContentMode.Sfw, "Last30Days", "All", true, "", 2, "Your filters hide 4: 4 older than Last 30 days.")]
    [InlineData(ContentMode.Nsfw, "Last30Days", "Pictures", true, "", 3, "Your filters hide 5: 3 older than Last 30 days, 2 videos.")]
    [InlineData(ContentMode.Nsfw, "ThisYear", "Videos", true, "", 1, "Your filters hide 7: 6 pictures, 1 older than This year.")]
    [InlineData(ContentMode.Nsfw, "AllTime", "All", false, "", 5, "Your filters hide 3: 3 in sub-folders.")]
    [InlineData(ContentMode.Sfw, "ThisYear", "Pictures", false, "", 2, "Your filters hide 4: 2 in sub-folders, 1 video, 1 older than This year.")]
    [InlineData(ContentMode.Nsfw, "AllTime", "All", true, "old", 3, "Your filters hide 5: 5 by the search.")]
    [InlineData(ContentMode.Sfw, "AllTime", "All", true, "old", 2, "Your filters hide 4: 4 by the search.")]
    [InlineData(ContentMode.Sfw, "Last6Months", "Pictures", true, "t", 2, "Your filters hide 4: 2 videos, 1 older than Last 6 months, 1 by the search.")]
    public async Task EveryNumberAgrees(ContentMode mode, string date, string kinds, bool subFolders, string search, int shown, string? filters)
    {
        var cut = RenderEight(mode);

        Choose(cut, "ga-date", date);
        Choose(cut, "ga-kinds", kinds);
        Choose(cut, "ga-sub-folders", subFolders);
        await Type(cut, search);

        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(shown));
        Eventually(cut, () => Note(cut, ".ga-filtered").Should().Be(filters is null ? null : filters + " Show all"));
        Note(cut, ".sbar-all").Should().Be($"Select all {shown}");
        NumbersIn(Note(cut, ".ga-count")).Sum().Should().Be(shown);
        Note(cut, ".hidden-note").Should().Be(mode == ContentMode.Sfw ? "2 hidden by SFW mode" : null);
        (shown + NumbersIn(Note(cut, ".hidden-note")).Sum() + NumbersIn(filters).FirstOrDefault()).Should().Be(8);
        NumbersIn(System.Text.RegularExpressions.Regex.Replace(filters ?? "", "Last [0-9]+", "")).Skip(1).Sum().Should().Be(NumbersIn(filters).FirstOrDefault());
        if (mode == ContentMode.Sfw) cut.Markup.Should().NotContain("night").And.NotContain("older.png");
        if (search.Length > 0) Note(cut, ".search-note").Should().Contain($"{shown} of ").And.Contain($"match \"{search}\"");
    }

    private static IEnumerable<int> NumbersIn(string? text) =>
        System.Text.RegularExpressions.Regex.Matches(text ?? "", "[0-9]+").Select(m => int.Parse(m.Value));

    // The plan's example, and one of each.
    [Theory]
    [InlineData(0, 208, 29000, 0, 0, GalleryKinds.Pictures, GalleryDateRange.Last30Days, "Your filters hide 29,208: 29,000 older than Last 30 days, 208 videos.")]
    [InlineData(1, 1, 1, 1, 1, GalleryKinds.Videos, GalleryDateRange.Last10Days,
        "Your filters hide 5: 1 in sub-folders, 1 picture, 1 older than Last 10 days, 1 without a star, 1 by the search.")]
    [InlineData(0, 0, 2, 5988, 1, GalleryKinds.All, GalleryDateRange.ThisYear, "Your filters hide 5,991: 5,988 without a star, 2 older than This year, 1 by the search.")]
    [InlineData(0, 2, 0, 0, 0, GalleryKinds.Videos, GalleryDateRange.AllTime, "Your filters hide 2: 2 pictures.")]
    [InlineData(0, 0, 0, 0, 0, GalleryKinds.Videos, GalleryDateRange.ThisYear, null)]
    public void TheFilterLine_NamesEachFilterThatHides(
        int inSubFolders, int kind, int older, int notFavorites, int bySearch, GalleryKinds kinds, GalleryDateRange date, string? text) =>
        GalleryWords.FilteredText(new GalleryFiltered(inSubFolders, kind, older, notFavorites, 0, bySearch), GalleryViewSetting.Default with { Kinds = kinds, Date = date }, 0)
            .Should().Be(text);

    [Fact]
    public async Task ShowAll_ShowsEverything_AndKeepsTheOrderTheGroupsAndTheSize()
    {
        var cut = RenderEight();
        Choose(cut, "ga-sort", "OldestFirst");
        Choose(cut, "ga-group", "Year");
        Choose(cut, "ga-date", "Last30Days");
        Choose(cut, "ga-kinds", "Pictures");
        Choose(cut, "ga-sub-folders", false);
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("today.png")], true));
        Choose(cut, "ga-favorites-only", true);
        Slide(cut, 120);
        await Type(cut, "o");
        Eventually(cut, () => Names(cut).Should().Equal("today.png"));

        Press(cut, ".ga-show-all");

        Eventually(cut, () => Note(cut, ".sbar-all").Should().Be("Select all 8"));
        cut.FindAll(".ga-filtered, .search-note").Should().BeEmpty();
        Search.Text.Should().BeEmpty();
        Headings(cut).Should().Equal("2024 · 1", "2025 · 1", "2026 · 6");
        Session.Choices.Should().Be(new GalleryViewSetting(GallerySort.OldestFirst, GalleryDateRange.AllTime, GalleryGrouping.Year, GalleryKinds.All, true, false, 120));
        _settings.Settings.GalleryView.Should().Be(Session.Choices);
        (Value(cut, "ga-date"), Value(cut, "ga-kinds"), cut.Find(".ga-favorites-only").HasAttribute("checked")).Should().Be(("AllTime", "All", false));
    }

    [Theory]
    [InlineData(ContentMode.Nsfw)]
    [InlineData(ContentMode.Sfw)]
    public async Task WhenTheFiltersHideEverything_ItSaysSo_AndTheToolbarStays(ContentMode mode)
    {
        var cut = RenderEight(mode);
        SelectTile(cut, 0, 1);
        var toolbar = cut.FindComponent<GalleryToolbar>().Instance;

        await Type(cut, "zebra");

        Eventually(cut, () => Note(cut, ".ga-no-match").Should().Be("Nothing matches your filters."));
        cut.FindAll(".sgrid, .sbar, .ga-all-hidden").Should().BeEmpty();
        Note(cut, ".search-note").Should().StartWith($"None of the {(mode == ContentMode.Sfw ? 6 : 8)} files matches \"zebra\"");
        Note(cut, ".ga-filtered").Should().StartWith($"Your filters hide {(mode == ContentMode.Sfw ? 6 : 8)}: ");
        Eventually(cut, () => Session.Selection.Count.Should().Be(0));
        cut.FindComponent<GalleryToolbar>().Instance.Should().BeSameAs(toolbar, "a new one would lose the keyboard focus");
        Press(cut, ".ga-show-all");
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(mode == ContentMode.Sfw ? 6 : 8));
        cut.FindComponent<GalleryToolbar>().Instance.Should().BeSameAs(toolbar);
    }

    // Without the library NSFW mode shows the files: when none is left, the filters did it, not SFW mode.
    [Fact]
    public async Task WithoutTheLibrary_NsfwModeBlamesTheFilters_AndSfwModeNamesNoNumber()
    {
        EightFiles();
        _database.Status = DatabaseStatus.Unavailable;
        _database.Error = "The disk is asleep.";
        var cut = RenderWithTiles(8);

        await Type(cut, "zebra");
        Eventually(cut, () => Note(cut, ".ga-no-match").Should().NotBeNull());
        cut.FindAll(".ga-no-library").Should().BeEmpty();

        await Switch(cut, ContentMode.Sfw);
        Eventually(cut, () => Note(cut, ".ga-no-library").Should().StartWith("Studio's library could not be opened, so SFW mode cannot tell"));
        cut.FindAll(".ga-no-match, .ga-filtered, .search-note, .hidden-note").Should().BeEmpty();
    }

    [Theory]
    [InlineData("Day", new[] { "Today · 1", "Yesterday · 2", "Nov 1 · 1", "Oct 31 · 1", "Jan 1 · 1", "Jun 1, 2025 · 1", "Jun 1, 2024 · 1" })]
    [InlineData("Week", new[] { "Week 52, 2026 · 3", "Week 44, 2026 · 2", "Week 1, 2026 · 1", "Week 22, 2025 · 1", "Week 22, 2024 · 1" })]
    [InlineData("Month", new[] { "December 2026 · 3", "November 2026 · 1", "October 2026 · 1", "January 2026 · 1", "June 2025 · 1", "June 2024 · 1" })]
    [InlineData("Year", new[] { "2026 · 6", "2025 · 1", "2024 · 1" })]
    [InlineData("Folder", new[] { "gallery · 5", @"gallery\portraits · 3" })]
    public async Task Groups_HaveAHeadingWithTheirNumber(string group, string[] headings)
    {
        var cut = RenderEight();

        Choose(cut, "ga-group", group);

        Eventually(cut, () => Headings(cut).Should().Equal(headings));
        await DrawAll(cut);
        cut.FindAll(".sgrid-group").Select(g => $"{g.QuerySelectorAll(".sgrid-tile").Length}").Should().Equal(headings.Select(h => h[(h.LastIndexOf(' ') + 1)..]));
        Choose(cut, "ga-group", "None");
        Eventually(cut, () => Headings(cut).Should().BeEmpty());
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(8));
    }

    // The group's key holds no count: a new picture draws itself and the heading, not every tile of the day.
    [Fact]
    public async Task ANewPicture_InADay_DrawsNoOtherTileOfIt()
    {
        var cut = RenderEight();
        Choose(cut, "ga-group", "Day");
        Eventually(cut, () => Headings(cut).Should().HaveCount(7));
        var tile = cut.FindComponents<GalleryTile>().Single(t => t.Instance.Item.Title == "today.png");
        var renders = tile.RenderCount;

        _fixture.Created(_fixture.Picture("new.png"), "2026-12-22 09:00");
        await Refreshed(cut);

        Eventually(cut, () => Headings(cut).First().Should().Be("Today · 2"));
        cut.FindComponents<GalleryTile>().Single(t => t.Instance.Item.Title == "today.png").Instance.Should().BeSameAs(tile.Instance);
        tile.RenderCount.Should().Be(renders);
    }

    [Fact]
    public async Task ANewDay_RegroupsThePage()
    {
        var cut = RenderEight();
        Choose(cut, "ga-group", "Day");
        Eventually(cut, () => Headings(cut).First().Should().Be("Today · 1"));

        await cut.InvokeAsync(() => _clock.Advance(TimeSpan.FromHours(12)));

        Eventually(cut, () => Headings(cut).Take(2).Should().Equal("Yesterday · 1", "Dec 21 · 2"));
    }

    [Fact]
    public void WhatAFilterHides_LeavesTheSelection()
    {
        var cut = RenderEight();
        SelectTile(cut, 0, 1);
        SelectTile(cut, 3, 2, ctrl: true);
        Session.Selection.SelectedInOrder.Select(i => i.Title).Should().Equal("today.png", "old video.mp4");

        Choose(cut, "ga-kinds", "Pictures");

        Eventually(cut, () => Note(cut, ".sbar-count").Should().Be("1 selected"));
        Session.Selection.SelectedInOrder.Select(i => i.Title).Should().Equal("today.png");
        Choose(cut, "ga-kinds", "All");
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(8));
        Session.Selection.Count.Should().Be(1);
        Press(cut, ".sbar-all");
        Eventually(cut, () => Note(cut, ".sbar-count").Should().Be("8 selected"));
    }

    [Fact]
    public async Task APictureInTheViewer_ThatAFilterHides_IsNotBlamedOnSfwMode()
    {
        var cut = RenderEight(ContentMode.Sfw);
        Do(cut, () => cut.FindAll(".sgrid-tile")[2].DoubleClick());
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        Docked.Session!.Current!.Title.Should().Be("old video.mp4");

        await cut.InvokeAsync(() => Session.ChooseAsync(Session.Choices with { Kinds = GalleryKinds.Pictures }));
        Eventually(cut, () => Docked.Session!.HiddenNote.Should().Be("old video.mp4 is hidden by your filters."));
        Docked.Session!.Current!.Title.Should().Be("old.png");

        await cut.InvokeAsync(() => Session.MarkAsync([Session.View!.Items.Single(i => i.Title == "old.png")], true));
        Eventually(cut, () => Docked.Session!.HiddenNote.Should().Be("old.png is hidden by SFW mode"));

    }

    /// <summary>The page with one picture left, open in the viewer; another change then hides that one too.</summary>
    private IRenderedComponent<IComponent> RenderWithTheLastOpen(ContentMode mode, GalleryViewSetting choices)
    {
        var cut = RenderEight(mode);
        cut.InvokeAsync(() => Session.ChooseAsync(choices)).GetAwaiter().GetResult();
        Eventually(cut, () => Names(cut).Should().Equal("today.png"));
        cut.InvokeAsync(() => cut.Find(".sgrid-tile").DoubleClick()).GetAwaiter().GetResult();
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        return cut;
    }

    // Review round 1 of #76: the user marked the last picture NSFW, and the viewer said that nothing matches his filters.
    [Fact]
    public async Task WhenNoPictureIsLeftInTheViewer_ItSaysWhoHidesThem()
    {
        var today = GalleryViewSetting.Default with { Date = GalleryDateRange.Last10Days, IncludeSubFolders = false };
        var cut = RenderWithTheLastOpen(ContentMode.Sfw, today);
        await cut.InvokeAsync(() => Session.MarkAsync([Session.View!.Items.Single(i => i.Title == "today.png")], true));
        Eventually(cut, () => Docked.Session!.Items.Should().BeEmpty());
        Docked.Session!.EmptyText.Should().Be("SFW mode and your filters hide everything else.");
        Eventually(cut, () => Note(cut, ".ga-no-match").Should().Be("Nothing matches your filters."));

        // In NSFW mode it is the filters alone.
        await Switch(cut, ContentMode.Nsfw);
        await Type(cut, "zebra");
        Eventually(cut, () => cut.FindAll(".sgrid").Should().BeEmpty());
        Eventually(cut, () => Docked.Session!.EmptyText.Should().Be("Nothing matches your filters."));
    }

    [Fact]
    public async Task WhenSfwModeAloneHidesTheLast_TheViewerSaysItsOwnSentence()
    {
        _marks.Rate(_fixture.Picture("other.png", minutes: 1), "explicit");
        _fixture.Picture("a.png");
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderWithTiles(1);
        Do(cut, () => cut.Find(".sgrid-tile").DoubleClick());
        Eventually(cut, () => Docked.Session.Should().NotBeNull());

        await cut.InvokeAsync(() => Session.MarkAsync(Session.View!.Shown, true));

        Eventually(cut, () => Docked.Session!.Items.Should().BeEmpty());
        Docked.Session!.EmptyText.Should().BeNull("the viewer says that SFW mode shows nothing");
        Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session)).Find(".viewer-empty").TextContent.Should().Be("Nothing to show in SFW mode");
    }

    // The library goes away under an open viewer: SFW mode shows nothing then, whatever the filters say.
    [Fact]
    public async Task WhenNobodyCanTellWhatIsNsfw_TheViewerBlamesNoFilter()
    {
        var cut = RenderWithTheLastOpen(ContentMode.Sfw, GalleryViewSetting.Default with { Date = GalleryDateRange.Last10Days, IncludeSubFolders = false });

        await cut.InvokeAsync(() => _database.SetStatus(DatabaseStatus.Unavailable, "The disk is asleep."));

        Eventually(cut, () => Docked.Session!.Items.Should().BeEmpty());
        (Docked.Session!.EmptyText, Docked.Session.HiddenNote).Should().Be((null, null));
        Eventually(cut, () => Note(cut, ".ga-no-library").Should().NotBeNull());
    }

    // The session works on while the page draws: the headings are those of the list the grid was given.
    [Fact]
    public async Task TheHeadings_AreThoseOfTheListTheGridWasGiven()
    {
        var cut = RenderEight();
        Choose(cut, "ga-group", "Day");
        Eventually(cut, () => Headings(cut).Should().HaveCount(7));
        var grid = cut.FindComponent<SelectableGrid<GalleryItem>>().Instance;
        var today = Session.View!.Shown[0];

        await cut.InvokeAsync(() =>
        {
            // On the page's dispatcher, so it cannot draw meanwhile.
            Session.ChooseAsync(Session.Choices with { Group = GalleryGrouping.Year }).Wait(TimeSpan.FromSeconds(10)).Should().BeTrue();
            Session.View!.Groups[today].Heading.Should().Be("2026 · 6");
            (grid.HeadingBefore!(today), grid.GroupKeyBefore!(today)).Should().Be(("Today · 1", "Today"));
        });

        Eventually(cut, () => Headings(cut).First().Should().Be("2026 · 6"));
    }

    [Fact]
    public async Task NothingIsArrangedInARender()
    {
        var cut = RenderEight();
        Choose(cut, "ga-group", "Day");
        Eventually(cut, () => Headings(cut).Should().HaveCount(7));
        await DrawAll(cut);
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        var arrangements = Session.Arrangements;
        var page = cut.FindComponent<GalleryPage>();
        var renders = page.RenderCount;

        SelectTile(cut, 1, 1);
        SelectTile(cut, 2, 2, ctrl: true);
        ChooseLayout(cut, "Grid");
        Slide(cut, 300);
        await Refreshed(cut);
        page.Render();

        page.RenderCount.Should().BeGreaterThan(renders + 4);
        Session.Arrangements.Should().Be(arrangements);
    }

    [Fact]
    public async Task ThePlace_BelongsToOneArrangement_ButNotToATileSize()
    {
        var cut = RenderEight();
        IEnumerable<object?> Places() => JSInterop.Invocations["dnShell.keepScroll"].Select(i => i.Arguments[2]);
        await Wait.Until(() => Places().Count() == 1, "the 1. place");

        Slide(cut, 300);
        SelectTile(cut, 0, 1);
        Places().Should().HaveCount(1, "the same pictures stay in view");

        Choose(cut, "ga-sort", "NameAToZ");
        await Wait.Until(() => Places().Count() == 2, "the 2. place");
        Choose(cut, "ga-group", "Year");
        await Wait.Until(() => Places().Count() == 3, "the 3. place");
        await Type(cut, "o");
        await Wait.Until(() => Places().Count() == 4, "the 4. place");
        Choose(cut, "ga-kinds", "Pictures");
        await Wait.Until(() => Places().Count() == 5, "the 5. place");
        Choose(cut, "ga-date", "ThisYear");
        await Wait.Until(() => Places().Count() == 6, "the 6. place");
        Choose(cut, "ga-sub-folders", false);
        await Wait.Until(() => Places().Count() == 7, "the 7. place");
        await cut.InvokeAsync(() => Session.FavoriteAsync([.. Session.View!.Shown], true));
        Choose(cut, "ga-favorites-only", true);
        await Wait.Until(() => Places().Count() == 8, "the 8. place");
        Places().Should().OnlyHaveUniqueItems();
        JSInterop.Invocations["dnShell.keepScroll"].Should().OnlyContain(i => Equals(i.Arguments[1], "gallery"));
    }

    // ---------- the box ----------

    [Fact]
    public async Task ThePage_RegistersForTheBox_ReadsNothingForAText_AndForgetsIt()
    {
        var cut = RenderEight();
        Search.Narrows.Should().Be(SearchKind.Gallery);
        SearchKinds.Placeholder(SearchKind.Gallery).Should().Be("Search your gallery…");
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        var (loads, reads) = (_settings.LoadCalls, _marks.Reads);

        await Type(cut, "OLD");
        Eventually(cut, () => Names(cut).Should().Equal("old video.mp4", "old.png", "older.png"));
        Note(cut, ".search-note").Should().Be("3 of 8 files match \"OLD\" · Clear search");
        (_settings.LoadCalls, _marks.Reads, _settings.SavedGalleryViews.Count).Should().Be((loads, reads, 0));
        Press(cut, ".search-note button");
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(8));

        await Type(cut, "old");
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(3));
        await DisposeComponentsAsync();
        Search.Narrows.Should().BeNull();
        Session.Search.Should().BeEmpty("the box is empty when the page is opened again");

        // On the dispatcher: bunit only posts the event to it, and the page's last work may still be there (review round 1 of #79).
        await Renderer.Dispatcher.InvokeAsync(() => Services.GetRequiredService<NavigationManager>().NavigateTo("lora-viewer"));
        Search.Text.Should().BeEmpty();
        RenderWithTiles(8).FindAll(".search-note").Should().BeEmpty();
    }

    // The box empties for the next page before this one goes: that is no search of the user's.
    [Fact]
    public async Task ANavigationAway_DoesNotShowEverythingOnce()
    {
        var cut = RenderEight();
        await Type(cut, "old");
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(3));

        await cut.InvokeAsync(() => Services.GetRequiredService<NavigationManager>().NavigateTo("lora-viewer"));

        Search.Text.Should().BeEmpty();
        Session.Search.Should().Be("old");
    }

    [Fact]
    public void ATextFromAnotherPage_NarrowsTheFirstView()
    {
        EightFiles();
        Services.GetRequiredService<NavigationManager>().NavigateTo("lora-viewer");
        _ = Search.Path;
        Search.Open("gallery", "old");

        var cut = RenderWithTiles(3);

        Names(cut).Should().Equal("old video.mp4", "old.png", "older.png");
        Session.Arrangements.Should().BeLessThan(4);
    }

    // Review round 1 of #76: the page had been open before, and drew everything it had shown then until the text was worked in.
    [Fact]
    public async Task ATextFromAnotherPage_ToAGalleryThatWasOpenBefore_ShowsNoOtherTile()
    {
        RenderEight();
        await DisposeComponentsAsync();
        await Renderer.Dispatcher.InvokeAsync(() =>
        {
            Services.GetRequiredService<NavigationManager>().NavigateTo("lora-viewer");
            _ = Search.Path;
            Search.Open("gallery", "old");
        });
        using var hold = _clock.Hold = new ManualResetEventSlim();

        var cut = RenderPage();
        var seen = new HashSet<string?>();
        cut.OnMarkupUpdated += (_, _) => seen.UnionWith(Names(cut));

        cut.Find(".ga-waiting").TextContent.Should().Be("Reading your gallery");
        cut.FindAll(".sgrid, .ga-tools, .search-note, .ga-count").Should().BeEmpty();
        hold.Set();
        Eventually(cut, () => Names(cut).Should().Equal("old video.mp4", "old.png", "older.png"));
        seen.Should().BeSubsetOf(["old video.mp4", "old.png", "older.png"]);
        Note(cut, ".ga-count").Should().Be("2 pictures · 1 video");
    }

    [Fact]
    public async Task TypingLater_KeepsTheGrid_WhileItIsWorkedOut()
    {
        var cut = RenderEight();
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        using var hold = _clock.Hold = new ManualResetEventSlim();

        await cut.InvokeAsync(() => Search.SetText("old"));
        cut.FindComponent<GalleryPage>().Render(); // a click, or the end of a look

        Session.Search.Should().Be("old");
        cut.FindAll(".sgrid-tile").Should().HaveCount(8);
        cut.FindAll(".ga-waiting").Should().BeEmpty();
        hold.Set();
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(3));
    }

    // ---------- the viewer ----------

    [Fact]
    public async Task ADoubleClick_OpensTheViewer_WithTheFile_AndWhereItCanBeSent()
    {
        _fixture.Picture("a.png", minutes: 1, width: 10, height: 20);
        _fixture.Picture("b.png", minutes: 2, width: 30, height: 10);
        _settings.Settings = _settings.Settings with { GalleryLayout = GalleryLayout.Grid };
        var cut = RenderWithTiles(2);

        Do(cut, () => cut.FindAll(".sgrid-tile")[0].DoubleClick());
        Eventually(cut, () => Docked.Session.Should().NotBeNull());

        var session = Docked.Session!;
        session.Current!.Title.Should().Be("b.png");
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, session));
        var style = viewer.Find(".viewer-pic").GetAttribute("style");
        style.Should().Contain("aspect-ratio:3;", "its proportions were read before the viewer opened").And.Contain("?size=full");
        viewer.FindAll(".dest-btn").Should().ContainSingle().Which.TextContent.Should().Be("Send To… ▾", "to a dataset (#80) and to the comparer (#113)");
        viewer.FindAll(".viewer-delete").Should().HaveCount(1);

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
        Do(cut, () => cut.FindAll(".sgrid-tile")[0].DoubleClick());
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
        Do(cut, () => cut.FindAll(".sgrid-tile")[0].DoubleClick());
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
        Do(cut, () => cut.Find(".sgrid-tile").DoubleClick());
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
        Do(cut, () => cut.Find(".sgrid-tile").DoubleClick());
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));

        _settings.Settings = GalleryFixture.SettingsWith(_fixture.PathOf("gone"));
        await Refreshed(cut);

        Eventually(viewer, () => viewer.Find(".viewer-empty").TextContent.Should().Be(
            "There is nothing to show right now: some gallery folders could not be read."));
    }

    // ---------- how the open picture was made (#78) ----------

    private static string? Prompt(IRenderedComponent<ImageViewer> viewer) => viewer.FindAll("[data-gen='prompt'] .gen-value").SingleOrDefault()?.TextContent;

    [Fact]
    public async Task TheOpenPicture_ShowsHowItWasMade_AndAStepTheNextOnes()
    {
        _fixture.PictureMadeWith("a.png", "a red fox <lora:ink:0.7>\nNegative prompt: blurry\nSteps: 20, Sampler: Euler a, Seed: 5", minutes: 3, width: 30, height: 10);
        _fixture.PictureMadeWith("b.png", "a grey cat\nSteps: 8", minutes: 2);
        _fixture.Picture("c.png", minutes: 1);
        var reads = new System.Collections.Concurrent.ConcurrentQueue<string>();
        Session.GenerationOf = (path, _) =>
        {
            reads.Enqueue(Path.GetFileName(path));
            return GenerationDataReader.Read(path);
        };
        var cut = RenderWithTiles(3);
        reads.Should().BeEmpty("nobody has looked at a picture");

        var viewer = OpenViewer(cut, "a.png");
        Eventually(viewer, () => viewer.FindAll("[data-gen]").Select(r => r.QuerySelector(".gen-value")!.TextContent.Trim())
            .Should().Equal("a red fox", "blurry", "ink (0.70)", "Euler a", "20", "5", "30 × 10"));
        await Task.Delay(100); // whatever opening it still asks for
        reads.Should().Equal("a.png");

        await viewer.InvokeAsync(Docked.Session!.Next);
        Eventually(viewer, () => Prompt(viewer).Should().Be("a grey cat"));
        viewer.FindAll("[data-gen='negative'], [data-gen='loras']").Should().BeEmpty("those were the picture's before");

        await viewer.InvokeAsync(Docked.Session.Next);
        Eventually(viewer, () => viewer.Find(".gen-note").TextContent.Should().Be("No generation data in this file"));
        await viewer.InvokeAsync(Docked.Session.Previous);
        Eventually(viewer, () => Prompt(viewer).Should().Be("a grey cat"));
        reads.Should().Equal(["a.png", "b.png", "c.png"], "each once, when it is looked at");
    }

    [Fact]
    public async Task TheOpenPictureChangedOnTheDisk_ShowsHowTheNewOneWasMade()
    {
        _fixture.PictureMadeWith("a.png", "a red fox\nSteps: 20");
        var cut = RenderWithTiles(1);
        var viewer = OpenViewer(cut, "a.png");
        Eventually(viewer, () => Prompt(viewer).Should().Be("a red fox"));

        _fixture.PictureMadeWith("a.png", "a grey cat\nSteps: 8");
        await Refreshed(cut);

        Eventually(viewer, () => Prompt(viewer).Should().Be("a grey cat"));
    }

    [Fact]
    public async Task AFileThatCannotBeRead_SaysSo_WithoutItsFolder_UntilItIsFree()
    {
        var path = _fixture.PictureMadeWith("a.png", "a red fox\nSteps: 20");
        var cut = RenderWithTiles(1);
        IRenderedComponent<ImageViewer> viewer;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            viewer = OpenViewer(cut, "a.png");
            Eventually(viewer, () => viewer.Find(".gen-note").TextContent.Should().StartWith("The file could not be read: "));
            viewer.Markup.Should().NotContain(_fixture.Root);
            await Task.Delay(100);
            var draws = 0;
            Docked.Session!.Changed += () => Interlocked.Increment(ref draws);
            await Refreshed(cut);
            await Refreshed(cut);
            await Task.Delay(200);

            draws.Should().Be(0, "the same answer draws nothing");
        }

        // A read of the looks above may still be under way, and its answer counts for whoever asks meanwhile. The next look after it reads again.
        await Session.LoadGenerationAsync((GalleryItem)Docked.Session!.Current!, () => false);

        await Refreshed(cut);
        Eventually(viewer, () => Prompt(viewer).Should().Be("a red fox"));
    }

    // Review round 1: the picture was drawn as a square, and without its tags, for as long as its generation data was read.
    [Fact]
    public async Task ASlowReadOfHowItWasMade_HoldsBackNeitherTheSizeNorTheTags()
    {
        for (var i = 0; i < 9; i++) _fixture.Picture($"{i}.png", minutes: 20 - i, width: 30, height: 10);
        var last = Path.Combine(_fixture.Root, "8.png");
        _marks.Rate(last, "general");
        _marks.Tags[last] = [new GalleryTag("outdoor", 0.9)];
        using var slow = new ManualResetEventSlim();
        Session.GenerationOf = (path, _) =>
        {
            if (path == last) slow.Wait(PatientWaits.Hold);
            return GenerationDataReader.Read(path);
        };
        var sizeOf = Session.SizeOf;
        var isMeasured = false;
        Session.SizeOf = media => media.Path == last && !Volatile.Read(ref isMeasured) ? new PictureSize(null, false) : sizeOf(media);
        var cut = RenderWithTiles(9);
        var viewer = OpenViewer(cut, "0.png");
        Volatile.Write(ref isMeasured, true);

        await viewer.InvokeAsync(Docked.Session!.Last);

        Eventually(viewer, () => viewer.Find(".viewer-pic").GetAttribute("style").Should().Contain("aspect-ratio:3;"));
        Eventually(viewer, () => viewer.FindAll(".vc-tags .chip").Select(c => c.TextContent).Should().Equal("outdoor"));
        viewer.FindAll(".viewer-generation").Should().BeEmpty("that is still being read");
        slow.Set();
        Eventually(viewer, () => viewer.Find(".gen-note").TextContent.Should().Be("No generation data in this file"));
    }

    // Review round 1: 58 of 59 slow files were being read at once.
    [Fact]
    public async Task PicturesThatAreSteppedOver_AreNotRead_AndTheLastOneIs()
    {
        for (var i = 0; i < 51; i++) _fixture.PictureMadeWith($"{i:00}.png", $"picture {i:00}\nSteps: 20", minutes: 100 - i);
        using var hold = new ManualResetEventSlim();
        var started = 0;
        Session.GenerationOf = (path, _) =>
        {
            Interlocked.Increment(ref started);
            hold.Wait(PatientWaits.Hold);
            return GenerationDataReader.Read(path);
        };
        var cut = RenderWithTiles(51);
        var viewer = OpenViewer(cut, "00.png");
        await Wait.Until(() => Volatile.Read(ref started) == 1, "the first read");

        for (var i = 0; i < 50; i++) await viewer.InvokeAsync(Docked.Session!.Next);
        await Task.Delay(100);
        started.Should().Be(1, "one after the other");
        hold.Set();

        Eventually(viewer, () => Prompt(viewer).Should().Be("picture 50"));
        started.Should().BeLessThanOrEqualTo(3);
    }

    // Review round 3: an ordinary picture that a sleeping disk held back for 3 seconds was said to be unreadable for good.
    [Fact]
    public async Task APictureThatTakesLongerThanAnyoneWaits_ShowsItsDataWhenItComes_WithNobodyTouchingThePage()
    {
        _fixture.PictureMadeWith("a.png", "a red fox\nSteps: 20", minutes: 2);
        _fixture.PictureMadeWith("b.png", "a grey cat\nSteps: 8", minutes: 1);
        using var disk = new ManualResetEventSlim();
        var timed = new TimedReads(4);
        var opened = new System.Collections.Concurrent.ConcurrentQueue<string>();
        Session.GenerationOf = (path, late) =>
        {
            var isSlow = path.EndsWith("a.png", StringComparison.Ordinal);
            return timed.Run(() =>
            {
                opened.Enqueue(Path.GetFileName(path));
                if (isSlow) disk.Wait(PatientWaits.Hold);
                return GenerationDataReader.Read(path);
            }, isSlow ? TimeSpan.FromMilliseconds(200) : TimeSpan.FromSeconds(20), late);
        };
        var cut = RenderWithTiles(2);
        var viewer = OpenViewer(cut, "a.png");
        Eventually(viewer, () => viewer.Find(".gen-note").TextContent.Should().Be("The generation data in this file could not be read."));

        // Away and back: it is still being read.
        await viewer.InvokeAsync(Docked.Session!.Next);
        Eventually(viewer, () => Prompt(viewer).Should().Be("a grey cat"));
        await viewer.InvokeAsync(Docked.Session.Previous);
        Eventually(viewer, () => viewer.FindAll(".gen-note").Should().HaveCount(1));

        disk.Set();

        Eventually(viewer, () => Prompt(viewer).Should().Be("a red fox"));
        opened.Should().Equal("a.png", "b.png");
    }

    // The last round: 25 reads and 25 draws in 3 seconds, with nobody touching the page.
    [Fact]
    public async Task ReasonsThatTakeTurns_DoNotKeepThePageReading_AndDataIsStillShownByItself()
    {
        _fixture.Picture("a.png", minutes: 2);
        _fixture.Picture("b.png", minutes: 1);
        var late = new System.Collections.Concurrent.ConcurrentQueue<Action<GenerationRead>>();
        var reads = 0;
        Session.GenerationOf = (path, take) =>
        {
            if (!path.EndsWith("a.png", StringComparison.Ordinal)) return GenerationDataReader.Read(path);

            Interlocked.Increment(ref reads);
            late.Enqueue(take);
            return new GenerationRead(new ImageRecipeData(), null, GenerationReadState.TookTooLong, "It takes long.");
        };
        var cut = RenderWithTiles(2);
        var viewer = OpenViewer(cut, "a.png");

        // Answers every read that starts, with another reason each time, until none starts any more.
        async Task AnswerAll()
        {
            for (var quiet = 0; quiet < 10 && reads < 20; quiet++)
            {
                await Task.Delay(30);
                if (!late.TryDequeue(out var take)) continue;
                take(new GenerationRead(new ImageRecipeData(), null, GenerationReadState.NotReadable, reads % 2 == 0 ? "B" : "A", IsFileFault: true));
                quiet = 0;
            }
        }

        await AnswerAll();
        reads.Should().Be(2, "the look, and the one the page asks for when it hears of the first reason; the second reason is no news");
        Eventually(viewer, () => viewer.Find(".gen-note").TextContent.Should().StartWith("The file could not be read: "));

        // The next look tries once more, and what comes then is shown.
        await viewer.InvokeAsync(Docked.Session!.Next);
        Eventually(viewer, () => viewer.Find(".gen-note").TextContent.Should().Be("No generation data in this file"));
        await viewer.InvokeAsync(Docked.Session.Previous);
        await Wait.Until(() => !late.IsEmpty, "the third read");
        await Task.Delay(100);
        reads.Should().Be(3);
        late.TryDequeue(out var last).Should().BeTrue();
        await Task.Run(() => last!(new GenerationRead(new ImageRecipeData { Prompt = "a red fox" }, null, GenerationReadState.Read, null)));

        Eventually(viewer, () => Prompt(viewer).Should().Be("a red fox"));
    }

    // Review round 2: a drive that does not answer held up every picture after it.
    [Fact]
    public async Task ANeighbourWhoseDriveDoesNotAnswer_HoldsBackNothingOfTheOpenPicture()
    {
        _fixture.Picture("a.png", minutes: 3, width: 30, height: 10);
        var middle = _fixture.PictureMadeWith("b.png", "a grey cat\nSteps: 8", minutes: 2, width: 30, height: 10);
        var dead = _fixture.Picture("c.png", minutes: 1);
        using var never = new ManualResetEventSlim();
        using var measured = new ManualResetEventSlim();
        var (sizeOf, isOpen) = (Session.SizeOf, false);
        Session.SizeOf = media =>
        {
            if (Volatile.Read(ref isOpen) && media.Path == dead) never.Wait(PatientWaits.Hold);
            if (Volatile.Read(ref isOpen) && media.Path == middle) measured.Wait(PatientWaits.Hold);
            return Volatile.Read(ref isOpen) || media.Path == Path.Combine(_fixture.Root, "a.png") ? sizeOf(media) : new PictureSize(null, false);
        };
        var cut = RenderWithTiles(3);
        var viewer = OpenViewer(cut, "a.png");
        await Task.Delay(100); // whatever opening it still asks for
        Volatile.Write(ref isOpen, true);

        await viewer.InvokeAsync(Docked.Session!.Next);

        Eventually(viewer, () => Prompt(viewer).Should().Be("a grey cat"));
        viewer.FindAll("[data-gen='size']").Should().BeEmpty("its size takes longer, and that is not waited for");
        measured.Set();
        Eventually(viewer, () => viewer.Find("[data-gen='size'] .gen-value").TextContent.Should().Be("30 × 10"));
        never.Set();
    }

    // The question the page asks right before a read: a viewer that was closed meanwhile wants nothing.
    [Fact]
    public async Task AfterTheViewerWasClosed_NothingIsReadForIt()
    {
        _fixture.Picture("a.png", minutes: 2);
        _fixture.Picture("b.png", minutes: 1);
        using var hold = new ManualResetEventSlim();
        var reads = new System.Collections.Concurrent.ConcurrentQueue<string>();
        Session.GenerationOf = (path, _) =>
        {
            reads.Enqueue(Path.GetFileName(path));
            hold.Wait(PatientWaits.Hold);
            return GenerationDataReader.Read(path);
        };
        var cut = RenderWithTiles(2);
        var viewer = OpenViewer(cut, "a.png");
        await Wait.Until(() => reads.Count == 1, "the first read");
        await viewer.InvokeAsync(Docked.Session!.Next);
        await Task.Delay(100); // the read of the second waits

        await viewer.InvokeAsync(Docked.Session!.Close);
        hold.Set();
        await Task.Delay(200);

        reads.Should().Equal("a.png");
    }

    // What the user marks NSFW is gone with everything that was said of it.
    [Fact]
    public async Task InSfwMode_ThePromptOfAHiddenPicture_IsNotOnTheScreen()
    {
        _fixture.PictureMadeWith("a.png", "secret words\nSteps: 20", minutes: 2);
        _marks.Rate(_fixture.PictureMadeWith("b.png", "a grey cat\nSteps: 8", minutes: 1), "general");
        var cut = RenderWithTiles(2);
        var viewer = OpenViewer(cut, "a.png");
        Eventually(viewer, () => Prompt(viewer).Should().Be("secret words"));
        await cut.InvokeAsync(() => Session.MarkAsync([Session.View!.Items[0]], true));

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        Eventually(viewer, () => Prompt(viewer).Should().Be("a grey cat"));
        viewer.Markup.Should().NotContain("secret words");
    }

    // ---------- a blurred picture in the viewer (#89) ----------

    /// <summary>Three pictures nobody has checked, newest first, with their settings texts, in SFW mode. The files read for those are noted.</summary>
    private (IRenderedComponent<IComponent> Cut, System.Collections.Concurrent.ConcurrentQueue<string> Reads) RenderThreeUnchecked()
    {
        _fixture.PictureMadeWith("a.png", "a red fox\nSteps: 20", minutes: 3);
        _fixture.PictureMadeWith("b.png", "a grey cat\nSteps: 8", minutes: 2);
        _fixture.PictureMadeWith("c.png", "a white owl\nSteps: 9", minutes: 1);
        _mode.Mode = ContentMode.Sfw;
        var reads = new System.Collections.Concurrent.ConcurrentQueue<string>();
        Session.GenerationOf = (path, _) =>
        {
            reads.Enqueue(Path.GetFileName(path));
            return GenerationDataReader.Read(path);
        };
        return (RenderWithTiles(3), reads);
    }

    private static bool IsBlurredIn(IRenderedComponent<ImageViewer> viewer)
    {
        var isBlurred = viewer.FindAll(".viewer-blur").Count == 1;
        viewer.FindAll(".viewer-show").Should().HaveCount(isBlurred ? 1 : 0);
        return isBlurred;
    }

    [Fact]
    public async Task ABlurredPicture_InTheViewer_IsShownOnAClick_AndOnlyThenIsReadHowItWasMade()
    {
        var (cut, reads) = RenderThreeUnchecked();
        var viewer = OpenViewer(cut, "a.png");
        await Task.Delay(100); // whatever opening it still asks for
        IsBlurredIn(viewer).Should().BeTrue();
        viewer.Find(".gen-note").TextContent.Should().Be("Hidden while the picture is blurred.");
        viewer.Find(".vc-verdict").TextContent.Should().Be("Not checked");
        reads.Should().BeEmpty();

        Do(viewer, () => viewer.Find(".viewer-show").Click());

        Eventually(viewer, () => IsBlurredIn(viewer).Should().BeFalse());
        Eventually(viewer, () => Prompt(viewer).Should().Be("a red fox"));
        Eventually(cut, () => BlurredTiles(cut).Should().Equal(["b.png", "c.png"], "that picture alone, and its tile with it"));

        // The next one is another picture.
        await viewer.InvokeAsync(Docked.Session!.Next);
        Eventually(viewer, () => viewer.Find(".viewer-title").TextContent.Should().Be("b.png"));
        IsBlurredIn(viewer).Should().BeTrue();
        viewer.Markup.Should().NotContain("a red fox").And.NotContain("a grey cat");
        await Task.Delay(100);
        reads.Should().Equal("a.png");

        await viewer.InvokeAsync(Docked.Session.Previous);
        Eventually(viewer, () => Prompt(viewer).Should().Be("a red fox"));
        IsBlurredIn(viewer).Should().BeFalse();
    }

    [Fact]
    public async Task ShowPicture_WaitsForNoFile_AndABlurredPictureKeepsTheViewerQuiet()
    {
        var (cut, _) = RenderThreeUnchecked();
        using var hold = new ManualResetEventSlim();
        var read = Session.GenerationOf;
        Session.GenerationOf = (path, late) =>
        {
            hold.Wait(PatientWaits.Hold);
            return read(path, late);
        };
        var viewer = OpenViewer(cut, "a.png");
        await Task.Delay(100); // whatever opening it still asks for
        var renders = viewer.RenderCount;
        await Task.Delay(200);
        viewer.RenderCount.Should().Be(renders, "nothing is new");

        Do(viewer, () => viewer.Find(".viewer-show").Click());
        Eventually(viewer, () => IsBlurredIn(viewer).Should().BeFalse());
        hold.IsSet.Should().BeFalse("how it was made is still being read");
        viewer.FindAll(".viewer-generation").Should().BeEmpty();

        hold.Set();
        Eventually(viewer, () => Prompt(viewer).Should().Be("a red fox"));
    }

    [Fact]
    public async Task ShowPicture_RightAfterAnotherPictureCame_IsNotTaken()
    {
        var (cut, _) = RenderThreeUnchecked();
        var viewer = OpenViewer(cut, "a.png");
        await viewer.InvokeAsync(Docked.Session!.Next);
        Eventually(viewer, () => viewer.Find(".viewer-title").TextContent.Should().Be("b.png"));

        Do(viewer, () => viewer.Find(".viewer-show").Click());
        await Task.Delay(50);
        IsBlurredIn(viewer).Should().BeTrue();

        _clock.Advance(TimeSpan.FromMilliseconds(400));
        Do(viewer, () => viewer.Find(".viewer-show").Click());
        Eventually(viewer, () => IsBlurredIn(viewer).Should().BeFalse());
    }

    [Fact]
    public void InTheViewer_SafeEndsTheBlur_AndKeepsThePicture_AndNsfwMovesOn()
    {
        var (cut, _) = RenderThreeUnchecked();
        var viewer = OpenViewer(cut, "a.png");

        Do(viewer, () => viewer.FindAll(".vc-mark button").Single(b => b.TextContent == "Safe").Click());
        Eventually(viewer, () => IsBlurredIn(viewer).Should().BeFalse());
        viewer.Find(".viewer-title").TextContent.Should().Be("a.png");
        Eventually(viewer, () => Prompt(viewer).Should().Be("a red fox"));
        Eventually(cut, () => BlurredTiles(cut).Should().Equal("b.png", "c.png"));

        Do(viewer, () => viewer.FindAll(".vc-mark button").Single(b => b.TextContent == "NSFW").Click());
        Eventually(viewer, () => viewer.Find(".viewer-title").TextContent.Should().Be("b.png"));
        IsBlurredIn(viewer).Should().BeTrue();
        viewer.Markup.Should().NotContain("a red fox");
        Eventually(cut, () => Names(cut).Should().Equal("b.png", "c.png"));
    }

    // The headless check of #89: with the mark it was no longer "not checked", so its file was read before the viewer moved on, and
    // nothing kept it from being drawn sharp.
    [Fact]
    public async Task InTheViewer_ABlurredPictureMarkedNsfw_IsNeverDrawnSharp_NorRead()
    {
        var (cut, reads) = RenderThreeUnchecked();
        var viewer = OpenViewer(cut, "a.png");
        var drawnSharp = 0;
        viewer.OnMarkupUpdated += (_, _) =>
        {
            if (viewer.Find(".viewer-title").TextContent == "a.png" && viewer.FindAll(".viewer-blur").Count == 0) drawnSharp++;
        };

        Do(viewer, () => viewer.FindAll(".vc-mark button").Single(b => b.TextContent == "NSFW").Click());
        Eventually(viewer, () => viewer.Find(".viewer-title").TextContent.Should().Be("b.png"));
        await Task.Delay(100);

        drawnSharp.Should().Be(0);
        reads.Should().BeEmpty();
        IsBlurredIn(viewer).Should().BeTrue();
    }

    // What NSFW mode read stays known, and is not drawn.
    [Fact]
    public async Task ASwitchToSfwMode_BlursTheOpenPicture_AndHidesHowItWasMade()
    {
        var (cut, reads) = RenderThreeUnchecked();
        await Switch(cut, ContentMode.Nsfw);
        var viewer = OpenViewer(cut, "a.png");
        Eventually(viewer, () => Prompt(viewer).Should().Be("a red fox"));
        IsBlurredIn(viewer).Should().BeFalse();

        await Switch(cut, ContentMode.Sfw);
        Eventually(viewer, () => IsBlurredIn(viewer).Should().BeTrue());
        viewer.Markup.Should().NotContain("a red fox");
        viewer.Find(".viewer-title").TextContent.Should().Be("a.png");

        await cut.InvokeAsync(() => cut.Find(".ga-unblur-all").Click());
        Eventually(viewer, () => Prompt(viewer).Should().Be("a red fox"));
        Eventually(cut, () => BlurredTiles(cut).Should().BeEmpty());
        IsBlurredIn(viewer).Should().BeFalse();
        reads.Should().Equal("a.png");
    }

    [Fact]
    public async Task AReadThatWaits_IsDropped_WhenItsPictureIsBlurredMeanwhile()
    {
        var (cut, reads) = RenderThreeUnchecked();
        await Switch(cut, ContentMode.Nsfw);
        using var hold = new ManualResetEventSlim();
        var read = Session.GenerationOf;
        Session.GenerationOf = (path, late) =>
        {
            var answer = read(path, late);
            hold.Wait(PatientWaits.Hold);
            return answer;
        };
        var viewer = OpenViewer(cut, "a.png");
        await Wait.Until(() => reads.Count == 1, "the first read");
        await viewer.InvokeAsync(Docked.Session!.Next);

        await Switch(cut, ContentMode.Sfw);
        Eventually(viewer, () => IsBlurredIn(viewer).Should().BeTrue());
        hold.Set();
        await Task.Delay(100);

        reads.Should().Equal(["a.png"], "b.png is blurred by now");
    }

    [Fact]
    public void ABlurredVideo_InTheViewer_HasNoVideoUntilItIsAskedFor()
    {
        var cut = RenderFiveInSfwMode();
        var viewer = OpenViewer(cut, "clip.mp4");

        viewer.FindAll("video").Should().BeEmpty();
        viewer.Find(".viewer-show").TextContent.Should().Be("Show video");

        Do(viewer, () => viewer.Find(".viewer-show").Click());
        Eventually(viewer, () => viewer.FindAll("video.viewer-video").Should().HaveCount(1));
    }

    // ---------- a picture that is saved over while it is listed (#89, after review round 1) ----------

    /// <summary>"a.png" was rated safe, and is another picture on the disk by now, with a prompt of its own. No look has seen it.</summary>
    private IRenderedComponent<IComponent> RenderSafeAndSaveOver(ContentMode mode)
    {
        _marks.Rate(_fixture.PictureMadeWith("a.png", "a red fox\nSteps: 20", minutes: 2), "general");
        _fixture.Picture("b.png", minutes: 1);
        _mode.Mode = mode;
        var cut = RenderWithTiles(2);
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        Eventually(cut, () => Session.View!.Knowledge.IsKnown.Should().BeTrue());
        _fixture.PictureMadeWith("a.png", "secret words\nSteps: 8", minutes: 2, width: 30, height: 10);
        return cut;
    }

    // Review round 2 of #89: the size of the new file is not taken, and the grid never asked again. The tile stayed a square.
    [Fact]
    public async Task APictureThatWasSavedOverBeforeItsTileWasDrawn_GetsItsShapeWithTheNextLook()
    {
        _fixture.Picture("a.png", minutes: 2);
        _fixture.Picture("b.png", minutes: 1);
        var read = Session.SizeOf;
        var isDone = 0;
        Session.SizeOf = m =>
        {
            if (m.Name == "a.png" && Interlocked.Exchange(ref isDone, 1) == 0) _fixture.Picture("a.png", minutes: 2, width: 40, height: 10);
            return read(m);
        };
        var cut = RenderWithTiles(2);
        string? Shape() => cut.FindAll(".sgrid-tile")[0].GetAttribute("style");
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        Shape().Should().Contain("width:180px;height:180px");

        await Refreshed(cut);

        Eventually(cut, () => Shape().Should().Contain("width:720px;height:180px"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InSfwMode_ThePromptOfAPictureThatWasSavedOver_IsNowhere(bool isLate)
    {
        var cut = RenderSafeAndSaveOver(ContentMode.Sfw);
        var lates = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        if (isLate)
        {
            Session.GenerationOf = (path, late) =>
            {
                lates.Enqueue(() => late(GenerationDataReader.Read(path)));
                return new GenerationRead(new ImageRecipeData(), null, GenerationReadState.TookTooLong, "It takes too long.");
            };
        }

        // The look that follows is held, so what is on screen before it can be seen.
        _hold = new ManualResetEventSlim();
        var viewer = OpenViewer(cut, "a.png");
        var secret = 0;
        viewer.OnMarkupUpdated += (_, _) => { if (viewer.Markup.Contains("secret words", StringComparison.Ordinal)) secret++; };
        if (isLate)
        {
            await Wait.Until(() => !lates.IsEmpty, "the read that takes too long");
            await Task.Run(() => { while (lates.TryDequeue(out var late)) late(); });
        }

        await Wait.Until(() => _list.IsReading, "the look nobody asked for");
        await Task.Delay(100);
        viewer.Markup.Should().NotContain("secret words");
        viewer.FindAll("[data-gen], .copy").Should().BeEmpty();
        Item("a.png").IsBlurred.Should().BeFalse("nobody has looked yet");

        _hold.Set();
        Eventually(viewer, () => IsBlurredIn(viewer).Should().BeTrue());
        await Task.Delay(100);
        while (lates.TryDequeue(out var late)) await Task.Run(late);
        viewer.Find(".gen-note").TextContent.Should().Be("Hidden while the picture is blurred.");
        (viewer.Markup.Contains("secret words", StringComparison.Ordinal), secret).Should().Be((false, 0));
        viewer.Find(".viewer-title").TextContent.Should().Be("a.png");
    }

    [Fact]
    public async Task InNsfwMode_APictureThatWasSavedOver_ShowsItsDataAfterTheLook_NotBefore()
    {
        var cut = RenderSafeAndSaveOver(ContentMode.Nsfw);
        _hold = new ManualResetEventSlim();
        var viewer = OpenViewer(cut, "a.png");
        await Wait.Until(() => _list.IsReading, "the look nobody asked for");
        await Task.Delay(100);
        viewer.FindAll(".viewer-generation").Should().BeEmpty("the data on the disk is not of the picture that is listed");

        _hold.Set();

        Eventually(viewer, () => Prompt(viewer).Should().Be("secret words"));
        // Its size is read apart from its data, and may come later.
        Eventually(viewer, () => viewer.Find("[data-gen='size'] .gen-value").TextContent.Should().Be("30 × 10"));
    }

    // What a picture that was stepped over says is not the open picture's.
    [Fact]
    public async Task AReadThatEndsAfterTheStep_IsNotShownForTheNextPicture()
    {
        _fixture.PictureMadeWith("a.png", "a red fox\nSteps: 20", minutes: 2);
        _fixture.PictureMadeWith("b.png", "a grey cat\nSteps: 8", minutes: 1);
        var started = 0;
        using var slow = new ManualResetEventSlim();
        Session.GenerationOf = (path, _) =>
        {
            Interlocked.Increment(ref started);
            if (path.EndsWith("a.png", StringComparison.Ordinal)) slow.Wait(PatientWaits.Hold);
            return GenerationDataReader.Read(path);
        };
        var cut = RenderWithTiles(2);
        var viewer = OpenViewer(cut, "a.png");
        viewer.FindAll(".viewer-generation").Should().BeEmpty("not read yet");
        await Wait.Until(() => Volatile.Read(ref started) == 1, "the slow read");
        var prompts = new List<string?>();
        viewer.OnMarkupUpdated += (_, _) => prompts.Add(Prompt(viewer));

        await viewer.InvokeAsync(Docked.Session!.Next);
        slow.Set();

        Eventually(viewer, () => Prompt(viewer).Should().Be("a grey cat"));
        Session.View!.Items[0].Info!.Prompt.Should().Be("a red fox", "that one was read, too late");
        prompts.Should().NotContain("a red fox");
    }

    // Review round 3: a step to a picture that stays locked is drawn once.
    [Fact]
    public async Task AStepToAPictureThatStaysLocked_IsDrawnOnce_AndOnceMoreWithWhy()
    {
        _fixture.Picture("a.png", minutes: 2);
        using var locked = new FileStream(_fixture.Picture("b.png", minutes: 1), FileMode.Open, FileAccess.Read, FileShare.None);
        var cut = RenderWithTiles(2);
        Do(cut, () => cut.FindAll(".sgrid-tile")[0].DoubleClick());
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var session = Docked.Session!;
        await Task.Delay(100);
        var draws = 0;
        session.Changed += () => Interlocked.Increment(ref draws);

        session.Next();
        await Wait.Until(() => Session.View!.Items[1].Info is not null, "why it cannot be read");
        await Task.Delay(200);
        var drawn = Volatile.Read(ref draws);

        // The page goes while the file is still locked, so a rule that broke fails this test and does not run on.
        await DisposeComponentsAsync();
        drawn.Should().Be(2, "the step, and why the file could not be read (#78)");
    }

    // Review round 3: opening it again draws nothing, so it must not count as drawn with what is known by then.
    [Fact]
    public async Task ThePictureThatIsOpen_OpenedAgain_GetsItsProportions()
    {
        _fixture.Picture("a.png");
        var free = false;
        Session.SizeOf = _ => Volatile.Read(ref free) ? new PictureSize((30, 10), true) : new PictureSize(null, false);
        var cut = RenderWithTiles(1);
        Do(cut, () => cut.Find(".sgrid-tile").DoubleClick());
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Docked.Session!));
        await Task.Delay(100); // whatever opening it still asks for
        viewer.Find(".viewer-pic").GetAttribute("style").Should().Contain("aspect-ratio:1;");

        Volatile.Write(ref free, true);
        Do(cut, () => cut.Find(".sgrid-tile").DoubleClick());

        Eventually(viewer, () => viewer.Find(".viewer-pic").GetAttribute("style").Should().Contain("aspect-ratio:3;"));
    }

    // Review round 3: the end of a look waited for the size of the open picture, which had changed.
    [Fact]
    public async Task TheEndOfALook_IsDrawn_BeforeTheOpenPictureIsMeasured()
    {
        _fixture.Picture("a.png", minutes: 1);
        var cut = RenderWithTiles(1);
        Do(cut, () => cut.Find(".sgrid-tile").DoubleClick());
        Eventually(cut, () => Docked.Session.Should().NotBeNull());
        using var measured = new ManualResetEventSlim();
        Session.SizeOf = _ =>
        {
            measured.Wait(PatientWaits.Hold);
            return new PictureSize((3, 1), true);
        };

        _fixture.Picture("a.png", minutes: 1, width: 30, height: 10);
        _fixture.Picture("b.png", minutes: 2);
        try
        {
            await _list.RefreshAsync();

            Eventually(cut, () => cut.Find(".ga-count").TextContent.Should().Be("2 pictures"));
        }
        finally
        {
            measured.Set();
        }
    }

    // A picture that cannot be measured is drawn as it is: asking for it forever would draw the viewer forever.
    [Fact]
    public async Task APictureThatStaysLocked_DoesNotKeepTheViewerBusy()
    {
        var path = _fixture.Picture("a.png", width: 30, height: 10);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var cut = RenderWithTiles(1);
            Do(cut, () => cut.Find(".sgrid-tile").DoubleClick());
            Eventually(cut, () => Docked.Session.Should().NotBeNull());
            await Wait.Until(() => Session.View!.Items[0].Info is not null, "why it cannot be read");
            await Task.Delay(100); // drawn with it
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
        Do(cut, () => cut.FindAll(".sgrid-tile")[1].DoubleClick());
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
