using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Running;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Installing;

/// <summary>What Studio finds when it starts: nothing, an engine, one that was being installed, or a drive that is off.</summary>
public sealed class EngineStartUpTests : IDisposable
{
    private readonly EngineBench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task Without_an_engine_it_only_looks_at_the_card()
    {
        _bench.Host.Current.Stage.Should().Be(EngineStage.NotLooked);

        await _bench.Host.StartAsync();

        (_bench.Host.Current.Stage, _bench.Host.Current.Card!.Fits).Should().Be((EngineStage.None, true));
        _bench.Process.Starts.Should().Be(0);
    }

    // Studio was ended in the middle of a picture, and the engine may never start again: it may have been uninstalled since.
    [Fact]
    public async Task Copies_of_pictures_that_were_left_behind_are_gone_after_the_start()
    {
        var copy = _bench.Folder.File(@"input\studio-38.png");

        await _bench.Host.StartAsync();

        File.Exists(copy).Should().BeFalse();
    }

    [Fact]
    public async Task An_engine_is_there_again_and_off()
    {
        await _bench.InstalledAsync();
        await _bench.Process.StopAsync(StopReason.AppEnd);
        var before = _bench.Host.Current.Installed;

        await _bench.Restart().StartAsync();

        var state = _bench.Host.Current;
        (state.Stage, state.Power, state.Installed).Should().Be((EngineStage.Ready, EnginePower.Off, before));
        _bench.Process.Starts.Should().Be(1, "only the installation started it");
    }

    [Theory]
    [InlineData(InstallationStep.CloneMainRepository, 2)]
    [InlineData(InstallationStep.CreateVirtualEnvironment, 3)]
    [InlineData(InstallationStep.InstallTorch, 4)]
    [InlineData(InstallationStep.PostInstall, 5)]
    public async Task Studio_closed_in_the_middle_says_so_at_the_next_start(InstallationStep at, int step)
    {
        await CloseAt(at);

        await _bench.Restart().StartAsync();

        var state = _bench.Host.Current;
        (state.Stage, state.Install!.Step, state.Problem).Should().Be((EngineStage.Stopped, step, "Studio was closed in the middle of the installation."));
        _bench.Sdk.Installs.Should().ContainSingle();
    }

    [Fact]
    public async Task Closed_during_the_download_it_goes_on_by_itself()
    {
        _bench.Model.While = (_, ct) => Task.Delay(Timeout.Infinite, ct);
        await _bench.InstallAsync();
        await Wait.Until(() => _bench.Model.Fetches == 1, "the download");
        await _bench.Host.EndAsync();
        _bench.Model.While = null;

        await _bench.Restart().StartAsync();
        var state = await _bench.EndedAsync();

        state.Stage.Should().Be(EngineStage.Ready);
        _bench.Sdk.Installs.Should().ContainSingle();
        _bench.Model.Fetches.Should().Be(2);
    }

    [Fact]
    public async Task Stopped_by_the_user_during_the_download_it_does_not_go_on()
    {
        _bench.Model.While = (_, ct) => Task.Delay(Timeout.Infinite, ct);
        await _bench.InstallAsync();
        await Wait.Until(() => _bench.Model.Fetches == 1, "the download");
        _bench.Host.StopInstalling();
        await _bench.EndedAsync();

        await _bench.Restart().StartAsync();

        (_bench.Host.Current.Stage, _bench.Host.Current.Problem).Should().Be((EngineStage.Stopped, "The installation was stopped."));
        _bench.Model.Fetches.Should().Be(1);
    }

    [Fact]
    public async Task A_drive_that_is_off_is_not_a_missing_engine()
    {
        await _bench.InstalledAsync();
        var away = _bench.Engine + " away";
        Directory.Move(_bench.Engine, away);

        await _bench.Restart().StartAsync();

        _bench.Host.Current.Stage.Should().Be(EngineStage.FolderGone);
        _bench.Host.Current.Problem.Should().Be("The engine's folder cannot be found.");
        _bench.Settings.Settings.EngineFolder.Should().Be(_bench.Engine);
        Directory.Exists(_bench.Engine).Should().BeFalse("nothing is written there");

        Directory.Move(away, _bench.Engine);
        await _bench.Host.LookAgainAsync();
        _bench.Host.Current.Stage.Should().Be(EngineStage.Ready);
    }

