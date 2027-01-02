using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Electron.Components.Console;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Console;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Console;

/// <summary>The Unified Console's drawer and its place in the footer (#99).</summary>
public sealed class ConsoleDrawerTests : BunitContext
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 13, 2, 11, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"dn-studio-drawer-{Guid.NewGuid():N}");
    private readonly StudioLog _log = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly FakeClipboard _clipboard = new();
    private readonly FakeDesktopShell _desktop = new();
    private readonly ManualClock _clock = new(Now);
    private readonly ConsolePanelState _panel = new();

    public ConsoleDrawerTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_log);
        Services.AddSingleton(new LogFile(_log, new LogSecrets(), _folder, TimeProvider.System));
        Services.AddSingleton(_panel);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton<IClipboard>(_clipboard);
        Services.AddSingleton<IDesktopShell>(_desktop);
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddSingleton(NoInstallations.It);
        Services.AddSingleton(new WindowFocus());
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private void Add(LineLevel level, string message, string? detail = null) => _log.Add(Now, level, "GalleryList", message, detail);

    private static IEnumerable<string> Shown(IRenderedComponent<ConsoleDrawer> cut) => cut.FindAll(".con-msg").Select(e => e.TextContent);

    private static string Local(string format) => TimeZoneInfo.ConvertTime(Now, TimeZoneInfo.Local).ToString(format, System.Globalization.CultureInfo.InvariantCulture);

    // ---------- the rows ----------

    [Fact]
    public void ARow_HasTheLocalTimeTheLevelTheSourceAndTheMessage_TheNewestLast()
    {
        Add(LineLevel.Info, "one");
        Add(LineLevel.Warning, "two");
        Add(LineLevel.Error, "three");

        var cut = Render<ConsoleDrawer>();

        cut.FindAll(".con-line").Select(r => string.Join("|", r.QuerySelectorAll(".con-head > span").Select(s => s.TextContent))).Should().Equal(
            $"{Local("HH:mm:ss")}|INF|GalleryList|one", $"{Local("HH:mm:ss")}|WRN|GalleryList|two", $"{Local("HH:mm:ss")}|ERR|GalleryList|three");
        cut.FindAll(".con-line").Select(r => r.ClassList.Contains("wrn") ? "wrn" : r.ClassList.Contains("err") ? "err" : "").Should().Equal("", "wrn", "err");
        JSInterop.VerifyInvoke("dnShell.followEnd");
    }

    [Fact]
    public void WithoutALine_ItSaysSo_AndThereIsNothingToCopy()
    {
        var cut = Render<ConsoleDrawer>();
        cut.Find(".con-empty").TextContent.Should().Be("No lines.");
        cut.Find(".con-copy").HasAttribute("disabled").Should().BeTrue();

        Add(LineLevel.Debug, "hidden");
        _clock.Advance(RedrawLimit.Interval);

        cut.WaitForAssertion(() => cut.Find(".con-empty").TextContent.Should().Be("No lines at the levels that are switched on."));
    }

    [Fact]
    public void DetailsOpenUnderTheirRow_AndCloseAgain()
    {
        Add(LineLevel.Info, "without");
        Add(LineLevel.Error, "with", "X:\\one.png\nX:\\two.png");
        var cut = Render<ConsoleDrawer>();
        cut.FindAll(".con-more").Should().HaveCount(1);
        cut.FindAll(".con-detail").Should().BeEmpty();

        cut.Find(".con-more").Click();

        cut.FindAll(".con-line")[1].QuerySelector(".con-detail")!.TextContent.Should().Be("X:\\one.png\nX:\\two.png");
        cut.Find(".con-more").GetAttribute("aria-expanded").Should().Be("true");
        cut.Find(".con-more").Click();
        cut.FindAll(".con-detail").Should().BeEmpty();
    }

    [Fact]
    public void AtMostAThousandRowsAreDrawn_TheNewest_AndASentenceSaysHowManyMoreThereAre()
    {
        for (var i = 1; i <= 5000; i++) Add(LineLevel.Info, $"line {i}");
        var cut = Render<ConsoleDrawer>();

        Shown(cut).Should().HaveCount(1000).And.StartWith("line 4001").And.EndWith("line 5000");
        cut.Find(".con-older").TextContent.Should().Be("4,000 older lines are not shown here. An export holds them.");
    }

    [Fact]
    public void OneLineTooMany_IsOneLine()
    {
        for (var i = 1; i <= 1001; i++) Add(LineLevel.Info, "x");

        Render<ConsoleDrawer>().Find(".con-older").TextContent.Should().Be("1 older line is not shown here. An export holds it.");
    }

    // ---------- the levels ----------

    [Fact]
    public void Debug_IsOffAtFirst_AndEachLevelHasItsSwitch()
    {
        foreach (var level in Enum.GetValues<LineLevel>()) Add(level, level.ToString());
        var cut = Render<ConsoleDrawer>();
        cut.FindAll(".con-levels button").Select(b => (b.TextContent, b.GetAttribute("aria-pressed"))).Should().Equal(
            ("Debug", "false"), ("Info", "true"), ("Warnings", "true"), ("Errors", "true"));
        Shown(cut).Should().Equal("Info", "Warning", "Error");

        cut.FindAll(".con-levels button")[0].Click();
        cut.WaitForAssertion(() => Shown(cut).Should().Equal("Debug", "Info", "Warning", "Error"));
        cut.FindAll(".con-levels button")[2].Click();

        cut.WaitForAssertion(() => Shown(cut).Should().Equal("Debug", "Info", "Error"));
        cut.FindAll(".con-levels button")[2].GetAttribute("aria-pressed").Should().Be("false");
    }

    [Fact]
    public void Clear_EmptiesTheListAndTheCounts()
    {
        Add(LineLevel.Error, "one");
        var cut = Render<ConsoleDrawer>();

        cut.Find(".con-clear").Click();

        cut.FindAll(".con-line").Should().BeEmpty();
        (_log.Errors, _log.Lines.Count).Should().Be((0, 0));
    }

    // ---------- SFW mode ----------

    [Fact]
    public void InSfwMode_NoDetailIsAnywhereOnThePage_AndASentenceSaysWhere()
    {
        _mode.Mode = ContentMode.Sfw;
        Add(LineLevel.Error, "It failed.", @"X:\secret name.png");

        var cut = Render<ConsoleDrawer>();

        cut.Markup.Should().NotContain("secret").And.NotContain("Details</button>");
        cut.FindAll(".con-more").Should().BeEmpty();
        cut.Find(".con-sfw").TextContent.Should().Be("Details are hidden in SFW mode. They are in the log file and in an export.");
        Shown(cut).Should().Equal("It failed.");
    }

    [Fact]
    public async Task ASwitchToSfwMode_ClosesWhatIsOpen_AlsoForTheWayBack()
    {
        Add(LineLevel.Error, "It failed.", @"X:\secret name.png");
        var cut = Render<ConsoleDrawer>();
        cut.FindAll(".con-sfw").Should().BeEmpty();
        cut.Find(".con-more").Click();
        cut.Markup.Should().Contain("secret");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.Markup.Should().NotContain("secret", "at once, not with the next line");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.FindAll(".con-more").Should().HaveCount(1);
        cut.FindAll(".con-detail").Should().BeEmpty();
    }

    // The switch and the closing are two steps: between them a row may be drawn that still counts as open.
    [Fact]
    public void ARowThatIsStillOpen_ShowsNoDetailInSfwMode()
    {
        var line = new LogLine(1, Now, LineLevel.Error, "GalleryList", "It failed.", @"X:\secret name.png");

        var cut = Render<ConsoleRow>(p => p.Add(r => r.Line, line).Add(r => r.Zone, TimeZoneInfo.Utc).Add(r => r.IsOpen, true).Add(r => r.ShowDetails, false));

        cut.Markup.Should().Contain("It failed.").And.NotContain("secret").And.NotContain("details");
    }

    // ---------- copy ----------

    [Theory]
    [InlineData(ContentMode.Nsfw, true)]
    [InlineData(ContentMode.Sfw, false)]
    public void Copy_TakesTheLinesAsShown_TheDetailsOnlyInNsfwMode(ContentMode mode, bool withDetails)
    {
        _mode.Mode = mode;
        Add(LineLevel.Debug, "not shown");
        Add(LineLevel.Info, "one", @"X:\secret name.png");
        Add(LineLevel.Info, "two");
        var cut = Render<ConsoleDrawer>();

        cut.Find(".con-copy").Click();

        _clipboard.Copied.Should().ContainSingle().Which.ReplaceLineEndings("\n").Should().Be(
            $"{Local("yyyy-MM-dd HH:mm:ss")}.000 INF [GalleryList] one\n" + (withDetails ? "    X:\\secret name.png\n" : "")
            + $"{Local("yyyy-MM-dd HH:mm:ss")}.000 INF [GalleryList] two\n");
        cut.Find(".con-said").TextContent.Should().Be("2 lines copied");
    }

    [Fact]
    public void Copy_OfTooMuchForElectron_TakesTheNewestThatFit_AndSaysSo()
    {
        for (var i = 1; i <= 100; i++) Add(LineLevel.Info, $"line {i}", new string('ä', 15_000));
        var cut = Render<ConsoleDrawer>();

        cut.Find(".con-copy").Click();

        var text = _clipboard.Copied.Single();
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(text).Length.Should().BeLessThan(1_000_000);
        text.Should().Contain("line 100").And.NotContain("line 1\r").And.StartWith("2026");
        cut.Find(".con-said").TextContent.Should().Match("The newest * lines copied: more do not fit on the clipboard");
    }

    [Fact]
    public void Copy_ThatFails_SaysSo_AndTheWindowGoesOn()
    {
        Add(LineLevel.Info, "one");
        _clipboard.Error = new InvalidOperationException("the bridge is gone");
        var cut = Render<ConsoleDrawer>();

        cut.Find(".con-copy").Click();

        cut.Find(".con-said").TextContent.Should().Be("Not copied");
    }

    // ---------- export ----------

    // Also in SFW mode: an export is made on purpose, and the names are what a fault is found by.
    [Theory]
    [InlineData(ContentMode.Nsfw)]
    [InlineData(ContentMode.Sfw)]
    public async Task Export_WritesEveryMatchingLineWithItsDetails_AndShowsTheFile(ContentMode mode)
    {
        _mode.Mode = mode;
        Directory.CreateDirectory(_folder);
        var target = _desktop.PickedSaveFile = Path.Combine(_folder, "export.txt");
        for (var i = 1; i <= 1500; i++) Add(LineLevel.Info, $"line {i}", $"detail {i}");
        Add(LineLevel.Debug, "not at these levels");
        var cut = Render<ConsoleDrawer>();

        await cut.Find(".con-export").ClickAsync(new());

        cut.WaitForAssertion(() => _desktop.ShownItems.Should().Equal(target));
        var lines = (await File.ReadAllTextAsync(target)).ReplaceLineEndings("\n").Split('\n');
        lines[0].Should().Be($"===== DiffusionNexus Studio {AppVersion.Display}, log exported {Local("yyyy-MM-dd HH:mm:ss zzz")} =====");
        lines[1].Should().Be($"{Local("yyyy-MM-dd HH:mm:ss")}.000 INF [GalleryList] line 1");
        lines[2].Should().Be("    detail 1");
        lines.Should().HaveCount(1 + 3000 + 1).And.NotContain(l => l.Contains("not at these levels"));
        _desktop.ProposedFileNames.Should().Equal($"DiffusionNexusStudio_Log_{Local("yyyy-MM-dd_HHmmss")}.txt");
        cut.Find(".con-said").TextContent.Should().Be("1,500 lines exported");
    }

    [Fact]
    public async Task Export_WithoutADialog_SaysThatItCannotSaveHere()
    {
        _desktop.HasDialogs = false;
        Add(LineLevel.Info, "one");
        var cut = Render<ConsoleDrawer>();

        await cut.Find(".con-export").ClickAsync(new());

        cut.Find(".con-said").TextContent.Should().Be("Studio cannot save a file here");
        _desktop.ProposedFileNames.Should().BeEmpty();
    }

    [Fact]
    public async Task Export_Cancelled_SaysNothing()
    {
        Add(LineLevel.Info, "one");
        var cut = Render<ConsoleDrawer>();

        await cut.Find(".con-export").ClickAsync(new());

        cut.Find(".con-said").TextContent.Should().BeEmpty();
        cut.Find(".con-export").HasAttribute("disabled").Should().BeFalse();
        _desktop.ShownItems.Should().BeEmpty();
    }

    [Fact]
    public async Task Export_ThatCannotBeSaved_NamesNoPathOnTheScreen()
    {
        Add(LineLevel.Info, "one");
        _desktop.PickedSaveFile = Path.Combine(_folder, "secret folder", "export.txt");
        var cut = Render<ConsoleDrawer>();

        await cut.Find(".con-export").ClickAsync(new());

        cut.WaitForAssertion(() => cut.Find(".con-said").TextContent.Should().Be("The export could not be saved"));
        _desktop.ShownItems.Should().BeEmpty();
    }

    // ---------- the folder ----------

    [Fact]
    public async Task OpenLogFolder_OpensIt_OnceThereIsOne()
    {
        var cut = Render<ConsoleDrawer>();
        await cut.Find(".con-folder").ClickAsync(new());
        cut.Find(".con-said").TextContent.Should().Be("There is no log folder yet");
        _desktop.OpenedFolders.Should().BeEmpty();

        Directory.CreateDirectory(_folder);
        await cut.Find(".con-folder").ClickAsync(new());

        _desktop.OpenedFolders.Should().Equal(_folder);
        cut.Find(".con-said").TextContent.Should().BeEmpty();
    }

    // ---------- drawing ----------

    [Fact]
    public void NewLines_AreDrawnAtMostFourTimesASecond()
    {
        var cut = Render<ConsoleDrawer>();
        var before = cut.Instance.Renders;

        // Two seconds with 1,000 lines each 10 ms.
        for (var step = 0; step < 200; step++)
        {
            for (var i = 0; i < 1000; i++) Add(LineLevel.Info, "x");
            _clock.Advance(TimeSpan.FromMilliseconds(10));
        }

        (cut.Instance.Renders - before).Should().BeInRange(7, 9);
        _clock.Advance(RedrawLimit.Interval);
        cut.FindAll(".con-line").Should().HaveCount(1000);
    }

    // Whoever logs may hold a lock, and must not wait for a page.
    [Fact]
    public void ALine_IsNeverDrawnOnTheThreadThatLogged()
    {
        var cut = Render<ConsoleDrawer>();

        Add(LineLevel.Info, "one");
        cut.FindAll(".con-line").Should().BeEmpty("the clock stands still, so no timer has fired");
        _clock.Advance(TimeSpan.Zero);

        cut.WaitForAssertion(() => Shown(cut).Should().Equal("one"));
    }

    [Fact]
    public void ADrawnRow_IsNotDrawnAgainForANewLine()
    {
        Add(LineLevel.Info, "one", "detail");
        var cut = Render<ConsoleDrawer>();
        var row = cut.FindComponent<ConsoleRow>();

        Add(LineLevel.Info, "two");
        _clock.Advance(RedrawLimit.Interval);

        cut.WaitForAssertion(() => Shown(cut).Should().Equal("one", "two"));
        row.RenderCount.Should().Be(1);
    }

    [Fact]
    public async Task AClosedDrawer_ListensToNothing()
    {
        Render<ConsoleDrawer>();
        _mode.Listeners.Should().Be(1);

        await DisposeComponentsAsync();

        _mode.Listeners.Should().Be(0);
        Add(LineLevel.Info, "x");
        _clock.Timers.Should().Be(0);
    }

    // ---------- the footer ----------

    [Fact]
    public void TheFooter_CountsWarningsAndErrors_OnlyWhenThereAreAny()
    {
        var cut = Render<ConsoleFooterCell>();
        cut.FindAll("button").Select(b => b.TextContent).Should().Equal("Console");

        Add(LineLevel.Info, "x");
        Add(LineLevel.Warning, "x");
        for (var i = 0; i < 1200; i++) Add(LineLevel.Error, "x");
        _clock.Advance(RedrawLimit.Interval);

        cut.WaitForAssertion(() => cut.FindAll("button").Select(b => b.TextContent).Should().Equal("Console", "1 warning", "1,200 errors"));
        _log.Clear();
        _clock.Advance(RedrawLimit.Interval);
        cut.WaitForAssertion(() => cut.FindAll("button").Should().HaveCount(1));
    }

    [Fact]
    public void AClickOnACount_OpensTheDrawerWithThatLevelAndTheWorseOnes()
    {
        Add(LineLevel.Warning, "x");
        Add(LineLevel.Error, "x");
        var cut = Render<ConsoleFooterCell>();

        cut.Find(".con-count.wrn").Click();
        (_panel.IsOpen, On()).Should().Be((true, "Warning,Error"));

        cut.Find(".con-count.err").Click();
        (_panel.IsOpen, On()).Should().Be((true, "Error"), "it stays open");

        string On() => string.Join(",", Enum.GetValues<LineLevel>().Where(_panel.Shows));
    }

    [Fact]
    public void ANewWindow_StartsClosedWithEverythingButDebug()
    {
        var state = new ConsolePanelState();

        state.IsOpen.Should().BeFalse();
        Enum.GetValues<LineLevel>().Where(state.Shows).Should().Equal(LineLevel.Info, LineLevel.Warning, LineLevel.Error);
    }
}
