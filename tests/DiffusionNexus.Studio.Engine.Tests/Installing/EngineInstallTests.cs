using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Running;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Installing;

public sealed class EngineInstallTests : IDisposable
{
    private static readonly string[] StepNames =
    [
        "Checking this PC", "Fetching ComfyUI", "Setting up Python", "Installing PyTorch", "Installing the parts that write captions", "Getting the caption model",
        "Trying the engine out"
    ];

    private readonly EngineBench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task Seven_steps_in_their_order_make_an_engine_that_is_ready()
    {
        var seen = new List<int>();
        _bench.Host.Changed += () =>
        {
            if (_bench.Host.Current.Install is not { } now) return;
            lock (seen)
            {
                if (seen.LastOrDefault() != now.Step) seen.Add(now.Step);
            }
        };

        var state = await _bench.InstalledAsync();

        seen.Should().Equal(1, 2, 3, 4, 5, 6, 7);
        (state.Stage, state.Problem, state.Install).Should().Be((EngineStage.Ready, null, null));
        var installed = state.Installed!;
        (installed.Folder, installed.ComfyVersion, installed.ModelName, installed.ModelIsThere).Should().Be((_bench.Engine, "0.42.0", "Qwen3-VL-8B.Q8_0", true));
        installed.Bytes.Should().BePositive();
        _bench.Settings.Settings.EngineFolder.Should().Be(_bench.Engine);
        _bench.Sdk.Installs.Should().Equal(_bench.Engine);
        _bench.Note.End.Should().Be(NoteEnd.Done);
        _bench.Process.Start.Should().Be(new EngineStart(Path.Combine(_bench.Comfy, "venv", "Scripts", "python.exe"), _bench.Comfy, _bench.Folder.At("input"), 0, 1));
    }

    // They share pip's cache and the setup programs of Windows (#190).
    [Fact]
    public async Task It_waits_while_a_program_is_being_installed()
    {
        var program = await _bench.Turn.TakeAsync("AI-Toolkit", null, default);
        await _bench.InstallAsync();
        await Wait.Until(() => _bench.Host.Current.Install?.WaitsFor == "AI-Toolkit", "the engine to wait");
        _bench.Sdk.Installs.Should().BeEmpty();

        program.Dispose();

        (await _bench.EndedAsync()).Stage.Should().Be(EngineStage.Ready);
        (await _bench.Turn.TakeAsync("next", _ => throw new InvalidOperationException("the engine has given its turn back"), default)).Dispose();
    }

    [Fact]
    public async Task The_log_tells_every_step_with_its_time()
    {
        await _bench.InstalledAsync();

        _bench.Log.Line("Installing the engine: started").Detail.Should().Contain(_bench.Engine).And.Contain("catalog v11 (0123456)");
        foreach (var name in StepNames)
        {
            _bench.Log.Line($"{name}: started").Level.Should().Be(LineLevel.Info, name);
            _bench.Log.Line($"{name}: done in *").Level.Should().Be(LineLevel.Info, name);
        }

        _bench.Log.Line("Checking this PC: done in * (the graphics card has 32 GB, 105.0 GB of the disk are free)").Detail.Should().Contain("RTX 5090").And.Contain("617.14");
        _bench.Log.Line("Trying the engine out: done in * (a test caption of 7 words)").Detail.Should().Contain("A red house under a yellow sun.");
        _bench.Log.Line("Installing the engine: done in *").Level.Should().Be(LineLevel.Info);
        _bench.Log.Line("The installer wrote * lines").Level.Should().Be(LineLevel.Debug);
        _bench.Log.NoMessageHolds(_bench.Folder.Path, "RTX", "Qwen", "red house");
        _bench.Log.Log.Lines.Should().NotContain(l => l.Level >= LineLevel.Warning);
    }

