using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Studio.Core.Files;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Programs;
using DiffusionNexus.Studio.Engine.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Programs;

/// <summary>One installation from its first step to its end, and taking away what it left (#190).</summary>
public sealed class ProgramInstallerTests : IDisposable
{
    private readonly TempFolder _folder = new(), _history = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));
    private readonly TestLog _log = new();
    private readonly FakeProgramSdk _sdk = new();
    private readonly InstallTurn _turn = new();
    private readonly IInstallHistory _runs;
    private readonly ProgramInstaller _sut;
    private int _pathsTaken;

    private readonly List<ProgramStep> _steps = [];
    private readonly List<string> _lines = [], _waits = [];
    private FileIdentity? _made;
    private bool _isAppEnding;

    public ProgramInstallerTests()
    {
        _runs = new FileInstallHistory(new InstallHistoryOptions { Folder = _history.At("runs") });
        _sut = new ProgramInstaller(
            _sdk, _turn, new EngineHistory(_runs, new InstallRunApp("DiffusionNexus Studio", "9.8.7"), _log.Secrets, _clock), _clock, () => _pathsTaken++, _log.For<ProgramInstaller>());
    }

    public void Dispose()
    {
        _folder.Dispose();
        _history.Dispose();
    }

    private string Home => _folder.At("Programs", "Toolkit");

    private ProgramReports Reports => new() { WaitsFor = _waits.Add, Made = id => _made = id, Step = _steps.Add, Line = _lines.Add, IsAppEnding = () => _isAppEnding };

    private Task<ProgramEnd> Run(Guid? id = null, CancellationToken ct = default, bool isForProcessor = false) =>
        _sut.RunAsync(new ProgramOrder(id ?? FakeProgramSdk.Toolkit, "My Trainer", Home, isForProcessor), Reports, ct);

    private async Task<InstallRunEntry> OnlyRun() => (await _runs.ListAsync()).Should().ContainSingle().Which;

    [Fact]
    public async Task It_goes_through_its_steps_and_is_done()
    {
        var end = await Run();

        (end.Outcome, end.Reason).Should().Be((ProgramOutcome.Done, null));
        end.Missing.Should().BeEmpty();
        _sdk.Installs.Should().Equal((FakeProgramSdk.Toolkit, Home, false));
        _steps.Should().Equal(
            new ProgramStep("Looking for Git", 1, 5), new ProgramStep("Looking for Node.js", 2, 5), new ProgramStep("Fetching AI-Toolkit", 3, 5), new ProgramStep("Installing PyTorch", 4, 5),
            new ProgramStep("Writing its start scripts", 5, 5));
        _made.Should().Be(FileIdentity.OfFolder(Home));
        _lines.Should().Contain("at InstallTorch").And.Contain(l => l.Contains("Step 4 of 5: Installing PyTorch"));
        _pathsTaken.Should().BeGreaterThan(0, "Node.js may have been installed just now");
    }

    [Fact]
    public async Task The_folder_is_noted_before_anything_is_in_it()
    {
        var wasNoted = false;
        _sdk.At = (step, _, _) =>
        {
            if (step == InstallationStep.GitSetup) wasNoted = _made is not null;
            return Task.CompletedTask;
        };

        await Run();

        wasNoted.Should().BeTrue();
    }

    [Fact]
    public async Task A_folder_that_cannot_be_noted_is_not_used()
    {
        var end = await _sut.RunAsync(new ProgramOrder(FakeProgramSdk.Toolkit, "x", Home, false), Reports with { Made = _ => throw new IOException("the disk is full") }, default);

        end.Outcome.Should().Be(ProgramOutcome.Failed);
        _sdk.Installs.Should().BeEmpty();
        Directory.Exists(Home).Should().BeFalse("nobody would know whose it is");
    }

    [Fact]
    public async Task A_folder_that_holds_something_by_now_stays_as_it_is()
    {
        var mine = _folder.File(@"Programs\Toolkit\holiday.png");

        var end = await Run();

        (end.Outcome, end.Reason).Should().Be((ProgramOutcome.Failed, ProgramInstaller.TakenText));
        (_sdk.Installs.Count, _made, File.Exists(mine)).Should().Be((0, null, true));
    }

    [Fact]
    public async Task A_step_that_fails_is_the_reason()
    {
        _sdk.Fails = InstallationStep.InstallTorch;

        var end = await Run();

        (end.Outcome, end.Reason).Should().Be((ProgramOutcome.Failed, "Installing PyTorch did not work. The console shows why."));
        _lines.Should().Contain(l => l.Contains("no connection"));
        var run = await OnlyRun();
        (run.Status, run.Record.WorkloadName, run.Record.TargetFolder, run.Record.Message).Should().Be((InstallRunStatus.Failed, "AI-Toolkit", Home, "Installing PyTorch did not work. The log shows why."));
        run.Record.Report.Count(r => r.Outcome == InstallReportOutcome.Failed).Should().Be(1);
    }

    [Fact]
    public async Task Without_a_program_in_the_folder_nothing_was_installed()
    {
        _sdk.WritesNothing = true;

        var end = await Run();

        (end.Outcome, end.Reason).Should().Be((ProgramOutcome.Failed, "The installation came to its end, but AI-Toolkit is not complete. The console shows what was said."));
        (await OnlyRun()).Status.Should().Be(InstallRunStatus.Failed);
    }

    [Fact]
    public async Task What_did_not_work_beside_it_is_named()
    {
        Failed("Installing Triton", InstallReportCategory.Step);
        Failed("Installing custom node ComfyUI-Manager", InstallReportCategory.CustomNode);
        Failed("Checking the Visual C++ runtime", InstallReportCategory.Step);

        var end = await Run(FakeProgramSdk.Comfy);

        end.Outcome.Should().Be(ProgramOutcome.Done);
        end.Missing.Should().Equal("Triton", "ComfyUI-Manager", "Microsoft's Visual C++ runtime");

        void Failed(string what, InstallReportCategory category) => _sdk.Rows.Add(new() { PlannedOperation = what, Category = category, Outcome = InstallReportOutcome.Failed, IsWarning = true });
    }

    [Fact]
    public async Task For_the_processor_alone_is_passed_on()
    {
        await Run(FakeProgramSdk.Comfy, isForProcessor: true);
        _sdk.Installs.Should().ContainSingle().Which.IsForProcessor.Should().BeTrue();
    }

    [Fact]
    public async Task A_stop_is_a_stop()
    {
        using var stop = new CancellationTokenSource();
        _sdk.At = (step, _, _) => step == InstallationStep.InstallTorch ? stop.CancelAsync() : Task.CompletedTask;

        var end = await Run(ct: stop.Token);

        (end.Outcome, end.Reason).Should().Be((ProgramOutcome.Stopped, null));
        (await OnlyRun()).Status.Should().Be(InstallRunStatus.Cancelled);
    }

    // An end in the history would say that the user stopped it.
    [Fact]
    public async Task The_end_of_Studio_is_no_end_of_it()
    {
        using var stop = new CancellationTokenSource();
        _sdk.At = (step, _, _) =>
        {
            _isAppEnding = true;
            return step == InstallationStep.InstallTorch ? stop.CancelAsync() : Task.CompletedTask;
        };

        (await Run(ct: stop.Token)).Outcome.Should().Be(ProgramOutcome.Cut);
        (await OnlyRun()).Status.Should().Be(InstallRunStatus.Running);
    }

    [Fact]
    public async Task It_waits_for_its_turn_and_a_stop_ends_the_waiting()
    {
        var other = await _turn.TakeAsync("the engine", null, default);
        using var stop = new CancellationTokenSource();
        var stopped = Run(ct: stop.Token);
        _waits.Should().Equal("the engine");
        await stop.CancelAsync();
        (await stopped).Outcome.Should().Be(ProgramOutcome.Stopped);
        (_sdk.Installs.Count, _made, Directory.Exists(Home)).Should().Be((0, null, false));

        var run = Run();
        other.Dispose();
        (await run.WaitAsync(Wait.Guard)).Outcome.Should().Be(ProgramOutcome.Done);
        (await _turn.TakeAsync("next", _ => throw new InvalidOperationException("it has given its turn back"), default)).Dispose();
    }

    [Fact]
    public async Task A_program_the_catalog_does_not_know_any_more_is_said()
    {
        var end = await Run(Guid.NewGuid());
        (end.Outcome, end.Reason).Should().Be((ProgramOutcome.Failed, ProgramInstaller.UnknownText));
    }

    [Fact]
    public async Task An_error_nobody_thought_of_is_a_failure_too()
    {
        _sdk.At = (_, _, _) => throw new InvalidOperationException("what is this");

        (await Run()).Outcome.Should().Be(ProgramOutcome.Failed);
        _log.Line("Installing a program: failed*").Detail.Should().Contain("My Trainer");
    }

    [Fact]
    public async Task The_log_has_its_names_in_the_detail_alone()
    {
        await Run();

        _log.Line("Installing a program: done*").Detail.Should().Contain("My Trainer").And.Contain(Home);
        _log.NoMessageHolds("My Trainer", "Künstlich");
    }

    // ---------- what it left ----------

    private async Task<FileIdentity> Broken()
    {
        _sdk.Fails = InstallationStep.InstallTorch;
        await Run();
        return _made!.Value;
    }

    [Fact]
    public async Task What_it_left_is_measured_and_what_is_newer_is_told()
    {
        var mine = await Broken();
        var at = DateTimeOffset.UtcNow.AddMinutes(1);
        (await _sut.LookAsync(Home, mine, at)).Should().BeEquivalentTo(new { Folder = Home, NewerFiles = 0 });

        // Copied from elsewhere, a file keeps its old date; Windows notes when it came here.
        File.SetLastWriteTimeUtc(_folder.File(@"Programs\Toolkit\AI-Toolkit\output\mine.safetensors", 2000), DateTime.UtcNow.AddHours(1));
        var old = _folder.File(@"Programs\Toolkit\old.txt");
        File.SetLastWriteTimeUtc(old, new DateTime(2020, 1, 1));
        File.SetCreationTimeUtc(old, DateTime.UtcNow.AddHours(1));
        var look = (await _sut.LookAsync(Home, mine, at))!;
        (look.NewerFiles, look.Bytes > 2000).Should().Be((2, true), "each in a folder that is told by its file already");
        look.NewerNames.Should().BeEquivalentTo(@"AI-Toolkit\output\mine.safetensors", "old.txt");
    }

    [Fact]
    public async Task It_is_taken_away()
    {
        var mine = await Broken();

        (await _sut.RemoveAsync(Home, mine)).Should().BeNull();

        Directory.Exists(Home).Should().BeFalse();
        Directory.EnumerateFileSystemEntries(_folder.At("Programs")).Should().BeEmpty();
        _sdk.Forgotten.Should().Contain(Path.Combine(Home, "AI-Toolkit"));
        (await _sut.LookAsync(Home, mine, default)).Should().BeNull();
    }

    [Fact]
    public async Task Another_folder_of_the_name_is_not_its_own()
    {
        var mine = await Broken();
        Directory.Move(Home, _folder.At("moved by the user"));
        var file = _folder.File(@"Programs\Toolkit\holiday.png");

        (await _sut.LookAsync(Home, mine, default)).Should().BeNull();
        (await _sut.RemoveAsync(Home, mine)).Should().BeNull("there is nothing of it any more");

        (File.Exists(file), Directory.Exists(_folder.At("moved by the user"))).Should().Be((true, true));
    }

    [Fact]
    public async Task What_a_program_uses_is_not_deleted_at_all()
    {
        var mine = await Broken();
        using (File.Open(Path.Combine(Home, "AI-Toolkit", "run.py"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            (await _sut.RemoveAsync(Home, mine)).Should().Be(ProgramInstaller.HeldText);
            File.Exists(Path.Combine(Home, "AI-Toolkit", "ui", "package.json")).Should().BeTrue();
        }

        (await _sut.RemoveAsync(Home, mine)).Should().BeNull();
    }

    // Studio was ended in the middle of it: the folder has its other name already.
    [Fact]
    public async Task A_removal_that_was_cut_off_goes_on()
    {
        var mine = await Broken();
        Directory.Move(Home, Home + ".deleting-1");
        var other = _folder.File(@"Programs\Toolkit.deleting-0\somebody.txt");

        // What is half deleted has new dates, and the user has agreed to it already.
        (await _sut.LookAsync(Home, mine, default)).Should().BeEquivalentTo(new { Folder = Home + ".deleting-1", NewerFiles = 0 });
        (await _sut.RemoveAsync(Home, mine)).Should().BeNull();

        Directory.Exists(Home + ".deleting-1").Should().BeFalse();
        File.Exists(other).Should().BeTrue();
    }

    [Fact]
    public async Task A_link_in_it_leads_to_somebody_elses_files()
    {
        var mine = await Broken();
        var model = _folder.File(@"models\big.safetensors");
        await Links.MakeAsync(Path.Combine(Home, "AI-Toolkit", "models"), _folder.At("models"));

        (await _sut.RemoveAsync(Home, mine)).Should().BeNull();

        (Directory.Exists(Home), File.Exists(model)).Should().Be((false, true));
    }

    // Its drive is away: "nothing of it is there any more" would make Studio forget gigabytes.
    [Fact]
    public async Task What_lies_on_a_drive_that_is_away_is_not_gone()
    {
        var mine = await Broken();
        var folder = $@"{"QRSTUVWXYZ".First(l => !Directory.Exists($@"{l}:\"))}:\AI\Toolkit";

        var look = (await _sut.LookAsync(folder, mine, default))!;
        look.Unknown.Should().Be($"Its drive is not there right now: {folder[..3]}");
        (await _sut.RemoveAsync(folder, mine)).Should().Be(look.Unknown);
    }

    // Explorer moves a file on the same drive without a new date: it looks as old as it is.
    [Fact]
    public async Task A_model_that_was_moved_into_it_is_told_though_it_is_old()
    {
        var mine = await Broken();
        _folder.Folder(@"Programs\Toolkit\AI-Toolkit\checkpoints");
        var model = Old(_folder.File(@"downloads\mine.bin", 2000));
        var end = DateTimeOffset.UtcNow.AddMinutes(1);
        foreach (var place in Directory.EnumerateDirectories(Home, "*", SearchOption.AllDirectories).Prepend(Home)) Directory.SetLastWriteTimeUtc(place, DateTime.UtcNow);
        (await _sut.LookAsync(Home, mine, end))!.NewerFiles.Should().Be(0);

        var into = Path.Combine(Home, "AI-Toolkit", "checkpoints");
        File.Move(model, Path.Combine(into, "mine.bin"));
        Directory.SetLastWriteTimeUtc(into, end.UtcDateTime.AddMinutes(1));

        (await _sut.LookAsync(Home, mine, end))!.NewerNames.Should().Equal(@"AI-Toolkit\checkpoints\…");
    }

    // Also while it was still being installed: then no date tells anything.
    [Theory]
    [InlineData(@"models\loras\mine.safetensors", 1)]
    [InlineData(@"output\picture.png", 1)]
    [InlineData(@"models\put_loras_here.txt", 0)]
    [InlineData(@"venv\Lib\site-packages\x\models\weights.bin", 0)]
    [InlineData(@"docs\picture.png", 0)]
    [InlineData(@"output\song.mp3", 1)]
    [InlineData(@"user\default\workflows\mine.json", 1)]
    [InlineData(@"models\VAE-approx\model.pt", 0)]
    [InlineData(@"input\example.png", 0)]
    [InlineData(@"node_modules\x\models\picture.png", 0)]
    public async Task A_model_or_a_picture_where_users_put_theirs_is_told(string file, int count)
    {
        var mine = await Broken();
        Old(_folder.File($@"Programs\Toolkit\AI-Toolkit\{file}", 10));
        (await _sut.LookAsync(Home, mine, DateTimeOffset.UtcNow.AddMinutes(1)))!.NewerFiles.Should().Be(count);
    }

    private static string Old(string file)
    {
        File.SetCreationTimeUtc(file, new DateTime(2024, 1, 1));
        File.SetLastWriteTimeUtc(file, new DateTime(2024, 1, 1));
        return file;
    }

    [Fact]
    public async Task A_link_in_its_place_is_not_used()
    {
        _folder.Folder("real");
        _folder.Folder("Programs");
        await Links.MakeAsync(Home, _folder.At("real"));
        (await Run()).Reason.Should().Be(ProgramInstaller.LinkText);
        _sdk.Installs.Should().BeEmpty();
    }

    [Fact]
    public async Task A_stop_in_the_last_moment_does_not_throw_a_finished_one_away()
    {
        using var stop = new CancellationTokenSource();
        _sdk.At = (step, _, _) => step == InstallationStep.PostInstall ? stop.CancelAsync() : Task.CompletedTask;
        (await Run(ct: stop.Token)).Outcome.Should().Be(ProgramOutcome.Done);
    }

    [Fact]
    public async Task Another_program_in_its_folder_is_not_it()
    {
        _sdk.At = (step, folder, _) =>
        {
            // The program is there, and nothing that starts it.
            if (step == InstallationStep.PostInstall) foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) File.Delete(file);
            return Task.CompletedTask;
        };
        (await Run()).Outcome.Should().Be(ProgramOutcome.Failed);
    }

    // The user has moved it elsewhere and left a link: only the link would go, and the gigabytes would stay.
    [Fact]
    public async Task A_link_to_where_it_is_now_is_not_it()
    {
        var mine = await Broken();
        var moved = _folder.At("moved");
        Directory.Move(Home, moved);
        await Links.MakeAsync(Home, moved);

        var look = (await _sut.LookAsync(Home, mine, default))!;
        look.Unknown.Should().Be($"A link is at its place now, which leads to {moved}. Studio deletes nothing there.");
        (await _sut.RemoveAsync(Home, mine)).Should().Be(look.Unknown);
        (Directory.Exists(Home), File.Exists(Path.Combine(moved, "AI-Toolkit", "run.py"))).Should().Be((true, true));
    }

    // Windows gives the letter of a drive that was taken out to the next one.
    [Fact]
    public async Task Another_drive_at_its_place_does_not_mean_that_it_is_gone()
    {
        var mine = await Broken();
        var elsewhere = mine with { Volume = mine.Volume + 1 };

        var look = (await _sut.LookAsync(Home, elsewhere, default))!;
        look.Unknown.Should().Be($"Another drive is at its place right now: {Path.GetPathRoot(Home)}");
        (await _sut.RemoveAsync(Home, elsewhere)).Should().Be(look.Unknown);
        (await _sut.LookAsync(_folder.At("nobody", "made", "this"), elsewhere, default))!.Unknown.Should().Be(look.Unknown);
        Directory.Exists(Home).Should().BeTrue();
    }

    [Fact]
    public async Task What_Windows_keeps_is_said_and_not_gone()
    {
        var mine = await Broken();
        Directory.Move(Home, Home + ".deleting-1");
        using (File.Open(Path.Combine(Home + ".deleting-1", "AI-Toolkit", "run.py"), FileMode.Open, FileAccess.Read, FileShare.Read))
            (await _sut.RemoveAsync(Home, mine)).Should().Be($"Windows kept a part of it. Try it again in a moment, or delete the folder yourself: {Home}.deleting-1");

        (await _sut.LookAsync(Home, mine, default))!.NewerFiles.Should().Be(0);
        (await _sut.RemoveAsync(Home, mine)).Should().BeNull();
    }

    [Fact]
    public async Task Something_that_was_put_right_into_its_folder_is_told()
    {
        var mine = await Broken();
        foreach (var place in Directory.EnumerateDirectories(Home, "*", SearchOption.AllDirectories)) Directory.SetLastWriteTimeUtc(place, new DateTime(2024, 1, 1));
        foreach (var file in Directory.EnumerateFiles(Home, "*", SearchOption.AllDirectories)) Old(file);
        var end = DateTimeOffset.UtcNow.AddMinutes(1);
        Directory.SetLastWriteTimeUtc(Home, end.UtcDateTime.AddMinutes(1));
        (await _sut.LookAsync(Home, mine, end))!.NewerFiles.Should().Be(1);
    }

    // A drive without lasting identities (exFAT) may give it another one with its longer name.
    [Fact]
    public async Task What_a_removal_has_renamed_is_not_forgotten_when_Windows_knows_it_by_another_number()
    {
        var mine = await Broken();
        Directory.Move(Home, Home + ".deleting-1");
        var elsewhere = mine with { Index = mine.Index + 1 };

        var look = (await _sut.LookAsync(Home, elsewhere, default))!;
        look.Unknown.Should().Be($"A folder is beside its place that may be the rest of it. Studio is not sure and deletes nothing there. Delete it yourself: {Home}.deleting-1");
        (await _sut.RemoveAsync(Home, elsewhere)).Should().Be(look.Unknown);
        Directory.Exists(Home + ".deleting-1").Should().BeTrue();
    }
}
