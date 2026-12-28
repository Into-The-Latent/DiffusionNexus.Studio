using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Running;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Installing;

public sealed class EngineRemovalTests : IDisposable
{
    private readonly EngineBench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task All_of_it_goes_and_nothing_beside_it()
    {
        var beside = _bench.Folder.File(@"Mine\picture.png");
        await _bench.InstalledAsync();

        (await _bench.Host.RemoveAsync()).Should().BeNull();

        Directory.GetFileSystemEntries(_bench.Folder.Path).Select(Path.GetFileName).Should().BeEquivalentTo("Mine");
        File.Exists(beside).Should().BeTrue();
        (_bench.Host.Current.Stage, _bench.Host.Current.Installed, _bench.Settings.Settings.EngineFolder).Should().Be((EngineStage.None, null, null));
        _bench.Sdk.Forgotten.Should().Equal(_bench.Comfy);
        _bench.Process.Stops.Should().Equal(StopReason.Uninstall);
        _bench.Process.Start.Should().BeNull();
        var line = _bench.Log.Line("Uninstalling the engine: done in * (*)");
        (line.Level, line.Detail).Should().Be((LineLevel.Info, _bench.Engine));
        _bench.Log.NoMessageHolds(_bench.Folder.Path);
    }

    [Fact]
    public async Task A_model_in_the_users_own_folder_stays()
    {
        var model = _bench.Folder.File(@"Models\a.gguf");
        _bench.Model.There = new(model, _bench.Folder.File(@"Models\b.gguf"));
        await _bench.InstalledAsync();

        (await _bench.Host.LookAtContentsAsync()).Parts.Select(p => p.Part).Should().Equal("ComfyUI, Python and PyTorch");
        await _bench.Host.RemoveAsync();

        File.Exists(model).Should().BeTrue();
    }

    [Fact]
    public async Task What_is_not_Studios_is_counted_before()
    {
        await _bench.InstalledAsync();
        _bench.Folder.File(@"DiffusionNexusEngine\notes.txt", 100);
        _bench.Folder.File(@"DiffusionNexusEngine\ComfyUI\models\loras\mine.safetensors", 1000);
        _bench.Folder.File(@"DiffusionNexusEngine\ComfyUI\output\picture.png", 10);
        _bench.Folder.File(@"DiffusionNexusEngine\ComfyUI\custom_nodes\Mine\my.py", 1);

        var contents = await _bench.Host.LookAtContentsAsync();

        contents.Folder.Should().Be(_bench.Engine);
        contents.Parts.Select(p => p.Part).Should().Equal("ComfyUI, Python and PyTorch", "Caption model Qwen3-VL 8B");
        contents.Parts.Should().OnlyContain(p => p.Bytes > 0);
        (contents.OtherFiles, contents.OtherBytes).Should().Be((4, 1111));
    }

    // Other node packs look for their models in the same folder.
    [Fact]
    public async Task A_model_of_the_users_beside_the_caption_model_is_counted_as_theirs()
    {
        await _bench.InstalledAsync();
        _bench.Folder.File(@"DiffusionNexusEngine\ComfyUI\models\LLM\another.gguf", 1000);
        _bench.Folder.File(@"DiffusionNexusEngine\ComfyUI\models\LLM\Mine\model.gguf", 100);

        var contents = await _bench.Host.LookAtContentsAsync();

        (contents.OtherFiles, contents.OtherBytes).Should().Be((2, 1100));
        contents.Parts.Single(p => p.Part.StartsWith("Caption model")).Bytes.Should().Be("model".Length + "projector".Length);
    }

    // The note does not know the files before both are there.
    [Fact]
    public async Task What_is_there_of_the_caption_model_is_Studios_also_half_of_it()
    {
        _bench.Sdk.Entry = _bench.Sdk.Entry! with { Sizes = [new(8, new Uri("https://huggingface.co/a/b/resolve/main/Qwen.gguf"), new Uri("https://huggingface.co/a/b/resolve/main/sees.gguf"))] };
        _bench.Sdk.Fails = (InstallationStep.InstallTorch, "x");
        await _bench.InstalledAsync();
        foreach (var file in new[] { "Qwen.gguf.part", "Qwen.gguf.part.json", "sees_2.gguf" }) _bench.Folder.File($@"DiffusionNexusEngine\ComfyUI\models\LLM\{file}", 10);

        var contents = await _bench.Host.LookAtContentsAsync();

        (contents.OtherFiles, contents.Parts.Single(p => p.Part.StartsWith("Caption model")).Bytes).Should().Be((0, 30L));
    }

