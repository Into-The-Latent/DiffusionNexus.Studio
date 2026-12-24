using System.Globalization;
using AngleSharp.Html.Parser;
using Bunit;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Components.Mockups;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using DiffusionNexus.Studio.Electron.Components.Pages.Settings;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Settings;

/// <summary>
/// The one real part of the Settings page: where the old database is, what an import would find, what the last import
/// did, what it brought into the settings, and "Import again" with the shared progress. Fakes only; no database, no time.
/// </summary>
public class LegacyImportSectionTests : BunitContext
{
    private const string DefaultPath = @"X:\Fixture\Old\Diffusion_Nexus-core.db";
    private const string ChosenPath = @"X:\Fixture\Elsewhere\Diffusion_Nexus-core.db";

    private const string ImportHelp = "Adds LoRAs and gallery ratings that are new in DiffusionNexus. What is already in Studio is not changed.";

    private readonly FakeLegacyImportService _import = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly FakeDesktopShell _shell = new();

    public LegacyImportSectionTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ILegacyImportService>(_import);
        Services.AddSingleton<IStudioDatabase>(_database);
        Services.AddSingleton<IStudioSettingsStore>(_settings);
        Services.AddSingleton<IDesktopShell>(_shell);

        // As the real service: the chosen path when one is saved, else the default.
        _import.Resolver = async ct => (await _settings.LoadAsync(ct)).Settings.LegacyDatabasePath ?? DefaultPath;
    }

    // ---------- helpers ----------

    /// <summary>The section with its reads done.</summary>
    private IRenderedComponent<LegacyImportSection> RenderSection()
    {
        var cut = Render<LegacyImportSection>();
        cut.WaitForAssertion(() => cut.FindAll(".li-loading").Should().BeEmpty());
        return cut;
    }

    private static string Text(IRenderedComponent<LegacyImportSection> cut, string selector) => cut.Find(selector).TextContent.Trim();

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<LegacyImportSection> cut, string selector) => cut.Find(selector);

    private static bool IsDisabled(AngleSharp.Dom.IElement button) => button.HasAttribute("disabled");

    // The format itself is pinned in LibraryTextTests with a fixed zone; here only that the section uses it.
    private static string When(DateTimeOffset at) => LibraryText.Moment(at);

    private static ImportRunSummary Run(
        string outcome,
        DateTimeOffset? finishedAt = null,
        bool noFinish = false,
        int added = 3190,
        int skipped = 12,
        int pictures = 26557,
        int thumbnails = 26001,
        string? error = null) => new(
        new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
        noFinish ? null : finishedAt ?? new DateTimeOffset(2026, 12, 1, 10, 5, 0, TimeSpan.Zero),
        DefaultPath,
        added,
        skipped,
        pictures,
        thumbnails,
        outcome,
        error,
        []);

    private static IReadOnlyList<FolderSetting> Folders(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new FolderSetting($@"X:\Fixture\Folder{i}", true))];

    private static IReadOnlyList<BaseModelFolderSetting> BaseModelFolders(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new BaseModelFolderSetting($@"X:\Fixture\Base{i}", true, i == 1))];

    private static IReadOnlyList<DatasetCategorySetting> Categories(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new DatasetCategorySetting($"Category {i}", null, i == 1))];

    private int Reads => _settings.LoadCalls + _import.ResolveCalls + _import.ProbeCalls + _import.LastRunCalls;

    // ---------- the old database's path ----------

    [Theory]
    [InlineData(null, DefaultPath, "default location")]
    [InlineData(ChosenPath, ChosenPath, "chosen by you")]
    public void ShowsPath_DefaultOrSaved(string? saved, string shown, string origin)
    {
        _settings.Settings = _settings.Settings with { LegacyDatabasePath = saved };

        var cut = RenderSection();

        Text(cut, ".li-path-line .li-path").Should().Be(shown);
        Text(cut, ".li-path-line .li-origin").Should().Be(origin);
        Text(cut, "button.li-choose").Should().Be("Choose file…");

        // "Use default" only while a chosen path is saved.
        cut.FindAll("button.li-default").Should().HaveCount(saved is null ? 0 : 1);
        if (saved is not null)
            Text(cut, "button.li-default").Should().Be("Use default");
    }

    [Fact]
    public void ChooseFile_SavesPath_AndProbesAgain()
    {
        var cut = RenderSection();
        _import.ProbeCalls.Should().Be(1);

        _shell.PickedFile = ChosenPath;
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.NotFound, ChosenPath, 0, 0, null);
        Button(cut, "button.li-choose").Click();

        cut.WaitForAssertion(() => Text(cut, ".li-path-line .li-path").Should().Be(ChosenPath));
        _shell.PickCalls.Should().Be(1);
        _settings.SavedPaths.Should().Equal(ChosenPath);
        Text(cut, ".li-path-line .li-origin").Should().Be("chosen by you");
        cut.WaitForAssertion(() => Text(cut, ".li-probe").Should().Be($"No DiffusionNexus library found at {ChosenPath}."));
        _import.ProbeCalls.Should().Be(2);
        cut.FindAll("button.li-default").Should().ContainSingle();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ChooseFile_CancelledOrBlank_ChangesNothing(string? picked)
    {
        var cut = RenderSection();
        var reads = Reads;

        _shell.PickedFile = picked;
        Button(cut, "button.li-choose").Click();

        cut.WaitForAssertion(() => _shell.PickCalls.Should().Be(1));
        _settings.SavedPaths.Should().BeEmpty();
        Reads.Should().Be(reads);
        Text(cut, ".li-path-line .li-path").Should().Be(DefaultPath);
        cut.FindAll(".li-save-error").Should().BeEmpty();
    }

    [Fact]
    public void ChooseFile_SaveFails_SaysSo_AndKeepsThePath()
    {
        var cut = RenderSection();
        var reads = Reads;

        _shell.PickedFile = ChosenPath;
        _settings.SaveError = new IOException("the settings file is locked");
        Button(cut, "button.li-choose").Click();

        cut.WaitForAssertion(() => Text(cut, ".li-save-error").Should().Be("The location could not be saved: the settings file is locked"));
        Text(cut, ".li-path-line .li-path").Should().Be(DefaultPath);
        Text(cut, ".li-path-line .li-origin").Should().Be("default location");
        Reads.Should().Be(reads);
    }

    [Fact]
    public void UseDefault_ClearsPath()
    {
        _settings.Settings = _settings.Settings with { LegacyDatabasePath = ChosenPath };
        var cut = RenderSection();
        Text(cut, ".li-path-line .li-path").Should().Be(ChosenPath);

        Button(cut, "button.li-default").Click();

        cut.WaitForAssertion(() => Text(cut, ".li-path-line .li-path").Should().Be(DefaultPath));
        _settings.SavedPaths.Should().Equal([null]);
        Text(cut, ".li-path-line .li-origin").Should().Be("default location");
        cut.FindAll("button.li-default").Should().BeEmpty();
        _import.ProbeCalls.Should().Be(2);
    }

    [Fact]
    public void UseDefault_SaveFails_SaysSo_AndKeepsThePath()
    {
        _settings.Settings = _settings.Settings with { LegacyDatabasePath = ChosenPath };
        var cut = RenderSection();

        _settings.SaveError = new InvalidDataException("the settings file cannot be used");
        Button(cut, "button.li-default").Click();

        cut.WaitForAssertion(() => Text(cut, ".li-save-error").Should().Be("The location could not be saved: the settings file cannot be used"));
        Text(cut, ".li-path-line .li-path").Should().Be(ChosenPath);
        Text(cut, ".li-path-line .li-origin").Should().Be("chosen by you");
        _import.ProbeCalls.Should().Be(1);
    }

    // ---------- the probe ----------

    [Fact]
    public void ShowsProbeResult_Found()
    {
        var cut = RenderSection();

        Text(cut, ".li-probe").Should().Be("3,190 LoRAs · 26,557 preview pictures found");
        cut.Find(".li-probe").GetAttribute("data-outcome").Should().Be("found");
    }

    [Fact]
    public void ShowsProbeResult_NotFound()
    {
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.NotFound, DefaultPath, 0, 0, null);

        var cut = RenderSection();

        Text(cut, ".li-probe").Should().Be($"No DiffusionNexus library found at {DefaultPath}.");
    }

    [Fact]
    public void ShowsProbeResult_TooOld()
    {
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.TooOld, DefaultPath, 0, 0, "Models.IsUserEdited");

        var cut = RenderSection();

        Text(cut, ".li-probe").Should().Be("Open DiffusionNexus once so it updates its database, then come back.");
    }

    [Fact]
    public void ShowsProbeResult_Unreadable()
    {
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.Unreadable, DefaultPath, 0, 0, "file is not a database");

        var cut = RenderSection();

        Text(cut, ".li-probe").Should().Be($"The DiffusionNexus library at {DefaultPath} could not be read: file is not a database");
    }

    [Fact]
    public void ShowsProbeResult_WhenTheProbeItselfFails_AsUnreadable()
    {
        _import.ProbeError = new IOException("access denied");

        var cut = RenderSection();

        Text(cut, ".li-probe").Should().Be($"The DiffusionNexus library at {DefaultPath} could not be read: access denied");
        Text(cut, ".li-path-line .li-path").Should().Be(DefaultPath);
    }

    [Fact]
    public void CheckAgain_ProbesAgain()
    {
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.TooOld, DefaultPath, 0, 0, null);
        var cut = RenderSection();

        _import.Probe = new LegacyProbe(LegacyProbeOutcome.Found, DefaultPath, 12, 34, null);
        Button(cut, "button.li-recheck").Click();

        cut.WaitForAssertion(() => Text(cut, ".li-probe").Should().Be("12 LoRAs · 34 preview pictures found"));
        _import.ProbeCalls.Should().Be(2);
        Text(cut, "button.li-recheck").Should().Be("Check again");
    }

    // ---------- the last import ----------

    [Fact]
    public void ShowsLastImport()
    {
        var run = Run("Completed");
        _import.LastRun = run;

        var cut = RenderSection();

        Text(cut, ".li-run-head").Should().Be($"{When(run.FinishedAt!.Value)} · Completed");
        Text(cut, ".li-run-counts").Should().Be("3,190 LoRAs added · 12 already in Studio · 26,557 pictures · 26,001 thumbnails");
        Text(cut, ".li-run-source .li-path").Should().Be(DefaultPath);
        cut.FindAll(".li-run-error").Should().BeEmpty();
        cut.FindAll(".li-none").Should().BeEmpty();
    }

    // #75: named only when the run brought some.
    [Theory]
    [InlineData(1, "1 gallery rating")]
    [InlineData(4120, "4,120 gallery ratings")]
    public void ShowsLastImport_WithItsGalleryRatings(int ratings, string text)
    {
        _import.LastRun = Run("Completed") with { GalleryRatings = ratings };

        Text(RenderSection(), ".li-run-counts").Should().Be($"3,190 LoRAs added · 12 already in Studio · 26,557 pictures · 26,001 thumbnails · {text}");
    }

    [Fact]
    public void ShowsLastImport_None()
    {
        var cut = RenderSection();

        Text(cut, ".li-last .li-none").Should().Be("Nothing has been imported yet.");
        cut.FindAll(".li-run-head").Should().BeEmpty();
    }

    [Fact]
    public void ShowsLastImport_Failed_WithItsError()
    {
        _import.LastRun = Run("Failed", error: "disk full");

        var cut = RenderSection();

        Text(cut, ".li-run-head").Should().EndWith(" · Failed");
        Text(cut, ".li-run-error").Should().Be("The import stopped: disk full");
    }

    [Fact]
    public void ShowsLastImport_Cancelled_WithoutAFinish_ByItsStart()
    {
        var run = Run("Cancelled", noFinish: true, added: 1, skipped: 1, pictures: 1, thumbnails: 1);
        _import.LastRun = run;

        var cut = RenderSection();

        Text(cut, ".li-run-head").Should().Be($"{When(run.StartedAt)} · Cancelled");
        Text(cut, ".li-run-counts").Should().Be("1 LoRA added · 1 already in Studio · 1 picture · 1 thumbnail");
        cut.FindAll(".li-run-error").Should().BeEmpty();
    }

    // ---------- what was brought into settings ----------

    [Fact]
    public void ShowsSettingsBroughtOver_NeverKeyValues()
    {
        const string civitai = "AQAAANCMnd8BFdERjHoAwE-civitai-made-up-secret";
        const string huggingface = "AQAAANCMnd8BFdERjHoAwE-huggingface-made-up-secret";
        _settings.Settings = _settings.Settings with
        {
            Imported = new ImportedSettings(
                Folders(3), Folders(2), BaseModelFolders(4), @"X:\Fixture\Datasets", Categories(2), civitai, huggingface),
        };

        var cut = RenderSection();

        Text(cut, ".li-brought .li-sub").Should().Be("Settings in Studio that came from DiffusionNexus");
        // Review round 1 of #42: not the LoRA folders, the base model folders or the keys. The sections above show them, and
        // they may have been set in Studio. Nor the gallery folders (#73).
        Text(cut, ".li-brought-line").Should().Be("2 dataset categories");

        // Nowhere: not as text, not in an attribute, not in a comment.
        cut.Markup.Should().NotContain(civitai).And.NotContain(huggingface);
        cut.Markup.Should().NotContain("made-up-secret");

        // Nor after a run that failed with a message: the section then shows the service's error description.
        Button(cut, "button.li-import-again").Click();
        _import.Publish(new ImportProgress(ImportPhase.Failed, 0, 3190, "the settings file cannot be used"));
        cut.WaitForAssertion(() => Text(cut, ".li-import-error").Should().Be("The import stopped: the settings file cannot be used"));
        cut.Markup.Should().NotContain("made-up-secret");
    }

    [Fact]
    public void ShowsSettingsBroughtOver_SingularForms()
    {
        _settings.Settings = _settings.Settings with
        {
            Imported = new ImportedSettings(Folders(1), Folders(1), BaseModelFolders(1), @"X:\Fixture\Datasets", Categories(1), null, null),
        };

        var cut = RenderSection();

        Text(cut, ".li-brought-line").Should().Be("1 dataset category");
    }

    [Fact]
    public void ShowsSettingsBroughtOver_OnlyWhatIsPresent()
    {
        _settings.Settings = _settings.Settings with
        {
            Imported = new ImportedSettings(Folders(2), Folders(2), null, null, Categories(2), null, "AQAAAN-made-up"),
        };

        var cut = RenderSection();

        Text(cut, ".li-brought-line").Should().Be("2 dataset categories");
        cut.Markup.Should().NotContain("AQAAAN-made-up");
    }

    [Fact]
    public void ShowsSettingsBroughtOver_Nothing()
    {
        var cut = RenderSection();

        Text(cut, ".li-brought-line").Should().Be("None beyond the folders and keys, which are shown in their sections above.");
    }

    // Review round 1 of #73: the sentence must hold for these too.
    [Fact]
    public void ShowsSettingsBroughtOver_OnlyFoldersAndKeys()
    {
        _settings.Settings = _settings.Settings with
        {
            Imported = new ImportedSettings(Folders(2), Folders(1), BaseModelFolders(1), null, null, "AQAAAN-made-up", null),
        };

        var cut = RenderSection();

        Text(cut, ".li-brought-line").Should().Be("None beyond the folders and keys, which are shown in their sections above.");
    }

    // ---------- import again ----------

    [Fact]
    public void ImportAgain_StartsImport_SharesProgress()
    {
        var cut = RenderSection();
        Text(cut, "button.li-import-again").Should().Be("Import again");
        Text(cut, ".li-import-help").Should().Be(ImportHelp);
        cut.FindAll(".lv-progress").Should().BeEmpty();

        Button(cut, "button.li-import-again").Click();

        _import.StartCalls.Should().Be(1);
        cut.WaitForAssertion(() => Text(cut, ".li-import .lv-progress-count").Should().Be("Importing…"));
        Text(cut, ".li-import .lv-progress-phase").Should().Be("copying the database");

        // The one service's state, as the LoRA Viewer shows it; events come from the import's thread.
        _import.Publish(new ImportProgress(ImportPhase.ImportingLoras, 1200, 3190, null));
        cut.WaitForAssertion(() => Text(cut, ".li-import .lv-progress-count").Should().Be("Importing… 1,200 of 3,190"));
        Text(cut, ".li-import .lv-progress-phase").Should().Be("LoRAs");

        _import.Publish(new ImportProgress(ImportPhase.ImportingGalleryRatings, 3000, 4120, null));
        cut.WaitForAssertion(() => Text(cut, ".li-import .lv-progress-count").Should().Be("Bringing over the gallery's ratings · 3,000 of 4,120"));

        Button(cut, ".li-import button.lv-cancel").Click();
        _import.CancelCalls.Should().Be(1);
    }

    public static TheoryData<LegacyProbeOutcome, DatabaseStatus, bool, bool> ImportAgainCases => new()
    {
        { LegacyProbeOutcome.Found, DatabaseStatus.Ready, false, true },
        { LegacyProbeOutcome.NotFound, DatabaseStatus.Ready, false, false },
        { LegacyProbeOutcome.TooOld, DatabaseStatus.Ready, false, false },
        { LegacyProbeOutcome.Unreadable, DatabaseStatus.Ready, false, false },
        { LegacyProbeOutcome.Found, DatabaseStatus.Unavailable, false, false },
        { LegacyProbeOutcome.Found, DatabaseStatus.NotInitialized, false, false },
        { LegacyProbeOutcome.Found, DatabaseStatus.Ready, true, false },
    };

    [Theory]
    [MemberData(nameof(ImportAgainCases))]
    public void ImportAgain_IsEnabled_OnlyForFound_Ready_AndIdle(LegacyProbeOutcome outcome, DatabaseStatus status, bool running, bool enabled)
    {
        _import.Probe = new LegacyProbe(outcome, DefaultPath, 5, 6, outcome == LegacyProbeOutcome.Unreadable ? "broken" : null);
        _database.Status = status;
        _database.Error = status == DatabaseStatus.Unavailable ? "locked" : null;

        // A running import: the section is opened during it, after a probe that found the library.
        var cut = RenderSection();
        if (running)
        {
            _import.Publish(new ImportProgress(ImportPhase.ImportingLoras, 1, 5, null));
            cut.WaitForAssertion(() => cut.FindAll(".li-import .lv-progress").Should().ContainSingle());
        }

        IsDisabled(Button(cut, "button.li-import-again")).Should().Be(!enabled);

        Button(cut, "button.li-import-again").Click();
        _import.StartCalls.Should().Be(enabled ? 1 : 0);
    }

    [Fact]
    public void WhileImporting_ThePathButtons_AndCheckAgain_AreDisabled_AndNothingIsProbed()
    {
        _settings.Settings = _settings.Settings with { LegacyDatabasePath = ChosenPath };
        _import.Current = new ImportProgress(ImportPhase.ImportingLoras, 10, 3190, null);

        var cut = RenderSection();

        IsDisabled(Button(cut, "button.li-choose")).Should().BeTrue();
        IsDisabled(Button(cut, "button.li-default")).Should().BeTrue();
        IsDisabled(Button(cut, "button.li-recheck")).Should().BeTrue();
        IsDisabled(Button(cut, "button.li-import-again")).Should().BeTrue();
        _import.ProbeCalls.Should().Be(0);

        Button(cut, "button.li-choose").Click();
        Button(cut, "button.li-default").Click();
        Button(cut, "button.li-recheck").Click();
        _shell.PickCalls.Should().Be(0);
        _settings.SavedPaths.Should().BeEmpty();
        _import.ProbeCalls.Should().Be(0);
    }

    [Fact]
    public void OpenedWhileAnImportRuns_ShowsItAtOnce()
    {
        _import.Current = new ImportProgress(ImportPhase.ImportingLoras, 1200, 3190, null);

        // Held reads: the progress is the service's state in memory and needs none of them.
        var gate = new TaskCompletionSource<LegacyProbe>(TaskCreationOptions.RunContinuationsAsynchronously);
        _import.Resolver = async _ => (await gate.Task).Path;

        var cut = Render<LegacyImportSection>();

        Text(cut, ".li-import .lv-progress-count").Should().Be("Importing… 1,200 of 3,190");
        cut.FindAll(".li-loading").Should().ContainSingle();

        gate.SetResult(_import.Probe);
        cut.WaitForAssertion(() => cut.FindAll(".li-loading").Should().BeEmpty());
        Text(cut, ".li-import .lv-progress-count").Should().Be("Importing… 1,200 of 3,190");
    }

    [Fact]
    public void ARunThatEnds_ReloadsOnce_ButProgressEventsDoNot()
    {
        _import.Current = new ImportProgress(ImportPhase.ImportingLoras, 10, 3190, null);
        var cut = RenderSection();
        var loads = _settings.LoadCalls;
        var resolves = _import.ResolveCalls;
        var lastRuns = _import.LastRunCalls;
        _import.ProbeCalls.Should().Be(0);

        // Progress only re-renders the line.
        _import.Publish(new ImportProgress(ImportPhase.ImportingLoras, 1200, 3190, null));
        _import.Publish(new ImportProgress(ImportPhase.ImportingLoras, 2400, 3190, null));
        cut.WaitForAssertion(() => Text(cut, ".li-import .lv-progress-count").Should().Be("Importing… 2,400 of 3,190"));
        _settings.LoadCalls.Should().Be(loads);
        _import.ResolveCalls.Should().Be(resolves);
        _import.LastRunCalls.Should().Be(lastRuns);
        _import.ProbeCalls.Should().Be(0);

        // The end: the log, the settings and the probe, once.
        _import.LastRun = Run("Completed");
        _settings.Settings = _settings.Settings with { Imported = new ImportedSettings(null, null, null, null, Categories(1), null, null) };
        _import.Publish(new ImportProgress(ImportPhase.Completed, 3190, 3190, null));

        cut.WaitForAssertion(() => Text(cut, ".li-run-head").Should().EndWith(" · Completed"));
        cut.WaitForAssertion(() => Text(cut, ".li-brought-line").Should().Be("1 dataset category"));
        cut.WaitForAssertion(() => Text(cut, ".li-probe").Should().Be("3,190 LoRAs · 26,557 preview pictures found"));
        cut.FindAll(".li-import .lv-progress").Should().BeEmpty();
        _import.LastRunCalls.Should().Be(lastRuns + 1);
        _import.ProbeCalls.Should().Be(1);
        _settings.LoadCalls.Should().BeGreaterThan(loads);
        var afterEnd = Reads;

        // Another event after the end (the same state again) reads nothing more.
        _import.RaiseChanged();
        cut.WaitForAssertion(() => cut.FindAll("button.li-import-again").Should().ContainSingle());
        Reads.Should().Be(afterEnd);
    }

    [Fact]
    public void ARunStartedHere_ThatEnds_Reloads()
    {
        var cut = RenderSection();
        var lastRuns = _import.LastRunCalls;

        Button(cut, "button.li-import-again").Click();
        _import.LastRun = Run("Failed", error: "disk full");
        _import.Publish(new ImportProgress(ImportPhase.Failed, 0, 3190, "disk full"));

        cut.WaitForAssertion(() => Text(cut, ".li-run-error").Should().Be("The import stopped: disk full"));
        _import.LastRunCalls.Should().Be(lastRuns + 1);
    }

    // Final review E11: a failed run that wrote its log row says why once, in "Last import", not a second time in the
    // import area.
    [Fact]
    public void ARunThatFails_AndWroteItsLogRow_SaysWhyOnce()
    {
        var cut = RenderSection();

        Button(cut, "button.li-import-again").Click();
        _import.LastRun = Run("Failed", error: "disk full");
        _import.Publish(new ImportProgress(ImportPhase.Failed, 0, 3190, "disk full"));

        cut.WaitForAssertion(() => Text(cut, ".li-run-error").Should().Be("The import stopped: disk full"));
        cut.FindAll(".li-import-error").Should().BeEmpty();
        cut.FindAll("p").Count(p => p.TextContent.Contains("The import stopped: disk full", StringComparison.Ordinal)).Should().Be(1);
    }

    [Fact]
    public void ARunThatFails_WhileTheLogShowsAnotherFailure_SaysBoth()
    {
        _import.LastRun = Run("Failed", error: "disk full");
        var cut = RenderSection();

        Button(cut, "button.li-import-again").Click();
        _import.Publish(new ImportProgress(ImportPhase.Failed, 0, 0, "the old file is locked"));

        cut.WaitForAssertion(() => Text(cut, ".li-import .li-import-error").Should().Be("The import stopped: the old file is locked"));
        Text(cut, ".li-run-error").Should().Be("The import stopped: disk full");
    }

    // Review round 1 of task 12: a short run can end before Start() returns, so the section never sees it running.
    [Fact]
    public void ARunThatEndsBeforeItsStartReturns_StillReloadsOnce()
    {
        var cut = RenderSection();
        var lastRuns = _import.LastRunCalls;
        _import.OnStart = () => _import.Current = new ImportProgress(ImportPhase.Completed, 3190, 3190, null);

        Button(cut, "button.li-import-again").Click();
        _import.LastRun = Run("Completed");
        _import.RaiseChanged();

        cut.WaitForAssertion(() => Text(cut, ".li-run-head").Should().EndWith(" · Completed"));
        _import.LastRunCalls.Should().Be(lastRuns + 1);

        // The same end again reads nothing more.
        _import.RaiseChanged();
        cut.WaitForAssertion(() => cut.FindAll("button.li-import-again").Should().ContainSingle());
        _import.LastRunCalls.Should().Be(lastRuns + 1);
    }

    // A run started elsewhere whose events all reach the section after it ended: never seen running, still one reload.
    [Fact]
    public void ARunStartedElsewhere_SeenOnlyAfterItsEnd_ReloadsOnce()
    {
        var cut = RenderSection();
        var lastRuns = _import.LastRunCalls;
        var probes = _import.ProbeCalls;

        _import.Current = new ImportProgress(ImportPhase.ImportingLoras, 10, 3190, null);
        _import.Current = new ImportProgress(ImportPhase.Completed, 3190, 3190, null);
        _import.LastRun = Run("Completed");
        _import.RaiseChanged();
        _import.RaiseChanged();

        cut.WaitForAssertion(() => Text(cut, ".li-run-head").Should().EndWith(" · Completed"));
        _import.LastRunCalls.Should().Be(lastRuns + 1);
        _import.ProbeCalls.Should().Be(probes + 1);
        _import.StartCalls.Should().Be(0);
    }

    // Review round 1 of task 12: a Failed end that wrote no log row is not silent.
    [Fact]
    public void ARunThatFails_SaysWhy_InTheImportArea_UntilTheNextAction()
    {
        var cut = RenderSection();
        cut.FindAll(".li-import-error").Should().BeEmpty();

        Button(cut, "button.li-import-again").Click();
        _import.Publish(new ImportProgress(ImportPhase.Failed, 0, 0, "the old file is locked"));

        cut.WaitForAssertion(() => Text(cut, ".li-import .li-import-error").Should().Be("The import stopped: the old file is locked"));
        cut.Find(".li-last .li-none").TextContent.Should().Be("Nothing has been imported yet.");

        // The next action clears it.
        Button(cut, "button.li-recheck").Click();
        cut.WaitForAssertion(() => cut.FindAll(".li-import-error").Should().BeEmpty());
    }

    [Fact]
    public void ARunThatEnds_WithoutAFailure_SaysNoError()
    {
        var cut = RenderSection();

        Button(cut, "button.li-import-again").Click();
        _import.Publish(new ImportProgress(ImportPhase.Cancelled, 10, 3190, null));

        cut.WaitForAssertion(() => cut.FindAll(".li-import .lv-progress").Should().BeEmpty());
        cut.FindAll(".li-import-error").Should().BeEmpty();
    }

    // Review round 1 of task 12, finding 1: a probe asked before a save must never answer for the newly saved path.
    [Fact]
    public async Task AProbeInFlight_DuringASave_NeverShowsTheOldPathsCounts_WithAnEnabledButton()
    {
        var cut = RenderSection();
        Text(cut, ".li-probe").Should().Be("3,190 LoRAs · 26,557 preview pictures found");

        // A probe of the default path is in flight.
        var oldProbe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _import.ProbeGate = oldProbe.Task;
        Button(cut, "button.li-recheck").Click();
        cut.WaitForAssertion(() => _import.ProbeCalls.Should().Be(2));
        IsDisabled(Button(cut, "button.li-import-again")).Should().BeTrue();

        // From here on, no render may show the old path's counts beside an enabled button.
        var bad = new List<string>();
        void Watch()
        {
            var probe = cut.FindAll(".li-probe").Select(p => p.TextContent).FirstOrDefault();
            if (probe is not null && probe.Contains("3,190", StringComparison.Ordinal) && !IsDisabled(cut.Find("button.li-import-again")))
                bad.Add(cut.Markup);
        }

        cut.OnMarkupUpdated += (_, _) => Watch();

        // The user picks another file while it waits: "Choose file…" stays usable during a read.
        IsDisabled(Button(cut, "button.li-choose")).Should().BeFalse();
        _shell.PickedFile = ChosenPath;
        Button(cut, "button.li-choose").Click();
        cut.WaitForAssertion(() => _settings.SavedPaths.Should().Equal(ChosenPath));

        // The next probe is the new path's, and held too; then the old one answers.
        var newProbe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _import.ProbeGate = newProbe.Task;
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.Found, ChosenPath, 12, 34, null);
        await cut.InvokeAsync(oldProbe.SetResult);

        cut.WaitForAssertion(() => _import.ProbeCalls.Should().Be(3));
        Watch();
        cut.Markup.Should().NotContain("3,190 LoRAs");
        IsDisabled(Button(cut, "button.li-import-again")).Should().BeTrue();
        Text(cut, ".li-path-line .li-path").Should().Be(ChosenPath);

        await cut.InvokeAsync(newProbe.SetResult);

        cut.WaitForAssertion(() => Text(cut, ".li-probe").Should().Be("12 LoRAs · 34 preview pictures found"));
        cut.WaitForAssertion(() => IsDisabled(Button(cut, "button.li-import-again")).Should().BeFalse());
        bad.Should().BeEmpty();
    }

    // The same for a probe of the old path that fails: its failure is dropped like its answer, and nothing breaks.
    [Fact]
    public async Task AFailingProbeInFlight_DuringASave_IsDropped()
    {
        var cut = RenderSection();

        var oldProbe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _import.ProbeGate = oldProbe.Task;
        _import.ProbeError = new IOException("the old file is locked");
        Button(cut, "button.li-recheck").Click();
        cut.WaitForAssertion(() => _import.ProbeCalls.Should().Be(2));

        _shell.PickedFile = ChosenPath;
        Button(cut, "button.li-choose").Click();
        cut.WaitForAssertion(() => _settings.SavedPaths.Should().Equal(ChosenPath));

        _import.ProbeGate = null;
        _import.ProbeError = null;
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.Found, ChosenPath, 12, 34, null);
        await cut.InvokeAsync(oldProbe.SetResult);

        cut.WaitForAssertion(() => Text(cut, ".li-probe").Should().Be("12 LoRAs · 34 preview pictures found"));
        cut.Markup.Should().NotContain("the old file is locked");
        IsDisabled(Button(cut, "button.li-import-again")).Should().BeFalse();
    }

    [Fact]
    public void ImportAgain_IsDisabled_WhenTheProbeOnScreenIsForAnotherPath()
    {
        // The settings point elsewhere, but the probe answered for the default file.
        _settings.Settings = _settings.Settings with { LegacyDatabasePath = ChosenPath };

        var cut = RenderSection();

        Text(cut, ".li-path-line .li-path").Should().Be(ChosenPath);
        IsDisabled(Button(cut, "button.li-import-again")).Should().BeTrue();
    }

    [Fact]
    public void ImportAgain_ComparesThePaths_IgnoringCase()
    {
        _settings.Settings = _settings.Settings with { LegacyDatabasePath = ChosenPath.ToUpperInvariant() };
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.Found, ChosenPath, 1, 1, null);

        var cut = RenderSection();

        IsDisabled(Button(cut, "button.li-import-again")).Should().BeFalse();
    }

    // Review round 1 of task 12, finding 3: a settings file changed from outside never leaves a stale path beside a new probe.
    [Fact]
    public void CheckAgain_ReadsThePathAgain_TooHere()
    {
        var cut = RenderSection();

        _settings.Settings = _settings.Settings with { LegacyDatabasePath = ChosenPath };
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.NotFound, ChosenPath, 0, 0, null);
        Button(cut, "button.li-recheck").Click();

        cut.WaitForAssertion(() => Text(cut, ".li-path-line .li-path").Should().Be(ChosenPath));
        Text(cut, ".li-path-line .li-origin").Should().Be("chosen by you");
        Text(cut, ".li-probe").Should().Be($"No DiffusionNexus library found at {ChosenPath}.");
    }

    [Fact]
    public async Task ALateEvent_AfterTheComponentWent_TouchesNothing_AndTheImportGoesOn()
    {
        _import.Current = new ImportProgress(ImportPhase.ImportingLoras, 10, 3190, null);
        var cut = RenderSection();
        var handlers = _import.EverSubscribed.ToList();
        handlers.Should().ContainSingle();
        var reads = Reads;

        await DisposeComponentsAsync();

        _import.ChangedSubscribers.Should().Be(0);
        _import.CancelCalls.Should().Be(0);

        // An end already on its way when the section went, on the import's thread.
        _import.Current = new ImportProgress(ImportPhase.Completed, 3190, 3190, null);
        var act = () => Task.Run(() => handlers.ForEach(h => h()));
        await act.Should().NotThrowAsync();
        await Renderer.Dispatcher.InvokeAsync(() => { });
        Reads.Should().Be(reads);
    }

    // ---------- an unavailable library, failing reads ----------

    [Fact]
    public void LibraryUnavailable_ShowsPathAndProbe_ButNotTheLastImport()
    {
        _database.Status = DatabaseStatus.Unavailable;
        _database.Error = "database disk image is malformed";

        var cut = RenderSection();

        Text(cut, ".li-path-line .li-path").Should().Be(DefaultPath);
        Text(cut, ".li-probe").Should().Be("3,190 LoRAs · 26,557 preview pictures found");
        Text(cut, ".li-last .li-error").Should().Be("Studio's library could not be opened: database disk image is malformed");
        _import.LastRunCalls.Should().Be(0);
        IsDisabled(Button(cut, "button.li-import-again")).Should().BeTrue();
    }

    // ---------- owner's decision of 2026-12-11: the library opens in the background ----------

    [Theory]
    [InlineData(DatabaseStatus.NotInitialized)]
    [InlineData(DatabaseStatus.Opening)]
    public void WhileTheLibraryOpens_ShowsPathAndProbe_AndSaysSoForTheLastImport(DatabaseStatus status)
    {
        _database.Status = status;

        var cut = RenderSection();

        Text(cut, ".li-path-line .li-path").Should().Be(DefaultPath);
        Text(cut, ".li-probe").Should().Be("3,190 LoRAs · 26,557 preview pictures found");
        var waiting = cut.Find(".li-last .li-opening");
        waiting.TextContent.Should().Be("Opening your library");
        waiting.GetAttribute("role").Should().Be("status");
        cut.FindAll(".li-last .li-error").Should().BeEmpty();
        cut.Markup.Should().NotContain("it has not been opened yet");
        _import.LastRunCalls.Should().Be(0);

        IsDisabled(Button(cut, "button.li-import-again")).Should().BeTrue();
        Button(cut, "button.li-import-again").Click();
        _import.StartCalls.Should().Be(0);
    }

    [Fact]
    public void WhenTheLibraryIsReady_TheLastImportIsReadOnce_AndImportAgainTurnsOn()
    {
        _database.Status = DatabaseStatus.Opening;
        _import.LastRun = Run("Completed");
        var cut = RenderSection();
        IsDisabled(Button(cut, "button.li-import-again")).Should().BeTrue();
        var reads = (_settings.LoadCalls, _import.ResolveCalls, _import.ProbeCalls);

        _database.SetStatus(DatabaseStatus.Ready);

        cut.WaitForAssertion(() => Text(cut, ".li-run-counts").Should().StartWith("3,190 LoRAs added"));
        cut.FindAll(".li-opening").Should().BeEmpty();
        IsDisabled(Button(cut, "button.li-import-again")).Should().BeFalse();

        _database.RaiseChanged();
        cut.WaitForAssertion(() => Text(cut, ".li-run-counts").Should().StartWith("3,190 LoRAs added"));
        _import.LastRunCalls.Should().Be(1);
        (_settings.LoadCalls, _import.ResolveCalls, _import.ProbeCalls).Should().Be(reads, "the path and the probe need no library");
    }

    // Review of the owner's decisions, point 2: the library becomes ready while the first reads still wait on the probe.
    // That pass reads the log itself; the event must not make the loop read it a second time.
    [Fact]
    public void TheLibraryBecomingReady_WhileTheFirstReadsWait_ReadsTheLogOnce()
    {
        _database.Status = DatabaseStatus.Opening;
        var probe = new TaskCompletionSource();
        _import.ProbeGate = probe.Task;
        var cut = Render<LegacyImportSection>();
        cut.WaitForAssertion(() => _import.ProbeCalls.Should().Be(1));

        _database.SetStatus(DatabaseStatus.Ready);
        _import.ProbeGate = null;
        cut.InvokeAsync(probe.SetResult);

        // "Import again" turns on only once no read runs or waits: the loop is over.
        cut.WaitForAssertion(() => IsDisabled(Button(cut, "button.li-import-again")).Should().BeFalse());
        _import.LastRunCalls.Should().Be(1);
    }

    [Fact]
    public void WhenTheLibraryCannotBeOpened_ShowsWhy_AndImportAgainStaysOff()
    {
        _database.Status = DatabaseStatus.Opening;
        var cut = RenderSection();

        _database.SetStatus(DatabaseStatus.Unavailable, "database disk image is malformed");

        cut.WaitForAssertion(() => Text(cut, ".li-last .li-error").Should().Be("Studio's library could not be opened: database disk image is malformed"));
        cut.FindAll(".li-opening").Should().BeEmpty();
        _import.LastRunCalls.Should().Be(0);
        IsDisabled(Button(cut, "button.li-import-again")).Should().BeTrue();
    }

    [Fact]
    public async Task ALateLibraryEvent_AfterTheSectionWent_TouchesNothing()
    {
        _database.Status = DatabaseStatus.Opening;
        RenderSection();
        var handlers = _database.EverSubscribed.ToList();
        handlers.Should().ContainSingle();
        var reads = Reads;

        await DisposeComponentsAsync();
        _database.ChangedSubscribers.Should().Be(0);

        _database.Status = DatabaseStatus.Ready;
        var act = () => Task.Run(() => handlers.ForEach(h => h()));
        await act.Should().NotThrowAsync();
        await Renderer.Dispatcher.InvokeAsync(() => { });
        Reads.Should().Be(reads);
    }

    [Fact]
    public void FailingReads_ShowTheirPart_AndTheRestStillWorks()
    {
        _import.ResolveError = new IOException("resolve broke");
        _import.LastRunError = new InvalidOperationException("log broke");
        _settings.LoadError = new IOException("settings broke");

        var cut = RenderSection();

        Text(cut, ".li-source .li-error").Should().Be("The location could not be read: resolve broke");
        Text(cut, ".li-last .li-error").Should().Be("The last import could not be read: log broke");
        Text(cut, ".li-brought .li-error").Should().Be("The settings could not be read: settings broke");
        Text(cut, ".li-probe").Should().Be("3,190 LoRAs · 26,557 preview pictures found");

        // Still usable: a pick saves and reads again.
        _import.ResolveError = null;
        _settings.LoadError = null;
        _shell.PickedFile = ChosenPath;
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.Found, ChosenPath, 3190, 26557, null);
        Button(cut, "button.li-choose").Click();
        cut.WaitForAssertion(() => Text(cut, ".li-path-line .li-path").Should().Be(ChosenPath));
        IsDisabled(Button(cut, "button.li-import-again")).Should().BeFalse();
    }

    // ---------- the prerender, numbers, the mockup label ----------

    [Fact]
    public async Task Prerender_ReadsNothing_AndSaysLoading()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILegacyImportService>(_import);
        services.AddSingleton<IStudioDatabase>(_database);
        services.AddSingleton<IStudioSettingsStore>(_settings);
        services.AddSingleton<IDesktopShell>(_shell);
        await using var provider = services.BuildServiceProvider();

        // The static renderer, as the server prerenders a page before the circuit connects.
        string html;
        await using (var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance))
        {
            html = await renderer.Dispatcher.InvokeAsync(async () =>
                (await renderer.RenderComponentAsync<LegacyImportSection>()).ToHtmlString());
        }

        var document = new HtmlParser().ParseDocument(html);
        document.QuerySelector("h2.li-heading")!.TextContent.Should().Be("Data from DiffusionNexus");
        document.QuerySelector(".li-loading")!.TextContent.Should().Be("Loading");
        Reads.Should().Be(0);
        _shell.PickCalls.Should().Be(0);

        // The prerendered instance went with its renderer and holds no subscription.
        _import.ChangedSubscribers.Should().Be(0);
        _database.ChangedSubscribers.Should().Be(0);
    }

    [Fact]
    public void Numbers_UseInvariantThousands_UnderAGermanLocale()
    {
        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("de-DE");
        try
        {
            var run = Run("Completed");
            _import.LastRun = run;
            _settings.Settings = _settings.Settings with
            {
                Imported = new ImportedSettings(null, null, null, null, Categories(1200), null, null),
            };

            var cut = RenderSection();

            Text(cut, ".li-probe").Should().Be("3,190 LoRAs · 26,557 preview pictures found");
            Text(cut, ".li-run-head").Should().Be($"{When(run.FinishedAt!.Value)} · Completed");
            Text(cut, ".li-run-head").Should().MatchRegex(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2} · Completed$");
            Text(cut, ".li-run-counts").Should().Be("3,190 LoRAs added · 12 already in Studio · 26,557 pictures · 26,001 thumbnails");
            Text(cut, ".li-brought-line").Should().Be("1,200 dataset categories");

            _import.Publish(new ImportProgress(ImportPhase.ImportingLoras, 1200, 3190, null));
            cut.WaitForAssertion(() => Text(cut, ".li-import .lv-progress-count").Should().Be("Importing… 1,200 of 3,190"));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }

    [Fact]
    public void Section_HasNoMockupLabel()
    {
        Services.AddSingleton<DiffusionNexus.Studio.Core.Datasets.DatasetReader>();
        Services.AddSingleton<DiffusionNexus.Studio.Electron.Services.Datasets.IDatasetList, DiffusionNexus.Studio.Electron.Services.Datasets.DatasetList>();
        // #42: the folders and the keys.
        Services.AddSingleton(new LoraFolderChanges());
        Services.AddSingleton<IApiKeys>(new ApiKeys(_settings, new SettingsSectionContext.ReversingProtector(), new DiffusionNexus.Studio.Core.Logging.LogSecrets()));
        Services.AddSingleton<DiffusionNexus.Studio.Electron.Services.Accounts.IApiKeyCheck>(new SettingsSectionContext.FakeApiKeyCheck());
        Services.AddScoped<WindowFocus>();
        Services.AddSingleton<IFolderReachability>(new FolderReachability());
        Services.AddSingleton(new DiffusionNexus.Studio.Core.Settings.ModelFolderChanges());
        Services.AddSingleton(new GalleryFolderChanges());
        SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", isInteractive: true));

        var page = Render<SettingsPage>();
        page.WaitForAssertion(() => page.FindAll(".li-section .li-loading").Should().BeEmpty());

        // Real, and above the mockup: no marker, no "Mockup: this would …" inside it. The Datasets section, the folders
        // (#42, #73) and the keys are before it.
        page.FindAll(".li-section h2").Select(h => h.TextContent).Should().Equal(
            "Datasets", "LoRA folders", "Model folders", "Gallery folders", "Accounts", "Downloads", "Data from DiffusionNexus");
        var section = page.FindAll(".li-section")[^1];
        section.TextContent.Should().NotContain("Mockup");
        section.QuerySelectorAll(".mockup-banner, .mock-note").Should().BeEmpty();
        page.Nodes.OfType<AngleSharp.Dom.IElement>().First().ClassList.Should().Contain("li-section");

        // The rest of the page stays a marked mockup.
        page.Find(".mockup-banner").TextContent.Should().Be("Mockup: sample data");
        page.Find(".mock-page h1").TextContent.Should().Be("Settings");

        // A real component: it lives outside the mock folders.
        typeof(LegacyImportSection).Namespace.Should().Be("DiffusionNexus.Studio.Electron.Components.Pages.Settings");
    }
}
