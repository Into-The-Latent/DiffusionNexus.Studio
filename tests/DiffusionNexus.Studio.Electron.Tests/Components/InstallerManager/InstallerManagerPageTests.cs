using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Studio.Electron.Components.Pages.InstallerManager;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.InstallerManager;

/// <summary>The Installer Manager's History tab (#25).</summary>
public class InstallerManagerPageTests : InstallerManagerContext
{
    private IRenderedComponent<InstallerManagerPage> Page()
    {
        var cut = Render<InstallerManagerPage>();
        cut.WaitForState(() => cut.FindAll(".im-loading").Count == 0, PatientWaits.Guard);
        return cut;
    }

    private static List<string> Rows(IRenderedComponent<InstallerManagerPage> cut) => [.. cut.FindAll(".im-run").Select(r => r.GetAttribute("data-id")!)];

    private static List<string> Pills(IRenderedComponent<InstallerManagerPage> cut) => [.. cut.FindAll(".im-pills button").Select(b => b.TextContent.Trim())];

    private static IElement Row(IRenderedComponent<InstallerManagerPage> cut, string id) => cut.Find($".im-run[data-id='{id}']");

    private static Task Choose(IRenderedComponent<InstallerManagerPage> cut, string label) =>
        cut.InvokeAsync(() => cut.FindAll(".im-pills button").Single(b => b.TextContent.Trim().StartsWith(label, StringComparison.Ordinal)).Click());

    [Fact]
    public void WithoutAnyRun_ThePageSaysSo()
    {
        var cut = Page();

        cut.Find(".im-empty").TextContent.Should().Be("Nothing has been run yet.");
        cut.Find(".im-tabs button.on").TextContent.Should().Be("History");
        cut.FindAll(".im-tabs button")[0].HasAttribute("disabled").Should().BeTrue("managing the installs comes later");
    }

    // "Nothing" would be a claim before anybody has looked.
    [Fact]
    public async Task UntilTheHistoryIsRead_ThePageSaysThatItReads()
    {
        var gate = new TaskCompletionSource();
        History.Gates.Enqueue(gate);

        var cut = Render<InstallerManagerPage>();
        cut.Find(".im-loading").TextContent.Should().StartWith("Reading the history");
        cut.FindAll(".im-empty").Should().BeEmpty();

        gate.SetResult();
        cut.WaitForAssertion(() => cut.Find(".im-empty"), PatientWaits.Guard);
        await Wait.Until(() => Log.Messages.Any(m => m.Contains("(0 runs)")), "the line in the log");
    }

    [Fact]
    public void ARow_SaysWhatWasRunWhenByWhomAndHowItEnded()
    {
        History.Runs.Add(Run("a"));
        var row = Row(Page(), "a");

        var local = TimeZoneInfo.ConvertTime(Clock.GetUtcNow().AddHours(-1), Clock.LocalTimeZone);
        row.QuerySelector(".im-when")!.TextContent.Should().Contain($"{local:HH:mm}").And.Contain("took 11 min").And.Contain(Installer);
        row.QuerySelector(".im-what")!.TextContent.Should().Contain("Workload a").And.Contain("Install").And.Contain(Path.GetTempPath()).And.Contain("Message of a");
        row.QuerySelector(".im-badge")!.TextContent.Should().Be("Completed");
        row.QuerySelector("a")!.GetAttribute("href").Should().Be("installer-manager/history/a");
        row.QuerySelectorAll("button").Should().OnlyContain(b => !b.HasAttribute("disabled"));
        row.QuerySelectorAll(".im-folder").Should().BeEmpty();
    }

    [Theory]
    [InlineData(InstallRunStatus.Running, "Running", "grey", "Started")]
    [InlineData(InstallRunStatus.DidNotFinish, "Did not finish", "grey", "The app was closed or stopped during this run.")]
    [InlineData(InstallRunStatus.Failed, "Failed", "bad", "Message of a")]
    [InlineData(InstallRunStatus.CompletedWithProblems, "Completed with problems", "warn", "Message of a")]
    [InlineData(InstallRunStatus.Cancelled, "Cancelled", "grey", "Message of a")]
    public void ABadge_SaysHowTheRunEnded(InstallRunStatus status, string badge, string look, string message)
    {
        History.Runs.Add(Run("a", status));
        var row = Row(Page(), "a");

        row.QuerySelector(".im-badge")!.TextContent.Should().Be(badge);
        row.QuerySelector(".im-badge")!.ClassList.Should().Contain(look);
        row.QuerySelector(".im-message")!.TextContent.Should().StartWith(message);
    }

    [Fact]
    public void WithRunsOfOneApp_ThereAreNoPillsForApps()
    {
        History.Runs.AddRange([Run("a"), Run("b", InstallRunStatus.Failed)]);

        Pills(Page()).Should().Equal("All 2", "Problems 1");
    }

