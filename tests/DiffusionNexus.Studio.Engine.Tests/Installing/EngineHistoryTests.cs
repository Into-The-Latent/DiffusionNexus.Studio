using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Running;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Installing;

/// <summary>Every try to install the engine is a run in the history Studio and the installer share (#131).</summary>
public sealed class EngineHistoryTests : IDisposable
{
    private readonly EngineBench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task An_installation_that_works_is_a_run_with_its_whole_log()
    {
        _bench.Sdk.Rows.Add(new() { PlannedOperation = "Installing PyTorch", Category = InstallReportCategory.Step, Outcome = InstallReportOutcome.Success });

        await _bench.InstalledAsync();

        var (run, log) = await OnlyRunAsync();
        run.Status.Should().Be(InstallRunStatus.Completed);
        var record = run.Record;
        (record.App, record.Kind, record.WorkloadName, record.TargetFolder, record.RepositoryPath).Should().Be(
            (new InstallRunApp("DiffusionNexus Studio", "9.8.7"), InstallRunKind.Install, "Studio Engine: Captions", _bench.Engine, _bench.Comfy));
        (record.Headline, record.Message, record.Catalog).Should().Be(("Installation complete", "Studio's engine is ready.", "catalog v11 (0123456)"));
        (record.StartedAt, record.WorkloadId).Should().Be((_bench.Clock.GetUtcNow(), DiffusionNexus.Studio.Engine.Catalog.EngineSdk.EntryId));
        record.Report.Select(r => (r.PlannedOperation, r.Outcome)).Should().Equal(
            ("Checking this PC", InstallReportOutcome.Success), ("Installing PyTorch", InstallReportOutcome.Success),
            ("Getting the caption model", InstallReportOutcome.Success), ("Trying the engine out", InstallReportOutcome.Success));

        // Studio's steps and what the SDK and its programs print, in one log and in their order.
        log.Should().ContainAll("Checking this PC: started", "NVIDIA GeForce RTX 5090", "[Info] at InstallTorch", "a test caption of 7 words", "Outcome: Installation complete");
        log.IndexOf("Installing PyTorch: started", StringComparison.Ordinal).Should().BeLessThan(log.IndexOf("at InstallTorch", StringComparison.Ordinal));
        log.Should().NotContain("The installer wrote", "the lines themselves are there");
    }

    [Fact]
    public async Task A_run_is_there_while_it_is_under_way()
    {
        var gate = new TaskCompletionSource();
        _bench.Sdk.At = (step, _, _) => step == InstallationStep.InstallTorch ? gate.Task : Task.CompletedTask;
        await _bench.InstallAsync();
        await Wait.Until(() => _bench.Host.Current.Install?.Step == 4, "PyTorch");

        (await _bench.RunsAsync()).Should().ContainSingle().Which.Status.Should().Be(InstallRunStatus.Running);

        gate.SetResult();
        await _bench.EndedAsync();
    }

    [Fact]
    public async Task One_that_fails_says_why_in_its_log()
    {
        _bench.Sdk.Fails = (InstallationStep.InstallTorch, "No matching distribution found for torch==2.11.0+cu130");

        await _bench.InstalledAsync();

        var (run, log) = await OnlyRunAsync();
        (run.Status, run.Record.Headline).Should().Be((InstallRunStatus.Failed, "Installation failed"));
        run.Record.Message.Should().Be("PyTorch could not be installed. The log says why.", "the history is no place where a Console is at hand");
        log.Should().ContainAll("[Error] Installing the engine: failed after", "No matching distribution found for torch==2.11.0+cu130");
        run.Record.Report.Should().ContainSingle(r => r.Outcome == InstallReportOutcome.Failed).Which.PlannedOperation.Should().Be("The SDK's InstallTorch", "it says it already");
    }

    // The SDK reports success then: its heading must not say so over an engine that is none.
    [Fact]
    public async Task One_whose_test_caption_does_not_work_has_failed()
    {
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("…", null);

        await _bench.InstalledAsync();

        var (run, _) = await OnlyRunAsync();
        (run.Status, run.Record.Message).Should().Be((InstallRunStatus.Failed, "The engine is there, but its test caption did not work. The log says why."));
        run.Record.Report[^1].Should().BeEquivalentTo(new { PlannedOperation = "Trying the engine out", Outcome = InstallReportOutcome.Failed });
    }