    [Fact]
    public async Task While_it_runs_the_step_and_the_download_can_be_followed()
    {
        var gate = new TaskCompletionSource();
        _bench.Model.While = async (progress, ct) =>
        {
            progress(3L << 30, FakeModel.Size);
            await gate.Task.WaitAsync(ct);
        };

        await _bench.InstallAsync();
        await Wait.Until(() => _bench.Host.Current.Install is { Step: 6, BytesDone: > 0 }, "the download");

        var state = _bench.Host.Current;
        state.Stage.Should().Be(EngineStage.Installing);
        (state.Install!.BytesDone, state.Install.BytesOfAll).Should().Be((3L << 30, FakeModel.Size));
        state.Install.Took.Take(5).Should().NotContainNulls();
        gate.SetResult();
        (await _bench.EndedAsync()).Stage.Should().Be(EngineStage.Ready);
    }

    [Theory]
    [InlineData(InstallationStep.GitSetup, 2, "ComfyUI could not be fetched. The Console says why.")]
    [InlineData(InstallationStep.CloneMainRepository, 2, "ComfyUI could not be fetched. The Console says why.")]
    [InlineData(InstallationStep.CreateVirtualEnvironment, 3, "Python could not be set up. The Console says why.")]
    [InlineData(InstallationStep.InstallTorch, 4, "PyTorch could not be installed. The Console says why.")]
    [InlineData(InstallationStep.InstallRequirements, 5, "The parts that write captions could not be installed. The Console says why.")]
    public async Task A_step_that_fails_is_one_error_that_names_the_step(InstallationStep at, int step, string sentence)
    {
        _bench.Sdk.Fails = (at, "No matching distribution found for torch==2.11.0+cu130");

        var state = await _bench.InstalledAsync();

        (state.Stage, state.Problem, state.Install!.Step).Should().Be((EngineStage.Stopped, sentence, step));
        (_bench.Note.Step, _bench.Note.End).Should().Be((step, NoteEnd.Failed));
        var line = _bench.Log.Log.Lines.Should().ContainSingle(l => l.Level == LineLevel.Error).Subject;
        line.Message.Should().StartWith("Installing the engine: failed after ").And.EndWith($"(at step {step} of 7)");
        line.Detail.Should().Contain("No matching distribution").And.Contain($"at {at}");
        _bench.Model.Fetches.Should().Be(0);
    }

    [Fact]
    public async Task The_SDKs_success_is_not_enough_when_llama_failed()
    {
        _bench.Sdk.Rows.Add(new() { PlannedOperation = "Installing LlamaCpp", Category = InstallReportCategory.Step, Outcome = InstallReportOutcome.Failed, Comment = "404", IsWarning = true });

        var state = await _bench.InstalledAsync();

        (state.Stage, state.Install!.Step).Should().Be((EngineStage.Stopped, 5));
        _bench.Log.Line("Installing the engine: failed after * (at step 5 of 7)").Detail.Should().Contain("404");
        _bench.Process.Starts.Should().Be(0);
    }

    [Fact]
    public async Task Nor_when_the_node_pack_failed()
    {
        _bench.Sdk.Rows.Add(new() { PlannedOperation = "Installing custom node x", Category = InstallReportCategory.CustomNode, Outcome = InstallReportOutcome.Failed, Comment = "no network" });

        (await _bench.InstalledAsync()).Install!.Step.Should().Be(5);
    }

    [Fact]
    public async Task Nor_when_the_engine_does_not_know_a_node()
    {
        _bench.Process.Comfy.Nodes.Remove("SimpleQwenUnload");

        var state = await _bench.InstalledAsync();

        (state.Stage, state.Install!.Step).Should().Be((EngineStage.Stopped, 5));
        _bench.Log.Line("Installing the engine: failed after * (at step 5 of 7)").Detail.Should().Contain("SimpleQwenUnload").And.Contain("the last line");
        _bench.Model.Fetches.Should().Be(0, "9 GB are not fetched for an engine that does not work");
        _bench.Process.Power.Should().Be(EnginePower.Off);
    }