    // The part has the whole file's length from its first byte on.
    [Fact]
    public async Task Of_half_a_model_only_what_has_arrived_gets_free()
    {
        _bench.Sdk.Entry = _bench.Sdk.Entry! with { Sizes = [new(8, new Uri("https://huggingface.co/a/b/resolve/main/Qwen.gguf"), new Uri("https://huggingface.co/a/b/resolve/main/sees.gguf"))] };
        _bench.Sdk.Fails = (InstallationStep.InstallTorch, "x");
        await _bench.InstalledAsync();
        Sparse.Make(Path.Combine(_bench.Folder.Folder(@"DiffusionNexusEngine\ComfyUI\models\LLM"), "Qwen.gguf.part"), 1L << 30, 1 << 20);

        var contents = await _bench.Host.LookAtContentsAsync();

        contents.Parts.Single(p => p.Part.StartsWith("Caption model")).Bytes.Should().BeInRange(1 << 20, 1 << 24);
        EngineFolder.Measure(_bench.Engine).Should().BeLessThan(1 << 25);
    }

    // A download that runs has its file open, and one that stays in the list would fill the folder again.
    [Fact]
    public async Task What_is_still_being_fetched_into_it_is_paused_before_and_leaves_the_list_when_the_folder_is_gone()
    {
        await _bench.InstalledAsync();

        await _bench.Host.RemoveAsync();

        _bench.Model.Downloads.Should().Equal(("paused", _bench.Engine, true), ("forgotten", _bench.Engine, false));
    }

    // Out of the list means that what has arrived is deleted: gigabytes, after a page that says nothing was deleted.
    [Fact]
    public async Task What_has_arrived_of_the_model_stays_when_Windows_refuses()
    {
        _bench.Model.While = (_, _) => throw new EngineProblemException("The download failed.");
        await _bench.InstalledAsync();
        using var held = new FileStream(Path.Combine(_bench.Comfy, "main.py"), FileMode.Open, FileAccess.Read, FileShare.Read);

        (await _bench.Host.RemoveAsync()).Should().Contain("Nothing was deleted");

        _bench.Model.Downloads.Should().Equal(("paused", _bench.Engine, true));
    }

    [Fact]
    public async Task A_download_that_cannot_leave_the_list_does_not_keep_the_engine()
    {
        await _bench.InstalledAsync();
        _bench.Model.ForgetFails = new IOException("The list is held.");

        (await _bench.Host.RemoveAsync()).Should().BeNull();

        Directory.GetFileSystemEntries(_bench.Folder.Path).Should().BeEmpty();
        _bench.Log.Line("The engine's downloads could not be taken out of the list.").Level.Should().Be(LineLevel.Warning);
    }

    [Fact]
    public async Task A_removal_that_breaks_off_is_a_sentence_and_the_engine_stays()
    {
        await _bench.InstalledAsync();
        _bench.Model.PauseFails = new IOException("The list is held.");

        (await _bench.Host.RemoveAsync()).Should().Be("The engine could not be removed. The Console says why.");

        var state = _bench.Host.Current;
        (state.Stage, state.IsRemoving, state.RemovalProblem).Should().Be((EngineStage.Ready, false, "The engine could not be removed. The Console says why."));
        Directory.Exists(_bench.Engine).Should().BeTrue();
        _bench.Log.Line("The engine could not be removed.").Level.Should().Be(LineLevel.Error);
    }