    // The number on a pill is the number of rows its click shows, whatever the other group says.
    [Fact]
    public async Task WithRunsOfTwoApps_EveryPillShowsAsManyRowsAsItSays()
    {
        History.Runs.AddRange(
        [
            Run("a"), Run("b", InstallRunStatus.Failed), Run("c", InstallRunStatus.DidNotFinish), Run("d", InstallRunStatus.Cancelled),
            Run("e", app: Studio), Run("f", InstallRunStatus.CompletedWithProblems, Studio),
        ]);
        var cut = Page();
        Pills(cut).Should().Equal("All 6", "Problems 3", "All apps 6", $"{Installer} 4", $"{Studio} 2");

        foreach (var status in new[] { "All ", "Problems" })
        {
            foreach (var app in new[] { "All apps", Installer, Studio })
            {
                await Choose(cut, status == "All " ? Pills(cut)[0] : status);
                await Choose(cut, app);

                var on = cut.FindAll(".im-pills button.on").Select(b => b.TextContent.Trim()).ToList();
                on.Should().HaveCount(2).And.OnlyContain(label => label.EndsWith($" {Rows(cut).Count}", StringComparison.Ordinal), $"{status} and {app} are chosen");
            }
        }

        Rows(cut).Should().Equal("f");
    }

    [Fact]
    public async Task FiltersThatMatchNothing_SaySo()
    {
        History.Runs.Add(Run("a"));
        var cut = Page();

        await Choose(cut, "Problems");

        cut.Find(".im-empty").TextContent.Should().Be("No runs match these filters.");
    }

    // Only the newest 50 are kept: the chosen app's last run can go while the page is open.
    [Fact]
    public async Task WhenTheChosenAppsLastRunIsGone_AllAppsIsChosen()
    {
        History.Runs.AddRange([Run("a"), Run("b", app: Studio), Run("c", app: "A third app")]);
        var cut = Page();
        await Choose(cut, Studio);
        Rows(cut).Should().Equal("b");

        History.Runs.RemoveAt(1);
        await cut.InvokeAsync(Focus.RaiseReturned);

        cut.WaitForAssertion(() => Rows(cut).Should().Equal("a", "c"), PatientWaits.Guard);
        cut.FindAll(".im-pills button.on").Select(b => b.TextContent.Trim()).Should().Equal("All 2", "All apps 2");
    }

    // The installer ran something while Studio was behind it.
    [Fact]
    public async Task ComingBackToTheWindow_ReadsTheHistoryAgain()
    {
        History.Runs.Add(Run("a", InstallRunStatus.Running));
        var cut = Page();

        History.Runs[0] = Run("a");
        History.Runs.Insert(0, Run("b", InstallRunStatus.Running));
        await cut.InvokeAsync(Focus.RaiseReturned);

        cut.WaitForAssertion(() => Rows(cut).Should().Equal("b", "a"), PatientWaits.Guard);
        Row(cut, "a").QuerySelector(".im-badge")!.TextContent.Should().Be("Completed");
    }

    // Studio's engine is being installed while its page is open: nobody leaves the window for that.
    [Fact]
    public void ARunOfStudiosOwn_ShowsAtOnceThatItBeganAndThatItEnded()
    {
        var cut = Page();

        History.Runs.Add(Run("a", InstallRunStatus.Running, Studio));
        Own.RaiseChanged();
        cut.WaitForAssertion(() => Rows(cut).Should().Equal("a"), PatientWaits.Guard);

        History.Runs[0] = Run("a", app: Studio);
        Own.RaiseChanged();
        cut.WaitForAssertion(() => Row(cut, "a").QuerySelector(".im-badge")!.TextContent.Should().Be("Completed"), PatientWaits.Guard);
    }

    [Fact]
    public async Task AfterThePageIsLeft_ARunOfStudiosOwnReadsNothing()
    {
        Page();
        await DisposeComponentsAsync();

        Own.RaiseChanged();

        History.Lists.Should().Be(1);
    }

    [Fact]
    public async Task ASlowerOlderList_DoesNotTakeTheNewOnesPlace()
    {
        History.Runs.Add(Run("a"));
        var cut = Page();
        var slow = new TaskCompletionSource();
        History.Gates.Enqueue(slow);

        await cut.InvokeAsync(Focus.RaiseReturned);
        await Wait.Until(() => History.Lists == 2 && History.Gates.Count == 0, "the slow look to begin");
        History.Runs.Insert(0, Run("b"));
        await cut.InvokeAsync(Focus.RaiseReturned);
        cut.WaitForAssertion(() => Rows(cut).Should().Equal("b", "a"), PatientWaits.Guard);

        slow.SetResult();
        await Wait.Until(() => Log.Messages.Count(m => m.Contains(" done ")) == 3, "the slow look to end");
        await cut.InvokeAsync(() => { });
        Rows(cut).Should().Equal("b", "a");
    }

    [Fact]
    public async Task OpenFolder_OpensTheFolderOfItsRun()
    {
        History.Runs.Add(Run("a"));
        var cut = Page();

        await cut.InvokeAsync(() => cut.Find(".im-open-folder").Click());

        await Wait.Until(() => Desktop.OpenedFolders.Count > 0, "the folder");
        Desktop.OpenedFolders.Should().Equal(Path.GetTempPath());
    }

