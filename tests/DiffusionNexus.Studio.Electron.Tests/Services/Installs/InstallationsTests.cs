using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Installs;

/// <summary>The list of the user's AI programs and how each of them stands (#166).</summary>
public sealed class InstallationsTests : IDisposable
{
    private const string Future = "0123456789abcdef0123456789abcdef";
    private const string ToolkitPage = "http://127.0.0.1:8675";

    private readonly string _root = Directory.CreateTempSubdirectory("dnx-installations-").FullName;
    private readonly FakeStudioSettingsStore _store = new();
    private readonly FakeStartedPrograms _programs = new();
    private readonly FakeLocalPages _pages = new();
    private readonly FakeAiToolkit _toolkit = new(new ToolkitFolders(@"X:\sets", @"X:\out"));
    private readonly GalleryFolderChanges _gallery = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
    private readonly TestLog _log = new();
    private readonly Installations _sut;

    public InstallationsTests() => _sut = New();

    public void Dispose()
    {
        _sut.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private Installations New(Func<string, FolderFacts>? look = null) => new(_store, _programs, _pages, _toolkit, new FakeUpdater(), new FakeInstaller(), new PendingInstalls(Path.Combine(_root, "installing")), _gallery, _clock, _log.Secrets, Path.Combine(_root, "out"), _ => true, _log.For<Installations>(), look);

    private string Folder(string name, params string[] files)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        foreach (var file in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, file))!);
            File.WriteAllText(Path.Combine(folder, file), "");
        }

        return folder;
    }

    private Task<string> AddToolkit(string name = "Trainer", bool isForTraining = false) =>
        _sut.AddAsync(new Installation("", name, Folder(name, "run.py", @"ui\package.json", @"toolkit\x"), InstallationKind.AiToolkit, null, isForTraining));

    private Task<string> AddComfy(string name = "Comfy") => _sut.AddAsync(new Installation("", name, Folder(name, "run.bat"), InstallationKind.ComfyUi, "run.bat"));

    private InstallationRow Row(string id) => _sut.Current.Rows.Single(r => r.Installation.Id == id);

    private async Task Later(int seconds)
    {
        _clock.Advance(TimeSpan.FromSeconds(seconds));
        await _sut.Settled;
    }

    // ---------- what happens while it starts (#170) ----------

    private void Write(string id, string text) => File.AppendAllText(_sut.OutputFileOf(id)!, text);

    [Fact]
    public async Task AStart_SaysHowLongItTakes_AndWhatWasWrittenLast()
    {
        var id = await AddToolkit();
        await _sut.StartAsync(id);
        Row(id).Start.Should().Be(new StartProgress(0, 0, 0, null));

        Write(id, "Building\r\n\u001b[32mCompiled 12 pages\u001b[0m\r\n\r\n");
        await Later(1);
        Row(id).Start.Should().Be(new StartProgress(1, 40, 0, "Compiled 12 pages"));

        for (var i = 0; i < 65; i++) await Later(1);
        Row(id).Start.Should().Be(new StartProgress(66, 40, 65, "Compiled 12 pages"));

        _pages.Answering.Add(ToolkitPage);
        await Later(1);
        (Row(id).State, Row(id).Start).Should().Be((ProgramState.Running, null));
    }

    // Nobody knows when it was begun.
    [Fact]
    public async Task OneThatAnEarlierStudioStarted_HasNoTime_ButItsLastLine()
    {
        var id = await AddToolkit();
        await _sut.StartAsync(id);
        Write(id, "one\ntwo");
        using var next = New();
        await next.LookAsync();
        next.Current.Rows[0].Start.Should().BeEquivalentTo(new { Seconds = (int?)null, LastLine = "two" });
    }

    [Fact]
    public async Task ItsLastLine_HasNoKey_AndIsNeverAWholeBook()
    {
        var id = await AddComfy();
        await _sut.StartAsync(id);
        _log.Secrets.Register("sk-very-secret-value");
        Write(id, "key sk-very-secret-value " + new string('x', 5000) + "\n");
        await Later(1);
        Row(id).Start!.LastLine.Should().StartWith("key ").And.NotContain("secret").And.HaveLength(300);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OneThatEndedBeforeItsPageWasThere_HasFailed_OneThatRanHasNot(bool isEarly)
    {
        var id = await AddToolkit();
        await _sut.StartAsync(id);
        if (!isEarly)
        {
            _pages.Answering.Add(ToolkitPage);
            await Later(1);
        }

        _programs.Running.Clear();
        _pages.Answering.Clear();
        await _sut.LookAsync();

        (Row(id).State, Row(id).HasFailed).Should().Be((ProgramState.Off, isEarly));
        if (!isEarly) return;

        await _sut.StartAsync(id);
        Row(id).HasFailed.Should().BeFalse("it is tried again");
    }

    // Nobody had looked at it since: another Studio, or a console that was closed.
    [Fact]
    public async Task SinceWhenNothingIsNew_IsWhatTheFileSays()
    {
        var id = await AddComfy();
        await _sut.StartAsync(id);
        Write(id, "one\n");
        File.SetLastWriteTimeUtc(_sut.OutputFileOf(id)!, _clock.GetUtcNow().UtcDateTime.AddHours(-2));
        (await _sut.ReadOutputAsync(id))!.QuietSeconds.Should().Be(7200);
        _clock.Advance(TimeSpan.FromSeconds(5));
        (await _sut.ReadOutputAsync(id))!.QuietSeconds.Should().Be(7205);
    }

    [Fact]
    public async Task OneThatCouldNotBeStarted_HasFailed()
    {
        var id = await AddToolkit();
        _programs.StartError = new InstallationException("no");
        await _sut.StartAsync(id);
        Row(id).HasFailed.Should().BeTrue();
    }

    [Fact]
    public async Task WhatItWrote_IsReadWithHowMuch_AndSinceWhenNothingIsNew()
    {
        var id = await AddComfy();
        await _sut.StartAsync(id);
        Write(id, "one\n");
        (await _sut.ReadOutputAsync(id))!.Should().BeEquivalentTo(new { Bytes = 4L, QuietSeconds = 0 });
        _clock.Advance(TimeSpan.FromSeconds(90));
        (await _sut.ReadOutputAsync(id))!.QuietSeconds.Should().Be(90);
        Write(id, "two\n");
        (await _sut.ReadOutputAsync(id))!.Should().BeEquivalentTo(new { Bytes = 8L, QuietSeconds = 0 });
    }

    // ---------- its folder (#168) ----------

    [Fact]
    public async Task TheVersion_AndAFolderThatIsGone_AreKnown()
    {
        var id = await AddComfy();
        Directory.CreateDirectory(Path.Combine(_root, "Comfy", ".git"));
        File.WriteAllText(Path.Combine(_root, "Comfy", ".git", "HEAD"), new string('a', 40));
        await _sut.LookAsync();
        await _sut.FoldersSettled;
        (Row(id).Version, Row(id).IsMissing, Row(id).CanStart).Should().Be(("aaaaaaa", false, true));

        Directory.Delete(Path.Combine(_root, "Comfy"), recursive: true);
        await _sut.LookAsync();
        await _sut.FoldersSettled;
        (Row(id).Version, Row(id).IsMissing, Row(id).CanStart, Row(id).WhyNoStart).Should().Be((null, true, false, "Its folder is not there right now."));
    }

    // A network drive that is away answers after many seconds.
    [Fact]
    public async Task AFolderThatDoesNotAnswer_HoldsNobodyUp_AndIsAskedOnceAtATime()
    {
        var answer = new TaskCompletionSource();
        var asked = 0;
        using var sut = New(_ =>
        {
            Interlocked.Increment(ref asked);
            answer.Task.Wait();
            return new FolderFacts(true, "v1");
        });
        var id = await sut.AddAsync(new Installation("", "Comfy", Folder("Comfy", "run.bat"), InstallationKind.ComfyUi, "run.bat"));
        await sut.LookAsync();
        await sut.StartAsync(id);
        await Wait.Until(() => asked > 0, "the first look, which nobody waits for");
        (sut.Current.Rows[0].State, sut.Current.Rows[0].Version, asked).Should().Be((ProgramState.Starting, null, 1));

        answer.SetResult();
        await sut.FoldersSettled;
        (sut.Current.Rows[0].Version, asked).Should().Be(("v1", 2), "the looks that came meanwhile are one");
    }

    // ---------- restart (#168) ----------

    [Fact]
    public async Task ARestart_EndsIt_AndStartsItAgain()
    {
        var id = await AddToolkit();
        _programs.Ended = _pages.Answering.Clear;
        await _sut.StartAsync(id);
        _pages.Answering.Add(ToolkitPage);
        await Later(1);
        Row(id).State.Should().Be(ProgramState.Running);

        await _sut.RestartAsync(id);

        (Row(id).State, _programs.Starts.Count).Should().Be((ProgramState.Starting, 2));
    }

    // Windows gives the address free a moment after the program has ended.
    [Fact]
    public async Task ARestart_WaitsForTheAddress()
    {
        var id = await AddToolkit();
        await _sut.StartAsync(id);
        _pages.Answering.Add(ToolkitPage);
        await Later(1);

        var restart = _sut.RestartAsync(id);
        await Wait.Until(() => !_programs.Running.Contains(id) && Row(id).State == ProgramState.Stopping, "the restart to wait");
        _programs.Starts.Should().ContainSingle();

        // Not at the first try.
        for (var tries = 0; tries < 3; tries++)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(50);
        }

        restart.IsCompleted.Should().BeFalse();
        _pages.Answering.Clear();
        while (!restart.IsCompleted)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        (Row(id).State, _programs.Starts.Count).Should().Be((ProgramState.Starting, 2));
    }

    // Review round 1: it was stopped and not started, without a word.
    [Fact]
    public async Task ARestartWhoseAddressStaysTaken_SaysSo()
    {
        var id = await AddToolkit();
        await _sut.StartAsync(id);
        _pages.Answering.Add(ToolkitPage);
        await Later(1);

        var seen = new List<ProgramState>();
        _sut.Changed += () => { lock (seen) seen.Add(Row(id).State); };
        var restart = _sut.RestartAsync(id);
        while (!restart.IsCompleted)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(500));
            await Task.WhenAny(restart, Task.Delay(5));
        }

        await restart;
        _programs.Starts.Should().ContainSingle();
        Row(id).State.Should().Be(ProgramState.Elsewhere);
        Row(id).Said.Should().Be("It was stopped and not started again: something still uses its address. Try again in a moment.");
        lock (seen) seen.Take(seen.Count - 1).Should().OnlyContain(s => s == ProgramState.Stopping, "nobody else had started it");

        // Review round 2: nobody looked any more, and the card had no button to try again with.
        _pages.Answering.Clear();
        await Later(5);
        (Row(id).State, Row(id).CanStart).Should().Be((ProgramState.Off, true));
        Row(id).Said.Should().StartWith("It was stopped and not started again");
        await _sut.StartAsync(id);
        Row(id).Said.Should().BeNull();
    }

    // Of any other program it is not the address.
    [Fact]
    public async Task ARestartWhoseFolderIsStillInUse_SaysThat()
    {
        var id = await AddComfy();
        await _sut.StartAsync(id);
        _programs.Elsewhere.Add(Row(id).Installation.Folder);
        var restart = _sut.RestartAsync(id);
        while (!restart.IsCompleted)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(500));
            await Task.WhenAny(restart, Task.Delay(5));
        }

        Row(id).Said.Should().Be("It was stopped and not started again: something still runs from its folder. Try again in a moment.");
    }

    // It would be ended, and could not be started any more.
    [Fact]
    public async Task ARestartOfOneWhoseFolderIsGone_EndsNothing()
    {
        var id = await AddComfy();
        await _sut.StartAsync(id);
        Directory.Delete(Path.Combine(_root, "Comfy"), recursive: true);

        await _sut.RestartAsync(id);

        _programs.Running.Should().Contain(id);
        (Row(id).State, Row(id).Said).Should().Be((ProgramState.Starting, "It was not restarted: its folder is not there right now."));
        _log.Messages.Should().Contain("A program was not restarted: its folder is not there.");
    }

    // The program would be ended, and could not be started any more.
    [Fact]
    public async Task ALookAtAFolder_ThatAnswersLate_TakesNothingBack()
    {
        var looks = 0;
        var (begun, late) = (new TaskCompletionSource(), new TaskCompletionSource());
        using var sut = New(_ =>
        {
            switch (Interlocked.Increment(ref looks))
            {
                case 101:
                    begun.SetResult();
                    late.Task.Wait();
                    return new FolderFacts(true, null);
                case > 101: return new FolderFacts(false, null);
                default: return new FolderFacts(true, null);
            }
        });
        var id = await sut.AddAsync(new Installation("", "Comfy", Folder("Comfy", "run.bat"), InstallationKind.ComfyUi, "run.bat"));
        await sut.StartAsync(id);
        await sut.FoldersSettled;
        Volatile.Write(ref looks, 100);
        var look = sut.LookAsync();
        await begun.Task.WaitAsync(PatientWaits.Guard);

        await sut.RestartAsync(id).WaitAsync(PatientWaits.Guard);
        late.SetResult();
        await look;
        await sut.FoldersSettled;

        sut.Current.Rows.Single().IsMissing.Should().BeTrue();
        _programs.Running.Should().Contain(id);
    }

    // Review round 3: a stop while the restart still looked at the folder was undone.
    [Fact]
    public async Task ARestart_CountsFromTheClickOn()
    {
        var isSlow = false;
        var look = new TaskCompletionSource();
        using var sut = New(_ =>
        {
            if (Volatile.Read(ref isSlow)) look.Task.Wait();
            return new FolderFacts(true, null);
        });
        var id = await sut.AddAsync(new Installation("", "Comfy", Folder("Comfy", "run.bat"), InstallationKind.ComfyUi, "run.bat"));
        await sut.FoldersSettled;
        await sut.StartAsync(id);
        await sut.FoldersSettled;
        Volatile.Write(ref isSlow, true);

        var restart = sut.RestartAsync(id);
        sut.Current.Rows.Single().State.Should().Be(ProgramState.Stopping);
        await sut.StopAsync(id);
        _programs.Running.Should().Contain(id, "the restart ends it");
        look.SetResult();
        await restart;
        (sut.Current.Rows.Single().State, _programs.Starts.Count).Should().Be((ProgramState.Starting, 2));
    }

    // All AI-Toolkits use one address: the one that is restarted still has it.
    [Fact]
    public async Task ARestart_MakesNoOtherOneLookStarted()
    {
        var id = await AddToolkit();
        var other = await AddToolkit("Other");
        await _sut.StartAsync(id);
        _pages.Answering.Add(ToolkitPage);
        await Later(1);
        List<ProgramState> seen = [];
        _sut.Changed += () => { lock (seen) seen.Add(Row(other).State); };
        var restart = _sut.RestartAsync(id);
        await Wait.Until(() => !_programs.Running.Contains(id), "its end");
        _clock.Advance(TimeSpan.FromMilliseconds(500));
        await Task.Delay(50);
        _pages.Answering.Clear();
        while (!restart.IsCompleted)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(500));
            await Task.WhenAny(restart, Task.Delay(5));
        }

        lock (seen) seen.Should().OnlyContain(s => s == ProgramState.Off);
    }

    // What was said of Studio's own run is not about the one somebody else has started since.
    [Fact]
    public async Task WhatWasSaid_GoesWhenSomebodyElseStartsIt()
    {
        var id = await AddComfy();
        await _sut.StartAsync(id);
        _programs.Running.Clear();
        await _sut.LookAsync();
        Row(id).Said.Should().NotBeNull();
        _programs.Elsewhere.Add(Row(id).Installation.Folder);
        await _sut.LookAsync();
        (Row(id).State, Row(id).Said).Should().Be((ProgramState.Elsewhere, null));
    }

    // Review round 1: a drive that came back while a slow look was on its way stayed "not found".
    [Fact]
    public async Task AFolderAskedForWhileItIsLookedAt_IsLookedAtOnceMore()
    {
        var first = new TaskCompletionSource();
        var looks = 0;
        using var sut = New(_ =>
        {
            if (Interlocked.Increment(ref looks) > 1) return new FolderFacts(true, null);

            first.Task.Wait();
            return new FolderFacts(false, null);
        });
        var id = await sut.AddAsync(new Installation("", "Comfy", Folder("Comfy", "run.bat"), InstallationKind.ComfyUi, "run.bat"));
        await sut.LookAsync();
        await sut.LookAsync();
        var settled = sut.FoldersSettled;
        first.SetResult();
        await settled;
        (sut.Current.Rows.Single(r => r.Installation.Id == id).IsMissing, looks).Should().Be((false, 2));
    }

    [Fact]
    public async Task AFolderThatIsBack_CanBeStartedAtOnce()
    {
        var isThere = false;
        using var sut = New(_ => new FolderFacts(isThere, null));
        var id = await sut.AddAsync(new Installation("", "Comfy", Folder("Comfy", "run.bat"), InstallationKind.ComfyUi, "run.bat"));
        await sut.FoldersSettled;
        sut.Current.Rows.Single().CanStart.Should().BeFalse();

        await sut.StartAsync(id);
        _programs.Starts.Should().BeEmpty();

        isThere = true;
        await sut.StartAsync(id);
        _programs.Starts.Should().ContainSingle();
    }

    [Fact]
    public async Task ARestart_StartsNothing_WhenItCouldNotBeEnded()
    {
        var id = await AddToolkit();
        await _sut.StartAsync(id);
        _programs.CannotEnd = true;

        await _sut.RestartAsync(id);

        _programs.Starts.Should().ContainSingle();
        Row(id).Said.Should().Be("It could not be ended. Try again in a moment.");
    }

    [Fact]
    public async Task ARestart_OfOneThatDoesNotRun_IsNothing()
    {
        var id = await AddToolkit();
        await _sut.RestartAsync(id);
        _programs.Starts.Should().BeEmpty();
    }

    // ---------- the list ----------

    [Fact]
    public async Task NothingIsKnown_UntilSomebodyLooks()
    {
        _sut.Current.IsKnown.Should().BeFalse();
        _clock.Timers.Should().Be(0);

        await _sut.LookAsync();
        (_sut.Current.IsKnown, _sut.Current.Rows.Count, _sut.ForTraining).Should().Be((true, 0, null));
    }

    [Fact]
    public async Task WhatIsAdded_IsInTheSettings_AndOneAlone_IsForTraining()
    {
        var comfy = await AddComfy();
        var first = await AddToolkit("A");
        _sut.ForTraining!.Installation.Id.Should().Be(first, "it is the only AI-Toolkit");

        var second = await AddToolkit("B", isForTraining: true);
        var third = await AddToolkit("C", isForTraining: true);
        _sut.ForTraining!.Installation.Id.Should().Be(third);
        await _sut.UseForTrainingAsync(second);

        _store.Settings.Installations.Select(i => (i.Id, i.Kind, i.IsForTraining)).Should()
            .Equal((comfy, "ComfyUi", false), (first, "AiToolkit", false), (second, "AiToolkit", true), (third, "AiToolkit", false));
        _log.NoMessageHolds("Trainer", "Comfy", _root);
    }

    [Fact]
    public async Task WhatCannotBeAdded_IsRefusedWithASentence()
    {
        var id = await AddComfy();
        var there = Row(id).Installation;

        await Refused(there with { Folder = there.Folder.ToUpperInvariant() + @"\" }, "This folder is already in the list.");
        await Refused(there with { Folder = Path.Combine(_root, "gone") }, "This folder is not there.");
        await Refused(there with { Folder = "relative" }, "This folder is not there.");
        await Refused(there with { Folder = Folder("n"), Name = "  " }, "Give it a name.");
        (await _sut.Invoking(s => s.ChangeAsync(id, "n", InstallationKind.ComfyUi, null)).Should().ThrowAsync<InstallationException>()).WithMessage("Choose what it is started with.");
        _store.SaveError = new IOException("disk");
        await Refused(there with { Folder = Folder("n") }, "The settings could not be saved: disk");
        _sut.Current.Rows.Should().ContainSingle();

        async Task Refused(Installation draft, string sentence) => (await _sut.Invoking(s => s.AddAsync(draft)).Should().ThrowAsync<InstallationException>()).WithMessage(sentence);
    }

    [Fact]
    public async Task ItsPictures_GoIntoTheGallery_OnlyWhenAsked_AndOnce()
    {
        var raised = 0;
        _gallery.Changed += () => raised++;
        var folder = Folder("Comfy", "run.bat", @"output\x.png", @"comfy\x");
        var draft = new Installation("", "Comfy", folder, InstallationKind.ComfyUi, "run.bat");
        await _sut.AddAsync(draft);
        _store.Settings.Imported.GalleryFolders.Should().BeNullOrEmpty();
        await _sut.RemoveAsync(_sut.Current.Rows[0].Installation.Id);

        await _sut.AddAsync(draft, showPictures: true);
        await _sut.RemoveAsync(_sut.Current.Rows[0].Installation.Id);
        await _sut.AddAsync(draft, showPictures: true);

        _store.Settings.Imported.GalleryFolders!.Select(f => (f.Path, f.Enabled)).Should().Equal((Path.Combine(folder, "output"), true));
        raised.Should().Be(1);
    }

    [Fact]
    public async Task OneOfANewerStudio_IsShown_AndStaysAsItIs()
    {
        _store.Settings = _store.Settings with { Installations = [new InstallationSetting(Future, "New", Folder("New"), "FromTheFuture", "a.bat")] };
        await AddComfy();
        Row(Future).Installation.Kind.Should().Be(InstallationKind.Other);

        await _sut.ChangeAsync(Future, "Newer", InstallationKind.Other, "b.bat");
        _store.Settings.Installations[0].Should().Be(new InstallationSetting(Future, "Newer", Path.Combine(_root, "New"), "FromTheFuture", "b.bat"));
        await _sut.ChangeAsync(Future, "Newer", InstallationKind.Forge, "b.bat");
        _store.Settings.Installations[0].Kind.Should().Be("Forge");
    }

    // The id is the name of a file and of a job.
    [Fact]
    public async Task WhatSomebodyWroteIntoTheSettings_LeadsNowhereElse()
    {
        InstallationSetting Of(string id, string name) => new(id, name, Folder("X"), "Other", "a.bat");
        _store.Settings = _store.Settings with { Installations = [Of(@"..\notes", "a"), Of("", "b"), Of(null!, "c"), Of(Future, "d"), Of(Future.ToUpperInvariant(), "e"), Of(Guid.NewGuid().ToString("N"), null!)] };
        await _sut.LookAsync();
        _sut.Current.Rows.Select(r => r.Installation.Name).Should().Equal("d");
    }

    [Fact]
    public async Task AStartThatFailsInAnyWay_IsSaid_AndCanBeTriedAgain()
    {
        _store.Settings = _store.Settings with { Installations = [new InstallationSetting(Future, "Odd", Folder("Odd"), "ComfyUi", "a\0.bat")] };
        await _sut.LookAsync();
        await _sut.StartAsync(Future);
        (Row(Future).State, Row(Future).CanStart).Should().Be((ProgramState.Off, true));
        Row(Future).Said.Should().StartWith("It could not be started: ");
    }

    [Fact]
    public async Task OneThatIsOverBeforeAnybodyLooks_SaysSo()
    {
        var id = await AddToolkit();
        _programs.EndsAtOnce = true;
        await _sut.StartAsync(id);
        (Row(id).State, Row(id).Said).Should().Be((ProgramState.Off, "It ended before its page was there."));
    }

    // It trains, and is too busy to answer: a second one would work on the same jobs.
    [Fact]
    public async Task AnAiToolkitThatIsBusy_CountsAsRunning_AndNoSecondOneIsStarted()
    {
        var id = await AddToolkit();
        _pages.Silent.Add(ToolkitPage);
        await _sut.StartAsync(id);
        _programs.Starts.Should().BeEmpty();
        await _sut.LookAsync();
        Row(id).State.Should().Be(ProgramState.Elsewhere);
    }

    [Fact]
    public async Task WithTwoAiToolkits_NobodyClaimsToKnowWhichOneRuns()
    {
        var (first, second) = (await AddToolkit("A"), await AddToolkit("B"));
        _pages.Answering.Add(ToolkitPage);
        await _sut.LookAsync();
        foreach (var id in new[] { first, second }) Row(id).Said.Should().Be("An AI-Toolkit is running that was started outside Studio. Studio cannot tell which one it is.");
    }

    [Fact]
    public async Task WhatRuns_IsNotTakenOffTheList()
    {
        var id = await AddComfy();
        await _sut.StartAsync(id);

        (await _sut.Invoking(s => s.RemoveAsync(id)).Should().ThrowAsync<InstallationException>()).WithMessage("It is running. Stop it first.");
        await _sut.StopAsync(id);
        await _sut.RemoveAsync(id);

        _sut.Current.Rows.Should().BeEmpty();
        Directory.GetFiles(Path.Combine(_root, "out")).Should().BeEmpty("what it wrote belongs to the entry");
        Directory.Exists(Path.Combine(_root, "Comfy")).Should().BeTrue();
    }

    [Fact]
    public async Task ALookThatCannotReadTheSettings_KeepsWhatIsKnown()
    {
        await AddComfy();
        _store.LoadError = new IOException("away");
        await _sut.LookAsync();
        _sut.Current.Rows.Should().ContainSingle();
        _sut.Current.Problem.Should().Be("The list could not be read: away");

        _store.LoadError = null;
        await _sut.LookAsync();
        _sut.Current.Problem.Should().BeNull();
    }

    // ---------- starting and stopping ----------

    [Fact]
    public async Task AStart_IsStarting_UntilItsPageAnswers()
    {
        var id = await AddToolkit();
        var states = new List<ProgramState>();
        _sut.Changed += () => states.Add(Row(id).State);
        (Row(id).State, Row(id).CanStart).Should().Be((ProgramState.Off, true));

        await _sut.StartAsync(id);
        (Row(id).State, Row(id).Address).Should().Be((ProgramState.Starting, null));
        _programs.Starts.Should().ContainSingle().Which.Command.CommandLine.Should().Contain("npm run build_and_start");

        await Later(1);
        Row(id).State.Should().Be(ProgramState.Starting);
        _pages.Answering.Add(ToolkitPage);
        await Later(1);
        (Row(id).State, Row(id).Address).Should().Be((ProgramState.Running, ToolkitPage));
        states.Distinct().Should().Equal(ProgramState.Starting, ProgramState.Running);
        _log.Messages.Should().Contain("A program was started.");
        _log.NoMessageHolds("Trainer", _root);
    }

    // It trains, and answers nobody for a while.
    [Fact]
    public async Task OneThatHasAnsweredOnce_IsNotAskedAgain()
    {
        var id = await AddToolkit();
        _programs.Running.Add(id);
        _pages.Answering.Add(ToolkitPage);
        await _sut.LookAsync();
        _pages.Answering.Clear();
        var asked = _pages.Asked.Count;

        await Later(5);
        await _sut.LookAsync();
        (Row(id).State, _pages.Asked.Count).Should().Be((ProgramState.Running, asked));
    }

    [Fact]
    public async Task OneOfAnEarlierStudio_IsKnownAgain_WithItsPage()
    {
        var id = await AddComfy();
        _programs.Writes = "Downloading http://127.0.0.1:1/x\nTo see the GUI go to: http://0.0.0.0:8199\n";
        await _sut.StartAsync(id);
        _pages.Answering.Add("http://127.0.0.1:8199");

        using var later = New();
        await later.LookAsync();
        var row = later.Current.Rows.Single();
        (row.State, row.Address).Should().Be((ProgramState.Running, "http://127.0.0.1:8199"));
    }

    [Fact]
    public async Task SomethingElse_RunsAtOnce_BecauseNobodyKnowsAboutAPage()
    {
        var id = await _sut.AddAsync(new Installation("", "Mine", Folder("Mine", "a.bat"), InstallationKind.Other, "a.bat"));
        await _sut.StartAsync(id);
        (Row(id).State, Row(id).Address).Should().Be((ProgramState.Running, null));
    }

    [Fact]
    public async Task WhyItDidNotStart_IsSaid_UntilTheNextTry()
    {
        var id = await AddToolkit();
        _programs.StartError = new InstallationException("Windows did not start it: no.");
        await _sut.StartAsync(id);
        (Row(id).State, Row(id).Said).Should().Be((ProgramState.Off, "Windows did not start it: no."));

        _programs.StartError = null;
        await _sut.StartAsync(id);
        Row(id).Said.Should().BeNull();
    }

    [Theory]
    [InlineData(false, "It ended before its page was there.")]
    [InlineData(true, "It has ended.")]
    public async Task OneThatEndsByItself_SaysSo(bool hasAnswered, string sentence)
    {
        var id = await AddToolkit();
        await _sut.StartAsync(id);
        if (hasAnswered)
        {
            _pages.Answering.Add(ToolkitPage);
            await Later(1);
        }

        _programs.Running.Clear();
        _pages.Answering.Clear();
        await Later(5);
        (Row(id).State, Row(id).Said, Row(id).HasOutput, Row(id).CanStart).Should().Be((ProgramState.Off, sentence, true, true));
        _clock.Timers.Should().Be(0, "nothing runs any more");
    }

    [Fact]
    public async Task AStop_EndsIt_AndSaysNothing()
    {
        var id = await AddToolkit();
        await _sut.StartAsync(id);
        await _sut.StopAsync(id);
        (Row(id).State, Row(id).Said).Should().Be((ProgramState.Off, null));

        await _sut.StartAsync(id);
        _programs.CannotEnd = true;
        await _sut.StopAsync(id);
        (Row(id).State, Row(id).Said).Should().Be((ProgramState.Starting, "It could not be ended. Try again in a moment."));
    }

    // "In a moment" is over some time.
    [Fact]
    public async Task ThatItCouldNotBeEnded_IsSaidForAMoment()
    {
        var id = await AddComfy();
        await _sut.StartAsync(id);
        _programs.CannotEnd = true;
        await _sut.StopAsync(id);
        await Later(5);
        Row(id).Said.Should().Be("It could not be ended. Try again in a moment.");
        await Later(6);
        Row(id).Said.Should().BeNull();
    }

    // It listens for the network alone. Studio opens nothing but this PC's own address, and does not wait for ever.
    [Fact]
    public async Task OneWhosePageIsAtAnotherAddress_Runs_AndCannotBeOpened()
    {
        var id = await AddComfy();
        _programs.Writes = "To see the GUI go to: http://192.168.1.5:8188\n";
        await _sut.StartAsync(id);
        (Row(id).State, Row(id).Address, Row(id).Said).Should().Be((ProgramState.Running, null, "Its page is not at this PC's own address. What it writes says where it is."));
        _pages.Asked.Should().BeEmpty();

        // The first line was of something else in it.
        File.AppendAllText(_sut.OutputFileOf(id)!, "To see the GUI go to: http://127.0.0.1:8188\n");
        _pages.Answering.Add("http://127.0.0.1:8188");
        await Later(5);
        (Row(id).Address, Row(id).Said).Should().Be(("http://127.0.0.1:8188", null));
    }

    // Taken over from the old app when nobody could tell.
    [Fact]
    public async Task OneWithoutAScript_CannotBeStarted_AndSaysWhatToDo()
    {
        var id = await _sut.AddAsync(new Installation("", "Comfy", Folder("Comfy", "a.bat"), InstallationKind.ComfyUi, null));
        (Row(id).CanStart, Row(id).WhyNoStart).Should().Be((false, "Say first what it is started with: click “⚙”."));
        await _sut.ChangeAsync(id, "Comfy", InstallationKind.ComfyUi, "a.bat");
        Row(id).CanStart.Should().BeTrue();
    }

    // Its Python lies beside the folder.
    [Fact]
    public async Task ComfyUisOwnPackage_IsSeen_AlsoByItsInnerFolder()
    {
        Folder("P", "run_cpu.bat", @"python_embeded\x", @"ComfyUI\comfy\x");
        var id = await _sut.AddAsync(new Installation("", "Comfy", Path.Combine(_root, "P", "ComfyUI"), InstallationKind.ComfyUi, @"..\run_cpu.bat"));
        _programs.Elsewhere.Add(Path.Combine(_root, "P", "python_embeded"));
        await _sut.LookAsync();
        Row(id).State.Should().Be(ProgramState.Elsewhere);
    }

    [Fact]
    public async Task ManyClicks_StartOnce()
    {
        var id = await AddToolkit();
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _sut.StartAsync(id)));
        _programs.Starts.Should().ContainSingle();
    }

    // ---------- started elsewhere ----------

    [Fact]
    public async Task OneThatSomebodyElseStarted_IsSeen_AndNeverStopped()
    {
        var (toolkit, comfy) = (await AddToolkit(), await AddComfy());
        _pages.Answering.Add(ToolkitPage);
        _programs.Elsewhere.Add(Path.Combine(_root, "Comfy"));
        await _sut.LookAsync();

        (Row(toolkit).State, Row(toolkit).Address, Row(toolkit).CanStart).Should().Be((ProgramState.Elsewhere, ToolkitPage, false));
        (Row(comfy).State, Row(comfy).Address, Row(comfy).CanStart).Should().Be((ProgramState.Elsewhere, null, false));
        _clock.Timers.Should().Be(0);

        await _sut.StopAsync(toolkit);
        await _sut.StartAsync(toolkit);
        _programs.Starts.Should().BeEmpty();
        Row(toolkit).State.Should().Be(ProgramState.Elsewhere);
    }

    // Started by its own script since the last look: a second one could not have its port.
    [Fact]
    public async Task AToolkitThatAnswersByNow_IsNotStartedASecondTime()
    {
        var id = await AddToolkit();
        _pages.Answering.Add(ToolkitPage);
        await _sut.StartAsync(id);
        _programs.Starts.Should().BeEmpty();
        Row(id).State.Should().Be(ProgramState.Elsewhere);
    }

    [Fact]
    public async Task OnlyOneAiToolkit_CanRunAtATime()
    {
        var (first, second) = (await AddToolkit("A"), await AddToolkit("B"));
        await _sut.StartAsync(first);
        (Row(second).State, Row(second).CanStart).Should().Be((ProgramState.Off, false));
        Row(second).WhyNoStart.Should().Be("Another AI-Toolkit is running, and both use the same address.");

        _pages.Answering.Add(ToolkitPage);
        await _sut.LookAsync();
        await _sut.StartAsync(second);
        (Row(second).State, _programs.Starts.Count).Should().Be((ProgramState.Off, 1));
    }

    // ---------- a training in it, and what it writes ----------

    [Fact]
    public async Task WhetherItTrains_IsAskedOfItself()
    {
        var id = await AddToolkit();
        _programs.Running.Add(id);
        await _sut.LookAsync();
        (await _sut.TrainsAsync(id)).Should().BeFalse();
        _toolkit.Jobs.Add(FakeAiToolkit.Job("r", "x", ToolkitStatus.Running));
        (await _sut.TrainsAsync(id)).Should().BeTrue();
        _toolkit.Before = _ => throw new ToolkitException(ToolkitProblem.NotThere, "no");
        (await _sut.TrainsAsync(id)).Should().BeNull();
    }

    // Only of one this Studio has started itself: an earlier one's may be training, and too busy to answer.
    [Fact]
    public async Task OneThatHasJustBeenStarted_TrainsNothing_UntilItsPageIsThere()
    {
        var id = await AddToolkit();
        _toolkit.Before = _ => throw new ToolkitException(ToolkitProblem.NotThere, "no");
        await _sut.StartAsync(id);
        (await _sut.TrainsAsync(id)).Should().BeFalse();
        using var later = New();
        await later.LookAsync();
        (await later.TrainsAsync(id)).Should().BeNull();

        _pages.Answering.Add(ToolkitPage);
        await Later(1);
        (await _sut.TrainsAsync(id)).Should().BeNull();
    }

    [Fact]
    public async Task WhatItWrites_IsShownWithoutKeys_AndOnlyItsEndWhenItIsLong()
    {
        _log.Secrets.Register("geheimnis-1234");
        var id = await AddComfy();
        (await _sut.ReadOutputAsync(id)).Should().BeNull("it was never started");

        _programs.Writes = "\u001b[32mfirst\u001b[0m\nkey geheimnis-1234\n";
        await _sut.StartAsync(id);
        (await _sut.ReadOutputAsync(id))!.End.Should().BeEquivalentTo(new RunLogEnd("first" + Environment.NewLine + "key ***", 2, 2));

        File.WriteAllText(_sut.OutputFileOf(id)!, string.Concat(Enumerable.Range(0, 400_000).Select(i => $"line {i}\n")));
        var end = (await _sut.ReadOutputAsync(id))!.End;
        end.Text.Should().EndWith("line 399999");
        (end.Lines, end.IsWhole).Should().Be((1000, false));

        // Cut in the middle of a key, and not yet written to its end.
        File.WriteAllText(_sut.OutputFileOf(id)!, "x geheimnis-1234" + string.Concat(Enumerable.Repeat("\r\n0123456789", 24_999)) + "\r\n01\r\n" + "key geheimnis-12");
        end = (await _sut.ReadOutputAsync(id))!.End;
        end.Text.Should().EndWith("key ***").And.NotContain("eimnis");
        end.Text.Split(Environment.NewLine)[0].Should().Be("0123456789");

        // All of it one line.
        File.WriteAllText(_sut.OutputFileOf(id)!, new string('.', 400_000));
        (await _sut.ReadOutputAsync(id))!.End.Text.Length.Should().BeGreaterThan(200_000);

        (await _sut.ReadOutputAsync(@"..\x")).Should().BeNull();
        _sut.OutputFileOf(@"..\x").Should().BeNull();
    }

    // ---------- when a start has failed (#170, review round 2) ----------

    [Fact]
    public async Task WhatSomebodyElseStarted_LeavesNoFailureBehind()
    {
        var id = await AddComfy();
        await _sut.StartAsync(id);
        _programs.Running.Clear();
        await _sut.LookAsync();
        Row(id).HasFailed.Should().BeTrue();

        _programs.Elsewhere.Add(Path.Combine(_root, "Comfy"));
        await _sut.LookAsync();
        _programs.Elsewhere.Clear();
        await _sut.LookAsync();
        (Row(id).State, Row(id).HasFailed, Row(id).Said).Should().Be((ProgramState.Off, false, null));
    }

    // It trained for hours and was too busy to answer.
    [Fact]
    public async Task OneOfAnEarlierStudio_HasNotFailed_WhenItEnds()
    {
        var id = await AddToolkit();
        await _sut.StartAsync(id);
        using var next = New();
        await next.LookAsync();
        _programs.Running.Clear();
        await next.LookAsync();
        next.Current.Rows.Single().Should().BeEquivalentTo(new { State = ProgramState.Off, HasFailed = false, Said = "It has ended." });
    }

    // Nobody knows its page, so it never says "Starting".
    [Theory]
    [InlineData(3, true, "It ended right after its start.")]
    [InlineData(30, false, "It has ended.")]
    public async Task AnOwnScript_ThatEndsAtOnce_HasFailed(int seconds, bool hasFailed, string said)
    {
        var id = await _sut.AddAsync(new Installation("", "Own", Folder("Own", "go.bat"), InstallationKind.Other, "go.bat"));
        await _sut.StartAsync(id);
        _clock.Advance(TimeSpan.FromSeconds(seconds));
        await _sut.Settled;
        _programs.Running.Clear();
        await _sut.LookAsync();
        (Row(id).HasFailed, Row(id).Said).Should().Be((hasFailed, said));
    }

    // Another Studio has started it meanwhile: what it writes is its own.
    [Fact]
    public async Task AFileThatIsWritten_IsNotTakenAway()
    {
        var id = await AddComfy();
        await _sut.StartAsync(id);
        await _sut.StopAsync(id);
        Write(id, "of the other one\n");
        _programs.Running.Add(id);
        await _sut.StartAsync(id);
        (await _sut.ReadOutputAsync(id))!.End.Text.Should().Contain("of the other one");
    }

    // ---------- review round 3 of #170 ----------

    // By its own looks: every five seconds would be too seldom to tell.
    [Theory]
    [InlineData(4, true)]
    [InlineData(7, true)]
    [InlineData(9, true)]
    [InlineData(14, false)]
    public async Task WhetherAnOwnScriptEndedAtOnce_IsToldByStudiosOwnLooks(int seconds, bool hasFailed)
    {
        var id = await _sut.AddAsync(new Installation("", "Own", Folder("Own", "go.bat"), InstallationKind.Other, "go.bat"));
        await _sut.StartAsync(id);
        for (var i = 0; i < 20; i++)
        {
            if (i == seconds) _programs.Running.Clear();
            _clock.Advance(TimeSpan.FromSeconds(1));
            await _sut.Settled;
        }

        (Row(id).State, Row(id).HasFailed).Should().Be((ProgramState.Off, hasFailed));
    }

    [Fact]
    public async Task OneThatAnotherStudioStarts_HasNothingOfTheLastRun()
    {
        var id = await AddComfy();
        await _sut.StartAsync(id);
        _programs.Running.Clear();
        await _sut.LookAsync();
        Row(id).HasFailed.Should().BeTrue();

        _clock.Advance(TimeSpan.FromHours(3));
        _programs.Running.Add(id);
        await _sut.LookAsync();
        (Row(id).State, Row(id).Said, Row(id).HasFailed, Row(id).Start?.Seconds).Should().Be((ProgramState.Starting, null, false, null));
        _programs.Running.Clear();
        await _sut.LookAsync();
        (Row(id).Said, Row(id).HasFailed).Should().Be(("It has ended.", false));
    }

    // It does not change every second, so it is read out.
    [Fact]
    public async Task ASentenceDuringAStart_Stays()
    {
        var id = await AddComfy();
        await _sut.StartAsync(id);
        _programs.CannotEnd = true;
        await _sut.StopAsync(id);
        Row(id).Should().Match<InstallationRow>(r => r.State == ProgramState.Starting && r.Said != null);
    }
}