    // The SDK was content, and Studio is not: nobody else says so.
    [Fact]
    public async Task What_only_Studio_finds_is_a_row_of_its_own()
    {
        _bench.Process.Comfy.Nodes.Remove("SimpleQwenUnload");

        await _bench.InstalledAsync();

        (await OnlyRunAsync()).Run.Record.Report.Should().ContainSingle(r => r.Outcome == InstallReportOutcome.Failed).Which.Should().BeEquivalentTo(
            new { PlannedOperation = "Installing the parts that write captions", Comment = "The parts that write captions could not be installed. The log says why." });
    }

    [Fact]
    public async Task Of_a_message_with_several_lines_all_are_in_the_log()
    {
        _bench.Sdk.Line = "[pip] Failed to install packages\r\n  the reason\r\nhint: last";

        await _bench.InstalledAsync();

        (await OnlyRunAsync()).Log.ReplaceLineEndings("\n").Should().Contain("[Info] [pip] Failed to install packages\n      the reason\n    hint: last\n");
    }

    // The row of the SDK says it already.
    [Fact]
    public async Task What_the_SDK_reports_as_failed_is_not_reported_twice()
    {
        _bench.Sdk.Rows.Add(new() { PlannedOperation = "Installing LlamaCpp", Category = InstallReportCategory.Step, Outcome = InstallReportOutcome.Failed, Comment = "404", IsWarning = true });

        await _bench.InstalledAsync();

        (await OnlyRunAsync()).Run.Record.Report.Where(r => r.Outcome == InstallReportOutcome.Failed).Should().ContainSingle().Which.Comment.Should().Be("404");
    }

    // One of its last, small steps failed and it went on: that is not why the test caption does not work.
    [Fact]
    public async Task A_step_of_Studios_own_that_failed_is_told_beside_what_the_SDK_reports()
    {
        _bench.Sdk.Rows.Add(new() { PlannedOperation = "Creating run.bat", Category = InstallReportCategory.Step, Outcome = InstallReportOutcome.Failed, Comment = "in use" });
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("…", null);

        await _bench.InstalledAsync();

        (await OnlyRunAsync()).Run.Record.Report.Where(r => r.Outcome == InstallReportOutcome.Failed).Select(r => r.PlannedOperation)
            .Should().Equal("Creating run.bat", "Trying the engine out");
    }

