using System.Diagnostics;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine.Running;
using DiffusionNexus.Studio.Engine.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Running;

public sealed class EngineProcessTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
    private readonly TestLog _log = new();
    private readonly List<FakeProgram> _programs = [];
    private readonly List<int> _ports = [];
    private readonly FakeComfy _comfy = new() { IsReady = true };
    private readonly EngineProcess _engine;
    private readonly EngineStart _start;
    private Exception? _notStarted;
    private Queue<int> _free = new([50123, 50124, 50125, 50126]);

    public EngineProcessTests()
    {
        _start = new EngineStart(_folder.File(@"Engine\ComfyUI\venv\Scripts\python.exe"), _folder.At("Engine", "ComfyUI"), _folder.At("Künstliche Bilder", "input"), 0, 1);
        _folder.File(@"Engine\ComfyUI\main.py");
        _engine = new EngineProcess(Start, port => { lock (_ports) _ports.Add(port); return _comfy; }, () => _free.Dequeue(), _clock, _log.For<EngineProcess>());
        _engine.Use(_start);
    }

    public void Dispose()
    {
        _engine.Dispose();
        _folder.Dispose();
    }

    private IRunningProgram Start(ProcessStartInfo info, Action<string> line)
    {
        if (_notStarted is { } why) throw why;
        var program = new FakeProgram(info, line, 4711 + _programs.Count);
        lock (_programs) _programs.Add(program);
        return program;
    }

    // Time goes on until it is so. The engine's own waiting is by this clock.
    private async Task Pass(Func<bool> until, string what)
    {
        for (var i = 0; i < 2000 && !until(); i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(2);
        }

        until().Should().BeTrue($"the test waited for {what}");
    }

    [Fact]
    public async Task Ten_who_need_it_at_once_start_it_once()
    {
        var clients = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => _engine.NeedAsync(default))).WaitAsync(Wait.Guard);

        clients.Should().OnlyContain(c => c == _comfy);
        _programs.Should().ContainSingle();
        (_engine.Power, _engine.ProcessId, _engine.Problem).Should().Be((EnginePower.On, 4711, null));
    }

    [Fact]
    public async Task It_is_started_with_full_paths_for_this_PC_only_and_with_its_own_input_folder()
    {
        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);

        var info = _programs.Single().Info;
        info.FileName.Should().Be(_start.Python);
        info.WorkingDirectory.Should().Be(_start.ComfyFolder);
        info.ArgumentList.Should().Equal(Path.Combine(_start.ComfyFolder, "main.py"), "--listen", "127.0.0.1", "--port", "50123", "--disable-auto-launch", "--input-directory", _start.InputFolder);
        info.Environment["PYTHONUTF8"].Should().Be("1");
        info.Environment["HF_HUB_USER_AGENT_ORIGIN"].Should().Be("diffusion-nexus-engine");
        info.Environment.Should().NotContainKey("CUDA_VISIBLE_DEVICES");
        _ports.Should().Equal(50123);
        File.Exists(Path.Combine(_start.InputFolder, "studio-test.png")).Should().BeTrue();
    }

    [Fact]
    public async Task With_several_cards_it_is_told_which_one()
    {
        _engine.Use(_start with { CardIndex = 1, CardCount = 2 });
        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);

        _programs.Single().Info.Environment["CUDA_DEVICE_ORDER"].Should().Be("PCI_BUS_ID");
        _programs.Single().Info.Environment["CUDA_VISIBLE_DEVICES"].Should().Be("1");
    }

    [Fact]
    public async Task The_port_of_the_users_own_ComfyUI_is_never_taken()
    {
        _free = new([8188, 50200]);
        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);

        _ports.Should().Equal(50200);
    }

    [Fact]
    public async Task Pictures_of_an_earlier_run_are_gone_after_a_start()
    {
        var old = Path.Combine(_start.InputFolder, "studio-1.png");
        Directory.CreateDirectory(_start.InputFolder);
        File.WriteAllText(old, "");

        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);

        File.Exists(old).Should().BeFalse();
    }

    [Fact]
    public async Task It_is_ready_when_it_answers_and_the_log_says_how_long_it_took()
    {
        _comfy.IsReady = false;
        var need = _engine.NeedAsync(default);
        await Wait.Until(() => _programs.Count == 1, "the program");
        for (var i = 0; i < 10; i++) { _clock.Advance(TimeSpan.FromSeconds(1)); await Task.Delay(5); }
        need.IsCompleted.Should().BeFalse();
        _engine.Power.Should().Be(EnginePower.Starting);

        _comfy.IsReady = true;
        await Pass(() => need.IsCompleted, "the answer");

        await need;
        _log.Line("Starting the engine: started").Level.Should().Be(LineLevel.Info);
        var line = _log.Line("Starting the engine: done in*");
        line.Level.Should().Be(LineLevel.Info);
        line.Detail.Should().Contain("http://127.0.0.1:50123").And.Contain("4711").And.Contain(_start.ComfyFolder);
        _log.NoMessageHolds(_folder.Path, "4711");
    }

    [Fact]
    public async Task A_PC_that_slept_while_it_was_starting_has_not_waited_for_it()
    {
        _comfy.IsReady = false;
        var need = _engine.NeedAsync(default);
        await Wait.Until(() => _programs.Count == 1, "the program");
        for (var i = 0; i < 5; i++)
        {
            _clock.Advance(TimeSpan.FromHours(1));
            await Task.Delay(20);
        }

        (_engine.Power, _programs[0].WasEnded).Should().Be((EnginePower.Starting, false));
        _engine.Running.Should().BeNull();

        _comfy.IsReady = true;
        await Pass(() => need.IsCompleted, "the answer");
        (await need).Should().Be(_comfy);
        _engine.Running.Should().Be(_comfy);
    }

    [Fact]
    public async Task No_answer_for_two_minutes_is_a_failure_with_what_it_printed_last()
    {
        _comfy.IsReady = false;
        var need = _engine.NeedAsync(default);
        await Wait.Until(() => _programs.Count == 1, "the program");
        for (var i = 1; i <= 60; i++) _programs[0].Print($"line {i}");

        await Pass(() => need.IsCompleted, "the failure");

        (await need.Invoking(n => n).Should().ThrowAsync<EngineProblemException>()).WithMessage("The engine did not start: it gave no answer for 2 minutes.");
        _programs[0].WasEnded.Should().BeTrue();
        (_engine.Power, _engine.ProcessId).Should().Be((EnginePower.Off, null));
        _engine.Problem.Should().Be("The engine did not start: it gave no answer for 2 minutes.");
        var line = _log.Line("Starting the engine: failed after 2 min * (it did not answer)");
        line.Level.Should().Be(LineLevel.Error);
        line.Detail.Should().Contain("line 60").And.Contain("line 11").And.NotContain("line 10\n");
        _engine.LastLines.Should().EndWith("line 60");
    }

    [Fact]
    public async Task One_that_ends_while_it_starts_has_failed_at_once()
    {
        _comfy.IsReady = false;
        var need = _engine.NeedAsync(default);
        await Wait.Until(() => _programs.Count == 1, "the program");
        _programs[0].Print("ModuleNotFoundError: No module named 'torch'");

        _programs[0].Exit(1);

        // The clock stands still: nothing waits for the two minutes.
        (await need.Invoking(n => n.WaitAsync(Wait.Guard)).Should().ThrowAsync<EngineProblemException>()).WithMessage("The engine did not start: it ended by itself.")
            .Which.Detail.Should().Contain("code 1").And.Contain("No module named 'torch'");
        _log.Line("Starting the engine: failed after * (it ended by itself, code 1)").Detail.Should().Contain("No module named 'torch'");
        _engine.Power.Should().Be(EnginePower.Off);
    }

    [Fact]
    public async Task After_a_failure_it_can_be_started_again()
    {
        _comfy.IsReady = false;
        var need = _engine.NeedAsync(default);
        await Wait.Until(() => _programs.Count == 1, "the program");
        _programs[0].Exit(1);
        await need.Invoking(n => n.WaitAsync(Wait.Guard)).Should().ThrowAsync<EngineProblemException>();

        _comfy.IsReady = true;
        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);

        (_engine.Power, _engine.Problem).Should().Be((EnginePower.On, null));
        _programs.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_stop_during_a_start_ends_it_and_is_no_error()
    {
        _comfy.IsReady = false;
        var waiting = new[] { _engine.NeedAsync(default), _engine.NeedAsync(default) };
        await Wait.Until(() => _programs.Count == 1, "the program");

        await _engine.StopAsync(StopReason.ByUser).WaitAsync(Wait.Guard);

        foreach (var one in waiting) await one.Invoking(n => n.WaitAsync(Wait.Guard)).Should().ThrowAsync<OperationCanceledException>();
        _programs[0].WasEnded.Should().BeTrue();
        (_engine.Power, _engine.Problem).Should().Be((EnginePower.Off, null));
        _log.Line("Starting the engine: stopped after*");
        _log.Log.Lines.Should().NotContain(l => l.Level == LineLevel.Error);
    }

    [Fact]
    public async Task A_stop_in_the_very_first_moment_leaves_nothing_running()
    {
        // Whoever hears of the start stops it: before the program is there, or just when it is.
        Task? stopping = null;
        _engine.Changed += () => { if (_engine.Power == EnginePower.Starting) stopping ??= _engine.StopAsync(StopReason.ByUser); };

        await _engine.Invoking(e => e.NeedAsync(default).WaitAsync(Wait.Guard)).Should().ThrowAsync<OperationCanceledException>();
        await stopping!.WaitAsync(Wait.Guard);

        _engine.Power.Should().Be(EnginePower.Off);
        _programs.Where(p => !p.WasEnded).Should().BeEmpty();
        _log.Line("Starting the engine: stopped after*");
    }

    [Fact]
    public async Task Whoever_stops_waiting_does_not_stop_the_start_for_the_others()
    {
        _comfy.IsReady = false;
        using var stop = new CancellationTokenSource();
        var (gone, stays) = (_engine.NeedAsync(stop.Token), _engine.NeedAsync(default));
        await Wait.Until(() => _programs.Count == 1, "the program");

        stop.Cancel();
        await gone.Invoking(n => n.WaitAsync(Wait.Guard)).Should().ThrowAsync<OperationCanceledException>();
        _comfy.IsReady = true;
        await Pass(() => stays.IsCompleted, "the others' start");

        (await stays).Should().Be(_comfy);
    }

    [Fact]
    public async Task One_that_ends_by_itself_is_off_and_the_log_says_why()
    {
        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);
        _programs[0].Print("CUDA out of memory");

        _programs[0].Exit(3);
        await Wait.Until(() => _engine.Power == EnginePower.Off, "the end");

        await Wait.Until(() => _log.Messages.Contains("The engine ended by itself"), "the log to say it");
        var line = _log.Line("The engine ended by itself");
        line.Level.Should().Be(LineLevel.Warning);
        line.Detail.Should().Contain("code 3").And.Contain("CUDA out of memory");
        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);
        _programs.Should().HaveCount(2);
    }

    // Review of #178: the captions look for its end for two seconds, and two pictures got none.
    [Fact]
    public async Task One_whose_output_is_still_held_is_off_at_once_and_its_last_lines_are_waited_for()
    {
        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);
        _programs[0].Holds = new TaskCompletionSource();

        _programs[0].Exit(3);
        await Wait.Until(() => _engine.Power == EnginePower.Off, "the end");
        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);
        _programs[0].Print("CUDA out of memory");
        _log.Messages.Should().NotContain("The engine ended by itself");
        _programs[0].Holds!.SetResult();

        await Wait.Until(() => _log.Messages.Contains("The engine ended by itself"), "the log to say it");
        _log.Line("The engine ended by itself").Detail.Should().Contain("CUDA out of memory");
        _engine.Power.Should().Be(EnginePower.On);
    }

    // An environment's python.exe starts the real one, which has the same output and ends a moment later. Until then it holds files of the engine's folder.
    [Fact]
    public async Task A_stop_waits_for_what_it_has_started_too()
    {
        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);
        var holds = _programs[0].Holds = new TaskCompletionSource();

        var stop = _engine.StopAsync(StopReason.Uninstall);
        await Wait.Until(() => _programs[0].Exited.IsCompleted, "the program to end");
        await Task.Delay(100);
        (stop.IsCompleted, _engine.Power).Should().Be((false, EnginePower.Stopping));
        holds.SetResult();

        await stop.WaitAsync(Wait.Guard);
        _engine.Power.Should().Be(EnginePower.Off);
    }

    [Fact]
    public async Task One_that_ends_while_it_starts_says_why_also_when_that_comes_late()
    {
        _comfy.IsReady = false;
        var need = _engine.NeedAsync(default);
        await Wait.Until(() => _programs.Count == 1, "the program");
        _programs[0].Holds = new TaskCompletionSource();
        _programs[0].Exit(1);
        await Task.Delay(200); // Whoever does not wait has looked by then.
        _programs[0].Print("ModuleNotFoundError: No module named 'torch'");
        _programs[0].Holds!.SetResult();

        (await need.Invoking(n => n.WaitAsync(Wait.Guard)).Should().ThrowAsync<EngineProblemException>()).Which.Detail.Should().Contain("No module named 'torch'");
    }

    [Fact]
    public async Task A_stop_counts_also_while_a_failed_start_is_heard_out()
    {
        _comfy.IsReady = false;
        var need = _engine.NeedAsync(default);
        await Wait.Until(() => _programs.Count == 1, "the program");
        var holds = _programs[0].Holds = new TaskCompletionSource();
        _programs[0].Exit(1);
        await Task.Delay(200);
        var stop = _engine.StopAsync(StopReason.ByUser);
        holds.SetResult();

        await stop.WaitAsync(Wait.Guard);
        await need.Invoking(n => n.WaitAsync(Wait.Guard)).Should().ThrowAsync<OperationCanceledException>();
        (_engine.Power, _engine.Problem).Should().Be((EnginePower.Off, null));
    }

    [Fact]
    public async Task It_stops_ten_minutes_after_the_last_work_and_not_while_there_is_some()
    {
        var (first, second) = (_engine.Work(), _engine.Work());
        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);
        first.Dispose();
        first.Dispose();
        _clock.Advance(TimeSpan.FromHours(1));
        _engine.Power.Should().Be(EnginePower.On);

        second.Dispose();
        _clock.Advance(TimeSpan.FromMinutes(9));
        _engine.Power.Should().Be(EnginePower.On);
        using (_engine.Work())
        {
            _clock.Advance(TimeSpan.FromMinutes(9));
        }

        _clock.Advance(TimeSpan.FromMinutes(9));
        _engine.Power.Should().Be(EnginePower.On);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await Wait.Until(() => _engine.Power == EnginePower.Off, "the stop");
        _log.Line("The engine was stopped (nothing to do for 10 minutes)").Level.Should().Be(LineLevel.Info);
        _programs[0].WasEnded.Should().BeTrue();
    }

    [Fact]
    public async Task One_that_nobody_worked_with_stops_as_well()
    {
        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);

        _clock.Advance(TimeSpan.FromMinutes(10));

        await Wait.Until(() => _engine.Power == EnginePower.Off, "the stop");
    }

    [Fact]
    public async Task Needed_while_it_is_being_stopped_it_starts_again_afterwards()
    {
        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);
        _programs[0].Clings = true;
        var stopping = _engine.StopAsync(StopReason.ByUser);
        _engine.Power.Should().Be(EnginePower.Stopping);
        var need = _engine.NeedAsync(default);
        await Task.Delay(20);
        _programs.Should().ContainSingle();

        _programs[0].Exit(0);

        await stopping.WaitAsync(Wait.Guard);
        await need.WaitAsync(Wait.Guard);
        _programs.Should().HaveCount(2);
        _log.Line("The engine was stopped (by the user)").Detail.Should().Contain("4711");
    }

    [Fact]
    public async Task One_that_does_not_let_go_does_not_keep_Studio_waiting()
    {
        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);
        _programs[0].Clings = true;

        var stopping = _engine.StopAsync(StopReason.AppEnd);
        await Pass(() => stopping.IsCompleted, "the stop");

        _engine.Power.Should().Be(EnginePower.Off);
    }

    [Fact]
    public async Task A_folder_that_is_gone_is_said_at_once()
    {
        Directory.Delete(_folder.At("Engine"), true);

        (await _engine.Invoking(e => e.NeedAsync(default).WaitAsync(Wait.Guard)).Should().ThrowAsync<EngineProblemException>())
            .WithMessage("The engine's folder is not there any more.");

        _programs.Should().BeEmpty();
        _engine.Power.Should().Be(EnginePower.Off);
        _log.Line("Starting the engine: failed after * (its folder is gone)").Detail.Should().Contain(_start.ComfyFolder);
    }

    [Fact]
    public async Task Without_an_engine_there_is_nothing_to_start()
    {
        _engine.Use(null);

        (await _engine.Invoking(e => e.NeedAsync(default)).Should().ThrowAsync<EngineProblemException>()).WithMessage("The engine is not installed.");
        await _engine.StopAsync(StopReason.ByUser);
    }

    [Fact]
    public async Task Whoever_wants_to_delete_it_can_ask_whether_somebody_works_with_it()
    {
        var told = 0;
        _engine.Changed += () => told++;
        var first = _engine.Work();
        var second = _engine.Work();
        first.Dispose();
        first.Dispose();
        (_engine.HasWork, told).Should().Be((true, 0), "the second one still does");

        second.Dispose();

        (_engine.HasWork, told).Should().Be((false, 1), "a page may be saying that it is at work");
        await _engine.StopAsync(StopReason.ByUser);
    }

    [Fact]
    public async Task A_start_that_failed_says_that_its_error_is_written()
    {
        File.Delete(_start.Python);

        var why = await FluentActions.Awaiting(() => _engine.NeedAsync(default)).Should().ThrowAsync<EngineProblemException>();

        why.Which.IsInLog.Should().BeTrue();
        _log.Log.Lines.Should().ContainSingle(l => l.Level == LineLevel.Error);
    }

    // A virus scanner. The installation has a log of its own, and there nobody else says why (#131).
    [Fact]
    public async Task A_program_that_Windows_does_not_start_says_why_to_whoever_needs_it()
    {
        _notStarted = new System.ComponentModel.Win32Exception(5, "Access is denied.");

        var why = await FluentActions.Awaiting(() => _engine.NeedAsync(default).WaitAsync(Wait.Guard)).Should().ThrowAsync<EngineProblemException>();

        (why.Which.Message, why.Which.Detail).Should().Be(("The engine did not start. The Console says why.", "Access is denied."));
    }

    [Fact]
    public async Task Why_it_was_stopped_is_known_until_it_is_started_again()
    {
        await _engine.NeedAsync(default);
        _engine.StoppedFor.Should().BeNull();

        await _engine.StopAsync(StopReason.ByUser);
        _engine.StoppedFor.Should().Be(StopReason.ByUser);

        await _engine.NeedAsync(default);
        _engine.StoppedFor.Should().BeNull();
        _programs[1].Exit(3);
        await Wait.Until(() => _engine.Power == EnginePower.Off, "its end");
        _engine.StoppedFor.Should().BeNull("nobody stopped it");
    }

    [Fact]
    public async Task Whoever_draws_it_hears_of_every_change()
    {
        var seen = new List<EnginePower>();
        _engine.Changed += () => { lock (seen) seen.Add(_engine.Power); };

        // Who is told asks for the state a moment later, and by then it may be the next one: so one after the other.
        _comfy.IsReady = false;
        var need = _engine.NeedAsync(default);
        await Wait.Until(() => Has(EnginePower.Starting), "it to be told that it starts");
        _comfy.IsReady = true;
        await Pass(() => need.IsCompleted, "the start");
        await need;
        await Wait.Until(() => Has(EnginePower.On), "it to be told that it is on");
        await _engine.StopAsync(StopReason.ByUser).WaitAsync(Wait.Guard);
        await Wait.Until(() => Has(EnginePower.Off), "it to be told that it is off");

        lock (seen) seen.Should().ContainInOrder(EnginePower.Starting, EnginePower.On, EnginePower.Stopping, EnginePower.Off);

        bool Has(EnginePower power)
        {
            lock (seen) return seen.Contains(power);
        }
    }

    [Fact]
    public async Task What_it_prints_is_in_the_log_for_finding_a_fault()
    {
        await _engine.NeedAsync(default).WaitAsync(Wait.Guard);
        _programs[0].Print("got prompt");
        _programs[0].Print("Prompt executed in 4.0 seconds");

        _clock.Advance(TimeSpan.FromSeconds(2));

        var line = _log.Line("The engine wrote 2 lines");
        line.Level.Should().Be(LineLevel.Debug);
        line.Detail.Should().Contain("got prompt");
    }
}
