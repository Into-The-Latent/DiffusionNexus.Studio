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

    // As the page does it: the user is shown what is there, and says yes to that.
    private static async Task<ProgramLeftover?> Agree(Installations sut, string id) => await sut.TryAgainAsync(id, await sut.LookAtLeftoverAsync(id));

    private static async Task<ProgramLeftover?> Delete(Installations sut, string id) => await sut.RemoveLeftoverAsync(id, await sut.LookAtLeftoverAsync(id));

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
        row.Installing.Should().Be(new InstallProgress(75, "Installing PyTorch", 4, 8, null, HasFolder: true));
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
        (Row(id).State, Row(id).Installing).Should().Be((ProgramState.Installing, new InstallProgress(0, "Getting the program", 1, 8, null, HasFolder: true)));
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

        (await Agree(_sut, id)).Should().BeNull();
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
        var removal = Delete(_sut, id);
        await Until(id, ProgramState.Removing);
        Notes.Read().Single().IsToGo.Should().BeTrue("the next Studio goes on with it, should this one be closed now");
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

        await Delete(_sut, id);
        (Row(id).State, Row(id).Said).Should().Be((ProgramState.NotInstalled, "Another program uses a file in its folder."));
        Notes.Read().Single().IsToGo.Should().BeFalse("the user may have thought better of it");
        File.ReadAllLines(_sut.OutputFileOf(id)!).Should().EndWith("In use: model.bin", "the card's “Console” leads there");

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
        await Delete(other, id);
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

        await Delete(_sut, id);
        await _sut.TryAgainAsync(id);
        (await _sut.LookAtLeftoverAsync(id)).Should().BeNull();
        (_installer.Removed.Count, _installer.Runs.Count).Should().Be((0, 1));
        _log.Log.Lines.Count(l => l.Message == "A program is installed and could not be put into the list.").Should().Be(1, "it is tried at every look");

        _store.SaveError = null;
        await _sut.TryAgainAsync(id);
        (Row(id).State, Row(id).Said).Should().Be((ProgramState.Off, "Triton could not be installed. It can be started without it."));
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

    // ---------- review round 1 ----------

    // A card that moves takes its buttons from under the mouse.
    [Fact]
    public async Task A_card_keeps_its_place_whatever_becomes_of_it_and_the_others()
    {
        List<string> ids = [];
        foreach (var name in new[] { "One", "Two", "Three" })
        {
            ids.Insert(0, await Install(name));
            await Until(ids[0], ProgramState.Installing);
            _clock.Advance(TimeSpan.FromSeconds(1));
        }

        Order().Should().Equal(ids);
        var runs = _installer.Runs.ToDictionary(r => r.Order.Name);
        runs["One"].Fail("no");
        await Until(ids[2], ProgramState.NotInstalled);
        Order().Should().Equal(ids);

        runs["Two"].Finish();
        await Until(ids[1], ProgramState.Off);
        Order().Should().Equal(ids, "the finished one is between an older one that failed and a newer one");

        runs["Three"].Finish();
        await Until(ids[0], ProgramState.Off);
        await Later(20);
        Order().Should().Equal(ids);

        await _sut.TryAgainAsync(ids[2]);
        await Until(ids[2], ProgramState.Installing);
        Order().Should().Equal(ids, "it was begun first");

        IEnumerable<string> Order() => _sut.Current.Rows.Select(r => r.Installation.Id);
    }

    [Fact]
    public async Task While_nobody_can_tell_what_is_there_nothing_is_forgotten()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        var made = Notes.Read().Single().Made;
        _installer.Unknown = _installer.RemoveProblem = @"Its drive is not there right now: X:\";

        (await _sut.LookAtLeftoverAsync(id))!.Unknown.Should().Be(_installer.Unknown);
        foreach (var act in new Func<Task>[] { () => _sut.TryAgainAsync(id), () => Agree(_sut, id), () => Delete(_sut, id) })
        {
            await act();
            (Row(id).State, Row(id).Said, _installer.Runs.Count).Should().Be((ProgramState.NotInstalled, _installer.Unknown, 1));
            Notes.Read().Single().Made.Should().Be(made);
        }
    }

    [Fact]
    public async Task While_Studio_looks_at_what_is_there_the_card_says_so_and_nothing_else_is_done()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        var until = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _installer.LookUntil = until.Task;

        var again = _sut.TryAgainAsync(id);
        Row(id).State.Should().Be(ProgramState.Checking);
        await _sut.RemoveLeftoverAsync(id, null);
        _installer.Removed.Should().BeEmpty();

        until.SetResult();
        await again;
        await Until(id, ProgramState.Installing);
    }

    // It took an hour, and the user has said something else meanwhile.
    [Fact]
    public async Task One_the_user_has_chosen_for_training_meanwhile_stays_it()
    {
        foreach (var name in new[] { "First", "Second" }) await _sut.AddAsync(new Installation("", name, Directory.CreateDirectory(At(name)).FullName, InstallationKind.AiToolkit, null));
        var chosen = _sut.Current.Rows.Single(r => r.Installation.Id != _sut.ForTraining!.Installation.Id).Installation;
        var id = await Install("New trainer", kind: InstallationKind.AiToolkit, isForTraining: true);
        await Until(id, ProgramState.Installing);
        await _sut.UseForTrainingAsync(chosen.Id);

        _installer.Last.Finish();
        await Until(id, ProgramState.Off);
        _sut.ForTraining!.Installation.Id.Should().Be(chosen.Id);
        Row(id).Said.Should().Be($"“{chosen.Name}” stays the one for training, because it was chosen meanwhile.");
        _store.Settings.Installations.Count(i => i.IsForTraining).Should().Be(1);
    }

    [Fact]
    public async Task Of_two_new_ones_for_training_the_later_one_is_it()
    {
        var one = await Install("One", kind: InstallationKind.AiToolkit, isForTraining: true);
        await Until(one, ProgramState.Installing);
        _clock.Advance(TimeSpan.FromSeconds(1));
        var two = await Install("Two", kind: InstallationKind.AiToolkit, isForTraining: true);
        await Until(two, ProgramState.Installing);
        foreach (var name in new[] { "One", "Two" })
        {
            _installer.Runs.Single(r => r.Order.Name == name).Finish();
            await Until(name == "One" ? one : two, ProgramState.Off);
        }

        _sut.ForTraining!.Installation.Id.Should().Be(two);
        Row(two).Said.Should().BeNull();
    }

    [Fact]
    public async Task An_error_while_it_is_looked_at_or_deleted_is_said_and_ends_nothing()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        _installer.Error = new InvalidOperationException("what is this");

        (await _sut.LookAtLeftoverAsync(id))!.Unknown.Should().Contain("nothing was deleted");
        await _sut.TryAgainAsync(id);
        (Row(id).State, Row(id).Said).Should().Be((ProgramState.NotInstalled, "That did not work, and nothing was deleted. The Console shows why."));
        await Delete(_sut, id);
        Row(id).Said.Should().Be("That did not work, and nothing was deleted. The Console shows why.");
        (_installer.Error, _installer.RemoveError) = (null, new InvalidOperationException("half way"));
        await Delete(_sut, id);
        Row(id).Said.Should().StartWith("That did not work, so a part of it may still be there.");
        Notes.Read().Single().IsToGo.Should().BeFalse();
    }

    // It would be tried at every look, for ever.
    [Fact]
    public async Task A_removal_that_was_cut_off_goes_on_once_and_not_again_and_again()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        Notes.Write(Notes.Read().Single() with { IsToGo = true });
        _installer.RemoveProblem = "Another program uses a file in its folder.";

        var next = New();
        using (new FileStream(Path.Combine(_root, "installing", $"{id}.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await next.LookAsync();
            await Until(next, s => s.Rows[0].Said == _installer.RemoveProblem);
            for (var i = 0; i < 5; i++) await next.LookAsync();
        }

        _installer.Tries.Should().Be(1);
    }

    [Fact]
    public async Task One_the_user_got_to_work_can_be_kept()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);

        await _sut.KeepLeftoverAsync(id);
        (_sut.Current.Rows.Count, Notes.Read().Count, _installer.Tries, Directory.Exists(At("My Comfy"))).Should().Be((0, 0, 0, true));
        await _sut.AddAsync(new Installation("", "Mine", At("My Comfy"), InstallationKind.ComfyUi, "run.bat"));
        _sut.Current.Rows.Should().ContainSingle();
    }

    // Neither its end nor the list could be saved, and then Studio was closed.
    [Fact]
    public async Task One_that_looks_complete_is_not_deleted_without_a_question()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        _installer.Last.Reports.Step(new ProgramStep("Writing its start scripts", 8, 8));
        await _sut.EndInstallingAsync();
        Directory.CreateDirectory(Path.Combine(At("My Comfy"), "program", "comfy"));
        File.WriteAllText(Path.Combine(At("My Comfy"), "program", "main.py"), "");
        File.WriteAllText(Path.Combine(At("My Comfy"), "program", "run.bat"), "");

        var next = New();
        await next.LookAsync();
        (await next.TryAgainAsync(id))!.IsComplete.Should().BeTrue();
        (_installer.Tries, _installer.Runs.Count).Should().Be((0, 1));
        await Agree(next, id);
        await Until(next, s => s.Rows[0].Installing?.Step is not null);
    }

    // The file still says that there is no end.
    [Fact]
    public async Task A_finished_one_whose_end_could_not_be_noted_is_not_deleted_and_noted_later()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        _store.SaveError = new IOException("the file is in use");
        using (new FileStream(Path.Combine(_root, "installing", $"{id}.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            _installer.Last.Finish();
            await Until(id, ProgramState.NotInstalled);
            await Delete(_sut, id);
            await Agree(_sut, id);
            (_installer.Tries, _installer.Runs.Count).Should().Be((0, 1));
            Notes.Read().Single().End.Should().Be(PendingEnd.None);
        }

        await _sut.LookAsync();
        Notes.Read().Single().End.Should().Be(PendingEnd.Done);
    }

    [Fact]
    public async Task One_that_was_taken_off_the_list_does_not_come_back()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        _installer.Last.Finish();
        await Until(id, ProgramState.Off);
        Notes.Write(new PendingInstall(id, "My Comfy", InstallationKind.ComfyUi, Comfy, At("My Comfy"), false, false) { End = PendingEnd.Done });
        await _sut.RemoveAsync(id);
        await _sut.LookAsync();
        _sut.Current.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task A_folder_inside_a_program_of_the_list_is_refused()
    {
        await _sut.AddAsync(new Installation("", "Old one", Directory.CreateDirectory(At("old")).FullName, InstallationKind.ComfyUi, "run.bat"));
        (await FluentActions.Awaiting(() => Install(folder: At(@"old\models\x"))).Should().ThrowAsync<InstallationException>()).WithMessage("This folder belongs to “Old one”*");
    }

    // Most of them bring the file that starts them with their very first step.
    [Fact]
    public async Task One_that_was_cut_off_in_the_middle_does_not_look_complete()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.EndInstallingAsync();
        Directory.CreateDirectory(Path.Combine(At("My Comfy"), "program", "comfy"));
        File.WriteAllText(Path.Combine(At("My Comfy"), "program", "main.py"), "");
        File.WriteAllText(Path.Combine(At("My Comfy"), "program", "run.bat"), "");

        var next = New();
        await next.LookAsync();
        (await next.TryAgainAsync(id)).Should().BeNull();
        await Until(next, s => s.Rows[0].Installing?.Step is not null);
    }

    // The question was open while the user copied something into it.
    [Fact]
    public async Task What_came_while_the_question_was_open_is_asked_about_again()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        var nothing = await _sut.LookAtLeftoverAsync(id);
        _installer.Newer = ["mine.txt"];

        (await _sut.RemoveLeftoverAsync(id, nothing))!.NewerNames.Should().Equal("mine.txt");
        (await _sut.TryAgainAsync(id, nothing))!.NewerNames.Should().Equal("mine.txt");
        (await _sut.RemoveLeftoverAsync(id, null))!.NewerNames.Should().Equal("mine.txt");
        (_installer.Tries, _installer.Runs.Count, Row(id).State).Should().Be((0, 1, ProgramState.NotInstalled));

        (await Delete(_sut, id)).Should().BeNull();
        _sut.Current.Rows.Should().BeEmpty();
    }

    // Another Studio has put it there, whatever its path looks like.
    [Fact]
    public async Task What_is_in_the_list_by_now_is_not_deleted()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        Links.Junction(At("link"), At("My Comfy"));
        Directory.CreateDirectory(At(@"My Comfy\ComfyUI"));
        _store.Settings = _store.Settings with { Installations = [new InstallationSetting(Guid.NewGuid().ToString("N"), "Mine", At(@"link\ComfyUI"), "ComfyUi", "run.bat", false)] };

        foreach (var act in new Func<Task>[] { () => _sut.TryAgainAsync(id), () => Agree(_sut, id), () => Delete(_sut, id) })
        {
            await act();
            Row(id).Said.Should().Be("“Mine” in your list is in its folder, so nothing was deleted. “Take it off the list, keep the files…” in its menu (⋮) leaves both as they are.");
        }

        (_installer.Tries, _installer.Runs.Count).Should().Be((0, 1));
        (await FluentActions.Awaiting(() => _sut.AddAsync(new Installation("", "Again", At("link"), InstallationKind.ComfyUi, "run.bat"))).Should().ThrowAsync<InstallationException>())
            .WithMessage("This folder belongs to “My Comfy”, which is not finished.*");
        Directory.Delete(At("link"));
    }

    [Fact]
    public async Task Without_the_settings_nothing_is_deleted()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        _store.LoadError = new IOException("the file is in use");
        await Delete(_sut, id);
        (_installer.Tries, Row(id).Said).Should().Be((0, "Studio could not read your list right now, so nothing was deleted. Try it again in a moment."));
    }

    [Fact]
    public async Task What_a_Studio_that_is_closing_is_asked_for_is_not_done()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        var left = await _sut.LookAtLeftoverAsync(id);
        await _sut.EndInstallingAsync();
        await _sut.RemoveLeftoverAsync(id, left);
        await _sut.TryAgainAsync(id, left);
        (_installer.Tries, _installer.Runs.Count).Should().Be((0, 1));
    }

    [Fact]
    public async Task A_finished_one_is_neither_given_up_nor_forgotten()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        _store.SaveError = new IOException("the file is in use");
        _installer.Last.Finish();
        await Until(id, ProgramState.NotInstalled);
        await _sut.KeepLeftoverAsync(id);
        Notes.Read().Should().ContainSingle();

        _store.SaveError = null;
        await _sut.LookAsync();
        Row(id).State.Should().Be(ProgramState.Off);
    }

    [Fact]
    public async Task One_that_is_tried_again_still_takes_the_place_it_was_to_take()
    {
        await _sut.AddAsync(new Installation("", "Old", Directory.CreateDirectory(At("Old")).FullName, InstallationKind.AiToolkit, null, true));
        var id = await Install("New", kind: InstallationKind.AiToolkit, isForTraining: true);
        await Until(id, ProgramState.Installing);
        _installer.Last.Fail("It did not work.");
        await Until(id, ProgramState.NotInstalled);
        await _sut.TryAgainAsync(id);
        await Until(id, ProgramState.Installing);
        _installer.Last.Finish();
        await Until(id, ProgramState.Off);
        _sut.ForTraining!.Installation.Id.Should().Be(id);
    }

    // Another Studio's removal was refused between this one's two looks at the note.
    [Fact]
    public async Task A_removal_that_is_not_wanted_any_more_does_not_go_on()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        await _sut.GoOnRemovingAsync(id);
        (_installer.Tries, Row(id).State).Should().Be((0, ProgramState.NotInstalled));
    }

    // ---------- what the third review found ----------

    // Studio was closed before anything was deleted, and the user went on with the folder by hand.
    [Fact]
    public async Task A_removal_that_was_cut_off_does_not_take_what_has_come_since()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        Notes.Write(Notes.Read().Single() with { IsToGo = true });
        _installer.Newer = ["mine.txt"];

        var next = New();
        await next.LookAsync();
        await Until(next, s => s.Rows[0] is { State: ProgramState.NotInstalled, Said: { } said } && said != "The installation was stopped.");
        (_installer.Tries, next.Current.Rows[0].Said, Notes.Read().Single().IsToGo).Should().Be((0, "Studio was closed before its files were deleted, and something has come into its folder since. Nothing was deleted.", false));

        (await Delete(next, id)).Should().BeNull("the user was asked again");
        next.Current.Rows.Should().BeEmpty();
    }

    // The drive of the output is full: what was written last is still in the stream, and closing it throws.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_it_wrote_cannot_be_kept_and_its_end_is_known_all_the_same(bool isDone)
    {
        // Only its locks stand in for a full drive.
        if (!OperatingSystem.IsWindows()) return;

        var id = await Install();
        await Until(id, ProgramState.Installing);
        using (var output = new FileStream(Path.Combine(_root, "out", $"{id}.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            output.Lock(0, long.MaxValue);
            _installer.Last.Reports.Line("the last words");
            if (isDone) _installer.Last.Finish();
            else _installer.Last.Fail("There is not enough space on the disk.");
            await Until(id, isDone ? ProgramState.Off : ProgramState.NotInstalled);
            output.Unlock(0, long.MaxValue);
        }

        if (isDone) _store.Settings.Installations.Should().ContainSingle(i => i.Id == id);
        else Row(id).Said.Should().Be("There is not enough space on the disk.");
    }

    // The folder counts once, however much is moved into it.
    [Fact]
    public async Task More_of_the_same_is_asked_about_again_too()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        _installer.Newer = ["…"];
        var agreed = await _sut.LookAtLeftoverAsync(id);
        _installer.Bytes += 5_000;

        (await _sut.RemoveLeftoverAsync(id, agreed)).Should().NotBeNull();
        (await _sut.TryAgainAsync(id, agreed)).Should().NotBeNull();
        (_installer.Tries, _installer.Runs.Count).Should().Be((0, 1));
    }

    // This Studio could not write its end, and another one has gone on with it since.
    [Fact]
    public async Task An_end_that_could_not_be_noted_does_not_take_the_place_of_another_Studios()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        using (new FileStream(Path.Combine(_root, "installing", $"{id}.json"), FileMode.Open, FileAccess.Read, FileShare.Read)) await _sut.StopAsync(id);
        var note = Notes.Read().Single();
        note.End.Should().Be(PendingEnd.None);
        Notes.Write(note with { Made = new DiffusionNexus.Studio.Core.Files.FileIdentity(1, 2), End = PendingEnd.Failed, Reason = "The other one's reason." });

        await _sut.LookAsync();
        (Notes.Read().Single().Reason, Row(id).Said).Should().Be(("The other one's reason.", "The other one's reason."));
    }

    // And one that is under way again has no end yet, but another folder.
    [Fact]
    public async Task Nor_of_one_another_Studio_has_begun_anew()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        using (new FileStream(Path.Combine(_root, "installing", $"{id}.json"), FileMode.Open, FileAccess.Read, FileShare.Read)) await _sut.StopAsync(id);
        Notes.Write(Notes.Read().Single() with { Made = new DiffusionNexus.Studio.Core.Files.FileIdentity(1, 2) });

        await _sut.LookAsync();
        (Notes.Read().Single().End, Notes.Read().Single().Made).Should().Be((PendingEnd.None, new DiffusionNexus.Studio.Core.Files.FileIdentity(1, 2)));
    }

    // The PC's clock was ahead and was put right since: no date says what came later.
    [Fact]
    public async Task An_end_that_has_not_come_yet_tells_nothing()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        await _sut.LookAtLeftoverAsync(id);
        _installer.LookedFor.Should().Be(_clock.GetUtcNow() + TimeSpan.FromMinutes(1));

        Notes.Write(Notes.Read().Single() with { At = _clock.GetUtcNow().AddDays(1) });
        await _sut.LookAsync();
        await _sut.LookAtLeftoverAsync(id);
        _installer.LookedFor.Should().Be(DateTimeOffset.MinValue, "then everything is asked about");
    }

    // With a yes that was given before it was finished.
    [Fact]
    public async Task A_finished_one_is_not_deleted_whatever_was_agreed_to()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        _store.SaveError = new IOException("the file is in use");
        _installer.Last.Finish();
        await Until(id, ProgramState.NotInstalled);

        await _sut.RemoveLeftoverAsync(id, new ProgramLeftover(At("My Comfy"), long.MaxValue, 99, [], true));
        (_installer.Tries, Directory.Exists(At("My Comfy")), Notes.Read().Count).Should().Be((0, true, 1));
    }

    [Fact]
    public async Task A_folder_that_cannot_be_noted_is_told_to_the_installer()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        using (new FileStream(Path.Combine(_root, "installing", $"{id}.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            FluentActions.Invoking(() => _installer.Last.Reports.Made(new DiffusionNexus.Studio.Core.Files.FileIdentity(1, 2))).Should().Throw<Exception>().Which.Should().Match(e => e is IOException || e is UnauthorizedAccessException);
        }
    }

    // Another Studio has finished it since this one's last look.
    [Fact]
    public async Task What_the_note_says_now_counts_and_not_what_it_said_at_the_last_look()
    {
        var id = await Install();
        await Until(id, ProgramState.Installing);
        await _sut.StopAsync(id);
        var agreed = await _sut.LookAtLeftoverAsync(id);
        _store.SaveError = new IOException("the file is in use");
        Notes.Write(Notes.Read().Single() with { End = PendingEnd.Done });

        await _sut.RemoveLeftoverAsync(id, agreed);
        _installer.Tries.Should().Be(0);
    }
}