    // The next start says that its folder cannot be found.
    [Fact]
    public async Task Settings_that_cannot_be_saved_do_not_bring_a_removed_engine_back()
    {
        await _bench.InstalledAsync();
        _bench.Settings.SaveError = new IOException("The disk is full.");

        (await _bench.Host.RemoveAsync()).Should().BeNull();

        (_bench.Host.Current.Stage, _bench.Host.Current.RemovalProblem).Should().Be((EngineStage.None, null));
        Directory.Exists(_bench.Engine).Should().BeFalse();
        _bench.Log.Line("The settings still name the engine that was removed.").Level.Should().Be(LineLevel.Warning);
    }

    [Fact]
    public async Task Every_page_knows_of_the_removal_and_of_what_came_of_it()
    {
        await _bench.InstalledAsync();
        var during = new List<bool>();
        _bench.Sdk.WhileForgetting = () => during.Add(_bench.Host.Current.IsRemoving);

        await _bench.Host.RemoveAsync();

        during.Should().Equal(true);
        (_bench.Host.Current.IsRemoving, _bench.Host.Current.RemovalProblem).Should().Be((false, null));
    }

    [Fact]
    public async Task That_it_is_at_work_is_said_as_long_as_it_is()
    {
        await _bench.InstalledAsync();
        using (_bench.Process.Work())
        {
            await _bench.Host.RemoveAsync();
            (_bench.Host.Current.IsRemoving, _bench.Host.Current.RemovalProblem).Should().Be((false, "The engine is at work. Wait for it, or stop that first."));

            await _bench.Host.LookAgainAsync();
            _bench.Host.Current.RemovalProblem.Should().NotBeNull();
        }

        _bench.Host.Current.RemovalProblem.Should().BeNull();
    }

    [Fact]
    public async Task That_it_is_being_installed_is_said_as_long_as_it_is()
    {
        // It ends before the engine is started for the first time.
        var at = new TaskCompletionSource();
        (_bench.Sdk.At, _bench.Sdk.Fails) = ((_, _, _) => at.Task, (InstallationStep.InstallTorch, "x"));
        await _bench.InstallAsync();

        (await _bench.Host.RemoveAsync()).Should().Be("The engine is being installed. Stop that first.");
        _bench.Host.Current.RemovalProblem.Should().NotBeNull();

        at.SetResult();
        (await _bench.EndedAsync()).RemovalProblem.Should().BeNull();
    }

    [Fact]
    public async Task Why_it_could_not_be_removed_is_said_until_something_else_begins()
    {
        await _bench.InstalledAsync();
        await _bench.Host.TurnOffAsync();
        using (new FileStream(Path.Combine(_bench.Comfy, "main.py"), FileMode.Open, FileAccess.Read, FileShare.Read)) await _bench.Host.RemoveAsync();

        await _bench.Host.LookAgainAsync();
        _bench.Host.Current.RemovalProblem.Should().NotBeNull("another page may be the one that shows it");

        await _bench.Host.TurnOnAsync();
        _bench.Host.Current.RemovalProblem.Should().BeNull();
    }

    [Fact]
    public async Task While_it_is_removed_it_is_not_started()
    {
        await _bench.InstalledAsync();
        await _bench.Host.TurnOffAsync();

        // Its card is known, so nothing but the removal is in the way of the start.
        await _bench.Host.LookAgainAsync();
        var starts = _bench.Process.Starts;
        _bench.Sdk.WhileForgetting = () => _ = _bench.Host.TurnOnAsync();

        await _bench.Host.RemoveAsync();

        _bench.Process.Starts.Should().Be(starts);
    }

