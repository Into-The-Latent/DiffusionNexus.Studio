using Bunit;
using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Studio.Electron.Components.Pages.InstallerManager;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;
using LogLevel = DiffusionNexus.Installer.SDK.Models.Enums.LogLevel;

namespace DiffusionNexus.Studio.Electron.Tests.Components.InstallerManager;

/// <summary>One recorded run's own page, and its two log buttons (#25).</summary>
public class InstallRunPageTests : InstallerManagerContext
{
    private IRenderedComponent<InstallRunPage> Page(string id)
    {
        var cut = Render<InstallRunPage>(p => p.Add(c => c.Id, id));
        cut.WaitForState(() => cut.FindAll(".im-loading").Count == 0, PatientWaits.Guard);
        return cut;
    }

    private static string Lines(int count) => string.Concat(Enumerable.Range(1, count).Select(i => $"line {i}\r\n"));

    [Fact]
    public void ARun_ShowsItsFactsItsLogAndItsReport()
    {
        History.Runs.Add(Run("a", InstallRunStatus.Failed, report: [new InstallReportEntry { PlannedOperation = "Download the model", Category = InstallReportCategory.Model, Outcome = InstallReportOutcome.Failed, Comment = "no network", IsWarning = true }]));
        History.Logs["a"] = Lines(3);
        var cut = Page("a");

        cut.Find("h1").TextContent.Should().Be("Failed");
        cut.Find(".im-lead").TextContent.Should().StartWith("Workload a · Install · ").And.EndWith(" · took 11 min");
        cut.Find(".im-facts").TextContent.Should().Contain("Message of a").And.Contain(Path.GetTempPath()).And.Contain($"{Installer} 9.8.7").And.NotContain("Catalog");
        cut.Find(".im-log").TextContent.ReplaceLineEndings("\n").Should().Be("line 1\nline 2\nline 3");
        cut.FindAll(".im-log-note").Should().BeEmpty();
        cut.Find(".im-report tr.warn").TextContent.Should().Be("Download the modelFailedno network");
        cut.Find(".im-back").GetAttribute("href").Should().Be("installer-manager");
    }

    [Fact]
    public void ALongLog_ShowsItsEndAndSaysSo()
    {
        History.Runs.Add(Run("a"));
        History.Logs["a"] = Lines(12_345);
        var cut = Page("a");

        cut.Find(".im-log-note").TextContent.Should().Be("Showing the last 1,000 of 12,345 lines. Open log shows all.");
        cut.Find(".im-log").TextContent.ReplaceLineEndings("\n").Should().StartWith("line 11346\n").And.EndWith("line 12345");
    }

    [Theory]
    [InlineData(InstallRunStatus.DidNotFinish, "The report is saved when a run ends.")]
    [InlineData(InstallRunStatus.Completed, "This run has no report.")]
    public void ARunWithoutAReport_SaysWhy(InstallRunStatus status, string why)
    {
        History.Runs.Add(Run("a", status, hasLog: false));
        var cut = Page("a");

        cut.FindAll(".im-report").Should().BeEmpty();
        cut.Markup.Should().Contain(why).And.Contain("No log was saved for this run.");
    }

    [Fact]
    public void AnIdNobodyKnows_IsNoLongerInTheHistory()
    {
        Page("..\\x").Find(".im-empty").TextContent.Should().Be("This run is no longer in the history.");
    }

    // The same page is used again for another address.
    [Fact]
    public void AnotherRunsAddress_ShowsThatRun()
    {
        History.Runs.AddRange([Run("a"), Run("b", InstallRunStatus.Failed)]);
        var cut = Page("a");

        cut.Render(p => p.Add(c => c.Id, "b"));

        cut.WaitForAssertion(() => cut.Find(".im-lead").TextContent.Should().StartWith("Workload b"), PatientWaits.Guard);
        cut.Find("h1").TextContent.Should().Be("Failed");
    }

    [Fact]
    public async Task ASlowerReadOfTheRunBefore_DoesNotTakeTheNewOnesPlace()
    {
        History.Runs.AddRange([Run("a"), Run("b", InstallRunStatus.Failed)]);
        var slow = History.HeldRuns["a"] = new TaskCompletionSource();
        var cut = Render<InstallRunPage>(p => p.Add(c => c.Id, "a"));
        await Wait.Until(() => Volatile.Read(ref History.Gets) == 1, "the slow read to begin");

        cut.Render(p => p.Add(c => c.Id, "b"));
        cut.WaitForAssertion(() => cut.Find(".im-lead").TextContent.Should().StartWith("Workload b"), PatientWaits.Guard);
        slow.SetResult();
        await Wait.Until(() => Log.Messages.Count(m => m.StartsWith("Reading a run of the install history: done", StringComparison.Ordinal)) == 2, "the slow read to end");
        await cut.InvokeAsync(() => { });

        cut.Find(".im-lead").TextContent.Should().StartWith("Workload b");
    }

