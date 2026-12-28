using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Running;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Installing;

/// <summary>"Try again" never builds on something half finished: the table of the design, and what of it is on the disk.</summary>
public sealed class TryAgainTests : IDisposable
{
    private readonly EngineBench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Theory]
    [InlineData(1, false, 0, 1, false, false)]
    [InlineData(2, false, 0, 2, true, true)]
    [InlineData(2, true, 0, 2, true, false)]
    [InlineData(3, true, 0, 2, true, false)]
    [InlineData(4, true, 0, 2, true, false)]
    [InlineData(5, true, 0, 2, true, false)]
    [InlineData(6, true, 0, 6, false, false)]
    [InlineData(7, true, 1, 7, false, false)]
    [InlineData(7, true, 0, 7, false, false)]
    [InlineData(7, true, 2, 2, true, false)]
    public void What_is_done_again_depends_on_where_it_ended(int step, bool hasComfy, int failedTests, int from, bool removeParts, bool removeComfy) =>
        RetryPlan.Of(new EngineNote { Step = step, HasComfy = hasComfy, FailedTests = failedTests }).Should().Be(new RetryPlan(from, removeParts, removeComfy));

    [Fact]
    public async Task Half_a_ComfyUI_is_removed_before_the_next_try()
    {
        // The clone was interrupted: git has made the folder, and the SDK would take it for a finished one.
        _bench.Sdk.At = (step, root, _) =>
        {
            if (step == InstallationStep.CloneMainRepository) _bench.Folder.File(@"DiffusionNexusEngine\ComfyUI\.git\half");
            return Task.CompletedTask;
        };
        _bench.Sdk.Fails = (InstallationStep.CloneMainRepository, "the connection was lost");
        (await _bench.InstalledAsync()).Install!.Step.Should().Be(2);

        await TryAgainAsync();

        _bench.Sdk.FoundAtStart[1].Should().BeEmpty();
        _bench.Host.Current.Stage.Should().Be(EngineStage.Ready);
    }

    [Fact]
    public async Task A_broken_environment_is_removed_and_ComfyUI_stays()
    {
        _bench.Sdk.Fails = (InstallationStep.InstallRequirements, "x");
        _bench.Sdk.At = (step, _, _) =>
        {
            if (step == InstallationStep.InstallRequirements && _bench.Sdk.Installs.Count == 1)
            {
                _bench.Folder.File(@"DiffusionNexusEngine\ComfyUI\custom_nodes\ComfyUI_Simple_Qwen3-VL-gguf\half.py");
                _bench.Folder.File(@"DiffusionNexusEngine\ComfyUI\custom_nodes\Mine\my.py");
                _bench.Folder.File(@"DiffusionNexusEngine\ComfyUI\models\LLM\model.gguf");
                _bench.Folder.File(@"DiffusionNexusEngine\ComfyUI\models\LLM\mmproj.gguf");
            }

            return Task.CompletedTask;
        };
        await _bench.InstalledAsync();

        await TryAgainAsync();

        _bench.Sdk.FoundAtStart[1].Should().Contain(@"ComfyUI\main.py").And.Contain(@"ComfyUI\models\LLM\model.gguf").And.Contain(@"ComfyUI\custom_nodes\Mine\my.py")
            .And.NotContain(f => f.Contains("venv") || f.Contains("Qwen3-VL-gguf"));
        _bench.Host.Current.Stage.Should().Be(EngineStage.Ready);
        _bench.Model.Fetches.Should().Be(0, "it was there");
    }

    [Fact]
    public async Task After_a_download_that_stopped_nothing_is_installed_again()
    {
        _bench.Model.While = (_, _) => throw new EngineProblemException("The download of the caption model is paused.");
        await _bench.InstalledAsync();

        await TryAgainAsync();

        _bench.Sdk.Installs.Should().ContainSingle();
        _bench.Model.Fetches.Should().Be(2);
        _bench.Host.Current.Stage.Should().Be(EngineStage.Ready);
        _bench.Host.Current.Installed!.ComfyVersion.Should().Be("0.42.0");
    }

    [Fact]
    public async Task A_test_caption_that_failed_is_tried_alone_and_the_second_time_the_parts_are_new()
    {
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("…", null);
        await _bench.InstalledAsync();
        _bench.Sdk.Installs.Should().HaveCount(1);

        _bench.Host.TryAgain();
        (await _bench.EndedAsync()).Install!.Step.Should().Be(7);
        _bench.Sdk.Installs.Should().HaveCount(1);
        _bench.Note.FailedTests.Should().Be(2);

        await TryAgainAsync();

        _bench.Sdk.Installs.Should().HaveCount(2);
        _bench.Sdk.FoundAtStart[1].Should().Contain(@"ComfyUI\models\LLM\model.gguf").And.Contain(@"ComfyUI\main.py").And.NotContain(f => f.Contains("venv"));
        _bench.Model.Fetches.Should().Be(1);
        _bench.Host.Current.Stage.Should().Be(EngineStage.Ready);
        _bench.Note.FailedTests.Should().Be(0);
    }

    // The card's driver is silent, twice. That says nothing about PyTorch, and the third time must not load all of it again.
    [Fact]
    public async Task Only_a_test_caption_that_was_tried_counts_as_failed()
    {
        await _bench.InstalledAsync();
        File.Delete(_bench.Host.Current.Installed!.Model.Model);
        _bench.Model.There = null;
        _bench.Cards.Answer = new([], [], true);

        _bench.Host.FetchModel();
        (await _bench.EndedAsync()).Problem.Should().Contain("does not answer");
        _bench.Host.TryAgain();
        await _bench.EndedAsync();
        _bench.Note.FailedTests.Should().Be(0);

        _bench.Cards.Answer = new([FakeCards.Rtx5090], [], false);
        await TryAgainAsync();
        _bench.Host.Current.Stage.Should().Be(EngineStage.Ready);
        _bench.Sdk.Installs.Should().ContainSingle();
    }

    // Another program holds the card's memory. That says nothing about PyTorch either, and the user can do something about it.
    [Fact]
    public async Task A_test_caption_that_failed_on_a_full_card_says_so_and_does_not_count()
    {
        _bench.Memory.Answer = new CardMemory(1L << 30, [new MemoryUser("UnrealEditor", 26L << 30)]);
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("…", null);

        var state = await _bench.InstalledAsync();
        for (var again = 0; again < 2; again++)
        {
            _bench.Host.TryAgain();
            state = await _bench.EndedAsync();
        }

        (state.Stage, state.Install!.Step).Should().Be((EngineStage.Stopped, 7));
        state.Problem.Should().Be(
            "The test caption did not work, and the graphics card is nearly full: 1.0 GB are free, about 1.5 GB are needed. Close what you do not need and try it again.");
        _bench.Note.FailedTests.Should().Be(0);
        _bench.Sdk.Installs.Should().ContainSingle();

        _bench.Memory.Answer = new CardMemory(20L << 30, []);
        await TryAgainAsync();
        _bench.Host.Current.Stage.Should().Be(EngineStage.Ready);
        _bench.Sdk.Installs.Should().ContainSingle();
    }

    // The card is full as well, but that is not why: no caption was tried. New parts may help here, and closing a program does not.
    [Fact]
    public async Task An_engine_that_does_not_start_is_not_put_down_to_a_full_card()
    {
        _bench.Memory.Answer = new CardMemory(1L << 30, [new MemoryUser("UnrealEditor", 26L << 30)]);
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("…", null);
        await _bench.InstalledAsync();
        _bench.Process.Fails = "The engine did not start: it gave no answer for 2 minutes.";

        _bench.Host.TryAgain();
        (await _bench.EndedAsync()).Problem.Should().Be("The engine did not start: it gave no answer for 2 minutes.");
        _bench.Host.TryAgain();
        await _bench.EndedAsync();
        _bench.Note.FailedTests.Should().Be(2);

        _bench.Process.Fails = null;
        await TryAgainAsync();
        _bench.Sdk.Installs.Should().HaveCount(2);
        _bench.Host.Current.Stage.Should().Be(EngineStage.Ready);
    }

    // The caption was written, and then Windows does not let Studio write its note.
    [Fact]
    public async Task A_note_that_cannot_be_written_is_not_put_down_to_the_test_caption()
    {
        _bench.Memory.Answer = new CardMemory(1L << 30, []);
        FileStream? held = null;
        _bench.Process.Comfy.Answer = (_, _) =>
        {
            held ??= new FileStream(Path.Combine(_bench.Host.Current.Folder!, EngineNote.FileName), FileMode.Open, FileAccess.Read, FileShare.Read);
            return new ComfyAnswer("A red house.", null);
        };

        var state = await _bench.InstalledAsync();
        held!.Dispose();

        (state.Stage, state.Problem).Should().Be((EngineStage.Stopped, "The engine is there, but Studio could not write into its folder. The Console says why."));
        await TryAgainAsync();
        _bench.Host.Current.Stage.Should().Be(EngineStage.Ready);
        _bench.Sdk.Installs.Should().ContainSingle();
    }

    [Fact]
    public async Task What_an_earlier_try_left_does_not_count_as_missing_space()
    {
        // 10 GB of a broken environment are on the drive. Counted while they lie there, there would not be enough.
        _bench.Sdk.Fails = (InstallationStep.InstallTorch, "x");
        await _bench.InstalledAsync();
        _bench.Space.Answer = _ => (Directory.Exists(Path.Combine(_bench.Comfy, "venv")) ? 10L : 20L) << 30;

        await TryAgainAsync();

        _bench.Host.Current.Stage.Should().Be(EngineStage.Ready);
    }

    private async Task TryAgainAsync()
    {
        _bench.Sdk.Fails = null;
        _bench.Model.While = null;
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("A red house.", null);
        _bench.Host.TryAgain();
        _bench.Host.Current.Stage.Should().Be(EngineStage.Installing);
        await _bench.EndedAsync();
    }
}