    [Fact]
    public async Task What_a_stopped_installation_left_can_be_removed_as_well()
    {
        _bench.Sdk.Fails = (InstallationStep.InstallTorch, "x");
        await _bench.InstalledAsync();

        (await _bench.Host.RemoveAsync()).Should().BeNull();

        Directory.Exists(_bench.Engine).Should().BeFalse();
        _bench.Host.Current.Stage.Should().Be(EngineStage.None);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    [InlineData("""{ "app": "Another program", "step": 7 }""")]
    [InlineData("not json")]
    public async Task A_folder_without_Studios_note_is_never_deleted(string? note)
    {
        // The setting names the user's own ComfyUI: a mistake, or a file edited by hand.
        var own = _bench.Folder.File(@"DiffusionNexusEngine\ComfyUI\main.py");
        if (note is not null) File.WriteAllText(Path.Combine(_bench.Engine, EngineNote.FileName), note);
        _bench.Settings.Settings = _bench.Settings.Settings with { EngineFolder = _bench.Engine };
        await _bench.Host.StartAsync();

        (await _bench.Host.RemoveAsync()).Should().Be("This folder is not one of Studio's. Nothing was deleted.");

        File.Exists(own).Should().BeTrue();
        _bench.Host.Current.Stage.Should().Be(EngineStage.FolderGone);
    }

    [Fact]
    public async Task A_drive_is_never_deleted_whatever_lies_on_it()
    {
        var removal = new EngineRemoval(_bench.Sdk, _bench.Model, _bench.Clock);

        (await removal.RemoveAsync(@"Q:\", new EngineNote(), default)).Should().Be(("This folder is not one of Studio's. Nothing was deleted.", true));
    }

    [Fact]
    public async Task While_captions_are_written_it_stays()
    {
        await _bench.InstalledAsync();
        using var work = _bench.Process.Work();

        (await _bench.Host.RemoveAsync()).Should().Be("The engine is at work. Wait for it, or stop that first.");

        Directory.Exists(_bench.Engine).Should().BeTrue();
    }

    [Fact]
    public async Task Nothing_is_installed_into_a_folder_that_is_being_deleted()
    {
        _bench.Sdk.Fails = (InstallationStep.InstallTorch, "x");
        await _bench.InstalledAsync();
        _bench.Sdk.WhileForgetting = _bench.Host.TryAgain;

        (await _bench.Host.RemoveAsync()).Should().BeNull();

        _bench.Host.Current.Stage.Should().Be(EngineStage.None);
        _bench.Sdk.Installs.Should().ContainSingle();
        Directory.Exists(_bench.Engine).Should().BeFalse();
    }

    [Fact]
    public async Task A_file_another_program_holds_keeps_all_of_it()
    {
        await _bench.InstalledAsync();
        using var held = new FileStream(Path.Combine(_bench.Comfy, "main.py"), FileMode.Open, FileAccess.Read, FileShare.Read);

        (await _bench.Host.RemoveAsync()).Should().Be("Another program uses a file in the engine's folder. Nothing was deleted; the Console says which file.");

        File.Exists(Path.Combine(_bench.Comfy, "venv", "Scripts", "python.exe")).Should().BeTrue();
        _bench.Host.Current.Stage.Should().Be(EngineStage.Ready);
        _bench.Log.Line("Uninstalling the engine: failed after *").Detail.Should().Contain("main.py");
        _bench.Settings.Settings.EngineFolder.Should().Be(_bench.Engine);
    }

    [Fact]
    public async Task A_removal_that_was_cut_off_is_finished_at_the_next_start()
    {
        await _bench.InstalledAsync();
        Directory.Move(_bench.Engine, _bench.Engine + ".deleting-1");

        await _bench.Restart().StartAsync();

        _bench.Host.Current.Stage.Should().Be(EngineStage.None);
        await Wait.Until(() => !Directory.Exists(_bench.Engine + ".deleting-1"), "the rest to go");
        _bench.Settings.Settings.EngineFolder.Should().BeNull();
        _bench.Model.Downloads.Should().Equal(("forgotten", _bench.Engine, false));
    }

    [Fact]
    public async Task A_link_in_the_folder_is_removed_and_not_what_it_leads_to()
    {
        var mine = _bench.Folder.File(@"Models\big.safetensors");
        await _bench.InstalledAsync();
        var link = Path.Combine(_bench.Comfy, "models", "checkpoints");
        await Links.MakeAsync(link, Path.GetDirectoryName(mine)!);

        (await _bench.Host.LookAtContentsAsync()).OtherFiles.Should().Be(0);
        (await _bench.Host.RemoveAsync()).Should().BeNull();

        File.Exists(mine).Should().BeTrue();
        Directory.Exists(_bench.Engine).Should().BeFalse();
    }
}
