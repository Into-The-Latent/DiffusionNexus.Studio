using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Waitlist;
using DiffusionNexus.Studio.Electron.Components.Downloads;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static DiffusionNexus.Studio.Electron.Tests.Support.FakeWaitlist;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Downloads;

/// <summary>The waitlist in the Downloads panel and the footer (#47), on a fake waitlist and a fixed clock.</summary>
public sealed class WaitlistPanelTests : BunitContext
{
    private readonly FakeDownloads _downloads = new();
    private readonly FakeWaitlist _waitlist = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly FakeDesktopShell _shell = new();
    private readonly FixedClock _clock = new(Now);

    public WaitlistPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IDownloads>(_downloads);
        Services.AddSingleton<IWaitlist>(_waitlist);
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton<IDesktopShell>(_shell);
        Services.AddSingleton<IStudioSettingsStore>(new FakeStudioSettingsStore());
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.IFreeSpace>(new FreeSpaceStub());
        Services.AddScoped<DownloadsPanelState>();
        Services.AddSingleton(new LoraFolderChanges());
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    /// <summary>A clock the test moves.</summary>
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FreeSpaceStub : DiffusionNexus.Studio.Downloads.IFreeSpace
    {
        public long? FreeBytes(string folder) => 1L << 40;
    }

    private DownloadsPanelState Panel => Services.GetRequiredService<DownloadsPanelState>();

    private void Entries(params WaitlistEntry[] entries) => _waitlist.Current = new WaitlistSnapshot(entries, false, null);

    private IRenderedComponent<DownloadsPanel> OpenOnWaitlist()
    {
        Panel.Open(DownloadsPanelState.Waitlist);
        return Render<DownloadsPanel>();
    }

    private static WaitlistEntry FreeOne(int versionId = 104, string name = "Mihaila Krea") =>
        Entry(versionId, name, freeAt: Now.AddDays(-1), state: WaitState.Free);

    // ---------- the tabs ----------

    [Fact]
    public void TheTabs_AreQueueWaitlistFinished_WithCounts()
    {
        Entries(FreeOne(1), Entry(2, freeAt: Now.AddDays(3)), Entry(3));

        var tabs = OpenOnWaitlist().FindAll(".tabs button");

        tabs.Select(t => t.QuerySelector("span")!.TextContent).Should().Equal("Queue", "Waitlist", "Finished");
        tabs[1].GetAttribute("aria-selected").Should().Be("true");
        tabs[1].QuerySelectorAll(".n").Select(n => n.TextContent).Should().Equal("3", "1 free");
        tabs[1].QuerySelector(".n.hot")!.TextContent.Should().Be("1 free");
    }

    [Fact]
    public void TheWaitlistTab_WithoutFreeOnes_HasNoGreenCount()
    {
        Entries(Entry(2, freeAt: Now.AddDays(3)));

        var tab = OpenOnWaitlist().FindAll(".tabs button")[1];

        tab.QuerySelectorAll(".n").Select(n => n.TextContent).Should().Equal("1");
        tab.QuerySelector(".hot").Should().BeNull();
    }

    [Fact]
    public void AClickOnTheTab_OpensIt()
    {
        Panel.Open();
        var cut = Render<DownloadsPanel>();

        cut.FindAll(".tabs button")[1].Click();

        Panel.Tab.Should().Be(DownloadsPanelState.Waitlist);
        cut.Find(".empty2").TextContent.Should().Be("Early-access LoRAs you want to wait for are listed here, with the time left.");
    }

    // ---------- the rows ----------

    public static TheoryData<WaitState, int?, string?, string[]> States => new()
    {
        { WaitState.Waiting, 5, null, ["Free in 5 hours"] },
        { WaitState.Waiting, null, null, ["Early access, no end date named"] },
        { WaitState.Free, -24, null, ["Free now · 100.0 MB"] },
        { WaitState.Paid, null, null, ["For sale for good. It will not become free."] },
        { WaitState.Gone, null, "This version is no longer on Civitai.", ["This version is no longer on Civitai."] },
        { WaitState.CheckFailed, 5, null, ["Civitai could not be reached at the last check. The date may be old.", "Free in 5 hours"] },
        { WaitState.CheckFailed, null, null, ["Civitai could not be reached at the last check. The date may be old."] },
        {
            WaitState.Waiting, 50, "The creator published this file again as \"A — B\". Studio follows that one.",
            ["Free in 3 days", "The creator published this file again as \"A — B\". Studio follows that one."]
        },
    };