    // The SDK is told to leave the model to Studio's own downloads, and calls that "Excluded by user selection".
    [Fact]
    public async Task The_model_is_not_reported_as_one_the_user_left_out()
    {
        _bench.Sdk.Rows.Add(new() { PlannedOperation = "Downloading Qwen", Category = InstallReportCategory.Model, Outcome = InstallReportOutcome.Skipped, Comment = "Excluded by user selection" });

        await _bench.InstalledAsync();

        (await OnlyRunAsync()).Run.Record.Report.Where(r => r.Category == InstallReportCategory.Model).Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new { PlannedOperation = "Getting the caption model", Outcome = InstallReportOutcome.Success, Comment = "9.0 GB" });
    }

    [Fact]
    public async Task One_the_user_stops_is_cancelled()
    {
        await StoppedAt(InstallationStep.InstallTorch, () =>
        {
            _bench.Host.StopInstalling();
            return _bench.EndedAsync();
        });

        var (run, log) = await OnlyRunAsync();
        (run.Status, run.Record.Headline, run.Record.Message).Should().Be((InstallRunStatus.Cancelled, "Cancelled", "The installation was stopped."));
        log.Should().Contain("Installing the engine: stopped after").And.Contain("Outcome: Cancelled");
    }

    // The history finds out by itself that the program which wrote it is gone. An end written here would say that the user stopped it.
    [Fact]
    public async Task One_that_ends_with_Studio_gets_no_end()
    {
        await StoppedAt(InstallationStep.InstallTorch, _bench.Host.EndAsync);

        var (run, log) = await OnlyRunAsync();
        (run.Record.EndedAt, run.Record.Outcome).Should().Be((null, null));
        log.Should().Contain("Studio is closing, at step 4 of 7").And.NotContain("Outcome:");
    }

    [Fact]
    public async Task Every_try_is_a_run_of_its_own()
    {
        _bench.Sdk.Fails = (InstallationStep.InstallTorch, "x");
        await _bench.InstalledAsync();
        _bench.Sdk.Fails = null;
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));

        _bench.Host.TryAgain();
        await _bench.EndedAsync();

        (await _bench.RunsAsync()).Select(r => (r.Record.Kind, r.Status)).Should().Equal(
            (InstallRunKind.Install, InstallRunStatus.Failed), (InstallRunKind.Install, InstallRunStatus.Completed));
    }

    // The engine is there; only its model was deleted.
    [Fact]
    public async Task Fetching_only_the_model_again_is_a_model_download()
    {
        await _bench.InstalledAsync();
        File.Delete(_bench.Host.Current.Installed!.Model.Model);
        _bench.Model.There = null;
        _bench.Model.While = (_, _) => throw new EngineProblemException("The download of the caption model is paused.");
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));
        _bench.Host.FetchModel();
        await _bench.EndedAsync();
        _bench.Model.While = null;
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));

        _bench.Host.TryAgain();
        await _bench.EndedAsync();

        (await _bench.RunsAsync()).Skip(1).Select(r => (r.Record.Kind, r.Record.Headline)).Should().Equal(
            (InstallRunKind.ModelDownload, "Download failed"), (InstallRunKind.ModelDownload, "Download complete"));
    }

    // Its test caption failed twice, so all of it is installed again, and that is interrupted at the model.
    [Fact]
    public async Task An_engine_that_is_installed_anew_is_no_model_download()
    {
        await _bench.InstalledAsync();
        File.Delete(_bench.Host.Current.Installed!.Model.Model);
        _bench.Model.There = null;
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("…", null);
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));
        _bench.Host.FetchModel();
        await _bench.EndedAsync();
        await AgainAsync();
        _bench.Model.There = null;
        _bench.Model.While = (_, _) => throw new EngineProblemException("The download of the caption model is paused.");
        foreach (var file in Directory.GetFiles(Path.Combine(_bench.Comfy, "models", "LLM"))) File.Delete(file);
        await AgainAsync();
        _bench.Note.Step.Should().Be(6);
        _bench.Model.While = null;
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("A red house.", null);
        await AgainAsync();

        (await _bench.RunsAsync()).Select(r => (r.Record.Kind, r.Status)).Should().Equal(
            (InstallRunKind.Install, InstallRunStatus.Completed), (InstallRunKind.ModelDownload, InstallRunStatus.Failed),
            (InstallRunKind.Install, InstallRunStatus.Failed), (InstallRunKind.Install, InstallRunStatus.Failed), (InstallRunKind.Install, InstallRunStatus.Completed));

        async Task AgainAsync()
        {
            _bench.Clock.Advance(TimeSpan.FromMinutes(1));
            _bench.Host.TryAgain();
            await _bench.EndedAsync();
        }
    }

    // The note of the engine that was complete names its last step; this try has begun none.
    [Fact]
    public async Task What_was_not_tried_is_not_reported_as_failed()
    {
        await _bench.InstalledAsync();
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));
        _bench.Cards.Answer = new([], [], true);

        _bench.Host.FetchModel();
        await _bench.EndedAsync();

        var run = (await _bench.RunsAsync())[^1];
        (run.Status, run.Record.Report.Count).Should().Be((InstallRunStatus.Failed, 0));
        run.Record.Message.Should().Contain("does not answer");
    }

    [Fact]
    public async Task A_step_is_not_reported_as_done_and_failed()
    {
        FileStream? held = null;
        _bench.Process.Comfy.Answer = (_, _) =>
        {
            held ??= new FileStream(Path.Combine(_bench.Engine, EngineNote.FileName), FileMode.Open, FileAccess.Read, FileShare.Read);
            return new ComfyAnswer("A red house.", null);
        };

        await _bench.InstalledAsync();
        held!.Dispose();

        var row = (await OnlyRunAsync()).Run.Record.Report.Should().ContainSingle(r => r.PlannedOperation == "Trying the engine out").Subject;
        (row.Outcome, row.Comment).Should().Be((InstallReportOutcome.Failed, "The engine is there, but Studio could not write into its folder. The log says why."));
    }

    [Fact]
    public async Task What_could_not_be_removed_is_in_the_log_too()
    {
        _bench.Sdk.Fails = (InstallationStep.InstallTorch, "x");
        await _bench.InstalledAsync();
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));
        using (new FileStream(Path.Combine(_bench.Comfy, "venv", "Scripts", "python.exe"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _bench.Host.TryAgain();
            await _bench.EndedAsync();
        }

        var run = (await _bench.RunsAsync())[^1];
        run.Record.Message.Should().Be("What the last try left could not be removed. Another program may use it; the log says which file.");
        (await _bench.History.ReadLogAsync(run.Record.Id)).Should().Contain("python.exe");
    }

    // Going on with the download of an installation that was never finished is no model download.
    [Fact]
    public async Task Going_on_with_the_download_is_still_the_installation()
    {
        _bench.Model.While = (_, _) => throw new EngineProblemException("The download of the caption model is paused.");
        await _bench.InstalledAsync();
        _bench.Model.While = null;
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));

        _bench.Host.TryAgain();
        await _bench.EndedAsync();

        (await _bench.RunsAsync()).Select(r => r.Record.Headline).Should().Equal("Installation failed", "Installation complete");
    }

    [Fact]
    public async Task One_that_cannot_even_begin_is_recorded_too()
    {
        var offer = await _bench.Host.OfferAsync(null);
        _bench.Folder.File(@"DiffusionNexusEngine\ComfyUI\mine.txt");

        _bench.Host.Install(offer);
        await _bench.EndedAsync();

        var (run, log) = await OnlyRunAsync();
        (run.Status, run.Record.Message).Should().Be((InstallRunStatus.Failed, "There is something in this folder now. Choose another one."));
        log.Should().Contain("The installation of the engine could not begin.");
        run.Record.RepositoryPath.Should().BeNull("what lies there is not Studio's");
    }

    [Fact]
    public async Task A_catalog_that_cannot_be_read_is_a_failed_run_as_well()
    {
        var offer = await _bench.Host.OfferAsync(null);
        _bench.Sdk.Entry = null;

        _bench.Host.Install(offer);
        await _bench.EndedAsync();

        var (run, _) = await OnlyRunAsync();
        (run.Status, run.Record.WorkloadName, run.Record.WorkloadId).Should().Be((InstallRunStatus.Failed, "Studio Engine", null));
    }

    // The other app shows this file, and the user may send it to somebody.
    [Fact]
    public async Task A_key_is_not_in_the_log()
    {
        _bench.Log.Secrets.Register("hf_abcdefgh12345678");
        _bench.Sdk.Line = "\u001b[31mfetching https://x/?token=hf_abcdefgh12345678\u001b[0m";
        _bench.Sdk.Fails = (InstallationStep.InstallTorch, "401 for hf_abcdefgh12345678");

        await _bench.InstalledAsync();

        var (run, log) = await OnlyRunAsync();
        run.Record.Report.Should().Contain(r => r.Comment == "401 for ***");
        log.Should().Contain("fetching https://x/?token=***").And.Contain("401 for ***").And.NotContain("hf_abc").And.NotContain("\u001b");
    }

    // A history folder that cannot be made: the engine is what counts.
    [Fact]
    public async Task Without_a_history_the_engine_is_installed_all_the_same()
    {
        _bench.HistoryFolder.File("runs");

        (await _bench.InstalledAsync()).Stage.Should().Be(EngineStage.Ready);

        (await _bench.RunsAsync()).Should().BeEmpty();
    }

    private async Task<(InstallRunEntry Run, string Log)> OnlyRunAsync()
    {
        var run = (await _bench.RunsAsync()).Should().ContainSingle().Subject;
        return (run, (await _bench.History.ReadLogAsync(run.Record.Id))!);
    }

    private async Task StoppedAt(InstallationStep at, Func<Task> stop)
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
        await stop();
    }
}