    [Fact]
    public async Task An_engine_that_does_not_start_is_not_told_twice_as_an_error()
    {
        _bench.Process.Fails = "The engine did not start: it ended by itself.";

        var state = await _bench.InstalledAsync();

        (state.Stage, state.Install!.Step, state.Problem).Should().Be((EngineStage.Stopped, 5, "The engine did not start: it ended by itself."));

        // The error is the start's own line, and the stand-in writes none.
        _bench.Log.Log.Lines.Should().NotContain(l => l.Level == LineLevel.Error);
        _bench.Log.Line("Installing the engine: stopped after * (at step 5 of 7)").Level.Should().Be(LineLevel.Warning);
    }

    [Theory]
    [InlineData("Installing Triton", "Triton could not be installed; captions do not need it")]
    [InlineData("Installing SageAttention", "SageAttention could not be installed; captions do not need it")]
    [InlineData("Checking the Visual C++ runtime", "The Visual C++ runtime could not be installed; the test caption shows whether it is missed")]
    public async Task What_captions_do_not_need_is_a_warning(string operation, string message)
    {
        _bench.Sdk.Rows.Add(new() { PlannedOperation = operation, Category = InstallReportCategory.Step, Outcome = InstallReportOutcome.Failed, Comment = "no wheel", IsWarning = true });

        (await _bench.InstalledAsync()).Stage.Should().Be(EngineStage.Ready);

        var line = _bench.Log.Line(message);
        (line.Level, line.Detail).Should().Be((LineLevel.Warning, "no wheel"));
    }