    [Theory]
    [MemberData(nameof(States))]
    public void ARow_PerState_ReadsItsLine(WaitState state, int? hours, string? note, string[] lines)
    {
        Entries(Entry(freeAt: hours is { } h ? Now.AddHours(h) : null, state: state, note: note));

        var row = OpenOnWaitlist().Find(".job");

        row.QuerySelector(".t")!.TextContent.Should().Be("Mihaila Krea");
        row.QuerySelector(".m")!.TextContent.Should().Be("V4 · Krea 2");
        row.QuerySelectorAll(".s").Select(s => s.TextContent.Replace("Download", "").Trim()).Should().Equal(lines);
        row.QuerySelectorAll("button.go").Should().HaveCount(state == WaitState.Free ? 1 : 0, "only a free row offers Download");
    }

    [Fact]
    public void ARow_HasOpenOnCivitai_AndRemove()
    {
        Entries(Entry(104, modelId: 2833924, nsfw: true));
        var cut = OpenOnWaitlist();

        cut.Find("button[title='Open on Civitai']").Click();

        _shell.OpenedUrls.Should().Equal("https://civitai.red/models/2833924?modelVersionId=104");
    }

    [Fact]
    public void AFreeRow_Download_CallsTheWaitlist_AndShowsItsSentenceWhenNotQueued()
    {
        Entries(FreeOne());
        _waitlist.DownloadAnswer = _ =>
        {
            // Civitai moved the date: the entry stays, waiting again.
            _waitlist.Current = new WaitlistSnapshot([Entry(freeAt: Now.AddDays(3))], false, null);
            return new WaitlistDownload(WaitlistDownloadResult.StillEarlyAccess, "It is still in early access: free in 3 days.", 104);
        };
        var cut = OpenOnWaitlist();

        cut.Find("button.go").Click();

        _waitlist.Downloads.Should().Equal(104);
        cut.WaitForAssertion(() => cut.Find(".job .said").TextContent.Should().Be("It is still in early access: free in 3 days."));
        cut.Find(".job .s").TextContent.Should().Be("Free in 3 days");

        // The next change of that entry takes the sentence away.
        Entries(Entry(freeAt: Now.AddDays(4)));
        _waitlist.RaiseChanged();
        cut.WaitForAssertion(() => cut.FindAll(".job .said").Should().BeEmpty());
    }

    [Fact]
    public void AFreeRow_ThatIsQueued_LeavesTheTab()
    {
        Entries(FreeOne());
        var cut = OpenOnWaitlist();

        cut.Find("button.go").Click();

        cut.WaitForAssertion(() => cut.FindAll(".job").Should().BeEmpty());
    }

    [Fact]
    public void WhileDownloading_TheButtonIsOff()
    {
        Entries(FreeOne());
        _waitlist.DownloadGate = new TaskCompletionSource();
        var cut = OpenOnWaitlist();

        cut.Find("button.go").Click();

        var button = cut.Find("button.go");
        button.HasAttribute("disabled").Should().BeTrue();
        button.TextContent.Should().Be("Checking with Civitai…");

        _waitlist.DownloadGate.SetResult();
        cut.WaitForAssertion(() => cut.FindAll(".job").Should().BeEmpty());
    }

    [Fact]
    public void Remove_RemovesTheEntry()
    {
        Entries(Entry(104), Entry(105, "Other"));
        var cut = OpenOnWaitlist();

        cut.FindAll("button[title='Remove from the waitlist']")[0].Click();

        _waitlist.Removed.Should().Equal(104);
        cut.WaitForAssertion(() => cut.FindAll(".job .t").Select(t => t.TextContent).Should().Equal("Other"));
    }