    [Fact]
    public void AFolderThatIsGone_OrOnADriveThatIsOff_CannotBeOpenedAndSaysWhy()
    {
        var gone = Path.Combine(Path.GetTempPath(), $"dn-gone-{Guid.NewGuid():N}");
        Reach.Away.Add(@"Q:\ComfyUI");
        History.Runs.AddRange([Run("a", folder: gone), Run("b", folder: @"Q:\ComfyUI"), Run("c")]);
        var cut = Page();

        cut.WaitForAssertion(() => Row(cut, "b").QuerySelector(".im-folder")!.TextContent.Should().Be("This folder cannot be reached right now."), PatientWaits.Guard);
        cut.WaitForAssertion(() => Row(cut, "a").QuerySelector(".im-folder")!.TextContent.Should().Be("This folder does not exist."), PatientWaits.Guard);
        cut.FindAll(".im-open-folder").Select(b => b.HasAttribute("disabled")).Should().Equal(true, true, false);
    }

    // It went after the list was read. Explorer would open some other folder for it.
    [Fact]
    public async Task AFolderThatWentSince_IsNotOpened_AndItsRowSaysSo()
    {
        var folder = Directory.CreateTempSubdirectory("dn-went-").FullName;
        History.Runs.Add(Run("a", folder: folder));
        var cut = Page();
        Directory.Delete(folder);

        await cut.InvokeAsync(() => cut.Find(".im-open-folder").Click());

        cut.WaitForAssertion(() => cut.Find(".im-folder").TextContent.Should().Be("This folder does not exist."), PatientWaits.Guard);
        Desktop.OpenedFolders.Should().BeEmpty();
    }

    // A network drive that is off answers after many seconds. The list must not wait for it, and a click must not open five windows then.
    [Fact]
    public async Task AFolderThatDoesNotAnswer_HoldsUpNothing_AndOpensOnce()
    {
        Reach.Gate = new TaskCompletionSource();
        History.Runs.Add(Run("a"));
        var cut = Render<InstallerManagerPage>();
        await Wait.Until(() => { Clock.Advance(InstallerManagerPage.Brief); return cut.FindAll(".im-run").Count == 1; }, "the list");

        await cut.InvokeAsync(() => cut.Find(".im-open-folder").Click());
        await Wait.Until(() => { Clock.Advance(InstallerManagerPage.Brief); return cut.FindAll(".im-folder").Count == 1; }, "the row's word");
        cut.Find(".im-folder").TextContent.Should().Be("Looking for the folder…");
        cut.Find(".im-open-folder").HasAttribute("disabled").Should().BeTrue();
        Reach.Looks.Should().Be(1, "it is being asked already");

        Reach.Gate.SetResult();
        await Wait.Until(() => Desktop.OpenedFolders.Count > 0, "the folder");
        cut.WaitForAssertion(() => cut.FindAll(".im-folder").Should().BeEmpty(), PatientWaits.Guard);
        Desktop.OpenedFolders.Should().ContainSingle();
    }

    [Fact]
    public async Task AFolderThatAnswersAfterTheListIsThere_ChangesItsRowByItself()
    {
        Reach.Gate = new TaskCompletionSource();
        Reach.Away.Add(@"Q:\ComfyUI");
        History.Runs.Add(Run("a", folder: @"Q:\ComfyUI"));
        var cut = Render<InstallerManagerPage>();
        await Wait.Until(() => { Clock.Advance(InstallerManagerPage.Brief); return cut.FindAll(".im-run").Count == 1; }, "the list");
        cut.FindAll(".im-folder").Should().BeEmpty("nothing is known yet");

        Reach.Gate.SetResult();

        cut.WaitForAssertion(() => cut.Find(".im-folder").TextContent.Should().Be("This folder cannot be reached right now."), PatientWaits.Guard);
    }

    [Fact]
    public async Task AFolderThatAnswersAfterThePageWasLeft_IsNotOpened()
    {
        Reach.Gate = new TaskCompletionSource();
        History.Runs.Add(Run("a"));
        var cut = Render<InstallerManagerPage>();
        await Wait.Until(() => { Clock.Advance(InstallerManagerPage.Brief); return cut.FindAll(".im-run").Count == 1; }, "the list");
        var click = cut.InvokeAsync(() => cut.Find(".im-open-folder").ClickAsync(new()));

        await cut.InvokeAsync(cut.Instance.Dispose);
        Reach.Gate.SetResult();
        await click.WaitAsync(PatientWaits.Guard);

        Desktop.OpenedFolders.Should().BeEmpty();
    }

    [Fact]
    public void ARunWithoutALog_SaysWhyItsButtonsAreOff()
    {
        History.Runs.Add(Run("a", hasLog: false));
        var row = Row(Page(), "a");

        row.QuerySelector(".im-open-log")!.HasAttribute("disabled").Should().BeTrue();
        row.QuerySelector(".im-copy-log")!.HasAttribute("disabled").Should().BeTrue();
        row.TextContent.Should().Contain("No log was saved for this run.");
    }
}