    /// <summary>The SDK's report names its steps by texts. When a new SDK changes one, this fails, and not the user's installation.</summary>
    [Fact]
    public void The_SDK_names_its_steps_as_Studio_reads_them()
    {
        var name = typeof(DiffusionNexus.Installer.SDK.Services.Installation.InstallationPipeline).GetMethod(
            "GetStepDisplayName", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

        foreach (var (step, text) in Engine.Programs.ProgramSteps.Reported) name.Invoke(null, [step]).Should().Be(text);
    }

    [Fact]
    public async Task A_model_that_does_not_arrive_stops_it_at_step_6()
    {
        _bench.Model.While = (_, _) => throw new EngineProblemException("The caption model could not be downloaded. The Downloads panel says why.") { IsInLog = true };

        var state = await _bench.InstalledAsync();

        (state.Install!.Step, state.Problem).Should().Be((6, "The caption model could not be downloaded. The Downloads panel says why."));
    }

    [Theory]
    [InlineData("…", null)]
    [InlineData("❌ Inference failed: Failed to load model", null)]
    [InlineData(null, "SimpleQwenVLggufV2: CUDA error")]
    public async Task Only_a_caption_with_words_in_it_makes_it_an_engine(string? text, string? error)
    {
        _bench.Process.Comfy.Answer = (_, workflow) => IsUnload(workflow) ? new ComfyAnswer("", null) : new ComfyAnswer(text, error);

        var state = await _bench.InstalledAsync();

        (state.Stage, state.Install!.Step, state.Problem).Should().Be((EngineStage.Stopped, 7, "The engine is there, but its test caption did not work. The Console says why."));
        (_bench.Note.Step, _bench.Note.FailedTests).Should().Be((7, 1));

        // It is stopped next. A model that hangs would hold up another job for five more minutes.
        _bench.Process.Comfy.Queued.Select(q => IsUnload(q.Workflow)).Should().Equal(false);
    }

    // It would work, only slowly: a card that is always this full must not be locked out.
    [Fact]
    public async Task On_a_card_that_is_nearly_full_the_test_caption_is_tried_all_the_same_and_the_page_knows()
    {
        _bench.Memory.Answer = new CardMemory(1L << 30, [new MemoryUser("UnrealEditor", 26L << 30)]);
        List<(int Step, bool IsFull)> seen = [];
        _bench.Host.Changed += () =>
        {
            if (_bench.Host.Current.Install is { } install) lock (seen) seen.Add((install.Step, install.CardIsFull));
        };

        (await _bench.InstalledAsync()).Stage.Should().Be(EngineStage.Ready);

        seen.Should().Contain((7, true)).And.NotContain(s => s.Step < 7 && s.IsFull);
        var line = _bench.Log.Line("The graphics card is nearly full (1.0 GB free, about 1.5 GB needed)");
        (line.Level, line.Detail).Should().Be((LineLevel.Warning, "UnrealEditor: 26.0 GB"));
    }

    [Fact]
    public async Task After_the_test_caption_the_card_is_free_again()
    {
        await _bench.InstalledAsync();

        _bench.Process.Comfy.Queued.Select(q => IsUnload(q.Workflow)).Should().Equal(false, true);
        _bench.Process.Works.Should().Be(0);
    }

    // A request that got no answer in time ends as a cancel, although nobody cancelled anything. The caption was right all the same.
    [Fact]
    public async Task A_model_that_does_not_leave_the_card_in_time_does_not_spoil_the_installation()
    {
        _bench.Process.Comfy.Answer = (_, workflow) => IsUnload(workflow) ? throw new TaskCanceledException("HttpClient.Timeout") : new ComfyAnswer("A red house.", null);

        (await _bench.InstalledAsync()).Stage.Should().Be(EngineStage.Ready);
    }

    [Theory]
    [InlineData(InstallationStep.CloneMainRepository, 2)]
    [InlineData(InstallationStep.InstallTorch, 4)]
    [InlineData(InstallationStep.PostInstall, 5)]
    public async Task A_stop_ends_the_step_under_way(InstallationStep at, int step)
    {
        var reached = new TaskCompletionSource();
        _bench.Sdk.At = async (now, _, ct) =>
        {
            if (now != at) return;
            reached.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
        };
        await _bench.InstallAsync();
        await reached.Task.WaitAsync(Wait.Guard);
        var wasSaid = false;
        _bench.Host.Changed += () => wasSaid |= _bench.Host.Current is { Stage: EngineStage.Installing, Install.IsStopping: true };

        _bench.Host.StopInstalling();

        wasSaid.Should().BeTrue();
        var state = await _bench.EndedAsync();
        (state.Stage, state.Problem, state.Install!.Step).Should().Be((EngineStage.Stopped, "The installation was stopped.", step));
        (_bench.Note.Step, _bench.Note.End).Should().Be((step, NoteEnd.Stopped));
        _bench.Log.Line($"Installing the engine: stopped after * (at step {step} of 7)").Level.Should().Be(LineLevel.Info);
        _bench.Log.Log.Lines.Should().NotContain(l => l.Level == LineLevel.Error);
    }

    [Fact]
    public async Task A_stop_while_the_engine_starts_ends_that_as_well()
    {
        _bench.Process.Gate = new TaskCompletionSource();
        await _bench.InstallAsync();
        await Wait.Until(() => _bench.Process.Power == EnginePower.Starting, "the start");

        _bench.Host.StopInstalling();

        (await _bench.EndedAsync()).Install!.Step.Should().Be(5);
        _bench.Process.Power.Should().Be(EnginePower.Off);
    }

    [Fact]
    public async Task A_check_that_fails_installs_nothing()
    {
        var offer = await _bench.Host.OfferAsync(null);
        _bench.Space.Answer = _ => 1L << 30;

        _bench.Host.Install(offer);

        var state = await _bench.EndedAsync();
        (state.Stage, state.Install!.Step).Should().Be((EngineStage.Stopped, 1));
        state.Problem.Should().StartWith("There is not enough space on ");
        _bench.Sdk.Installs.Should().BeEmpty();
    }

    [Fact]
    public async Task Two_installations_at_once_are_one()
    {
        var offer = await _bench.Host.OfferAsync(null);

        _bench.Host.Install(offer);
        _bench.Host.Install(offer);
        await _bench.EndedAsync();

        _bench.Sdk.Installs.Should().ContainSingle();
    }

    private static bool IsUnload(System.Text.Json.Nodes.JsonObject workflow) => workflow.Any(n => (string?)n.Value!["class_type"] == "SimpleQwenUnload");
}