    // ---------- the tab's foot ----------

    [Fact]
    public void TheFoot_CountsTheLoras()
    {
        Entries(Entry(1));
        OpenOnWaitlist().Find(".sum span").TextContent.Should().Be("1 LoRA");

        Entries(Entry(1), Entry(2));
        OpenOnWaitlist().Find(".sum span").TextContent.Should().Be("2 LoRAs");
    }

    [Fact]
    public void CheckDates_IsOffWhileChecking()
    {
        Entries(Entry(1));
        _waitlist.CheckGate = new TaskCompletionSource();
        var cut = OpenOnWaitlist();

        cut.Find("button.check").Click();

        _waitlist.Checks.Should().Be(1);
        cut.WaitForAssertion(() =>
        {
            cut.Find("button.check").HasAttribute("disabled").Should().BeTrue();
            cut.Find("button.check").TextContent.Should().Be("Checking…");
        });

        _waitlist.CheckGate.SetResult();
        cut.WaitForAssertion(() =>
        {
            cut.Find("button.check").HasAttribute("disabled").Should().BeFalse();
            cut.Find("button.check").TextContent.Should().Be("Check dates");
        });
    }

    [Fact]
    public void DownloadAllFreeOnes_ShowsFromTwo()
    {
        Entries(FreeOne(1), Entry(2, freeAt: Now.AddDays(2)));
        var cut = OpenOnWaitlist();
        cut.FindAll("button.all").Should().BeEmpty("one free one has its own Download");

        Entries(FreeOne(1), FreeOne(3, "Third"), Entry(2, freeAt: Now.AddDays(2)));
        _waitlist.RaiseChanged();
        cut.WaitForAssertion(() => cut.Find("button.all").TextContent.Should().Be("Download all free ones"));

        cut.Find("button.all").Click();
        cut.WaitForAssertion(() => _waitlist.Downloads.Should().Equal([1, 3], "each free one the tab shows, in its order"));
    }

    [Fact]
    public void Empty_SaysWhatTheListIsFor()
    {
        var cut = OpenOnWaitlist();

        cut.Find(".empty2").TextContent.Should().Be("Early-access LoRAs you want to wait for are listed here, with the time left.");
        cut.Find(".sum span").TextContent.Should().Be("0 LoRAs");
    }

    [Fact]
    public void AProblemOfTheList_ShowsAboveTheRows()
    {
        _waitlist.Current = new WaitlistSnapshot([Entry()], false, "The waitlist could not be saved: The disk is full.");

        OpenOnWaitlist().Find(".list > .dl-notice").TextContent.Should().Be("The waitlist could not be saved: The disk is full.");
    }

    [Fact]
    public void AnNsfwEntry_InSfwMode_ShowsNoNsfwPicture()
    {
        _mode.Mode = ContentMode.Sfw;
        Entries(
            Entry(1, "Safe one", picture: "https://image.civitai.com/x/safe.jpeg"),
            Entry(2, "Nsfw one", nsfw: true, picture: "https://image.civitai.com/x/nsfw.jpeg", freeAt: Now.AddDays(-1), state: WaitState.Free));

        var cut = OpenOnWaitlist();

        cut.Markup.Should().NotContain("nsfw.jpeg").And.NotContain("Nsfw one");
        cut.Markup.Should().Contain("safe.jpeg");
        cut.Find(".dl-hidden").TextContent.Should().Be("1 hidden by SFW mode");
        cut.FindAll(".tabs button")[1].QuerySelectorAll(".n").Select(n => n.TextContent).Should().Equal("1");
    }

    [Fact]
    public void AnNsfwEntry_InNsfwMode_ShowsItsPicture()
    {
        Entries(Entry(2, "Nsfw one", nsfw: true, picture: "https://image.civitai.com/x/nsfw.jpeg"));

        OpenOnWaitlist().Find(".job .th").GetAttribute("style").Should().Contain("nsfw.jpeg");
    }