    // A network drive that is off answers after many seconds.
    [Fact]
    public async Task ADriveThatDoesNotAnswer_DoesNotHoldUpTheRun()
    {
        Reach.Gate = new TaskCompletionSource();
        Reach.Away.Add(@"Q:\ComfyUI");
        History.Runs.Add(Run("a", folder: @"Q:\ComfyUI"));
        var cut = Render<InstallRunPage>(p => p.Add(c => c.Id, "a"));

        await Wait.Until(() => { Clock.Advance(InstallerManagerPage.Brief); return cut.FindAll(".im-facts").Count == 1; }, "the run");
        cut.Find(".im-facts").TextContent.Should().NotContain("cannot be reached");

        Reach.Gate.SetResult();
        cut.WaitForAssertion(() => cut.Find(".im-facts").TextContent.Should().Contain("This folder cannot be reached right now."), PatientWaits.Guard);
    }

    [Fact]
    public async Task ARunThatIsOver_IsNotReadAgain()
    {
        History.Runs.Add(Run("a"));
        var cut = Page("a");

        await cut.InvokeAsync(Focus.RaiseReturned);
        await cut.InvokeAsync(() => { });

        History.Gets.Should().Be(1);
    }

    [Fact]
    public void ARunOfStudiosOwn_ShowsItsEndAtOnce()
    {
        History.Runs.Add(Run("a", InstallRunStatus.Running, Studio));
        History.Logs["a"] = Lines(1);
        var cut = Page("a");

        History.Runs[0] = Run("a", app: Studio);
        History.Logs["a"] = Lines(2);
        Own.RaiseChanged();

        cut.WaitForAssertion(() => cut.Find("h1").TextContent.Should().Be("Completed"), PatientWaits.Guard);
        cut.Find(".im-log").TextContent.Should().EndWith("line 2");
    }

    // It was opened a moment before the end: the first look has seen "Running", and is not on the page yet.
    [Fact]
    public async Task ARunOfStudiosOwnThatEndsWhileThePageIsRead_IsNotLeftRunning()
    {
        History.Runs.Add(Run("a", InstallRunStatus.Running, Studio));
        var held = History.HeldRuns["a"] = new TaskCompletionSource();
        var cut = Render<InstallRunPage>(p => p.Add(x => x.Id, "a"));
        await Wait.Until(() => History.Gets == 1, "the first look");

        History.Runs[0] = Run("a", app: Studio);
        Own.RaiseChanged();
        cut.WaitForAssertion(() => cut.Find("h1").TextContent.Should().Be("Completed"), PatientWaits.Guard);

        held.SetResult();
        await cut.InvokeAsync(() => { });
        cut.Find("h1").TextContent.Should().Be("Completed");
    }

    [Fact]
    public async Task ARunThatWasUnderWay_IsReadAgainWhenTheUserComesBack()
    {
        History.Runs.Add(Run("a", InstallRunStatus.Running));
        History.Logs["a"] = Lines(1);
        var cut = Page("a");

        History.Runs[0] = Run("a");
        History.Logs["a"] = Lines(2);
        await cut.InvokeAsync(Focus.RaiseReturned);

        cut.WaitForAssertion(() => cut.Find("h1").TextContent.Should().Be("Completed"), PatientWaits.Guard);
        cut.Find(".im-log").TextContent.Should().EndWith("line 2");
    }

    [Fact]
    public async Task OpenLog_OpensTheHistorysFile_AndSaysWhenWindowsRefuses()
    {
        History.Runs.Add(Run("a"));
        History.Logs["a"] = Lines(1);
        var cut = Page("a");

        await cut.InvokeAsync(() => cut.Find(".im-open-log").ClickAsync(new()));
        Desktop.OpenedTexts.Should().Equal(@"C:\history\a.log.txt");
        cut.Find(".im-said").TextContent.Should().BeEmpty();

        Desktop.CannotOpenTexts = true;
        await cut.InvokeAsync(() => cut.Find(".im-open-log").ClickAsync(new()));
        cut.Find(".im-said").TextContent.Should().Be("Windows could not open the log. The Console says why.");
    }

    // The other app keeps only the newest 50.
    [Fact]
    public async Task ALogThatWentSince_IsSaid()
    {
        History.Runs.Add(Run("a"));
        History.Logs["a"] = Lines(1);
        var cut = Page("a");
        History.Logs.Clear();

        await cut.InvokeAsync(() => cut.Find(".im-open-log").ClickAsync(new()));
        cut.Find(".im-said").TextContent.Should().Be("No log was saved for this run.");
        await cut.InvokeAsync(() => cut.Find(".im-copy-log").ClickAsync(new()));
        cut.Find(".im-said").TextContent.Should().Be("No log was saved for this run.");

        Desktop.OpenedTexts.Should().BeEmpty();
        Clipboard.Copied.Should().BeEmpty();
    }

