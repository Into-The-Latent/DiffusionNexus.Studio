using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine.Programs;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Installs;

/// <summary>Programs that are being installed are rows of the list (#190). The installing itself is made up.</summary>
public sealed class InstallingTests : IDisposable
{
    private static readonly Guid Comfy = Guid.NewGuid();

    private readonly string _root = Directory.CreateTempSubdirectory("dnx-installing-").FullName;
    private readonly FakeStudioSettingsStore _store = new();
    private readonly FakeStartedPrograms _programs = new();
    private readonly FakeUpdater _updater = new();
    private readonly FakeInstaller _installer = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));
    private readonly TestLog _log = new();
    private readonly List<Installations> _all = [];
    private readonly Installations _sut;

    public InstallingTests() => _sut = New();

    public void Dispose()
    {
        foreach (var one in _all)
        {
            one.EndInstallingAsync().GetAwaiter().GetResult();
            one.Dispose();
        }

        Directory.Delete(_root, recursive: true);
    }

    private PendingInstalls Notes => new(Path.Combine(_root, "installing"));

    private Installations New()
    {
        var one = new Installations(_store, _programs, new FakeLocalPages(), new FakeAiToolkit(new ToolkitFolders(@"X:\sets", @"X:\out")), _updater, _installer, Notes, new GalleryFolderChanges(), _clock, _log.Secrets,
            Path.Combine(_root, "out"), _ => true, _log.For<Installations>());
        _all.Add(one);
        return one;
    }

    private string At(string name) => Path.Combine(_root, name);

    private Task<string> Install(string name = "My Comfy", string? folder = null, InstallationKind kind = InstallationKind.ComfyUi, bool isForTraining = false) =>
        _sut.InstallAsync(new InstallDraft(Comfy, kind, name, folder ?? At(name), IsForTraining: isForTraining));

    private InstallationRow Row(string id) => _sut.Current.Rows.Single(r => r.Installation.Id == id);

    // Of a list: the run's end comes from another thread.
    private static Task Until(Installations sut, Func<InstallationsState, bool> isSo) => Wait.Until(() => isSo(sut.Current), "the row to get there");

    private Task Until(string id, ProgramState state) => Until(_sut, s => s.Rows.Any(r => r.Installation.Id == id && r.State == state && (state != ProgramState.Installing || r.Installing!.Step is not null)));

    private async Task Later(int seconds)
    {
        _clock.Advance(TimeSpan.FromSeconds(seconds));
        await _sut.Settled;
    }

    // ---------- while it is installed ----------

    [Fact]
    public async Task It_is_in_the_list_at_once_and_says_how_it_goes()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        var order = _installer.Last.Order;
        (order.ProgramId, order.Name, order.Folder).Should().Be((Comfy, "My Comfy", At("My Comfy")));

        _installer.Last.Reports.Step(new ProgramStep("Installing PyTorch", 4, 8));
        await Later(75);
        var row = Row(id);
        row.Installing.Should().Be(new InstallProgress(75, "Installing PyTorch", 4, 8, null));
        (row.IsInstalled, row.CanStart, row.CanUpdate, row.HasOutput).Should().Be((false, false, false, true));
        _store.Settings.Installations.Should().BeEmpty("it is not there yet");
    }

    [Fact]
    public async Task What_it_prints_is_in_its_own_file_without_keys_and_never_in_the_log()
    {
        _log.Secrets.Register("sk-very-secret-value");
        var id = await Install();
        await Until(id, ProgramState.Installing);
        _installer.Last.Reports.Line("Receiving objects: 100%");
        _installer.Last.Reports.Line("with sk-very-secret-value");

        (await _sut.ReadOutputAsync(id))!.End.Text.Should().Contain("Receiving objects: 100%");
        AtomicFile.ReadAllText(Path.Combine(_root, "out", $"{id}.txt")).Should().NotContain("secret-value");
        _installer.Last.Finish();
        await Until(id, ProgramState.Off);
        _log.NoMessageHolds("Receiving", "My Comfy", _root);
    }

    [Fact]
    public async Task One_that_is_finished_is_in_the_settings_under_the_same_id_and_can_be_started()
    {
        var old = await _sut.AddAsync(new Installation("", "Old one", Directory.CreateDirectory(At("old")).FullName, InstallationKind.ComfyUi, "run.bat"));
        var id = await Install();
        await Until(id, ProgramState.Installing);
        _installer.Last.Finish();
        await Until(id, ProgramState.Off);

        _sut.Current.Rows.Select(r => r.Installation.Id).Should().Equal([id, old], "it stays where it stood");
        var row = Row(id);
        (row.IsInstalled, row.CanStart, row.IsNew, row.Said).Should().Be((true, true, true, null));
        _store.Settings.Installations[0].Should().Be(new InstallationSetting(id, "My Comfy", At("My Comfy"), "ComfyUi", @"program\run.bat", false));
        Notes.Read().Should().BeEmpty();

        await _sut.StartAsync(id);
        _programs.Starts.Should().ContainSingle(s => s.Id == id);
        Row(id).IsNew.Should().BeFalse();
    }

    [Fact]
    public async Task What_could_not_be_installed_beside_it_is_named()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        _installer.Last.Finish("Triton");
        await Until(id, ProgramState.Off);
        Row(id).Said.Should().Be("Triton could not be installed. It can be started without it.");
    }

    [Fact]
    public async Task One_that_waits_says_for_whom()
    {
        _installer.WaitsFor = "Studio's engine";
        var id = await Install();
        await Until(id, ProgramState.Waiting);
        Row(id).Installing!.WaitsFor.Should().Be("Studio's engine");

        _installer.Last.Begin();
        (Row(id).State, Row(id).Installing).Should().Be((ProgramState.Installing, new InstallProgress(0, "Getting the program", 1, 8, null)));
    }

    // ---------- when it does not work ----------

    [Fact]
    public async Task One_that_failed_says_why_and_is_tried_again_from_the_start()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        File.WriteAllText(Path.Combine(At("My Comfy"), "half"), "");
        _installer.Last.Fail("Installing PyTorch did not work. The console shows why.");
        await Until(id, ProgramState.NotInstalled);
        (Row(id).Said, Row(id).HasFailed).Should().Be(("Installing PyTorch did not work. The console shows why.", true));

        (await _sut.TryAgainAsync(id)).Should().BeNull();
        await Until(id, ProgramState.Installing);
        _installer.Removed.Should().Equal(At("My Comfy"));
        File.Exists(Path.Combine(At("My Comfy"), "half")).Should().BeFalse();
        _installer.Runs.Should().HaveCount(2);
        _installer.Last.Order.Should().Be(_installer.Runs[0].Order);

        _installer.Last.Finish();
        await Until(id, ProgramState.Off);
    }

    [Fact]
    public async Task A_stopped_one_says_so_and_Studio_waits_for_its_end()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        (Row(id).State, Row(id).Said, Row(id).HasFailed).Should().Be((ProgramState.NotInstalled, "The installation was stopped.", false));
        Notes.Read().Single().End.Should().Be(PendingEnd.Stopped);
    }

    // The user may have got it to work by hand.
    [Fact]
    public async Task Files_that_came_since_are_deleted_only_after_a_question()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        _installer.Newer = [@"models\mine.safetensors"];

        (await _sut.TryAgainAsync(id))!.NewerNames.Should().Equal(@"models\mine.safetensors");
        (_installer.Removed.Count, _installer.Runs.Count, Row(id).State).Should().Be((0, 1, ProgramState.NotInstalled));
        _installer.LookedFor.Should().BeAfter(_clock.GetUtcNow(), "what the programs wrote while they ended is not the user's");

        (await _sut.TryAgainAsync(id, isAgreed: true)).Should().BeNull();
        await Until(id, ProgramState.Installing);
        _installer.Removed.Should().HaveCount(1);
    }

    [Fact]
    public async Task What_it_left_can_be_taken_away_and_then_it_is_gone()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        (await _sut.LookAtLeftoverAsync(id))!.Bytes.Should().Be(1_500_000_000);

        var until = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _installer.RemoveUntil = until.Task;
        var removal = _sut.RemoveLeftoverAsync(id);
        Row(id).State.Should().Be(ProgramState.Removing);
        await _sut.TryAgainAsync(id);
        _installer.Runs.Should().HaveCount(1, "it is being taken away");
        until.SetResult();
        await removal;

        _sut.Current.Rows.Should().BeEmpty();
        Notes.Read().Should().BeEmpty();
        Directory.Exists(At("My Comfy")).Should().BeFalse();
        _sut.OutputFileOf(id).Should().BeNull();
    }

    [Fact]
    public async Task What_cannot_be_taken_away_stays_in_the_list_and_says_why()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        _installer.RemoveProblem = "Another program uses a file in its folder.";

        await _sut.RemoveLeftoverAsync(id);
        (Row(id).State, Row(id).Said).Should().Be((ProgramState.NotInstalled, "Another program uses a file in its folder."));
        Notes.Read().Single().IsToGo.Should().BeFalse("the user may have thought better of it");

        await _sut.TryAgainAsync(id);
        (_installer.Runs.Count, Row(id).Said).Should().Be((1, "Another program uses a file in its folder."));
    }

    // ---------- Studio is closed ----------

    [Fact]
    public async Task One_that_ended_with_Studio_is_there_again_and_does_not_go_on_by_itself()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        _installer.Last.Reports.Step(new ProgramStep("Installing PyTorch", 4, 8));
        await _sut.EndInstallingAsync();
        (await FluentActions.Awaiting(() => Install("Two")).Should().ThrowAsync<InstallationException>()).WithMessage("Studio is closing.");

        var next = New();
        await next.LookAsync();
        var row = next.Current.Rows.Single();
        (row.Installation.Id, row.State, row.Said).Should().Be((id, ProgramState.NotInstalled, "Studio was closed while it was installed, at “Installing PyTorch”."));
        _installer.Runs.Should().HaveCount(1);

        await next.TryAgainAsync(id);
        await Until(next, s => s.Rows[0].Installing?.Step is not null);
    }

    [Fact]
    public async Task A_removal_that_was_cut_off_goes_on()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        Notes.Write(Notes.Read().Single() with { IsToGo = true });

        var next = New();
        await next.LookAsync();
        await Until(next, s => s.Rows.Count == 0);
        _installer.Removed.Should().Equal(At("My Comfy"));
    }

    [Fact]
    public async Task Another_Studio_only_looks_on()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        var other = New();
        await other.LookAsync();
        (other.Current.Rows[0].State, other.Current.Rows[0].Said).Should().Be((ProgramState.Installing, "Another Studio on this PC is at work on it."));

        await other.TryAgainAsync(id);
        await other.RemoveLeftoverAsync(id);
        await other.StopAsync(id);
        (_installer.Runs.Count, _installer.Removed.Count, Row(id).State).Should().Be((1, 0, ProgramState.Installing));

        _installer.Last.Finish();
        await Until(id, ProgramState.Off);
        _clock.Advance(TimeSpan.FromSeconds(6));
        await other.Settled;
        other.Current.Rows.Single().State.Should().Be(ProgramState.Off);
    }

    // ---------- the list ----------

    // A finished one is the user's: nothing may begin anew or delete it, whatever the settings do.
    [Fact]
    public async Task One_that_is_finished_is_never_lost_when_the_settings_cannot_be_saved()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        _store.SaveError = new IOException("the file is in use");
        _installer.Last.Finish("Triton");
        await Until(id, ProgramState.NotInstalled);
        Row(id).Said.Should().Be("It is installed, but the list could not be saved: the file is in use");

        await _sut.RemoveLeftoverAsync(id);
        await _sut.TryAgainAsync(id);
        (await _sut.LookAtLeftoverAsync(id)).Should().BeNull();
        (_installer.Removed.Count, _installer.Runs.Count).Should().Be((0, 1));
        _log.Log.Lines.Count(l => l.Message == "A program is installed and could not be put into the list.").Should().Be(1, "it is tried at every look");

        _store.SaveError = null;
        await _sut.TryAgainAsync(id);
        Row(id).State.Should().Be(ProgramState.Off);
        _store.Settings.Installations.Should().ContainSingle(i => i.Id == id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_one_that_trains_stays_it_unless_the_user_said_otherwise(bool isForTraining)
    {
        var old = await _sut.AddAsync(new Installation("", "Trainer", Directory.CreateDirectory(At("old")).FullName, InstallationKind.AiToolkit, null));
        var id = await Install("New trainer", kind: InstallationKind.AiToolkit, isForTraining: isForTraining);
        await Until(id, ProgramState.Installing);
        _sut.ForTraining!.Installation.Id.Should().Be(old);

        _installer.Last.Finish();
        await Until(id, ProgramState.Off);
        _sut.ForTraining!.Installation.Id.Should().Be(isForTraining ? id : old);
        _store.Settings.Installations.Count(i => i.IsForTraining).Should().Be(1);
    }

    [Fact]
    public async Task A_folder_that_belongs_to_another_one_is_refused()
    {
        await _sut.AddAsync(new Installation("", "Old one", Directory.CreateDirectory(At(@"old\inside")).FullName, InstallationKind.ComfyUi, "run.bat"));
        (await FluentActions.Awaiting(() => Install(folder: At("old"))).Should().ThrowAsync<InstallationException>()).WithMessage("This folder belongs to “Old one” in your list.*");

        var id = await Install();
        await Until(id, ProgramState.Installing);
        foreach (var folder in new[] { At("My Comfy"), At(@"My Comfy\program") })
            (await FluentActions.Awaiting(() => Install("Two", folder)).Should().ThrowAsync<InstallationException>()).WithMessage("This folder belongs to “My Comfy”*");
        await FluentActions.Awaiting(() => _sut.AddAsync(new Installation("", "Mine", At("My Comfy"), InstallationKind.ComfyUi, "run.bat"))).Should().ThrowAsync<InstallationException>();
        await FluentActions.Awaiting(() => _sut.RemoveAsync(id)).Should().ThrowAsync<InstallationException>();
        _installer.Runs.Should().HaveCount(1);
    }

    [Fact]
    public async Task One_that_is_not_installed_is_not_asked_for_updates()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.LookForUpdatesAsync();
        await _sut.CheckForUpdatesAsync(id);
        await _sut.StartAsync(id);
        await _sut.UpdateAsync(id);
        (_updater.Looks.Count, _updater.Updates.Count, _programs.Starts.Count).Should().Be((0, 0, 0));
    }

    // Whoever reads the note later has nothing else that says when a killed Studio has stopped.
    [Fact]
    public async Task It_is_noted_again_and_again_that_it_is_at_work()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await Later(1);
        var file = Path.Combine(_root, "installing", $"{id}.json");
        File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, 1));
        await Later(5);
        File.GetLastWriteTimeUtc(file).Year.Should().Be(2026);
        await Later(15);
        File.GetLastWriteTimeUtc(file).Should().BeAfter(new DateTime(2026, 6, 1));
    }
}