    [Fact]
    public void ARow_RendersAgain_OnlyWhenItsEntryChanged()
    {
        Entries(Entry(1, freeAt: Now.AddDays(2)), Entry(2, "Other", freeAt: Now.AddDays(3)));
        var cut = OpenOnWaitlist();
        var rows = cut.FindComponents<WaitlistRow>();
        var before = rows.Select(r => r.RenderCount).ToList();

        Entries(Entry(1, freeAt: Now.AddDays(2)), Entry(2, "Other", freeAt: Now.AddDays(5)));
        _waitlist.RaiseChanged();

        cut.WaitForAssertion(() => rows[1].RenderCount.Should().Be(before[1] + 1));
        rows[0].RenderCount.Should().Be(before[0], "its entry is the same");
    }

    [Fact]
    public async Task ThePanel_AndTheFooter_LetGoOfTheWaitlist_WhenDisposed()
    {
        OpenOnWaitlist();
        Render<DownloadsFooterCell>();
        _waitlist.Listeners.Should().Be(2);

        await DisposeComponentsAsync();

        _waitlist.Listeners.Should().Be(0);
    }

    // ---------- review round 1 ----------

    [Fact]
    public void ARowsTimeLeft_CountsDown_WhileThePanelIsOpen()
    {
        // Finding E: "Free in 5 hours" read so 4 hours later; the truth was 1 hour.
        Entries(Entry(1, "Counting", freeAt: Now.AddHours(5)));
        var cut = OpenOnWaitlist();
        cut.Find(".job .s").TextContent.Trim().Should().Be("Free in 5 hours");

        _clock.Now = Now.AddHours(4);
        cut.InvokeAsync(_waitlist.RaiseChanged);

        cut.WaitForAssertion(() => cut.Find(".job .s").TextContent.Trim().Should().Be("Free in 1 hour"));
    }

    private static string GoButton(IRenderedComponent<DownloadsPanel> cut, string name) =>
        cut.FindAll(".job").Single(j => j.QuerySelector(".t")!.TextContent == name).QuerySelector("button.go")!.TextContent;

    [Fact]
    public void DownloadAll_TheSecondRow_ShowsBusy_WhileItsCallRuns()
    {
        // Review round 2: during "Download all free ones" only the first row read "Checking with Civitai…".
        Entries(FreeOne(1, "First"), FreeOne(2, "Second"), FreeOne(3, "Third"));
        var gate1 = new TaskCompletionSource();
        _waitlist.DownloadGate = gate1;
        var cut = OpenOnWaitlist();

        cut.Find("button.all").Click();

        GoButton(cut, "First").Should().Be("Checking with Civitai…");
        cut.Find("button.all").TextContent.Should().Be("Downloading…");
        cut.Find("button.all").HasAttribute("disabled").Should().BeTrue();

        var gate2 = new TaskCompletionSource();
        _waitlist.DownloadGate = gate2;
        cut.InvokeAsync(gate1.SetResult);
        cut.WaitForAssertion(() => _waitlist.Downloads.Should().Equal(1, 2));
        cut.WaitForAssertion(() => cut.FindAll(".job").Should().HaveCount(2));
        cut.WaitForAssertion(() => GoButton(cut, "Second").Should().Be("Checking with Civitai…", "its call runs"));
        GoButton(cut, "Third").Should().Be("Download", "its call has not begun");
        cut.Find("button.all").TextContent.Should().Be("Downloading…", "the run lasts though fewer than two are free");

        _waitlist.DownloadGate = null;
        cut.InvokeAsync(gate2.SetResult);
        cut.WaitForAssertion(() => cut.FindAll(".job").Should().BeEmpty());
        cut.FindAll("button.all").Should().BeEmpty("the run ended, and nothing is free any more");
    }