    [Fact]
    public async Task CopyLog_CopiesAllOfIt_NotOnlyWhatIsShown()
    {
        History.Runs.Add(Run("a"));
        History.Logs["a"] = Lines(1_500);
        var cut = Page("a");

        await cut.InvokeAsync(() => cut.Find(".im-copy-log").ClickAsync(new()));

        Clipboard.Copied.Should().ContainSingle().Which.Split(Environment.NewLine).Should().HaveCount(1_500);
        cut.Find(".im-said").TextContent.Should().Be("Copied");

        Clock.Advance(TimeSpan.FromSeconds(5));
        cut.WaitForAssertion(() => cut.Find(".im-said").TextContent.Should().BeEmpty(), PatientWaits.Guard);
    }

    [Fact]
    public async Task ALogTooLongForTheClipboard_IsCopiedFromItsEnd_AndSaysSo()
    {
        History.Runs.Add(Run("a"));
        History.Logs["a"] = string.Concat(Enumerable.Range(1, 1_000).Select(i => $"{i:0000} {new string('x', 1_993)}\n"));
        var cut = Page("a");

        await cut.InvokeAsync(() => cut.Find(".im-copy-log").ClickAsync(new()));

        Clipboard.Copied.Should().ContainSingle().Which.Should().EndWith("x").And.Contain("1000 x").And.NotContain("0001 x");
        cut.Find(".im-said").TextContent.Should().MatchRegex(@"^The last 4\d\d of 1,000 lines copied: more do not fit on the clipboard\.$");
    }

    [Fact]
    public async Task ALineThatIsTooLongAlone_IsNotCopied_AndSaysWhereToSeeIt()
    {
        History.Runs.Add(Run("a"));
        History.Logs["a"] = new string('x', 950_000);
        var cut = Page("a");

        await cut.InvokeAsync(() => cut.Find(".im-copy-log").ClickAsync(new()));

        Clipboard.Copied.Should().BeEmpty();
        cut.Find(".im-said").TextContent.Should().Be("The log does not fit on the clipboard. Open log shows it.");
    }

    [Fact]
    public async Task AClipboardThatFails_IsSaid_AndIsInTheLog()
    {
        History.Runs.Add(Run("a"));
        History.Logs["a"] = Lines(1);
        Clipboard.Error = new InvalidOperationException("the bridge is gone");
        var cut = Page("a");

        await cut.InvokeAsync(() => cut.Find(".im-copy-log").ClickAsync(new()));

        cut.Find(".im-said").TextContent.Should().Be("Not copied");
        Log.Line("The log of an install could not be copied.").Detail.Should().Contain("the bridge is gone");
    }

    // A PC the installer never ran on. Looking is no reason to make the folder.
    [Fact]
    public void WithoutAHistoryFolder_NothingHasBeenRun_AndNoFolderIsMade()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"dn-history-{Guid.NewGuid():N}");
        History.Real = new FileInstallHistory(new InstallHistoryOptions { Folder = folder });

        var list = Render<InstallerManagerPage>();

        list.WaitForAssertion(() => list.Find(".im-empty").TextContent.Should().Be("Nothing has been run yet."), PatientWaits.Guard);
        Directory.Exists(folder).Should().BeFalse();
    }

    // The SDK's own history, on a folder of the test: what the installer writes is what Studio shows.
    [Fact]
    public void ARunTheInstallerRecorded_IsShownWithItsLogAndItsOutcome()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"dn-history-{Guid.NewGuid():N}");
        try
        {
            var real = new FileInstallHistory(new InstallHistoryOptions { Folder = folder });
            var run = real.Begin(new InstallRunStart
            {
                App = new InstallRunApp(Installer, "9.8.7"), Kind = InstallRunKind.ModelDownload, WorkloadName = "Krea", TargetFolder = Path.GetTempPath(), StartedAt = Clock.GetUtcNow(),
            });
            run.AppendLog(Clock.GetUtcNow(), LogLevel.Info, "Downloading");
            run.Complete(new InstallRunEnd
            {
                Outcome = InstallRunOutcome.Completed, Headline = "Download complete", Message = "All there", OutcomeText = "Completed: All there", EndedAt = Clock.GetUtcNow().AddMinutes(1),
            });
            History.Real = real;

            var list = Render<InstallerManagerPage>();
            list.WaitForAssertion(() => list.Find(".im-badge").TextContent.Should().Be("Download complete"), PatientWaits.Guard);
            var cut = Page(run.Id!);

            cut.Find("h1").TextContent.Should().Be("Download complete");
            cut.Find(".im-lead").TextContent.Should().StartWith("Krea · Model download · ");
            cut.Find(".im-log").TextContent.Should().Contain("Downloading").And.Contain("Outcome: Completed: All there");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