    [Fact]
    public async Task A_model_that_was_deleted_is_missed_and_can_be_fetched()
    {
        await _bench.InstalledAsync();
        var model = _bench.Host.Current.Installed!.Model.Model;
        File.Delete(model);

        await _bench.Restart().StartAsync();

        _bench.Host.Current.Stage.Should().Be(EngineStage.Ready);
        _bench.Host.Current.Installed!.ModelIsThere.Should().BeFalse();

        _bench.Host.FetchModel();
        (await _bench.EndedAsync()).Installed!.ModelIsThere.Should().BeTrue();
        File.Exists(model).Should().BeTrue();
        _bench.Sdk.Installs.Should().ContainSingle();
    }

    [Fact]
    public async Task Switching_it_on_and_off_is_shown_and_a_failure_is_no_exception()
    {
        await _bench.InstalledAsync();
        await _bench.Host.TurnOffAsync();
        _bench.Host.Current.Power.Should().Be(EnginePower.Off);

        await _bench.Host.TurnOnAsync();
        _bench.Host.Current.Power.Should().Be(EnginePower.On);

        await _bench.Host.TurnOffAsync();
        _bench.Process.Fails = "The engine did not start: it ended by itself.";
        await _bench.Host.TurnOnAsync();
        (_bench.Host.Current.Power, _bench.Host.Current.Problem).Should().Be((EnginePower.Off, "The engine did not start: it ended by itself."));
    }

    // Windows is updating the driver, or it is slow after the PC was switched on.
    [Fact]
    public async Task A_card_that_does_not_answer_when_Studio_starts_is_asked_again_at_Start()
    {
        await _bench.InstalledAsync();
        await _bench.Process.StopAsync(StopReason.AppEnd);
        _bench.Process.Use(null);
        _bench.Cards.Answer = new([], [], true);
        await _bench.Restart().StartAsync();

        var state = _bench.Host.Current;
        (state.Stage, state.Problem).Should().Be((EngineStage.Ready, state.Card!.Problem));
        state.Problem.Should().Contain("its driver does not answer");

        await _bench.Host.TurnOnAsync();
        (_bench.Host.Current.Power, _bench.Host.Current.Problem).Should().Be((EnginePower.Off, state.Problem));
        _bench.Process.Work().Dispose();
        (_bench.Host.Current.Power, _bench.Host.Current.Problem).Should().Be((EnginePower.Off, state.Problem), "a run that could not begin has not woken the card");

        // Said once, however often it is looked at.
        var line = _bench.Log.Line("The graphics card does not answer.");
        (line.Level, line.Detail).Should().Be((LineLevel.Warning, state.Problem));

        _bench.Cards.Answer = new([FakeCards.Rtx5090], [], false);
        await _bench.Host.TurnOnAsync();
        (_bench.Host.Current.Power, _bench.Host.Current.Problem).Should().Be((EnginePower.On, null));
    }

    [Fact]
    public async Task A_card_that_answers_during_the_installation_is_known_afterwards()
    {
        _bench.Sdk.Fails = (InstallationStep.InstallTorch, "x");
        await _bench.InstalledAsync();
        _bench.Cards.Answer = new([], [], true);
        await _bench.Restart().StartAsync();
        _bench.Host.Current.Card!.Card.Should().BeNull();

        _bench.Cards.Answer = new([FakeCards.Rtx5090], [], false);
        _bench.Sdk.Fails = null;
        _bench.Host.TryAgain();

        var state = await _bench.EndedAsync();
        (state.Stage, state.Card!.Card).Should().Be((EngineStage.Ready, FakeCards.Rtx5090));
    }

    [Fact]
    public async Task A_look_that_was_under_way_does_not_hide_an_installation_that_began()
    {
        var offer = await _bench.Host.OfferAsync(null);
        _bench.Cards.Gate = new TaskCompletionSource();
        var looking = _bench.Host.LookAgainAsync();
        await Wait.Until(() => _bench.Cards.Looks == 2, "the look");

        _bench.Host.Install(offer);
        await Wait.Until(() => _bench.Settings.Settings.EngineFolder is not null, "the installation");
        var at = new TaskCompletionSource();
        _bench.Sdk.At = (_, _, _) => at.Task;
        _bench.Cards.Gate.SetResult();
        await looking.WaitAsync(Wait.Guard);

        _bench.Host.Current.Stage.Should().Be(EngineStage.Installing);
        at.SetResult();
        (await _bench.EndedAsync()).Stage.Should().Be(EngineStage.Ready);
    }

    [Fact]
    public async Task Closing_Studio_ends_the_engine()
    {
        await _bench.InstalledAsync();

        await _bench.Host.EndAsync();

        _bench.Process.Stops.Should().Equal(StopReason.AppEnd);
    }

    private async Task CloseAt(InstallationStep at)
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
        await _bench.Host.EndAsync();
    }
}