    [Fact]
    public void DownloadAll_InSfwMode_DownloadsOnlyTheShownOnes()
    {
        // Finding B: the tab said "2 free" and "Download all free ones" downloaded three.
        _mode.Mode = ContentMode.Sfw;
        Entries(FreeOne(1, "Safe A"), FreeOne(2, "Safe B"), Entry(3, "Nsfw C", freeAt: Now.AddDays(-1), state: WaitState.Free, nsfw: true));
        var cut = OpenOnWaitlist();
        cut.Find(".tabs .n.hot").TextContent.Should().Be("2 free");

        cut.Find("button.all").Click();

        cut.WaitForAssertion(() => _waitlist.Downloads.Should().Equal(1, 2));
        _waitlist.DownloadAlls.Should().Be(0, "the service's own loop knows no content mode");
    }

    [Fact]
    public void ADownload_ThatFindsItGone_SaysTheNoteOnce()
    {
        const string note = "This version is no longer on Civitai.";
        Entries(FreeOne(1, "Gone one"));
        _waitlist.DownloadAnswer = id =>
        {
            // As the real waitlist does: the check made the entry Gone with its note, then the answer is the note.
            Entries(Entry(1, "Gone one", freeAt: Now.AddDays(-1), state: WaitState.Gone, note: note));
            return new WaitlistDownload(WaitlistDownloadResult.Gone, note, 1);
        };
        var cut = OpenOnWaitlist();

        cut.Find("button.go").Click();

        cut.WaitForAssertion(() => cut.Find(".job .s").TextContent.Trim().Should().Be(note));
        cut.FindAll(".job .s").Select(s => s.TextContent.Trim()).Count(t => t == note).Should().Be(1, "the state line says it already");
        cut.FindAll(".job .said").Should().BeEmpty();
    }

    [Fact]
    public void ADownload_ThatFindsItPaid_SaysNothingMore()
    {
        Entries(FreeOne(1, "Paid one"));
        _waitlist.DownloadAnswer = id =>
        {
            Entries(Entry(1, "Paid one", state: WaitState.Paid));
            return new WaitlistDownload(WaitlistDownloadResult.Paid, "It is for sale for good now and will not become free.", 1);
        };
        var cut = OpenOnWaitlist();

        cut.Find("button.go").Click();

        cut.WaitForAssertion(() => cut.Find(".job .s").TextContent.Trim().Should().Be("For sale for good. It will not become free."));
        cut.FindAll(".job .said").Should().BeEmpty();
    }

    [Fact]
    public void ADownload_ThatFollows_AndIsStillEarlyAccess_SaysSoUnderTheNewRow()
    {
        // Finding 8: the call followed the file to version 2; its sentence belongs under the row of version 2.
        const string followed = "The creator published this file again as \"A — B\". Studio follows that one.";
        Entries(FreeOne(1, "Followed"));
        _waitlist.DownloadAnswer = id =>
        {
            Entries(Entry(2, "Followed", freeAt: Now.AddDays(3), note: followed));
            return new WaitlistDownload(WaitlistDownloadResult.StillEarlyAccess, "It is still in early access: free in 3 days.", 2);
        };
        var cut = OpenOnWaitlist();

        cut.Find("button.go").Click();

        cut.WaitForAssertion(() => cut.Find(".job .said").TextContent.Should().Be("It is still in early access: free in 3 days."));
        cut.FindAll(".job .s").Select(s => s.TextContent.Trim()).Should().Equal(
            "Free in 3 days", followed, "It is still in early access: free in 3 days.");
    }

