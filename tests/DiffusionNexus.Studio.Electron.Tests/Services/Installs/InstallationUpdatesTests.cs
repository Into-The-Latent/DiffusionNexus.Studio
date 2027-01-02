using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Installs;

/// <summary>Updates in the list of the user's programs (#169); the updater itself is made up.</summary>
public sealed class InstallationUpdatesTests : IDisposable
{
    private const string ToolkitPage = "http://127.0.0.1:8675";

    private static readonly UpdateFinding Behind = new("12 commits behind main.");

    private readonly string _root = Directory.CreateTempSubdirectory("dnx-updates-").FullName;
    private readonly FakeStudioSettingsStore _store = new();
    private readonly FakeStartedPrograms _programs = new();
    private readonly FakeLocalPages _pages = new();
    private readonly FakeUpdater _updater = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));
    private readonly TestLog _log = new();
    private readonly Installations _sut;

    public InstallationUpdatesTests() => _sut = New();

    public void Dispose()
    {
        _sut.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private Installations New() =>
        new(_store, _programs, _pages, new FakeAiToolkit(new ToolkitFolders(@"X:\sets", @"X:\out")), _updater, new FakeInstaller(), new PendingInstalls(Path.Combine(_root, "installing")), new GalleryFolderChanges(), _clock, _log.Secrets, Path.Combine(_root, "out"), _ => true, _log.For<Installations>());

    private string Folder(string name)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        foreach (var file in new[] { "run.bat", "run.py", @"ui\package.json", @"toolkit\x" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, file))!);
            File.WriteAllText(Path.Combine(folder, file), "");
        }

        return folder;
    }

    private Task<string> Add(string name, InstallationKind kind) => _sut.AddAsync(new Installation("", name, Folder(name), kind, kind == InstallationKind.AiToolkit ? null : "run.bat"));

    private IEnumerable<LogLine> Warnings => _log.Log.Lines.Where(l => l.Level >= LineLevel.Warning);

    private InstallationRow Row(string id) => _sut.Current.Rows.Single(r => r.Installation.Id == id);

    // ---------- what is new ----------

    [Fact]
    public async Task WhatIsNew_IsAskedWhenThePageIsOpened_AndNotAgainWithinMinutes()
    {
        var toolkit = await Add("Trainer", InstallationKind.AiToolkit);
        var comfy = await Add("Comfy", InstallationKind.ComfyUi);
        await Add("Forge", InstallationKind.Forge);
        _updater.News["Trainer"] = Behind;

        await _sut.LookForUpdatesAsync();
        (Row(toolkit).Update, Row(comfy).Update).Should().Be((Behind, null));
        _updater.Looks.Should().BeEquivalentTo([("Trainer", false), ("Comfy", false)], "nobody can update a Forge");

        await _sut.LookForUpdatesAsync();
        _updater.Looks.Should().HaveCount(2);
        _clock.Advance(TimeSpan.FromMinutes(11));
        await _sut.LookForUpdatesAsync();
        _updater.Looks.Should().HaveCount(4);
    }

    [Fact]
    public async Task ThatNobodyAnswers_IsNoFault_AndWhatWasKnownStays()
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        _updater.News["Trainer"] = Behind;
        await _sut.LookForUpdatesAsync();

        _updater.LookError = new UpdateProblemException("The newest code could not be fetched. Is the internet there?");
        _clock.Advance(TimeSpan.FromMinutes(11));
        await _sut.LookForUpdatesAsync();
        (Row(id).Update, Row(id).Said).Should().Be((Behind, null));
        Warnings.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0, "It is up to date.")]
    [InlineData(1, "12 commits behind main.")]
    [InlineData(2, "No internet.")]
    public async Task WhoAsksForIt_IsToldWhatCameOfIt(int how, string said)
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        await _sut.LookForUpdatesAsync();
        if (how == 1) _updater.News["Trainer"] = Behind;
        if (how == 2) _updater.LookError = new UpdateProblemException("No internet.");
        var until = new TaskCompletionSource();
        _updater.LookUntil = until.Task;

        var check = _sut.CheckForUpdatesAsync(id);
        Row(id).Said.Should().Be("Looking for updates…");
        until.SetResult();
        await check;
        Row(id).Said.Should().Be(said);
    }

    [Fact]
    public async Task ALookThatNeverEnds_IsGivenUp()
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        _updater.LookUntil = new TaskCompletionSource().Task;
        var check = _sut.CheckForUpdatesAsync(id);
        await Wait.Until(() => _updater.Looks.Count == 1, "the look");

        // A slow line is no reason to give up on what the user has asked for.
        _clock.Advance(TimeSpan.FromMinutes(20));
        (check.IsCompleted, Row(id).Said).Should().Be((false, "Looking for updates…"));
        _clock.Advance(TimeSpan.FromMinutes(11));
        await check.WaitAsync(PatientWaits.Guard);
        Row(id).Said.Should().StartWith("It took too long");
    }

    // ---------- an update ----------

    [Fact]
    public async Task AnUpdate_SaysWhatItIsAt_AndWhatCameOfIt()
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        _updater.News["Trainer"] = Behind;
        await _sut.LookForUpdatesAsync();
        var (step, until) = (new TaskCompletionSource(), new TaskCompletionSource());
        _updater.Run = async (onStep, _) =>
        {
            onStep("Fetching the newest code");
            step.SetResult();
            await until.Task;
            return "It is up to date now: main @ 1a2b3c4.";
        };

        var update = _sut.UpdateAsync(id);
        await step.Task.WaitAsync(PatientWaits.Guard);
        _clock.Advance(TimeSpan.FromSeconds(1));
        await _sut.Settled;
        (Row(id).State, Row(id).Updating, Row(id).CanStart).Should().Be((ProgramState.Updating, new UpdateProgress(1, "Fetching the newest code"), false));
        (await _sut.ReadOutputAsync(id))!.End.Text.Should().Be("git says");
        await _sut.StartAsync(id);
        await _sut.UpdateAsync(id);
        (_programs.Starts.Count, _updater.Updates.Count).Should().Be((0, 1));
        await FluentActions.Awaiting(() => _sut.RemoveAsync(id)).Should().ThrowAsync<InstallationException>().WithMessage("It is being updated.*");

        until.SetResult();
        await update;
        (Row(id).State, Row(id).Said, Row(id).Update, Row(id).Updating).Should().Be((ProgramState.Off, "It is up to date now: main @ 1a2b3c4.", null, null));
        _updater.Looks[^1].Should().Be(("Trainer", true), "it was fetched a moment ago");
        _log.Messages.Should().Contain("The update of an installation: Fetching the newest code.").And.Contain("An installation was updated.");
        _log.NoMessageHolds("Trainer", _root, "1a2b3c4");
        Row(id).CanStart.Should().BeTrue();
    }

    [Fact]
    public async Task OneThatFailed_SaysWhy_AndCanBeRepeated()
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        _updater.News["Trainer"] = Behind;
        _updater.Run = (_, _) => throw new UpdateProblemException("Its packages could not be installed.");
        await _sut.UpdateAsync(id);
        (Row(id).Said, Row(id).HasFailed, Row(id).CanUpdate, Row(id).Update).Should().Be(("Its packages could not be installed.", true, true, Behind));
        Warnings.Should().ContainSingle();

        _updater.Run = (_, _) => Task.FromResult("Done.");
        await _sut.UpdateAsync(id);
        (Row(id).Said, Row(id).HasFailed).Should().Be(("Done.", false));
    }

    [Fact]
    public async Task OneThatIsStopped_CanBeRepeated()
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        var begun = new TaskCompletionSource();
        var ended = new TaskCompletionSource();
        _updater.Run = async (_, stop) =>
        {
            begun.SetResult();
            try { await Task.Delay(Timeout.Infinite, stop); }
            finally { await ended.Task; }
            return "";
        };
        var update = _sut.UpdateAsync(id);
        await begun.Task.WaitAsync(PatientWaits.Guard);

        await _sut.StopAsync(id);
        Row(id).State.Should().Be(ProgramState.Stopping);
        ended.SetResult();
        await update.WaitAsync(PatientWaits.Guard);
        (Row(id).State, Row(id).Said, Row(id).HasFailed).Should().Be((ProgramState.Off, "The update was stopped. It can be done again.", false));
    }

    // Two gits in one folder are in each other's way.
    [Fact]
    public async Task ALookThatGoesOn_EndsBeforeTheUpdateBegins()
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        _updater.LookUntil = new TaskCompletionSource().Task;
        var check = _sut.CheckForUpdatesAsync(id);
        await Wait.Until(() => _updater.Looks.Count == 1, "the look");
        _updater.LookUntil = Task.CompletedTask;
        await _sut.UpdateAsync(id).WaitAsync(PatientWaits.Guard);
        await check.WaitAsync(PatientWaits.Guard);
        _updater.Updates.Should().ContainSingle();
        Row(id).Said.Should().StartWith("It is up to date now");
    }

    // ---------- never while it runs ----------

    [Fact]
    public async Task OneThatRuns_IsNotTouched()
    {
        var id = await Add("Comfy", InstallationKind.ComfyUi);
        await _sut.StartAsync(id);
        Row(id).CanUpdate.Should().BeFalse();
        await _sut.UpdateAsync(id);
        _updater.Updates.Should().BeEmpty();
    }

    // It was started since the last look.
    [Fact]
    public async Task OneThatWasStartedOutsideStudio_IsNotTouched()
    {
        var id = await Add("Comfy", InstallationKind.ComfyUi);
        _programs.Elsewhere.Add(Path.Combine(_root, "Comfy"));
        await _sut.UpdateAsync(id);
        _updater.Updates.Should().BeEmpty();
    }

    [Fact]
    public async Task AnAiToolkitThatMayBeTraining_IsNotTouched_ButOneBesideStudiosOwnIs()
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        _pages.Answering.Add(ToolkitPage);
        await _sut.UpdateAsync(id);
        _updater.Updates.Should().BeEmpty();

        _pages.Answering.Clear();
        await _sut.LookAsync();
        var other = await Add("Other", InstallationKind.AiToolkit);
        await _sut.StartAsync(other);
        _pages.Answering.Add(ToolkitPage);
        await _sut.UpdateAsync(id);
        _updater.Updates.Should().ContainSingle();
    }

    // ComfyUI's package and the ComfyUI in it can both be in the list.
    [Fact]
    public async Task AnotherEntryOfTheSameFolder_CountsToo()
    {
        var whole = await Add("Comfy", InstallationKind.ComfyUi);
        var part = await Add(@"Comfy\ComfyUI", InstallationKind.ComfyUi);
        await _sut.StartAsync(part);
        await _sut.UpdateAsync(whole);
        _updater.Updates.Should().BeEmpty();
        Row(whole).Said.Should().Be("A program runs from its folder, so nothing was updated. Close it first.");

        await _sut.StopAsync(part);
        var (begun, until) = (new TaskCompletionSource(), new TaskCompletionSource<string>());
        _updater.Run = (_, _) =>
        {
            begun.SetResult();
            return until.Task;
        };
        var update = _sut.UpdateAsync(whole);
        await begun.Task.WaitAsync(PatientWaits.Guard);

        // Its git and its Python run from there now.
        _programs.Elsewhere.Add(Path.Combine(_root, "Comfy"));
        _programs.Elsewhere.Add(Path.Combine(_root, @"Comfy\ComfyUI"));
        await _sut.LookAsync();
        (Row(part).State, Row(part).WhyNoStart).Should().Be((ProgramState.Off, "A program in its folder is being updated."));
        await _sut.StartAsync(part);
        await _sut.UpdateAsync(part);
        (_programs.Starts.Count, _updater.Updates.Count).Should().Be((1, 1));
        _programs.Elsewhere.Clear();
        until.SetResult("Done.");
        await update;
        Row(part).CanStart.Should().BeTrue();
    }

    [Fact]
    public async Task ItIsUpdatedWhileAnotherOneRuns_WhichIsStillSeen()
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        var other = await Add("Comfy", InstallationKind.ComfyUi);
        var until = new TaskCompletionSource<string>();
        _updater.Run = (_, _) => until.Task;
        var update = _sut.UpdateAsync(id);
        await _sut.StartAsync(other).WaitAsync(PatientWaits.Guard);
        Row(other).State.Should().Be(ProgramState.Starting);
        until.SetResult("Done.");
        await update;
    }

    // ---------- a Studio that was closed in the middle ----------

    [Fact]
    public async Task WhatAnEarlierStudioBegan_IsSeen_UntilItHasEnded()
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        _programs.Running.Add(InstallationUpdater.JobOf(id));
        _updater.News["Trainer"] = new UpdateFinding("Its Python packages are not all in yet.");
        using var next = New();
        await next.LookAsync();
        InstallationRow Now() => next.Current.Rows.Single();
        (Now().State, Now().Updating, Now().CanStart).Should().Be((ProgramState.Updating, new UpdateProgress(null, null), false));
        await next.UpdateAsync(id);
        _updater.Updates.Should().BeEmpty();

        _programs.Running.Clear();
        _clock.Advance(TimeSpan.FromSeconds(5));
        await next.Settled;
        Now().State.Should().Be(ProgramState.Off);
        await Wait.Until(() => Now().Update is not null, "what is still to be done");
    }

    [Fact]
    public async Task WhatAnEarlierStudioBegan_CanBeStopped()
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        _programs.Running.Add(InstallationUpdater.JobOf(id));
        await _sut.LookAsync();
        await _sut.StopAsync(id);
        (_programs.Running.Count, Row(id).State).Should().Be((0, ProgramState.Off));
    }

    [Fact]
    public async Task AnOldFileSomebodyHasOpen_IsNoReasonNotToUpdate()
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        _updater.News["Trainer"] = Behind;
        await _sut.LookForUpdatesAsync();
        var file = Path.Combine(_root, "out", $"{id}.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "old");
        await using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            await _sut.UpdateAsync(id);
        }

        _updater.Updates.Should().ContainSingle();
        Row(id).HasFailed.Should().BeFalse();
    }

    // ---------- what review round 1 found ----------

    // The answer is no news about the program: why its last update failed is still true after it.
    [Fact]
    public async Task WhatACheckHasSaid_GoesAgain_AndWhatWasThereBeforeIsBack()
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        _updater.Run = (_, _) => throw new UpdateProblemException("Its packages could not be installed.");
        await _sut.UpdateAsync(id);
        await _sut.CheckForUpdatesAsync(id);
        Row(id).Said.Should().Be("It is up to date.");

        // Nobody asks for a look: the page is only left open.
        _clock.Advance(TimeSpan.FromMinutes(2));
        await Wait.Until(() => Row(id) is { HasFailed: true, Said: "Its packages could not be installed." }, "what was there before");
    }

    // Two gits in one folder are in each other's way.
    [Fact]
    public async Task TwoEntriesOfOnePlace_AreLookedAtOneAfterTheOther_AndNotWhileItIsUpdated()
    {
        var whole = await Add("Comfy", InstallationKind.ComfyUi);
        var part = await Add(@"Comfy\ComfyUI", InstallationKind.ComfyUi);
        var until = new TaskCompletionSource();
        _updater.LookUntil = until.Task;
        var looks = _sut.LookForUpdatesAsync();
        await Wait.Until(() => _updater.Looks.Count == 1, "the first look");
        await Task.Yield();
        _updater.Looks.Should().ContainSingle();
        until.SetResult();
        await looks.WaitAsync(PatientWaits.Guard);
        _updater.Looks.Should().HaveCount(2);

        var (begun, end) = (new TaskCompletionSource(), new TaskCompletionSource<string>());
        _updater.Run = (_, _) =>
        {
            begun.SetResult();
            return end.Task;
        };
        var update = _sut.UpdateAsync(whole);
        await begun.Task.WaitAsync(PatientWaits.Guard);
        await _sut.CheckForUpdatesAsync(part);
        (_updater.Looks.Count, Row(part).Said).Should().Be((2, "It is being updated right now."));
        end.SetResult("Done.");
        await update.WaitAsync(PatientWaits.Guard);
        _updater.Looks.Skip(2).Should().BeEquivalentTo([("Comfy", true), (@"Comfy\ComfyUI", true)], "the other one has new code, too");
    }

    private void MakeUnfinished(string name)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(folder, ".git"));
        Directory.CreateDirectory(Path.Combine(folder, "venv", "Scripts"));
        File.WriteAllText(Path.Combine(folder, "venv", "Scripts", "python.exe"), "");
        File.WriteAllText(Path.Combine(folder, "venv", PythonPackages.PendingMark), "");
    }

    // Without a network nothing else would say why it does not start.
    [Fact]
    public async Task OneThatIsHalfUpdated_SaysSo_WithoutAskingAnybody()
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        MakeUnfinished("Trainer");
        using var next = New();
        await next.LookAsync();
        await next.FoldersSettled;
        var row = next.Current.Rows.Single();
        (row.Said, row.Update, row.CanStart).Should().Be(("Its last update did not come to its end, so it may not start. Update it first.", UpdateState.Unfinished, true));
        row.Installation.Id.Should().Be(id);
        _updater.Looks.Should().BeEmpty();
    }

    // Git is at work in it: ended now, half of the files would be new.
    [Fact]
    public async Task WhatAnEarlierStudioBegan_IsNotStopped_WhileItsCodeIsPutInPlace()
    {
        var id = await Add("Trainer", InstallationKind.AiToolkit);
        var git = Directory.CreateDirectory(Path.Combine(_root, "Trainer", ".git")).FullName;
        File.WriteAllText(Path.Combine(git, GitFolder.MoveMark), "{}");
        _programs.Running.Add(InstallationUpdater.JobOf(id));
        await _sut.LookAsync();
        await _sut.StopAsync(id);
        _programs.Running.Should().ContainSingle();
        Row(id).State.Should().Be(ProgramState.Updating);
    }
}
