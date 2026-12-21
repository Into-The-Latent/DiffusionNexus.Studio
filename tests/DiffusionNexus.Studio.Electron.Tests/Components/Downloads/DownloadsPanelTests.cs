using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Electron.Components.Downloads;
using DiffusionNexus.Studio.Electron.Components.Pages.Settings;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static DiffusionNexus.Studio.Electron.Tests.Support.FakeDownloads;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Downloads;

/// <summary>The footer's download cell, the Downloads panel and the setting "At the same time" (#43).</summary>
public sealed class DownloadsPanelTests : BunitContext
{
    private const long MB = 1024 * 1024;

    private readonly FakeDownloads _downloads = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly FakeDesktopShell _shell = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly FreeSpace _space = new();
    private readonly LoraFolderChanges _folderChanges = new();

    public DownloadsPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IDownloads>(_downloads);
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.Waitlist.IWaitlist>(new FakeWaitlist());
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton<IDesktopShell>(_shell);
        Services.AddSingleton<IStudioSettingsStore>(_settings);
        Services.AddSingleton<IFreeSpace>(_space);
        Services.AddScoped<DownloadsPanelState>();
        Services.AddSingleton(_folderChanges);
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private DownloadsPanelState Panel => Services.GetRequiredService<DownloadsPanelState>();

    private void Jobs(params DownloadJob[] jobs) => _downloads.Current = new DownloadsSnapshot(jobs, false);

    private static DownloadJob Running(string title = "Plastic Toy World", long done = 50 * MB, string key = "a", bool nsfw = false) =>
        Job(Request(title, key, nsfw: nsfw), DownloadState.Running, done, 228 * MB, 2 * MB);

    // ---------- the footer ----------

    [Fact]
    public void Idle_SaysNoDownloadsRunning() =>
        Render<DownloadsFooterCell>().Find(".dlcell").TextContent.Trim().Should().Be("No downloads running");

    [Fact]
    public void OneRunning_NamesIt_WithSizeAndSpeed()
    {
        Jobs(Running());

        Render<DownloadsFooterCell>().Find(".dlcell").TextContent.Trim().Should().Be("Plastic Toy World · 178.0 MB left · 2.0 MB/s");
    }

    [Fact]
    public void Several_CountsThem()
    {
        Jobs(Running(), Job(Request("Other", "b"), DownloadState.Queued));

        Render<DownloadsFooterCell>().Find(".dlcell").TextContent.Trim().Should().Be("2 downloads · 406.0 MB left · 2.0 MB/s");
    }

    [Fact]
    public void AllPaused_SaysPaused()
    {
        _downloads.Current = new DownloadsSnapshot([Job(Request(), DownloadState.Paused, 50 * MB, 228 * MB)], AllPaused: true);

        Render<DownloadsFooterCell>().Find(".dlcell").TextContent.Trim().Should().Be("Plastic Toy World · 178.0 MB left · Paused");
    }

    [Fact]
    public void Failed_IsCounted()
    {
        Jobs(Job(Request(), DownloadState.Failed, failure: DownloadFailureKind.Gone, message: "This file is no longer there."));

        var cell = Render<DownloadsFooterCell>().Find(".dlcell");

        cell.TextContent.Trim().Should().Be("No downloads running1 failed");
        cell.QuerySelector(".dl-failed")!.TextContent.Should().Be("1 failed");
    }

    [Fact]
    public void Click_OpensAndClosesThePanel()
    {
        var cut = Render<DownloadsFooterCell>();

        cut.Find(".dlcell").Click();
        Panel.IsOpen.Should().BeTrue();
        cut.Find(".dlcell").ClassList.Should().Contain("on");

        cut.Find(".dlcell").Click();
        Panel.IsOpen.Should().BeFalse();
    }

    // #65: the footer counts every job, as the panel lists every job; one NSFW job alone is masked.
    [Fact]
    public void SfwMode_OneNsfwJob_IsMasked_AndCounted()
    {
        _mode.Mode = ContentMode.Sfw;
        Jobs(SecretRunning());

        var cell = Render<DownloadsFooterCell>().Find(".dlcell");

        cell.TextContent.Trim().Should().Be("Mi… NSFW · 178.0 MB left · 2.0 MB/s");
        ShowsNoName(cell);
    }

    [Fact]
    public void SfwMode_CountsTheNsfwJobs()
    {
        _mode.Mode = ContentMode.Sfw;
        Jobs(Running(), SecretRunning(),
            Job(Secret("f"), DownloadState.Failed, failure: DownloadFailureKind.Gone, message: "This file is no longer there."));

        var cut = Render<DownloadsFooterCell>();

        cut.Find(".dlcell").TextContent.Trim().Should().Be("2 downloads · 356.0 MB left · 4.0 MB/s1 failed");
        ShowsNoName(cut.Find(".dlcell"));
    }

    [Fact]
    public void NsfwMode_OneNsfwJob_IsNamed()
    {
        Jobs(SecretRunning());

        Render<DownloadsFooterCell>().Find(".dlcell").TextContent.Trim().Should().Be("Mihaila Krea · 178.0 MB left · 2.0 MB/s");
    }

    [Fact]
    public void AModeSwitch_MasksTheFootersName_AndUnmasksIt()
    {
        Jobs(SecretRunning());
        var cut = Render<DownloadsFooterCell>();

        cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => cut.Find(".dlcell").TextContent.Trim().Should().StartWith("Mi… NSFW · "), Patience);

        cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => cut.Find(".dlcell").TextContent.Trim().Should().StartWith("Mihaila Krea · "), Patience);
    }

    [Fact]
    public void Progress_RendersTheFooterCell()
    {
        Jobs(Running());
        var cut = Render<DownloadsFooterCell>();

        Jobs(Running(done: 100 * MB));
        _downloads.RaiseProgressed();

        cut.WaitForAssertion(() => cut.Find(".dlcell").TextContent.Should().Contain("128.0 MB left"));
    }

    // ---------- the panel ----------

    private IRenderedComponent<DownloadsPanel> OpenPanel(string tab = DownloadsPanelState.Queue)
    {
        Panel.Open(tab);
        return Render<DownloadsPanel>();
    }

    private static IReadOnlyList<AngleSharp.Dom.IElement> Rows(IRenderedComponent<DownloadsPanel> cut) => cut.FindAll(".job");

    private static IReadOnlyList<string> Buttons(AngleSharp.Dom.IElement row) =>
        [.. row.QuerySelectorAll(".act button").Select(b => b.GetAttribute("title")!)];

    [Fact]
    public void Queue_ShowsEachState_WithItsButtons()
    {
        Jobs(
            Running(),
            Job(Request("Waiting one", "b"), DownloadState.Queued),
            Job(Request("Paused one", "c"), DownloadState.Paused, 20 * MB, 228 * MB),
            Job(Request("Failed one", "d"), DownloadState.Failed, 20 * MB, failure: DownloadFailureKind.Connection,
                message: "The connection broke off at 20.0 MB. What is there is kept; \"Try again\" goes on from it."));

        var cut = OpenPanel();
        var rows = Rows(cut);

        rows.Select(r => r.QuerySelector(".t")!.TextContent).Should().Equal("Plastic Toy World", "Waiting one", "Paused one", "Failed one");
        rows[0].QuerySelector(".m")!.TextContent.Should().Be("v2.0 · Krea 2 · from a link");
        rows[0].QuerySelector(".s")!.TextContent.Should().Be("50.0 MB of 228.0 MB · 2.0 MB/s · 1 min left");
        rows[1].QuerySelector(".s")!.TextContent.Should().Be("Waiting · 228.0 MB");
        rows[2].QuerySelector(".s")!.TextContent.Should().Be("Paused at 20.0 MB of 228.0 MB");
        rows[3].QuerySelector(".s.bad")!.TextContent.Should().StartWith("The connection broke off at 20.0 MB.");
        Buttons(rows[0]).Should().Equal("Pause", "Cancel");
        Buttons(rows[1]).Should().Equal("Pause", "Cancel");
        Buttons(rows[2]).Should().Equal("Continue", "Cancel");
        Buttons(rows[3]).Should().Equal("Try again", "Remove");
        // Review round 4: "waiting" is queued jobs only; paused jobs are named as paused.
        cut.Find(".dl .sum span").TextContent.Should().Be("1 running · 1 waiting · 1 paused · 614.0 MB left · 2.0 MB/s");
        cut.Find(".dl .tabs").TextContent.Should().Contain("Queue").And.Contain("4");
    }

    [Fact]
    public void PauseAll_ThenContinueAll()
    {
        Jobs(Running());
        var cut = OpenPanel();

        cut.FindAll(".dl .sum button").Single(b => b.TextContent == "Pause all").Click();
        _downloads.Calls.Should().Equal(("PauseAll", Guid.Empty));

        _downloads.Current = _downloads.Current with { AllPaused = true };
        _downloads.RaiseChanged();
        cut.WaitForAssertion(() => cut.Find(".dl .sum button").TextContent.Should().Be("Continue all"));
        cut.Find(".dl .sum button").Click();
        _downloads.Calls.Last().Should().Be(("ResumeAll", Guid.Empty));
    }

    [Fact]
    public void TryAgain_QueuesIt()
    {
        var failed = Job(Request(), DownloadState.Failed, failure: DownloadFailureKind.Gone, message: "This file is no longer there.");
        Jobs(failed);

        OpenPanel().FindAll(".act button").Single(b => b.GetAttribute("title") == "Try again").Click();

        _downloads.Calls.Should().Equal(("Resume", failed.Id));
    }

    [Fact]
    public void Cancel_WithBytes_Asks()
    {
        var job = Running();
        Jobs(job);
        var cut = OpenPanel();

        cut.FindAll(".act button").Single(b => b.GetAttribute("title") == "Cancel").Click();

        cut.Find(".dlg h3").TextContent.Should().Be("Cancel this download?");
        cut.Find(".dlg-body").TextContent.Should().Contain("What has arrived so far is deleted.");
        cut.Find(".dlg-cancel").TextContent.Should().Be("Keep");
        _downloads.Calls.Should().BeEmpty();
        cut.Find(".dlg-go").TextContent.Should().Be("Cancel download");
        cut.Find(".dlg-go").Click();
        _downloads.Calls.Should().Equal(("Remove", job.Id));
    }

    // #53: the download finished while the question was open: "Cancel download" deletes nothing then, so it removes nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cancel_AnsweredAfterTheDownloadFinished_RemovesNothing(bool stillBeingAdded)
    {
        var job = Running();
        Jobs(job);
        var cut = OpenPanel();
        cut.FindAll(".act button").Single(b => b.GetAttribute("title") == "Cancel").Click();
        cut.Find(".dlg h3").TextContent.Should().Be("Cancel this download?");

        Jobs(stillBeingAdded
            ? job with { HandingOver = true, BytesPerSecond = 0 }
            : job with { State = DownloadState.Done, BytesPerSecond = 0, FinalPath = @"X:\Fixture\Loras\toy.safetensors", FinishedAt = DateTimeOffset.UtcNow });
        _downloads.RaiseChanged();
        cut.Find(".dlg-go").Click();

        _downloads.Calls.Should().BeEmpty("its file has arrived: nothing is deleted, and the job stays");
        cut.FindAll(".dlg").Should().BeEmpty("the question is closed");
    }

    [Fact]
    public void Cancel_AnsweredWhileItStillDownloads_RemovesIt()
    {
        var job = Running();
        Jobs(job);
        var cut = OpenPanel();
        cut.FindAll(".act button").Single(b => b.GetAttribute("title") == "Cancel").Click();

        Jobs(job with { BytesDone = 120 * MB });
        _downloads.RaiseChanged();
        cut.Find(".dlg-go").Click();

        _downloads.Calls.Should().Equal(("Remove", job.Id));
    }

    // Review round 4: every removal of a job with bytes on the disk asks first, a failed one's too.
    [Fact]
    public void RemoveOnAFailedRow_WithBytes_Asks()
    {
        var job = Job(Request(), DownloadState.Failed, 20 * MB, 228 * MB, failure: DownloadFailureKind.Connection, message: "The connection broke off.");
        Jobs(job);
        var cut = OpenPanel();

        cut.FindAll(".act button").Single(b => b.GetAttribute("title") == "Remove").Click();

        cut.Find(".dlg h3").TextContent.Should().Be("Cancel this download?");
        _downloads.Calls.Should().BeEmpty();
        cut.Find(".dlg-go").Click();
        _downloads.Calls.Should().Equal(("Remove", job.Id));
    }

    [Fact]
    public void RemoveOnAFailedRow_WithoutBytes_DoesNotAsk()
    {
        var job = Job(Request(), DownloadState.Failed, failure: DownloadFailureKind.Gone, message: "This file is no longer there.");
        Jobs(job);
        var cut = OpenPanel();

        cut.FindAll(".act button").Single(b => b.GetAttribute("title") == "Remove").Click();

        cut.FindAll(".dlg").Should().BeEmpty();
        _downloads.Calls.Should().Equal(("Remove", job.Id));
    }

    [Fact]
    public void Cancel_Queued_DoesNotAsk()
    {
        var job = Job(Request(), DownloadState.Queued);
        Jobs(job);
        var cut = OpenPanel();

        cut.FindAll(".act button").Single(b => b.GetAttribute("title") == "Cancel").Click();

        cut.FindAll(".dlg").Should().BeEmpty();
        _downloads.Calls.Should().Equal(("Remove", job.Id));
    }

    [Fact]
    public void NeedsKey_OffersSettings()
    {
        Jobs(Job(Request(), DownloadState.Failed, failure: DownloadFailureKind.NeedsKey,
            message: "Civitai wants a key for this download. Add one in Settings."));
        var cut = OpenPanel();

        cut.Find(".job .text-button").TextContent.Should().Be("Open Settings");
        cut.Find(".job .text-button").Click();

        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/settings");
    }

    [Fact]
    public void Finished_NewestFirst_WithOpenFolder()
    {
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [new(@"X:\Loras", true)] });
        var at = new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
        Jobs(
            Job(Request("Older"), DownloadState.Done, finalPath: @"X:\Loras\older.safetensors", finishedAt: at) with { FileSha256 = "AB" },
            Job(Request("Newer", "b"), DownloadState.Done, finalPath: @"X:\Loras\Krea 2\newer.safetensors", finishedAt: at.AddHours(1),
                message: "The file is saved, but Studio could not add it to the library: it is still opening."));
        var cut = OpenPanel(DownloadsPanelState.Finished);

        var rows = Rows(cut);
        rows.Select(r => r.QuerySelector(".t")!.TextContent).Should().Equal("Newer", "Older");
        rows[0].QuerySelector(".s")!.TextContent.Should().Be("The file is saved, but Studio could not add it to the library: it is still opening.");
        rows[1].QuerySelector(".s")!.TextContent.Should().StartWith("In your library · checked · 2026-12-18");
        rows[0].QuerySelector(".path")!.TextContent.Should().Be(@"X:\Loras\Krea 2");

        rows[0].QuerySelectorAll(".act button").Single(b => b.GetAttribute("title") == "Open folder").Click();
        _shell.ShownItems.Should().Equal(@"X:\Loras\Krea 2\newer.safetensors");
    }

    [Fact]
    public void ClearList()
    {
        Jobs(Job(Request(), DownloadState.Done, finalPath: @"X:\a.safetensors", finishedAt: DateTimeOffset.UtcNow));
        var cut = OpenPanel(DownloadsPanelState.Finished);

        cut.FindAll(".dl .sum button").Single(b => b.TextContent == "Clear list").Click();

        _downloads.Calls.Should().Equal(("ClearFinished", Guid.Empty));
    }

    [Fact]
    public void EmptyStates()
    {
        OpenPanel().Find(".empty2").TextContent.Should().Be("Nothing is downloading. Whatever any page downloads shows up here.");
        Panel.Open(DownloadsPanelState.Finished);
        Render<DownloadsPanel>().Find(".empty2").TextContent.Should().Be("Nothing finished yet.");
    }

    [Fact]
    public void DriveLine_SumsWhatIsStillToCome()
    {
        _space.Free = 900 * MB;
        Jobs(Running(), Job(Request("Other", "b"), DownloadState.Queued));

        var line = OpenPanel().Find(".disk .row");

        line.TextContent.Should().Contain("Drive X:").And.Contain("900.0 MB free · 406.0 MB still to come");
    }

    // ---------- #65: in SFW mode an NSFW job is shown masked, never hidden ----------

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private const string SecretFolder = @"X:\Fixture\Loras\Krea 2";
    private const string SecretPath = SecretFolder + @"\mihaila_krea_v3.safetensors";

    // Everything that names the NSFW model: its name, its version's name, its file's name and its picture.
    private static readonly string[] SecretNames = ["Mihaila", "Velvet", "mihaila_krea_v3", "secret.jpeg"];

    private static DownloadRequest Secret(string key = "s") =>
        Request("Mihaila Krea", key, nsfw: true, folder: SecretFolder, picture: "https://image.civitai.com/x/width=450/secret.jpeg")
            with { Detail = "v3 Velvet · Krea 2", FileName = "mihaila_krea_v3.safetensors" };

    private static DownloadJob SecretRunning(string key = "s") => Job(Secret(key), DownloadState.Running, 50 * MB, 228 * MB, 2 * MB);

    // No text and no attribute of the element holds a name (case ignored).
    private static void ShowsNoName(AngleSharp.Dom.IElement element)
    {
        foreach (var name in SecretNames)
            element.OuterHtml.Should().NotContainEquivalentOf(name);
    }

    private static AngleSharp.Dom.IElement Masked(IRenderedComponent<DownloadsPanel> cut) => cut.Find(".job.masked");

    [Fact]
    public void SfwMode_ShowsAnNsfwJobMasked_BesideTheSafeOne()
    {
        _mode.Mode = ContentMode.Sfw;
        Jobs(Running(), SecretRunning());

        var cut = OpenPanel();

        var rows = Rows(cut);
        rows.Should().HaveCount(2);
        rows[0].ClassList.Should().NotContain("masked");
        rows[0].QuerySelector(".t")!.TextContent.Should().Be("Plastic Toy World");
        var masked = rows[1];
        masked.ClassList.Should().Contain("masked");
        masked.QuerySelector(".t")!.TextContent.Should().Be("Mi…NSFW");
        masked.QuerySelector(".t")!.GetAttribute("title").Should().Be("Mi…");
        masked.QuerySelector(".t .chip.nsfw")!.TextContent.Should().Be("NSFW");
        masked.QuerySelector(".th")!.GetAttribute("style").Should().BeNull("no picture of an NSFW model in SFW mode");
        masked.QuerySelector(".th svg").Should().NotBeNull("the box icon instead");
        masked.QuerySelector(".m")!.TextContent.Should().Be("from a link");
        masked.QuerySelector(".s")!.TextContent.Should().Be("50.0 MB of 228.0 MB · 2.0 MB/s · 1 min left");
        masked.QuerySelector(".pbar").Should().NotBeNull();
        Buttons(masked).Should().Equal("Pause", "Cancel");
        ShowsNoName(masked);

        // Nothing is hidden, so nothing says so; every count holds the masked job too.
        cut.Markup.Should().NotContain("hidden by SFW mode");
        cut.Find(".dl .tabs button .n").TextContent.Should().Be("2");
        cut.Find(".dl .sum span").TextContent.Should().Be("2 running · 356.0 MB left · 4.0 MB/s");
        cut.Find(".disk .row").TextContent.Should().Contain("356.0 MB still to come");
    }

    [Fact]
    public void SfwMode_AMaskedModel_NamesItsKindOnly()
    {
        _mode.Mode = ContentMode.Sfw;
        Jobs(Job(Secret() with { Kind = DownloadKind.Checkpoint }, DownloadState.Queued));

        var masked = Masked(OpenPanel());

        masked.QuerySelector(".m")!.TextContent.Should().Be("Checkpoint · from a link");
        ShowsNoName(masked);
    }

    [Fact]
    public void SfwMode_TheMaskedRowsButtons_ActOnItsJob()
    {
        _mode.Mode = ContentMode.Sfw;
        var secret = SecretRunning();
        Jobs(Running(), secret);
        var cut = OpenPanel();

        Masked(cut).QuerySelectorAll(".act button").Single(b => b.GetAttribute("title") == "Pause").Click();
        _downloads.Calls.Should().Equal(("Pause", secret.Id));

        Jobs(Running(), secret with { State = DownloadState.Paused, BytesPerSecond = 0 });
        _downloads.RaiseChanged();
        cut.WaitForAssertion(() => Buttons(Masked(cut)).Should().Equal("Continue", "Cancel"), Patience);
        Masked(cut).QuerySelectorAll(".act button").Single(b => b.GetAttribute("title") == "Continue").Click();
        _downloads.Calls.Last().Should().Be(("Resume", secret.Id));

        // Cancel with bytes on the disk asks; the question names nothing of the model.
        Masked(cut).QuerySelectorAll(".act button").Single(b => b.GetAttribute("title") == "Cancel").Click();
        cut.Find(".dlg h3").TextContent.Should().Be("Cancel this download?");
        ShowsNoName(cut.Find(".dlg"));
        cut.Find(".dlg-go").Click();
        _downloads.Calls.Last().Should().Be(("Remove", secret.Id));
    }

    [Fact]
    public void SfwMode_AFinishedNsfwJob_IsMasked_AndOpensItsFolder()
    {
        _mode.Mode = ContentMode.Sfw;
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [new(@"X:\Fixture\Loras", true)] });
        var at = DateTimeOffset.UtcNow;
        var secret = Job(Secret(), DownloadState.Done, 228 * MB, 228 * MB, finalPath: SecretPath, finishedAt: at.AddMinutes(1)) with { FileSha256 = "AB" };
        Jobs(Job(Request("Safe one", "f"), DownloadState.Done, finalPath: @"X:\Fixture\Loras\safe.safetensors", finishedAt: at), secret);

        var cut = OpenPanel(DownloadsPanelState.Finished);

        cut.WaitForAssertion(() => Rows(cut).Should().HaveCount(2), Patience);
        var masked = Masked(cut);
        masked.QuerySelector(".t")!.TextContent.Should().Be("Mi…NSFW");
        masked.QuerySelector(".s")!.TextContent.Should().StartWith("In your library · checked · ");
        masked.QuerySelector(".path")!.TextContent.Should().Be(SecretFolder);
        masked.QuerySelector(".path")!.GetAttribute("title").Should().Be(SecretFolder);
        ShowsNoName(masked);
        cut.FindAll(".dl .tabs button")[2].QuerySelector(".n")!.TextContent.Should().Be("2");
        cut.Find(".dl .sum span").TextContent.Should().Be("2 downloads");
        cut.Markup.Should().NotContain("hidden by SFW mode");

        // "Open folder" opens Explorer at the file, outside Studio.
        masked.QuerySelectorAll(".act button").Single(b => b.GetAttribute("title") == "Open folder").Click();
        _shell.ShownItems.Should().Equal(SecretPath);
    }

    [Fact]
    public void SfwMode_TheRemoveQuestionOfAMaskedJob_NamesTheFolderOnly()
    {
        _mode.Mode = ContentMode.Sfw;
        var secret = Job(Secret(), DownloadState.Done, finalPath: SecretPath, finishedAt: DateTimeOffset.UtcNow,
            message: "The file is saved, but Studio could not add it to the library: it is still opening.") with { HandOverOpen = true };
        Jobs(secret);
        var cut = OpenPanel(DownloadsPanelState.Finished);

        cut.WaitForAssertion(() => Masked(cut).QuerySelectorAll(".text-button").Should().HaveCount(2), Patience);
        Masked(cut).QuerySelectorAll(".text-button").Single(b => b.TextContent == "Remove").Click();

        cut.Find(".dlg h3").TextContent.Should().Be("Remove it from the list?");
        cut.Find(".dlg-body").TextContent.Trim().Should().Be($"The file stays where it is and is not in the library: {SecretFolder}");
        ShowsNoName(cut.Find(".dlg"));
        cut.Find(".dlg-go").Click();
        _downloads.Calls.Should().Equal(("Remove", secret.Id));
    }

    [Theory]
    [InlineData("The file is in use by another program right now: " + SecretPath, true,
        "The file is in use by another program right now: " + SecretFolder + @"\Mi…")]
    [InlineData("The download failed: Access to the path '" + SecretPath + ".part' is denied.", true,
        "The download failed: Access to the path '" + SecretFolder + @"\Mi….part' is denied.")]
    [InlineData("The download failed: the file name \"mihaila_krea_v3.safetensors\" does not fit the folder.", false,
        "The download failed: the file name \"Mi…\" does not fit the folder.")]
    [InlineData("The download failed: MIHAILA KREA v3 Velvet · Krea 2 could not be read.", false,
        "The download failed: Mi… Mi… could not be read.")]
    public void SfwMode_AFailedMaskedJobsMessage_HoldsNoName(string message, bool withPath, string shown)
    {
        _mode.Mode = ContentMode.Sfw;
        Jobs(Job(Secret(), DownloadState.Failed, 20 * MB, 228 * MB, failure: DownloadFailureKind.Other, message: message,
            finalPath: withPath ? SecretPath : null));

        var masked = Masked(OpenPanel());

        masked.QuerySelector(".s.bad")!.TextContent.Trim().Should().Be(shown);
        ShowsNoName(masked);
    }

    // Review round 1, S2: one row per layer of the message's mask; taking exactly that layer away fails exactly that row.
    // Escaped beyond its blanks: the unescaped address with "%20" for its blanks is not this one.
    private const string HfAddress = "https://huggingface.co/u/r/resolve/main/Mihaila%20Krea%20%28v3%29.safetensors";

    public static TheoryData<string, string, string?, string, string, string> Layers => new()
    {
        {
            // The full path, its folder another than the target folder ("Krea 2" is also a part of the line: unkept, it is masked).
            "full path", "The file is in use by another program right now: " + @"Y:\Models\Krea 2\mihaila_krea_v3.safetensors",
            @"Y:\Models\Krea 2\mihaila_krea_v3.safetensors", "mihaila_krea_v3.safetensors", "https://civitai.com/api/download/models/1",
            @"The file is in use by another program right now: Y:\Models\Krea 2\Mi…"
        },
        {
            // The name on the disk, shortened by the queue: neither the source's name nor the title holds it.
            "name on disk", "The download failed: mihaila_kr.safetensors is locked.",
            SecretFolder + @"\mihaila_kr.safetensors", "mihaila_krea_v3.safetensors", "https://civitai.com/api/download/models/1",
            "The download failed: Mi… is locked."
        },
        {
            // The source's name with a character the queue makes safe: quoted as the queue writes it.
            "safe name", "The download failed: the file name \"mihaila_krea_v3.safetensors\" does not fit the folder.",
            null, "mihaila:krea_v3.safetensors", "https://civitai.com/api/download/models/1",
            "The download failed: the file name \"Mi…\" does not fit the folder."
        },
        {
            // The source's name as the source sent it, before the queue made it safe.
            "source name", "The download failed: the source names its file \"mihaila:krea_v3.safetensors\".",
            null, "mihaila:krea_v3.safetensors", "https://civitai.com/api/download/models/1",
            "The download failed: the source names its file \"Mi…\"."
        },
        {
            "escaped address", $"The download failed: GET {HfAddress} answered 403.",
            null, "mihaila_krea_v3.safetensors", HfAddress, "The download failed: GET Mi… answered 403."
        },
        {
            "unescaped address", "The download failed: GET https://huggingface.co/u/r/resolve/main/Mihaila Krea (v3).safetensors answered 403.",
            null, "mihaila_krea_v3.safetensors", HfAddress, "The download failed: GET Mi… answered 403."
        },
    };

    [Theory]
    [MemberData(nameof(Layers))]
    public void SfwMode_EachLayerOfTheMessagesMask(string layer, string message, string? finalPath, string fileName, string url, string shown)
    {
        _mode.Mode = ContentMode.Sfw;
        Jobs(Job(Secret() with { FileName = fileName, Url = url }, DownloadState.Failed, 20 * MB, 228 * MB,
            failure: DownloadFailureKind.Other, message: message, finalPath: finalPath));

        var masked = Masked(OpenPanel());

        masked.QuerySelector(".s.bad")!.TextContent.Trim().Should().Be(shown, layer);
        ShowsNoName(masked);
    }

    // Review round 1, S3: the transport's free text quotes the name in another spelling.
    private const string ReasonNamesIt = "The download failed. The reason names the model: switch to NSFW mode to read it.";

    [Theory]
    [InlineData("The download failed: Mihaila_Krea refused the connection.", "The download failed: Mi… refused the connection.")]
    [InlineData("The download failed: Mihaila  Krea refused the connection.", "The download failed: Mi… refused the connection.")]
    [InlineData("The download failed: https://files.example/get?name=Mihaila%20Krea&t=1 answered 403.",
        "The download failed: https://files.example/get?name=Mi…&t=1 answered 403.")]
    [InlineData("The download failed: v3 Velvet is missing.", "The download failed: Mi… is missing.")]
    [InlineData("The download failed: velvet-edition.zip is gone.", ReasonNamesIt)]
    [InlineData("The download failed: https://files.example/mihaila-v9.zip answered 404.", ReasonNamesIt)]
    [InlineData("Mihaila's file broke.", "This message names the model: switch to NSFW mode to read it.")]
    [InlineData("The download failed: the server answered 500.", "The download failed: the server answered 500.")]
    public void SfwMode_AReasonInAnotherSpelling_IsMaskedOrNotShown(string message, string shown)
    {
        _mode.Mode = ContentMode.Sfw;
        Jobs(Job(Secret(), DownloadState.Failed, 20 * MB, 228 * MB, failure: DownloadFailureKind.Other, message: message));

        var masked = Masked(OpenPanel());

        masked.QuerySelector(".s.bad")!.TextContent.Trim().Should().Be(shown);
        ShowsNoName(masked);
        masked.QuerySelector(".s.bad")!.TextContent.Should().NotContainEquivalentOf("Krea");
    }

    // Review round 1, S1 and S3: a title of common words never garbles Studio's own words, nor turns them into the refusal.
    [Theory]
    [InlineData("The download failed: the server answered 500.", "The download failed: the server answered 500.")]
    [InlineData("The download failed: download helper.safetensors is locked", "The download failed: Do… is locked")]
    [InlineData("The download failed: Download Helper could not be read.", "The download failed: Do… could not be read.")]
    public void SfwMode_ATitleOfCommonWords_ReadsCorrectly(string message, string shown)
    {
        _mode.Mode = ContentMode.Sfw;
        Jobs(Job(Request("Download Helper", "h", nsfw: true) with { Detail = "v1 · SDXL", FileName = "download helper.safetensors" },
            DownloadState.Failed, 20 * MB, 228 * MB, failure: DownloadFailureKind.Other, message: message));

        var row = Masked(OpenPanel());

        row.QuerySelector(".s.bad")!.TextContent.Trim().Should().Be(shown);
        row.QuerySelector(".s.bad")!.TextContent.Should().NotContainEquivalentOf("helper");
    }

    // DownloadFailure's own sentences (a key, a refusal, …) hold no name: shown as they are, whatever the title.
    [Fact]
    public void SfwMode_AFixedFailureSentence_IsShownAsItIs()
    {
        _mode.Mode = ContentMode.Sfw;
        Jobs(Job(Request("Download Settings", "k", nsfw: true), DownloadState.Failed, failure: DownloadFailureKind.NeedsKey,
            message: "Civitai wants a key for this download. Add one in Settings."));

        Masked(OpenPanel()).QuerySelector(".s.bad")!.TextContent.Should().Contain("Civitai wants a key for this download. Add one in Settings.");
    }

    [Fact]
    public void SfwMode_AFinishedMaskedJobsWarning_HoldsNoName()
    {
        _mode.Mode = ContentMode.Sfw;
        Jobs(Job(Secret(), DownloadState.Done, finalPath: SecretPath, finishedAt: DateTimeOffset.UtcNow,
            message: "The file is no longer there: " + SecretPath));
        var cut = OpenPanel(DownloadsPanelState.Finished);

        cut.WaitForAssertion(() => Masked(cut).QuerySelector(".s.warn")!.TextContent.Trim()
            .Should().Be("The file is no longer there: " + SecretFolder + @"\Mi…"), Patience);
        ShowsNoName(Masked(cut));
    }

    [Fact]
    public void AModeSwitch_UnmasksTheRow_AndMasksItAgain()
    {
        // The row alone: it renders on the mode's change itself, not only when the panel passes it something.
        var secret = SecretRunning();
        Jobs(secret);
        var row = Render<DownloadRow>(p => p.Add(r => r.JobId, secret.Id));
        row.Find(".t").TextContent.Should().Be("Mihaila Krea");

        _mode.SetModeAsync(ContentMode.Sfw);
        row.WaitForAssertion(() => row.Find(".t").TextContent.Should().Be("Mi…NSFW"), Patience);
        ShowsNoName(row.Find(".job"));

        _mode.SetModeAsync(ContentMode.Nsfw);
        row.WaitForAssertion(() => row.Find(".t").TextContent.Should().Be("Mihaila Krea"), Patience);
        row.Find(".m").TextContent.Should().Be("v3 Velvet · Krea 2 · from a link");
    }

    [Fact]
    public void NsfwMode_AnNsfwJobsRow_IsUnchanged()
    {
        Jobs(SecretRunning(), Job(Secret("f"), DownloadState.Failed, 20 * MB, 228 * MB, failure: DownloadFailureKind.Other,
            message: "The file is in use by another program right now: " + SecretPath, finalPath: SecretPath));

        var rows = Rows(OpenPanel());

        rows[0].MarkupMatches(
            """
            <div class="job running">
              <div class="th" style="background-image:url('https://image.civitai.com/x/width=450/secret.jpeg')"></div>
              <div class="t" title="Mihaila Krea">Mihaila Krea</div>
              <div class="act">
                <button type="button" title="Pause" aria-label="Pause"><svg class="icon" viewBox="0 0 24 24" aria-hidden="true"><path d="M8 5v14M16 5v14"></path></svg></button>
                <button type="button" title="Cancel" aria-label="Cancel"><svg class="icon" viewBox="0 0 24 24" aria-hidden="true"><path d="M6 6l12 12M18 6 6 18"></path></svg></button>
              </div>
              <div class="m">v3 Velvet · Krea 2 · from a link</div>
              <div class="pbar"><i style="width:21.9%"></i></div>
              <div class="s">50.0 MB of 228.0 MB · 2.0 MB/s · 1 min left</div>
            </div>
            """);
        rows[1].QuerySelector(".s.bad")!.TextContent.Trim().Should().Be("The file is in use by another program right now: " + SecretPath);
    }

    [Fact]
    public void Progress_RendersTheRowsOnly_NotThePage()
    {
        var job = Running();
        Jobs(job);
        var cut = OpenPanel();
        var row = cut.FindComponent<DownloadRow>();
        var panelRenders = cut.Instance.Renders;

        _downloads.Current = new DownloadsSnapshot([job with { BytesDone = 100 * MB }], false);
        _downloads.RaiseProgressed();

        row.WaitForAssertion(() => row.Find(".s").TextContent.Should().StartWith("100.0 MB of 228.0 MB"));
        cut.Instance.Renders.Should().Be(panelRenders, "a progress event renders the rows, not the panel");
    }

    [Fact]
    public void ARow_FollowsItsJobsStateChange()
    {
        // Found in the running app: a job that failed while the panel was open kept its "running" row.
        var job = Running();
        Jobs(job);
        var row = Render<DownloadRow>(p => p.Add(r => r.JobId, job.Id));

        Jobs(job with { State = DownloadState.Failed, Failure = DownloadFailureKind.NeedsKey, BytesPerSecond = 0,
            Message = "Civitai wants a key for this download. Add one in Settings." });
        _downloads.RaiseChanged();

        row.WaitForAssertion(() => row.Find(".s.bad").TextContent.Should().StartWith("Civitai wants a key for this download."));
    }

    // #65: a switch to SFW masks the NSFW job and leaves the queue's line and the drive lines as they were.
    [Fact]
    public void AModeSwitch_MasksTheRow_AndChangesNoCount()
    {
        Jobs(Running(), Job(Secret("b"), DownloadState.Queued));
        var cut = OpenPanel();
        cut.Find(".dl .sum span").TextContent.Should().Be("1 running · 1 waiting · 406.0 MB left · 2.0 MB/s");

        _mode.SetModeAsync(ContentMode.Sfw);

        cut.WaitForAssertion(() => Masked(cut).QuerySelector(".t")!.TextContent.Should().Be("Mi…NSFW"), Patience);
        cut.Find(".dl .sum span").TextContent.Should().Be("1 running · 1 waiting · 406.0 MB left · 2.0 MB/s");
        cut.Find(".disk .row").TextContent.Should().Contain("406.0 MB still to come");
        Rows(cut).Should().HaveCount(2);
    }

    private static DownloadJob OpenHandOver(string title = "Not in yet", string key = "h") =>
        Job(Request(title, key), DownloadState.Done, finalPath: $@"X:\Fixture\Loras\{key}.safetensors", finishedAt: DateTimeOffset.UtcNow,
            message: "The file is saved, but Studio could not add it to the library: it is still opening.") with { HandOverOpen = true };

    [Fact]
    public void AnOpenHandOver_OffersToAddItNow()
    {
        var job = OpenHandOver();
        Jobs(job);
        var cut = OpenPanel(DownloadsPanelState.Finished);

        cut.Find(".job .text-button").TextContent.Should().Be("Add it to the library");
        cut.Find(".job .text-button").Click();

        _downloads.Calls.Should().Equal(("RetryArrival", job.Id));
    }

    [Fact]
    public void ClearList_SaysWhatCouldNotBeCleared()
    {
        Jobs(OpenHandOver(), Job(Request("In", "i"), DownloadState.Done, finalPath: @"X:\Fixture\Loras\i.safetensors", finishedAt: DateTimeOffset.UtcNow));
        var cut = OpenPanel(DownloadsPanelState.Finished);

        cut.FindAll(".dl .sum button").Single(b => b.TextContent == "Clear list").Click();
        _downloads.Current = new DownloadsSnapshot([OpenHandOver()], false);
        _downloads.RaiseChanged();

        cut.WaitForAssertion(() => cut.Find(".dl-uncleared").TextContent.Should().Be("1 could not be cleared: their files are not in the library yet."));
    }

    [Fact]
    public void AFolderOutsideTheLoraFolders_IsNotCalledTheLibrary()
    {
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [new(@"X:\Fixture\Loras", true)] });
        Jobs(
            Job(Request("Inside"), DownloadState.Done, finalPath: @"X:\Fixture\Loras\in.safetensors", finishedAt: DateTimeOffset.UtcNow) with { FileSha256 = "AB" },
            Job(Request("Outside", "o"), DownloadState.Done, finalPath: @"Y:\Elsewhere\out.safetensors", finishedAt: DateTimeOffset.UtcNow.AddMinutes(1)) with { FileSha256 = "AB" },
            Job(Request("Unchecked", "u"), DownloadState.Done, finalPath: @"Y:\Elsewhere\u.safetensors", finishedAt: DateTimeOffset.UtcNow.AddMinutes(2)));

        var cut = OpenPanel(DownloadsPanelState.Finished);

        cut.WaitForAssertion(() =>
        {
            var lines = cut.FindAll(".job .s").Select(s => s.TextContent).ToList();
            lines[0].Should().StartWith("Saved · ").And.EndWith(" · not in a LoRA folder").And.NotContain("checked");
            lines[1].Should().StartWith("Saved · checked · ").And.EndWith(" · not in a LoRA folder");
            lines[2].Should().StartWith("In your library · checked · ");
        });
    }

    private static DownloadRequest ModelRequest(string key = "m") =>
        Request("Flux VAE", key, folder: @"X:\Fixture\Models\vae") with { Kind = DownloadKind.Vae, Detail = "v1 · Flux.1 D" };

    [Fact]
    public void AModelRow_NamesItsKind()
    {
        Jobs(Job(ModelRequest(), DownloadState.Running, 50 * MB, 228 * MB, 2 * MB), Running("A LoRA", key: "l"));

        var meta = OpenPanel().FindAll(".job .m").Select(m => m.TextContent).ToList();

        meta.Should().Equal("v1 · Flux.1 D · VAE · from a link", "v2.0 · Krea 2 · from a link");
    }

    [Fact]
    public void ADoneModel_ReadsSaved()
    {
        // Even inside a LoRA folder a model is never "In your library", and never "not in a LoRA folder".
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [new(@"X:\Fixture", true)] });
        Jobs(
            Job(ModelRequest(), DownloadState.Done, finalPath: @"X:\Fixture\Models\vae\ae.safetensors", finishedAt: DateTimeOffset.UtcNow) with { FileSha256 = "AB" },
            Job(ModelRequest("n"), DownloadState.Done, finalPath: @"X:\Fixture\Models\vae\ae_2.safetensors", finishedAt: DateTimeOffset.UtcNow.AddMinutes(1)));

        var cut = OpenPanel(DownloadsPanelState.Finished);

        cut.WaitForAssertion(() =>
        {
            var lines = cut.FindAll(".job .s").Select(s => s.TextContent).ToList();
            lines[0].Should().StartWith("Saved · ").And.NotContain("checked").And.NotContain("LoRA").And.NotContain("library");
            lines[1].Should().StartWith("Saved · checked · ").And.NotContain("LoRA").And.NotContain("library");
        });
    }

    // #53: "· checked" is the hash Studio compared with the file, not the one Civitai named.
    [Fact]
    public void Checked_IsTheHashStudioCompared_NotTheOneTheSourceNamed()
    {
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [new(@"X:\Fixture\Loras", true)] });
        Jobs(
            Job(Request("Named only") with { Sha256 = "AB" }, DownloadState.Done, finalPath: @"X:\Fixture\Loras\n.safetensors", finishedAt: DateTimeOffset.UtcNow),
            Job(Request("Compared", "c"), DownloadState.Done, finalPath: @"X:\Fixture\Loras\c.safetensors", finishedAt: DateTimeOffset.UtcNow.AddMinutes(1))
                with { FileSha256 = "AB" });

        var cut = OpenPanel(DownloadsPanelState.Finished);

        cut.WaitForAssertion(() =>
        {
            var lines = cut.FindAll(".job .s").Select(s => s.TextContent).ToList();
            lines[0].Should().StartWith("In your library · checked · ");
            lines[1].Should().StartWith("In your library · ").And.NotContain("checked");
        });
    }

    [Fact]
    public void AJobBeingHandedOver_ShowsThat_AndHasNoPauseOrCancel()
    {
        Jobs(Running() with { HandingOver = true });

        var row = OpenPanel().Find(".dl .job");

        row.QuerySelector(".lv-waiting")!.TextContent.Should().Be("Adding it to your library");
        row.QuerySelector(".pbar").Should().BeNull();
        row.QuerySelectorAll(".act button").Should().BeEmpty();
    }

    // Review round 3: a hand-over is not a transfer. It is not "running", and its file has arrived: nothing of it is "left".
    private static DownloadJob BeingAdded(string key = "h") =>
        Running("Being added", done: 100 * MB, key: key) with { HandingOver = true, BytesPerSecond = 0 };

    [Fact]
    public void TheQueuesLine_CountsTransfers_NotHandOvers()
    {
        Jobs(Running(), BeingAdded(), Running("Also running", key: "c"), Job(Request("Waiting", "w"), DownloadState.Queued));

        var cut = OpenPanel();

        cut.Find(".dl .sum span").TextContent.Should().Be("2 running · 1 waiting · 584.0 MB left · 4.0 MB/s · 1 being added to your library");
        cut.Find(".disk .row").TextContent.Should().Contain("584.0 MB still to come");
    }

    [Fact]
    public void OnlyAHandOver_SaysSo_WithNothingLeft()
    {
        Jobs(BeingAdded());

        var cut = OpenPanel();

        cut.Find(".dl .sum span").TextContent.Should().Be("1 being added to your library");
        cut.FindAll(".disk .row").Should().BeEmpty();
        cut.FindAll(".dl .sum button").Should().BeEmpty("there is nothing to pause");
    }

    // Review round 4: a file being checked at the start is neither running nor being added; paused jobs are named.
    private static DownloadJob Checking(string key = "v") =>
        Running("Being checked", done: 100 * MB, key: key) with { HandingOver = true, Checking = true, BytesPerSecond = 0 };

    [Theory]
    [InlineData("rqp", "1 running · 1 waiting · 1 paused · 584.0 MB left · 2.0 MB/s")]
    [InlineData("rp", "1 running · 1 paused · 356.0 MB left · 2.0 MB/s")]
    [InlineData("qq", "0 running · 2 waiting · 456.0 MB left")]
    [InlineData("rhv", "1 running · 178.0 MB left · 2.0 MB/s · 1 being added to your library")]
    [InlineData("hv", "1 being added to your library")]
    [InlineData("v", "Nothing is downloading")]
    [InlineData("rqphv", "1 running · 1 waiting · 1 paused · 584.0 MB left · 2.0 MB/s · 1 being added to your library")]
    public void TheQueuesLine_ForEveryMix(string mix, string line)
    {
        var jobs = new List<DownloadJob>();
        foreach (var (kind, i) in mix.Select((c, i) => (c, i)))
        {
            var key = $"{kind}{i}";
            jobs.Add(kind switch
            {
                'r' => Running(key: key),
                'q' => Job(Request("Waiting", key), DownloadState.Queued, 0, 228 * MB),
                'p' => Job(Request("Paused", key), DownloadState.Paused, 50 * MB, 228 * MB),
                'h' => BeingAdded(key),
                _ => Checking(key),
            });
        }

        Jobs([.. jobs]);

        OpenPanel().Find(".dl .sum span").TextContent.Should().Be(line);
    }

    [Fact]
    public void AFileBeingChecked_ReadsCheckingTheFile_WithNoButtons()
    {
        Jobs(Checking());

        var row = OpenPanel().Find(".dl .job");

        row.QuerySelector(".lv-waiting")!.TextContent.Should().Be("Checking the file");
        row.QuerySelectorAll(".act button").Should().BeEmpty();
    }

    [Fact]
    public void TheFooter_DoesNotCountAHandOver()
    {
        Jobs(Running(), BeingAdded());

        Render<DownloadsFooterCell>().Find(".dlcell").TextContent.Trim().Should().Be("Plastic Toy World · 178.0 MB left · 2.0 MB/s");
    }

    [Fact]
    public void AnOpenHandOver_CanBeRemovedFromTheList_AndNothingIsDeleted()
    {
        var job = OpenHandOver();
        Jobs(job);
        var cut = OpenPanel(DownloadsPanelState.Finished);

        cut.FindAll(".job .text-button").Single(b => b.TextContent == "Remove").Click();

        cut.Find(".dlg h3").TextContent.Should().Be("Remove it from the list?");
        cut.Find(".dlg-body").TextContent.Should().Contain($"The file stays where it is and is not in the library: {job.FinalPath}");
        cut.Find(".dlg-go").TextContent.Should().Be("Remove");
        cut.Find(".dlg-go").Click();
        _downloads.Calls.Should().Equal(("Remove", job.Id));
    }

    [Fact]
    public void AddItToTheLibrary_ThatFailsAgain_SaysSo()
    {
        Jobs(OpenHandOver());
        var cut = OpenPanel(DownloadsPanelState.Finished);

        cut.FindAll(".job .text-button").Single(b => b.TextContent == "Add it to the library").Click();

        cut.WaitForAssertion(() => cut.Find(".job .dl-tried").TextContent.Should().Be("Tried again: it is still not in the library."));
    }

    [Fact]
    public void AFinishedRow_NeverFlashesTheWrongWords()
    {
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [new(@"X:\Loras", true)] });
        _settings.LoadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Jobs(Job(Request("In"), DownloadState.Done, finalPath: @"X:\Loras\in.safetensors", finishedAt: DateTimeOffset.UtcNow) with { FileSha256 = "AB" });

        var cut = OpenPanel(DownloadsPanelState.Finished);

        cut.Markup.Should().NotContain("not in a LoRA folder").And.NotContain("Saved ·");
        _settings.LoadGate.SetResult();
        cut.WaitForAssertion(() => cut.Find(".job .s").TextContent.Should().StartWith("In your library · checked"));
    }

    [Fact]
    public void EnablingAFolder_ChangesTheRowsWords()
    {
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [new(@"X:\Loras", false)] });
        Jobs(Job(Request("In"), DownloadState.Done, finalPath: @"X:\Loras\in.safetensors", finishedAt: DateTimeOffset.UtcNow) with { FileSha256 = "AB" });
        var cut = OpenPanel(DownloadsPanelState.Finished);
        cut.WaitForAssertion(() => cut.Find(".job .s").TextContent.Should().EndWith("not in a LoRA folder"));

        _settings.Settings = _settings.Settings with { Imported = ImportedSettings.None with { LoraFolders = [new(@"X:\Loras", true)] } };
        cut.InvokeAsync(_folderChanges.Raise);

        cut.WaitForAssertion(() => cut.Find(".job .s").TextContent.Should().StartWith("In your library"));
    }

    [Fact]
    public void ANoticeAboutTheList_IsShown()
    {
        _downloads.Current = new DownloadsSnapshot([], false, "The list of downloads could not be read and was set aside.");

        OpenPanel().Find(".dl-notice").TextContent.Should().Be("The list of downloads could not be read and was set aside.");
    }

    [Fact]
    public void TheCross_ClosesThePanel()
    {
        var cut = OpenPanel();

        cut.Find(".dl header button").Click();

        Panel.IsOpen.Should().BeFalse();
    }

    // ---------- the setting ----------

    [Fact]
    public void AtTheSameTime_SavesOnChange()
    {
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, DownloadsAtOnce: 2);
        var cut = Render<DownloadsSection>();
        cut.WaitForAssertion(() => cut.Find("select").GetAttribute("value").Should().Be("2"));
        cut.FindAll("select option").Select(o => o.TextContent).Should().Equal("1", "2", "3", "4");

        cut.Find("select").Change("3");

        cut.WaitForAssertion(() => _settings.Settings.DownloadsAtOnce.Should().Be(3));
        _settings.SavedKeys.Should().Equal("downloadsAtOnce");
        cut.Find("h2").TextContent.Should().Be("Downloads");
        cut.Find("label").TextContent.Should().Contain("At the same time");
    }

    private sealed class FreeSpace : IFreeSpace
    {
        public long? Free { get; set; } = 900 * MB;

        public long? FreeBytes(string folder) => Free;
    }
}
