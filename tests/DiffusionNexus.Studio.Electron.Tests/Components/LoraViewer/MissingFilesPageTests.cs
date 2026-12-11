using System.Globalization;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.LoraViewer;

/// <summary>
/// The missing-files page: a fresh check first, then the library entries whose LoRA file is gone, and a cleanup that
/// asks inline before it removes entries from Studio's library. Fakes only; the check, the list and the removal are held
/// by gates the test completes, never by time.
/// </summary>
public class MissingFilesPageTests : BunitContext
{
    private const string ConfirmMany =
        "Remove {0} entries from Studio's library? The files are already gone from disk. Nothing on disk and nothing in DiffusionNexus is changed.";

    private const string ConfirmOne =
        "Remove 1 entry from Studio's library? The file is already gone from disk. Nothing on disk and nothing in DiffusionNexus is changed.";

    private const string NoMissing = "No missing files. Every LoRA file in the library was found on disk.";

    private const string StoppedNote = "The check was stopped. This list is from the last finished check.";

    private readonly FakeLoraLibrary _library = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };

    public MissingFilesPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ILoraLibrary>(_library);
        Services.AddSingleton<IStudioDatabase>(_database);
        Services.AddSingleton<IContentModeService>(_mode);

        // The page as the circuit renders it; the static prerender reads nothing (its own test). After the services:
        // this resolves the renderer.
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    // ---------- helpers ----------

    private static MissingFile Missing(
        int fileId,
        string loraName,
        bool nsfw = false,
        bool unreachable = false,
        DateTimeOffset? lastCheckedAt = null,
        string folder = @"X:\Fixture\Loras") =>
        LoraFixtures.Missing(fileId, loraName, nsfw, unreachable, lastCheckedAt, folder);

    // As MainLayout does: the header outlet and the page.
    private IRenderedComponent<IComponent> RenderPage() =>
        Render(b =>
        {
            b.OpenComponent<SectionOutlet>(0);
            b.AddAttribute(1, nameof(SectionOutlet.SectionName), MainLayout.HeaderSection);
            b.CloseComponent();
            b.OpenComponent<MissingFilesPage>(2);
            b.CloseComponent();
        });

    /// <summary>Holds every check until the test completes or the page cancels it.</summary>
    private TaskCompletionSource HoldCheck() =>
        (_library.VerifyGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    private TaskCompletionSource HoldRemove() =>
        (_library.RemoveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    /// <summary>
    /// Waits until a library call has ended and the page's continuation of it has run: that continuation is queued on the
    /// renderer's dispatcher when the call completes, and the dispatcher runs its work in order.
    /// </summary>
    private async Task SettleAsync(Task? call)
    {
        if (call is not null)
        {
            try
            {
                await call;
            }
            catch (Exception)
            {
                // Cancelled or failed: either way it ended.
            }
        }

        await Renderer.Dispatcher.InvokeAsync(() => { });
    }

    /// <summary>The page with its list on screen, the check already finished.</summary>
    private IRenderedComponent<IComponent> RenderList(params MissingFile[] files)
    {
        _library.MissingFiles = files;
        var cut = RenderPage();
        cut.WaitForAssertion(() => cut.FindAll(".mf-head").Should().ContainSingle());
        return cut;
    }

    private static IReadOnlyList<string> RowNames(IRenderedComponent<IComponent> cut) =>
        [.. cut.FindAll("li.mf-row .mf-name").Select(n => n.TextContent)];

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<IComponent> cut, int fileId) =>
        cut.Find($"li.mf-row[data-file-id='{fileId}']");

    private static string Text(IRenderedComponent<IComponent> cut, string selector) => cut.Find(selector).TextContent.Trim();

    private static string Checked(DateTimeOffset at) =>
        at.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    // ---------- the brief's tests ----------

    [Fact]
    public async Task Open_RunsCheckFirst_ShowsProgress()
    {
        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("de-DE");
        try
        {
            var gate = HoldCheck();
            _library.MissingFiles = [Missing(1, "Neon")];

            var cut = RenderPage();

            // The check runs before anything is listed.
            cut.WaitForAssertion(() => _library.VerifyCalls.Should().Be(1));
            Text(cut, ".mf-check .lv-progress-count").Should().Be("Checking…");
            cut.Find(".mf-check").GetAttribute("role").Should().Be("status");
            Text(cut, ".mf-check button.lv-cancel").Should().Be("Cancel");
            cut.FindAll(".mf-head, .mf-list, li.mf-row, .mf-empty").Should().BeEmpty();
            _library.MissingListReads.Should().Be(0);

            // Reports come from the check's own thread; numbers with the invariant culture.
            _library.VerifyProgress!.Report((0, 3309));
            cut.WaitForAssertion(() => Text(cut, ".mf-check .lv-progress-count").Should().Be("Checking 0 of 3,309 files…"));
            await Task.Run(() => _library.VerifyProgress!.Report((1200, 3309)));
            cut.WaitForAssertion(() => Text(cut, ".mf-check .lv-progress-count").Should().Be("Checking 1,200 of 3,309 files…"));
            cut.FindAll("li.mf-row").Should().BeEmpty();

            gate.SetResult();

            cut.WaitForAssertion(() => RowNames(cut).Should().Equal("Neon"));
            _library.MissingListReads.Should().Be(1);
            cut.FindAll(".mf-check").Should().BeEmpty();
            cut.FindAll(".mf-stopped").Should().BeEmpty();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }

    // Final review E2: the static prerender of a full load (Ctrl+R) neither checks the disk nor reads the list; the
    // circuit does it, once.
    [Fact]
    public void Prerender_ShowsTheHeaderAndLoading_AndChecksNothing()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        _library.MissingFiles = [Missing(1, "Neon")];

        var cut = RenderPage();

        Text(cut, ".crumb b").Should().Be("Missing files");
        Text(cut, ".mf-page .mf-loading").Should().Be("Loading…");
        cut.FindAll(".mf-check, .mf-head, li.mf-row, .mf-empty, .mf-error").Should().BeEmpty();
        _library.Calls.Should().Be(0);
    }

    // No flash of "No missing files" between the end of the check and the list.
    [Fact]
    public void AfterTheCheck_TheProgressStays_UntilTheListIsRead()
    {
        var list = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _library.MissingListGate = list;
        _library.MissingFiles = [Missing(1, "Desert")];

        var cut = RenderPage();

        cut.WaitForAssertion(() => _library.MissingListReads.Should().Be(1));
        cut.FindAll(".mf-check").Should().ContainSingle();
        cut.FindAll(".mf-empty, .mf-head, li.mf-row").Should().BeEmpty();

        list.SetResult();

        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("Desert"));
        cut.FindAll(".mf-check").Should().BeEmpty();
    }

    // Review focus 5: leaving the page stops its check, and the check's end touches nothing.
    [Fact]
    public async Task Dispose_CancelsCheck()
    {
        HoldCheck();
        var cut = RenderPage();
        cut.WaitForAssertion(() => _library.VerifyCalls.Should().Be(1));
        var progress = _library.VerifyProgress!;
        _library.VerifyToken.IsCancellationRequested.Should().BeFalse();

        await DisposeComponentsAsync();

        _library.VerifyToken.IsCancellationRequested.Should().BeTrue();
        await SettleAsync(_library.LastVerify);
        _library.LastVerify!.IsCanceled.Should().BeTrue();

        // A report already on its way when the page went, on the check's thread: dropped, never thrown.
        var late = () => Task.Run(() => progress.Report((200, 3309)));
        await late.Should().NotThrowAsync();
        await SettleAsync(null);

        _library.MissingListReads.Should().Be(0);
        _library.Calls.Should().Be(1);
    }

    [Fact]
    public async Task List_ShowsRows_SfwHidesNsfw_WithCount()
    {
        _mode.Mode = ContentMode.Sfw;
        var at = new DateTimeOffset(2026, 12, 8, 21, 5, 0, TimeSpan.Zero);
        var cut = RenderList(
            Missing(1, "Desert", lastCheckedAt: at, folder: @"X:\Fixture\Loras\Flux"),
            Missing(2, "Spicy one", nsfw: true, lastCheckedAt: at),
            Missing(3, "Forest"));

        RowNames(cut).Should().Equal("Desert", "Forest");
        Text(cut, "p.hidden-note").Should().Be("1 hidden by SFW mode");
        cut.Markup.Should().NotContain("Spicy");
        Text(cut, ".mf-title").Should().Be("2 files no longer on disk");

        var desert = Row(cut, 1);
        desert.QuerySelector(".mf-file")!.TextContent.Should().Be("Desert.safetensors");
        desert.QuerySelector(".mf-folder")!.TextContent.Should().Be(@"X:\Fixture\Loras\Flux");
        desert.QuerySelector(".mf-checked")!.TextContent.Should().Be(Checked(at));
        desert.QuerySelector("button.mf-remove")!.TextContent.Should().Be("Remove");
        Row(cut, 3).QuerySelector(".mf-checked")!.TextContent.Should().Be("never");

        // The column names above the rows.
        cut.FindAll(".mf-cols span").Select(s => s.TextContent).Should().Equal("LoRA", "File", "Folder", "Last checked");

        // A hidden row can only be shown, never acted on, until the mode changes.
        Text(cut, "button.mf-remove-all").Should().Be("Remove all 2 from the library");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("Desert", "Spicy one", "Forest"));
        cut.FindAll(".hidden-note").Should().BeEmpty();
        Text(cut, "button.mf-remove-all").Should().Be("Remove all 3 from the library");
    }

    [Fact]
    public void Remove_AsksInline_ThenRemovesOne()
    {
        _library.RemoveAnswer = new RemoveResult(1, 0, 0);
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"), Missing(3, "Neon"));

        Row(cut, 2).QuerySelector("button.mf-remove")!.Click();

        // In that row's place; never a pop-up.
        Row(cut, 2).QuerySelector(".mf-confirm-text")!.TextContent.Should().Be(ConfirmOne);
        Row(cut, 2).QuerySelector(".mf-name").Should().BeNull();
        cut.FindAll(".mf-confirm").Should().ContainSingle();
        cut.FindAll("[role=dialog], [aria-modal]").Should().BeEmpty();
        Row(cut, 2).QuerySelector("button.mf-confirm-remove")!.TextContent.Should().Be("Remove");
        Row(cut, 2).QuerySelector("button.mf-confirm-cancel")!.TextContent.Should().Be("Cancel");
        _library.RemoveCalls.Should().BeEmpty();

        // The list after the removal comes from the stored flags: no new full check.
        _library.MissingFiles = [Missing(1, "Desert"), Missing(3, "Neon")];
        Row(cut, 2).QuerySelector("button.mf-confirm-remove")!.Click();

        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("Desert", "Neon"));
        _library.RemoveCalls.Should().ContainSingle().Which.Should().Equal(2);
        _library.MissingListReads.Should().Be(2);
        _library.VerifyCalls.Should().Be(1);
        Text(cut, ".mf-result").Should().Be("Removed 1 entry.");
        cut.FindAll(".mf-confirm").Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveAll_AsksInline_ActsOnVisibleOnly()
    {
        _mode.Mode = ContentMode.Sfw;
        _library.RemoveAnswer = new RemoveResult(2, 0, 0);
        var cut = RenderList(
            Missing(1, "Desert"),
            Missing(2, "Spicy", nsfw: true),
            Missing(3, "Offline", unreachable: true),
            Missing(4, "Forest"));

        // Two visible rows can be removed: the hidden one and the one on a drive that is not connected stay.
        cut.Find("button.mf-remove-all").Click();

        Text(cut, ".mf-confirm-text").Should().Be(string.Format(CultureInfo.InvariantCulture, ConfirmMany, 2));
        cut.Find(".mf-confirm").ParentElement!.ClassList.Should().Contain("mf-listing");
        cut.Find(".mf-confirm").Closest("li").Should().BeNull();
        cut.FindAll("[role=dialog], [aria-modal]").Should().BeEmpty();

        // A row that becomes visible while the confirmation is open is not part of it.
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => RowNames(cut).Should().Contain("Spicy"));
        Text(cut, ".mf-confirm-text").Should().Be(string.Format(CultureInfo.InvariantCulture, ConfirmMany, 2));

        cut.Find("button.mf-confirm-remove").Click();

        cut.WaitForAssertion(() => Text(cut, ".mf-result").Should().Be("Removed 2 entries."));
        _library.RemoveCalls.Should().ContainSingle().Which.Should().Equal(1, 4);
    }

    [Fact]
    public void Cancel_ConfirmationLeavesList()
    {
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"));

        Row(cut, 1).QuerySelector("button.mf-remove")!.Click();
        Row(cut, 1).QuerySelector("button.mf-confirm-cancel")!.Click();

        cut.FindAll(".mf-confirm").Should().BeEmpty();
        RowNames(cut).Should().Equal("Desert", "Forest");

        cut.Find("button.mf-remove-all").Click();
        cut.Find("button.mf-confirm-cancel").Click();

        cut.FindAll(".mf-confirm").Should().BeEmpty();
        RowNames(cut).Should().Equal("Desert", "Forest");
        _library.RemoveCalls.Should().BeEmpty();
        _library.MissingListReads.Should().Be(1);
    }

    [Theory]
    [InlineData(0, 1, 0, "Removed 0 entries. 1 file is back on disk and was kept.")]
    [InlineData(3, 2, 0, "Removed 3 entries. 2 files are back on disk and were kept.")]
    [InlineData(1, 0, 1, "Removed 1 entry. 1 file is on a drive that is not connected and was kept.")]
    [InlineData(1200, 2, 3, "Removed 1,200 entries. 2 files are back on disk and were kept. 3 files are on a drive that is not connected and were kept.")]
    public void CameBack_IsReported(int removed, int cameBack, int unreachable, string expected)
    {
        _library.RemoveAnswer = new RemoveResult(removed, cameBack, unreachable);
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"));

        cut.Find("button.mf-remove-all").Click();
        cut.Find("button.mf-confirm-remove").Click();

        cut.WaitForAssertion(() => Text(cut, ".mf-result").Should().Be(expected));
        cut.Find(".mf-result").GetAttribute("role").Should().Be("status");

        // The line stays until the next action: opening a confirmation is one.
        Row(cut, 1).QuerySelector("button.mf-remove")!.Click();
        cut.FindAll(".mf-result").Should().BeEmpty();
    }

    [Fact]
    public void NoMissing_SaysSo()
    {
        var cut = RenderList();

        Text(cut, ".mf-empty").Should().Be(NoMissing);
        cut.FindAll("li.mf-row, .mf-list, .mf-cols, .mf-title, button.mf-remove-all, .hidden-note").Should().BeEmpty();
        Text(cut, "button.mf-recheck").Should().Be("Check again");
    }

    // ---------- the decisions the brief's list does not name ----------

    [Fact]
    public void Header_IsTheCrumbBackToTheLoraViewer()
    {
        var cut = RenderList(Missing(1, "Desert"));

        var link = cut.Find(".crumb a");
        link.GetAttribute("href").Should().Be("lora-viewer");
        link.TextContent.Should().Be("LoRA Viewer");
        Text(cut, ".crumb b").Should().Be("Missing files");

        // No sidebar entry of its own: the LoRA Viewer's note is the way in.
        NavItems.All.Should().NotContain(i => i.Href.Contains("missing", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CancelCheck_ShowsTheStoredList_WithTheNote()
    {
        HoldCheck();
        _library.MissingFiles = [Missing(1, "Desert")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => _library.VerifyCalls.Should().Be(1));

        cut.Find(".mf-check button.lv-cancel").Click();

        _library.VerifyToken.IsCancellationRequested.Should().BeTrue();
        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("Desert"));
        Text(cut, ".mf-stopped").Should().Be(StoppedNote);
        Text(cut, "button.mf-recheck").Should().Be("Check again");
        _library.MissingListReads.Should().Be(1);
    }

    [Fact]
    public void CheckAgain_RunsANewCheck_AndDropsTheStoppedNote()
    {
        var first = HoldCheck();
        _library.MissingFiles = [Missing(1, "Desert")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => _library.VerifyCalls.Should().Be(1));
        cut.Find(".mf-check button.lv-cancel").Click();
        cut.WaitForAssertion(() => cut.FindAll(".mf-stopped").Should().ContainSingle());
        var firstProgress = _library.VerifyProgress!;

        var second = HoldCheck();
        cut.Find("button.mf-recheck").Click();

        cut.WaitForAssertion(() => _library.VerifyCalls.Should().Be(2));
        Text(cut, ".mf-check .lv-progress-count").Should().Be("Checking…");
        cut.FindAll("li.mf-row, .mf-stopped").Should().BeEmpty();

        // A late report of the stopped check does not show as this one's.
        firstProgress.Report((600, 900));
        _library.VerifyProgress!.Report((200, 900));
        cut.WaitForAssertion(() => Text(cut, ".mf-check .lv-progress-count").Should().Be("Checking 200 of 900 files…"));

        _library.MissingFiles = [Missing(1, "Desert"), Missing(5, "Neon")];
        second.SetResult();

        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("Desert", "Neon"));
        cut.FindAll(".mf-stopped").Should().BeEmpty();
        Text(cut, "button.mf-recheck").Should().Be("Check again");
        first.Task.IsCanceled.Should().BeTrue();
    }

    [Fact]
    public void UnreachableRows_SayDriveNotConnected_HaveNoRemove_AndAreLeftOutOfRemoveAll()
    {
        var cut = RenderList(
            Missing(1, "Desert"),
            Missing(2, "Offline one", unreachable: true),
            Missing(3, "Offline two", unreachable: true));

        Row(cut, 2).QuerySelector(".mf-offline")!.TextContent.Should().Be("Drive not connected");
        Row(cut, 2).QuerySelector("button").Should().BeNull();
        Row(cut, 3).QuerySelector("button").Should().BeNull();
        Text(cut, ".mf-offline-note").Should().Be("2 files are on a drive that is not connected. They are left alone.");
        Text(cut, "button.mf-remove-all").Should().Be("Remove all 1 from the library");

        cut.Find("button.mf-remove-all").Click();
        Text(cut, ".mf-confirm-text").Should().Be(ConfirmOne);
        cut.Find("button.mf-confirm-remove").Click();

        cut.WaitForAssertion(() => _library.RemoveCalls.Should().ContainSingle().Which.Should().Equal(1));
    }

    // Final review E6 changed this test's heading expectation: a row on a drive that is not connected is counted only in
    // its own note, so a list of only such rows has no "N files no longer on disk" heading (it said "1 file" before).
    [Fact]
    public void UnreachableRowsOnly_OneFile_IsSingular_AndThereIsNoRemoveAll()
    {
        var cut = RenderList(Missing(2, "Offline one", unreachable: true));

        RowNames(cut).Should().Equal("Offline one");
        Text(cut, ".mf-offline-note").Should().Be("1 file is on a drive that is not connected. It is left alone.");
        cut.FindAll(".mf-title").Should().BeEmpty();
        cut.FindAll("button.mf-remove-all, button.mf-remove").Should().BeEmpty();
        cut.FindAll(".mf-empty").Should().BeEmpty();
    }

    // Final review E6: the heading, "Remove all N" and the LoRA Viewer's note (LoraViewerPageTests.MissingNote_…) show one
    // number: flagged missing, on a connected drive, visible in the mode.
    [Theory]
    [InlineData(ContentMode.Nsfw, "3 files no longer on disk", "Remove all 3 from the library")]
    [InlineData(ContentMode.Sfw, "2 files no longer on disk", "Remove all 2 from the library")]
    public void OneNumber_CountsOnlyVisibleRowsOnAConnectedDrive(ContentMode mode, string heading, string removeAll)
    {
        _mode.Mode = mode;

        var cut = RenderList(LoraFixtures.MixedMissing());

        Text(cut, ".mf-title").Should().Be(heading);
        Text(cut, "button.mf-remove-all").Should().Be(removeAll);
    }

    [Theory]
    [InlineData(ContentMode.Nsfw, 3, 2)]
    [InlineData(ContentMode.Sfw, 2, 1)]
    public void MissingFilesView_CountsOnlyVisibleRowsOnAConnectedDrive(ContentMode mode, int count, int unreachable)
    {
        var view = MissingFilesView.Of(LoraFixtures.MixedMissing(), mode);

        view.Count.Should().Be(count);
        view.Removable.Should().HaveCount(count);
        view.Unreachable.Should().Be(unreachable);
        view.HiddenCount.Should().Be(mode == ContentMode.Sfw ? 2 : 0);
        view.Visible.Should().HaveCount(count + unreachable);
    }

    [Fact]
    public void ConfirmationTexts_AreTheDesignsQuote()
    {
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"), Missing(3, "Neon"));

        cut.Find("button.mf-remove-all").Click();
        Text(cut, ".mf-confirm-text").Should().Be(
            "Remove 3 entries from Studio's library? The files are already gone from disk. Nothing on disk and nothing in DiffusionNexus is changed.");

        // Only one at a time: opening another replaces it.
        Row(cut, 1).QuerySelector("button.mf-remove")!.Click();
        cut.FindAll(".mf-confirm").Should().ContainSingle();
        Row(cut, 1).QuerySelector(".mf-confirm-text")!.TextContent.Should().Be(
            "Remove 1 entry from Studio's library? The file is already gone from disk. Nothing on disk and nothing in DiffusionNexus is changed.");

        Row(cut, 3).QuerySelector("button.mf-remove")!.Click();
        cut.FindAll(".mf-confirm").Should().ContainSingle();
        Row(cut, 3).QuerySelector(".mf-confirm").Should().NotBeNull();
        Row(cut, 1).QuerySelector(".mf-name")!.TextContent.Should().Be("Desert");

        // Nothing offers to delete a file on disk.
        cut.Markup.Should().NotContainEquivalentOf("delete");
        cut.Markup.Should().NotContainEquivalentOf("recycle");
    }

    [Fact]
    public async Task WhileARemovalRuns_EveryRemoveAndCheckAgainIsDisabled()
    {
        var gate = HoldRemove();
        _library.RemoveAnswer = new RemoveResult(1, 0, 0);
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"));

        Row(cut, 1).QuerySelector("button.mf-remove")!.Click();
        Row(cut, 1).QuerySelector("button.mf-confirm-remove")!.Click();

        cut.WaitForAssertion(() => cut.Find("button.mf-recheck").HasAttribute("disabled").Should().BeTrue());
        cut.FindAll("button.mf-remove, button.mf-remove-all, button.mf-confirm-remove, button.mf-confirm-cancel")
            .Should().NotBeEmpty().And.OnlyContain(b => b.HasAttribute("disabled"));
        _library.RemoveCalls.Should().ContainSingle();

        // A second confirm while it runs (a double click) starts nothing.
        await cut.InvokeAsync(() => cut.FindComponent<MissingFileRow>().Instance.OnConfirm.InvokeAsync());
        _library.RemoveCalls.Should().ContainSingle();

        _library.MissingFiles = [Missing(2, "Forest")];
        gate.SetResult();

        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("Forest"));
        cut.FindAll("button.mf-remove, button.mf-remove-all, button.mf-recheck")
            .Should().OnlyContain(b => !b.HasAttribute("disabled"));
    }

    [Fact]
    public async Task AConfirmation_WhoseRowSfwHides_IsDismissed()
    {
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Spicy", nsfw: true));

        Row(cut, 2).QuerySelector("button.mf-remove")!.Click();
        cut.FindAll(".mf-confirm").Should().ContainSingle();

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.FindAll(".mf-confirm").Should().BeEmpty());
        cut.Markup.Should().NotContain("Spicy");

        // "Remove all" opened in NSFW mode covers the row SFW then hides: dismissed too.
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("Desert", "Spicy"));
        cut.Find("button.mf-remove-all").Click();
        cut.FindAll(".mf-confirm").Should().ContainSingle();

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.FindAll(".mf-confirm").Should().BeEmpty());
        _library.RemoveCalls.Should().BeEmpty();
    }

    [Fact]
    public void ARender_BeforeTheModeEventArrives_AlreadyHidesTheRow_AndItsConfirmation()
    {
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Spicy", nsfw: true));
        Row(cut, 2).QuerySelector("button.mf-remove")!.Click();

        // The service holds the new mode; its event has not reached the page yet.
        _mode.Mode = ContentMode.Sfw;
        cut.FindComponent<MissingFilesPage>().Render();

        RowNames(cut).Should().Equal("Desert");
        cut.Markup.Should().NotContain("Spicy");
        cut.FindAll(".mf-confirm").Should().BeEmpty();
        Text(cut, "p.hidden-note").Should().Be("1 hidden by SFW mode");
    }

    [Fact]
    public void AllRowsHidden_ShowsTheCount_NotTheEmptyText()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderList(Missing(1, "Spicy", nsfw: true), Missing(2, "Spicier", nsfw: true));

        Text(cut, "p.hidden-note").Should().Be("2 hidden by SFW mode");
        cut.FindAll("li.mf-row, .mf-empty, button.mf-remove-all").Should().BeEmpty();
        cut.Markup.Should().NotContain("Spic");
    }

    [Theory]
    [InlineData("check")]
    [InlineData("list")]
    public void ALibraryFailure_IsShownOnThePage(string failing)
    {
        if (failing == "check")
            _library.VerifyError = new InvalidOperationException("database is locked");
        else
            _library.MissingListError = new InvalidOperationException("database is locked");

        var cut = RenderPage();

        cut.WaitForAssertion(() => Text(cut, ".mf-error").Should().Be("Studio's library could not be opened: database is locked"));
        cut.FindAll(".mf-check, li.mf-row, .mf-head").Should().BeEmpty();
    }

    [Fact]
    public void AFailedRemoval_SaysSo_AndKeepsTheList()
    {
        _library.RemoveError = new InvalidOperationException("disk I/O error");
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"));

        Row(cut, 1).QuerySelector("button.mf-remove")!.Click();
        Row(cut, 1).QuerySelector("button.mf-confirm-remove")!.Click();

        cut.WaitForAssertion(() => Text(cut, ".mf-result").Should().Be("The entries could not be removed: disk I/O error"));
        RowNames(cut).Should().Equal("Desert", "Forest");
        cut.FindAll(".mf-confirm").Should().BeEmpty();
        cut.Find("button.mf-recheck").HasAttribute("disabled").Should().BeFalse();
        _library.MissingListReads.Should().Be(1);
    }

    [Fact]
    public void LibraryUnavailable_ShowsTheError_AndCallsNothing()
    {
        _database.Status = DatabaseStatus.Unavailable;
        _database.Error = "disk I/O error";

        var cut = RenderPage();

        Text(cut, ".mf-error").Should().Be("Studio's library could not be opened: disk I/O error");
        cut.FindAll(".mf-check, .mf-head").Should().BeEmpty();
        _library.Calls.Should().Be(0);
    }

    // ---------- owner's decision of 2026-12-11: the library opens in the background ----------

    [Theory]
    [InlineData(DatabaseStatus.NotInitialized)]
    [InlineData(DatabaseStatus.Opening)]
    public void WhileTheLibraryOpens_SaysSo_AndChecksNothing(DatabaseStatus status)
    {
        _database.Status = status;

        var cut = RenderPage();

        var waiting = cut.Find(".mf-page .mf-opening");
        waiting.TextContent.Should().Be("Opening your library…");
        waiting.GetAttribute("role").Should().Be("status");
        cut.FindAll(".mf-error, .mf-check, .mf-head, .mf-loading").Should().BeEmpty();
        cut.Markup.Should().NotContain("it has not been opened yet");
        _library.Calls.Should().Be(0);
    }

    [Fact]
    public void WhenTheLibraryIsReady_ThePageChecksOnce_WithoutTheUserDoingAnything()
    {
        _database.Status = DatabaseStatus.Opening;
        _library.MissingFiles = [Missing(1, "Desert")];
        var cut = RenderPage();
        cut.Find(".mf-opening");

        _database.SetStatus(DatabaseStatus.Ready);

        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("Desert"));
        cut.FindAll(".mf-opening").Should().BeEmpty();

        _database.RaiseChanged();
        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("Desert"));
        _library.VerifyCalls.Should().Be(1);
        _library.MissingListReads.Should().Be(1);
    }

    [Fact]
    public void WhenTheLibraryCannotBeOpened_ShowsWhy_AndChecksNothing()
    {
        _database.Status = DatabaseStatus.Opening;
        var cut = RenderPage();
        cut.Find(".mf-opening");

        _database.SetStatus(DatabaseStatus.Unavailable, "disk I/O error");

        cut.WaitForAssertion(() => Text(cut, ".mf-error").Should().Be("Studio's library could not be opened: disk I/O error"));
        cut.FindAll(".mf-opening").Should().BeEmpty();
        _library.Calls.Should().Be(0);
    }

    [Fact]
    public async Task ALateLibraryEvent_AfterThePageWent_TouchesNothing()
    {
        _database.Status = DatabaseStatus.Opening;
        RenderPage();
        var handlers = _database.EverSubscribed.ToList();
        handlers.Should().ContainSingle();

        await DisposeComponentsAsync();
        _database.ChangedSubscribers.Should().Be(0);

        _database.Status = DatabaseStatus.Ready;
        var act = () => Task.Run(() => handlers.ForEach(h => h()));
        await act.Should().NotThrowAsync();
        await Renderer.Dispatcher.InvokeAsync(() => { });
        _library.Calls.Should().Be(0);
    }

    [Fact]
    public void Prerender_WhileTheLibraryOpens_SaysSo_AndChecksNothing()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        _database.Status = DatabaseStatus.Opening;

        var cut = RenderPage();

        Text(cut, ".mf-page .mf-opening").Should().Be("Opening your library…");

        _database.SetStatus(DatabaseStatus.Ready);
        cut.WaitForAssertion(() => Text(cut, ".mf-page .mf-loading").Should().Be("Loading…"));
        _library.Calls.Should().Be(0);
    }

    [Fact]
    public async Task ARemoval_ThatEndsAfterThePageWent_IsNotCancelled_AndTouchesNothing()
    {
        var gate = HoldRemove();
        _library.RemoveAnswer = new RemoveResult(1, 0, 0);
        var cut = RenderList(Missing(1, "Desert"));
        Row(cut, 1).QuerySelector("button.mf-remove")!.Click();
        Row(cut, 1).QuerySelector("button.mf-confirm-remove")!.Click();
        cut.WaitForAssertion(() => _library.RemoveCalls.Should().ContainSingle());

        await DisposeComponentsAsync();

        // One short transaction: leaving does not cancel it.
        _library.RemoveTokens.Should().ContainSingle().Which.IsCancellationRequested.Should().BeFalse();

        gate.SetResult();
        await SettleAsync(_library.LastRemove);

        _library.MissingListReads.Should().Be(1);
    }

    // ---------- final review E4: keyboard focus through a removal ----------

    private const string FocusIdentifier = "Blazor._internal.domWrapper.focus";

    /// <summary>The element reference ID the last FocusAsync call went to.</summary>
    private string? LastFocused() =>
        JSInterop.Invocations[FocusIdentifier].LastOrDefault().Arguments is [ElementReference target, ..] ? target.Id : null;

    /// <summary>
    /// An element's reference ID, as bunit writes it into the markup. Only in the render that created the element: a
    /// later render of its component keeps the element but writes an empty ID, so read it before.
    /// </summary>
    private static string? RefOf(AngleSharp.Dom.IElement element) => element.GetAttribute("blazor:elementReference");

    [Fact]
    public void AConfirmation_IsAGroupNamedByItsQuestion_AndFocusesItsCancel()
    {
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"));

        Row(cut, 2).QuerySelector("button.mf-remove")!.GetAttribute("aria-label").Should().Be("Remove Forest.safetensors from the library");
        Row(cut, 2).QuerySelector("button.mf-remove")!.Click();

        var group = Row(cut, 2).QuerySelector(".mf-confirm")!;
        group.GetAttribute("role").Should().Be("group");
        var text = group.QuerySelector(".mf-confirm-text")!;
        text.Id.Should().NotBeNullOrEmpty();
        group.GetAttribute("aria-labelledby").Should().Be(text.Id);
        LastFocused().Should().NotBeNull().And.Be(RefOf(group.QuerySelector("button.mf-confirm-cancel")!));

        // "Remove all" too.
        cut.Find("button.mf-remove-all").Click();
        LastFocused().Should().Be(RefOf(cut.Find(".mf-listing > .mf-confirm button.mf-confirm-cancel")));
    }

    [Fact]
    public void Cancel_ReturnsTheFocusToTheButtonThatAsked()
    {
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"));
        var removeAll = RefOf(cut.Find("button.mf-remove-all"));
        removeAll.Should().NotBeNullOrEmpty();

        Row(cut, 2).QuerySelector("button.mf-remove")!.Click();
        Row(cut, 2).QuerySelector("button.mf-confirm-cancel")!.Click();

        // The row drew its Remove anew, so its ID is in this render's markup.
        LastFocused().Should().NotBeNull().And.Be(RefOf(Row(cut, 2).QuerySelector("button.mf-remove")!));

        cut.Find("button.mf-remove-all").Click();
        cut.Find("button.mf-confirm-cancel").Click();
        LastFocused().Should().Be(removeAll);
    }

    [Fact]
    public void ARemoval_FocusesTheResultLine()
    {
        _library.RemoveAnswer = new RemoveResult(1, 0, 0);
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"));

        Row(cut, 1).QuerySelector("button.mf-remove")!.Click();
        _library.MissingFiles = [Missing(2, "Forest")];
        Row(cut, 1).QuerySelector("button.mf-confirm-remove")!.Click();

        cut.WaitForAssertion(() => Text(cut, ".mf-result").Should().Be("Removed 1 entry."));
        cut.Find(".mf-result").GetAttribute("tabindex").Should().Be("-1");
        LastFocused().Should().NotBeNull().And.Be(RefOf(cut.Find(".mf-result")));
    }

    // ---------- final review E8: the destructive path against stale handlers ----------

    [Fact]
    public async Task AStaleConfirm_OfAQuestionThatWasReplaced_RemovesNothing()
    {
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"));
        cut.Find("button.mf-remove-all").Click();
        var staleRemove = cut.FindComponent<RemoveConfirmation>().Instance.OnRemove;
        cut.Find("button.mf-confirm-cancel").Click();
        Row(cut, 1).QuerySelector("button.mf-remove")!.Click();

        // The first question's Remove, clicked before the browser saw it go.
        await cut.InvokeAsync(() => staleRemove.InvokeAsync());

        _library.RemoveCalls.Should().BeEmpty();
        Row(cut, 1).QuerySelector(".mf-confirm").Should().NotBeNull();
    }

    [Fact]
    public async Task AStaleRemove_WhileACheckRuns_AsksNothing()
    {
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"));
        var row = cut.FindComponents<MissingFileRow>().Single(r => r.Instance.File.FileId == 1).Instance;
        var (staleAsk, staleFile) = (row.OnRemove, row.File);
        var gate = HoldCheck();
        cut.Find("button.mf-recheck").Click();
        cut.WaitForAssertion(() => _library.VerifyCalls.Should().Be(2));

        await cut.InvokeAsync(() => staleAsk.InvokeAsync(staleFile));
        await cut.InvokeAsync(gate.SetResult);

        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("Desert", "Forest"));
        cut.FindAll(".mf-confirm").Should().BeEmpty();
    }

    [Fact]
    public async Task AStaleRemove_OfARowNowOnADriveThatIsNotConnected_AsksNothing()
    {
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"));
        var row = cut.FindComponents<MissingFileRow>().Single(r => r.Instance.File.FileId == 1).Instance;
        var (staleAsk, staleFile) = (row.OnRemove, row.File);

        // The next check finds the drive gone.
        _library.MissingFiles = [Missing(1, "Desert", unreachable: true), Missing(2, "Forest")];
        cut.Find("button.mf-recheck").Click();
        cut.WaitForAssertion(() => Row(cut, 1).QuerySelector(".mf-offline").Should().NotBeNull());

        await cut.InvokeAsync(() => staleAsk.InvokeAsync(staleFile));

        cut.FindAll(".mf-confirm").Should().BeEmpty();
    }

    // A question opened by a stale click during a check, whose row the check then finds on a drive that is gone: the
    // list closes it, because only removable rows can be asked about.
    [Fact]
    public async Task AQuestion_WhoseRowIsNoLongerRemovable_Closes()
    {
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"));
        var row = cut.FindComponents<MissingFileRow>().Single(r => r.Instance.File.FileId == 1).Instance;
        var (staleAsk, staleFile) = (row.OnRemove, row.File);
        var gate = HoldCheck();
        cut.Find("button.mf-recheck").Click();
        cut.WaitForAssertion(() => _library.VerifyCalls.Should().Be(2));
        await cut.InvokeAsync(() => staleAsk.InvokeAsync(staleFile));

        _library.MissingFiles = [Missing(1, "Desert", unreachable: true), Missing(2, "Forest")];
        await cut.InvokeAsync(gate.SetResult);

        cut.WaitForAssertion(() => Row(cut, 1).QuerySelector(".mf-offline").Should().NotBeNull());
        cut.FindAll(".mf-confirm").Should().BeEmpty();
    }

    [Fact]
    public void AListReadThatFails_AfterARemoval_KeepsTheResult_AndSaysWhyBesideIt()
    {
        _library.RemoveAnswer = new RemoveResult(1, 0, 0);
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"));
        Row(cut, 1).QuerySelector("button.mf-remove")!.Click();
        _library.MissingListError = new InvalidOperationException("database is locked");

        Row(cut, 1).QuerySelector("button.mf-confirm-remove")!.Click();

        cut.WaitForAssertion(() => Text(cut, ".mf-result").Should().Be("Removed 1 entry."));
        Text(cut, ".mf-list-error").Should().Be("The list could not be read again: database is locked The list below is from before the removal.");
        cut.FindAll(".mf-head").Should().ContainSingle();
        cut.FindAll(".mf-error:not(.mf-list-error)").Should().BeEmpty();

        // The next action clears it.
        _library.MissingListError = null;
        Row(cut, 2).QuerySelector("button.mf-remove")!.Click();
        cut.FindAll(".mf-list-error, .mf-result").Should().BeEmpty();
    }

    [Fact]
    public void WhileTheListIsReadAfterAFinishedCheck_ThereIsNoCancel()
    {
        var list = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _library.MissingListGate = list;
        _library.MissingFiles = [Missing(1, "Desert")];

        var cut = RenderPage();

        cut.WaitForAssertion(() => _library.MissingListReads.Should().Be(1));
        cut.FindAll(".mf-check").Should().ContainSingle();
        cut.FindAll(".mf-check button.lv-cancel").Should().BeEmpty();

        list.SetResult();
        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("Desert"));
    }

    [Fact]
    public async Task AStaleReport_AfterTheNewChecksReport_IsDropped()
    {
        var first = HoldCheck();
        _library.MissingFiles = [Missing(1, "Desert")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => _library.VerifyCalls.Should().Be(1));
        cut.Find(".mf-check button.lv-cancel").Click();
        cut.WaitForAssertion(() => cut.FindAll(".mf-stopped").Should().ContainSingle());
        var firstProgress = _library.VerifyProgress!;

        HoldCheck();
        cut.Find("button.mf-recheck").Click();
        cut.WaitForAssertion(() => _library.VerifyCalls.Should().Be(2));

        _library.VerifyProgress!.Report((200, 900));
        await Task.Run(() => firstProgress.Report((600, 900)));
        await SettleAsync(null);

        Text(cut, ".mf-check .lv-progress-count").Should().Be("Checking 200 of 900 files…");
        first.Task.IsCanceled.Should().BeTrue();
    }

    [Fact]
    public void Confirming_AfterTheModeChangedWithoutItsEvent_SendsNothing()
    {
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Spicy", nsfw: true));
        Row(cut, 2).QuerySelector("button.mf-remove")!.Click();

        // The service holds the new mode; its event has not reached the page yet. The button is still on screen.
        _mode.Mode = ContentMode.Sfw;
        Row(cut, 2).QuerySelector("button.mf-confirm-remove")!.Click();

        _library.RemoveCalls.Should().BeEmpty();
        cut.Markup.Should().NotContain("Spicy");
    }

    // With ~1,100 rows, a confirmation on one row must not render the others.
    [Fact]
    public void OpeningAConfirmation_RendersOnlyItsRow()
    {
        var cut = RenderList(Missing(1, "Desert"), Missing(2, "Forest"), Missing(3, "Neon"));
        var rows = cut.FindComponents<MissingFileRow>().ToDictionary(r => r.Instance.File.FileId);
        var renders = rows.ToDictionary(r => r.Key, r => r.Value.RenderCount);

        Row(cut, 2).QuerySelector("button.mf-remove")!.Click();

        Row(cut, 2).QuerySelector(".mf-confirm").Should().NotBeNull();
        rows[2].RenderCount.Should().BeGreaterThan(renders[2]);
        rows[1].RenderCount.Should().Be(renders[1]);
        rows[3].RenderCount.Should().Be(renders[3]);

        // Cancelling renders that row back, and no other.
        renders = rows.ToDictionary(r => r.Key, r => r.Value.RenderCount);
        Row(cut, 2).QuerySelector("button.mf-confirm-cancel")!.Click();
        rows[2].RenderCount.Should().BeGreaterThan(renders[2]);
        rows[1].RenderCount.Should().Be(renders[1]);
        rows[3].RenderCount.Should().Be(renders[3]);

        // So does "Remove all": it opens above the list and renders no row.
        renders = rows.ToDictionary(r => r.Key, r => r.Value.RenderCount);
        cut.Find("button.mf-remove-all").Click();
        rows.Should().AllSatisfy(r => r.Value.RenderCount.Should().Be(renders[r.Key]));
    }
}