    [Fact]
    public void DownloadAll_SaysEachSentenceUnderItsRow()
    {
        Entries(FreeOne(1, "First"), FreeOne(2, "Second"), Entry(3, "Third", freeAt: Now.AddDays(9)));
        _waitlist.DownloadAnswer = id =>
        {
            if (id == 1)
            {
                Entries(Entry(1, "First", freeAt: Now.AddDays(3)), FreeOne(2, "Second"), Entry(3, "Third", freeAt: Now.AddDays(9)));
                return new WaitlistDownload(WaitlistDownloadResult.StillEarlyAccess, "It is still in early access: free in 3 days.", 1);
            }

            return new WaitlistDownload(WaitlistDownloadResult.CouldNotCheck, "Civitai could not be reached. Nothing was downloaded.", 2);
        };
        var cut = OpenOnWaitlist();

        cut.Find("button.all").Click();

        cut.WaitForAssertion(() => cut.FindAll(".job .said").Should().HaveCount(2));
        string? Said(string name) =>
            cut.FindAll(".job").Single(j => j.QuerySelector(".t")!.TextContent == name).QuerySelector(".said")?.TextContent;
        Said("First").Should().Be("It is still in early access: free in 3 days.");
        Said("Second").Should().Be("Civitai could not be reached. Nothing was downloaded.");
        Said("Third").Should().BeNull();
        cut.FindAll(".list > .dl-notice").Should().BeEmpty("no combined notice above the rows any more");

        // A sentence goes when its entry changes again.
        Entries(Entry(1, "First", freeAt: Now.AddDays(4)), FreeOne(2, "Second"), Entry(3, "Third", freeAt: Now.AddDays(9)));
        cut.InvokeAsync(_waitlist.RaiseChanged);
        cut.WaitForAssertion(() => Said("First").Should().BeNull());
        Said("Second").Should().NotBeNull();
    }

    [Fact]
    public async Task AnOldEntry_NotNsfw_InSfwMode_ShowsNoPicture()
    {
        // Finding C: the old app's picture of an entry it calls safe may be an NSFW one; read as the waitlist reads it.
        var folder = Path.Combine(Path.GetTempPath(), $"dn-studio-oldlist-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            var file = Path.Combine(folder, "civitai-waitlist.json");
            File.WriteAllText(file, """
                [{"ModelId":1,"VersionId":11,"ModelName":"Old one","VersionName":"v1","PreviewImageUrl":"https://image.civitai.com/x/first-image-of-the-version.jpeg","IsNsfw":false,"EarlyAccessDeadline":"2126-01-01T00:00:00Z","Status":"Waiting"}]
                """);
            var old = await WaitlistFile.ReadOldAppAsync(file, CancellationToken.None);
            _mode.Mode = ContentMode.Sfw;
            Entries([.. old]);

            var cut = OpenOnWaitlist();

            cut.Find(".job .t").TextContent.Should().Be("Old one");
            cut.Markup.Should().NotContain("first-image-of-the-version");
            cut.Find(".job .th").GetAttribute("style").Should().BeNull();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // ---------- the footer ----------

    [Fact]
    public void TheFooter_SaysNNowFree_AndOpensTheWaitlistTab()
    {
        Entries(FreeOne(1), Entry(2, freeAt: Now.AddDays(2)));
        var cut = Render<DownloadsFooterCell>();

        var free = cut.Find(".dl-free");
        free.TextContent.Should().Be("1 now free");
        cut.Find(".dlcell").TextContent.Trim().Should().Be("No downloads running", "the cell shows what it showed before");

        free.Click();

        Panel.IsOpen.Should().BeTrue();
        Panel.Tab.Should().Be(DownloadsPanelState.Waitlist);
        _waitlist.Downloads.Should().BeEmpty("the click opens the tab; the download is the row's click");
    }

    [Fact]
    public void TheFooter_FollowsTheWaitlist()
    {
        var cut = Render<DownloadsFooterCell>();
        cut.FindAll(".dl-free").Should().BeEmpty();

        Entries(FreeOne(1), FreeOne(2));
        _waitlist.RaiseChanged();

        cut.WaitForAssertion(() => cut.Find(".dl-free").TextContent.Should().Be("2 now free"));
    }

    [Fact]
    public void TheFooter_ShowsNothingOfIt_WhenNoneIsFree()
    {
        Entries(Entry(2, freeAt: Now.AddDays(2)));

        Render<DownloadsFooterCell>().FindAll(".dl-free").Should().BeEmpty();
    }

    [Fact]
    public void TheFooter_InSfwMode_DoesNotCountAnNsfwEntry()
    {
        _mode.Mode = ContentMode.Sfw;
        Entries(Entry(2, nsfw: true, freeAt: Now.AddDays(-1), state: WaitState.Free));

        Render<DownloadsFooterCell>().FindAll(".dl-free").Should().BeEmpty();
    }
}
