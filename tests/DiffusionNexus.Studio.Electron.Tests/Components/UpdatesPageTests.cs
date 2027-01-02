using Bunit;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Electron.Updates;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;
using UpdatesPage = DiffusionNexus.Studio.Electron.Components.Pages.Updates;

namespace DiffusionNexus.Studio.Electron.Tests.Components;

/// <summary>
/// The Updates page: the two channel radios, the App row and its buttons, and the updater log.
/// Adapted from the installer's UpdatesPageTests with the catalog parts removed.
/// </summary>
public class UpdatesPageTests : BunitContext
{
    private const string RestartButton = "Restart and install";

    private readonly FakeUpdateChannelService _channels = new();
    private readonly FakeAppUpdaterShell _shell = new();
    private readonly UpdaterLog _log = new();
    private readonly ClosingBench _closing = new();

    // An installed app: the checker sends nothing without electron-builder's app-update.yml. One shared
    // file in the temp folder, the same content for every test.
    private static readonly string ShippedConfig = WriteShippedConfig();

    public UpdatesPageTests()
    {
        _shell.UpdateConfigPath = ShippedConfig;

        var feed = new Mock<IAppReleaseFeed>();
        feed.Setup(f => f.ReadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("<feed xmlns=\"http://www.w3.org/2005/Atom\"></feed>");

        Services.AddSingleton<IUpdateChannelService>(_channels);
        Services.AddSingleton(_log);
        Services.AddSingleton<IAppUpdaterShell>(_shell);
        Services.AddSingleton(_closing.Sut);
        Services.AddSingleton(new AppUpdateChecker(_channels, _shell, _log, feed.Object));
    }

    private static string WriteShippedConfig()
    {
        var path = Path.Combine(Path.GetTempPath(), "dn-studio-page-tests-app-update.yml");
        File.WriteAllText(path, "owner: Into-The-Latent\nrepo: DiffusionNexus.Studio\nprovider: github\n");
        return path;
    }

    private static string Radio(UpdateChannel channel) => $"input[name='update-channel'][value='{channel}']";

    [Fact]
    public void Shows_both_channels_with_the_current_one_checked()
    {
        _channels.Channel = UpdateChannel.Preview;

        var page = Render<UpdatesPage>();

        page.FindAll("input[name='update-channel']").Should().HaveCount(2);
        page.Find(Radio(UpdateChannel.Preview)).HasAttribute("checked").Should().BeTrue();
        page.Find(Radio(UpdateChannel.Stable)).HasAttribute("checked").Should().BeFalse();
    }

    [Fact]
    public void The_channels_are_offered_in_our_words()
    {
        var section = Render<UpdatesPage>().Find(".update-channel").TextContent;

        section.Should().Contain("Stable").And.Contain("Preview");
        section.Should().NotContainAny("latest", "beta", "prerelease");
    }

    [Fact]
    public void The_hint_says_what_preview_is_and_that_leaving_it_does_not_downgrade()
    {
        var hint = Render<UpdatesPage>().Find(".update-channel .panel-hint").TextContent;

        hint.Should().Contain("before everyone else").And.Contain("until Stable catches up");
    }

    [Fact]
    public void The_channel_is_resolved_when_the_page_opens()
    {
        Render<UpdatesPage>();

        _channels.ChannelResolutions.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Clicking_preview_switches_then_checks()
    {
        var page = Render<UpdatesPage>();

        page.Find(Radio(UpdateChannel.Preview)).Change("Preview");

        _channels.Switches.Should().Equal(UpdateChannel.Preview);
        page.WaitForAssertion(() => _shell.Calls.Should().Equal(["autoInstallOnAppQuit=False", "allowPrerelease=True", "check"]));
        page.WaitForAssertion(() => page.Find(Radio(UpdateChannel.Preview)).HasAttribute("checked").Should().BeTrue());
    }

    [Fact]
    public void A_failed_save_shows_the_reason_and_keeps_stable_checked()
    {
        _channels.SwitchFailure = new IOException("settings.json is locked");
        var page = Render<UpdatesPage>();

        page.Find(Radio(UpdateChannel.Preview)).Change("Preview");

        page.WaitForAssertion(() => page.Markup.Should().Contain("The channel could not be saved: settings.json is locked"));
        page.Find(Radio(UpdateChannel.Stable)).HasAttribute("checked").Should().BeTrue();
        _shell.Calls.Should().BeEmpty();
    }

    [Fact]
    public void Radios_are_disabled_under_the_environment_override_and_the_note_names_the_variable()
    {
        _channels.Channel = UpdateChannel.Preview;
        _channels.Source = ChannelSource.Environment;

        var page = Render<UpdatesPage>();

        page.Find(Radio(UpdateChannel.Preview)).HasAttribute("disabled").Should().BeTrue();
        page.Find(Radio(UpdateChannel.Stable)).HasAttribute("disabled").Should().BeTrue();
        page.Markup.Should().Contain("Set by DIFFUSIONNEXUS_CATALOG_CHANNEL for this run");
    }

    [Fact]
    public void An_ignored_environment_value_is_named()
    {
        _channels.IgnoredEnvironmentValue = "beta";

        var page = Render<UpdatesPage>();

        page.Find(".update-channel").TextContent.Should().Contain("DIFFUSIONNEXUS_CATALOG_CHANNEL is set to 'beta', which is neither Stable nor Preview, so it is ignored.");
    }

    [Fact]
    public void A_reset_settings_file_is_mentioned()
    {
        _channels.SettingsWereReset = true;

        var page = Render<UpdatesPage>();

        page.Markup.Should().Contain("The saved settings could not be read, so the channel was reset to Stable.");
    }

    [Fact]
    public void The_radios_stay_disabled_while_the_check_after_a_switch_runs()
    {
        _shell.CheckGate = new TaskCompletionSource();
        var page = Render<UpdatesPage>();

        page.Find(Radio(UpdateChannel.Preview)).Change("Preview");

        page.WaitForAssertion(() => page.Find(Radio(UpdateChannel.Stable)).HasAttribute("disabled").Should().BeTrue());

        _shell.CheckGate.SetResult();

        page.WaitForAssertion(() => page.Find(Radio(UpdateChannel.Stable)).HasAttribute("disabled").Should().BeFalse());
    }

    [Fact]
    public void Restart_and_install_shows_only_when_an_update_is_ready()
    {
        var page = Render<UpdatesPage>();
        page.FindAll("button").Should().NotContain(b => b.TextContent.Trim() == RestartButton);

        _log.MarkAvailable("0.5.0");
        _log.MarkUpdateReady("0.5.0");

        page.WaitForAssertion(() => page.FindAll("button").Should().Contain(b => b.TextContent.Trim() == RestartButton));
        page.Find(".app-status").TextContent.Should().Contain("v0.5.0 is ready to install");
    }

    [Fact]
    public void Restart_and_install_disappears_after_a_channel_switch_forgets_the_download()
    {
        _channels.Channel = UpdateChannel.Preview;
        var page = Render<UpdatesPage>();
        page.Find(".check-for-updates").Click();
        page.WaitForAssertion(() => _shell.Calls.Should().EndWith("check"));
        _log.MarkAvailable("0.5.0");
        _log.MarkUpdateReady("0.5.0");
        page.WaitForAssertion(() => page.FindAll("button").Should().Contain(b => b.TextContent.Trim() == RestartButton));

        page.Find(Radio(UpdateChannel.Stable)).Change("Stable");

        page.WaitForAssertion(() => page.FindAll("button").Should().NotContain(b => b.TextContent.Trim() == RestartButton));
    }

    [Fact]
    public void Restart_and_install_does_it_at_once_when_nothing_is_being_installed()
    {
        _log.MarkAvailable("0.5.0");
        _log.MarkUpdateReady("0.5.0");

        RestartButtonOf(Render<UpdatesPage>())!.Click();

        _shell.Calls.Should().Equal("quitAndInstall");
    }

    // #191: the setup program starts first and waits for Studio's end, so the question has to come before it.
    [Fact]
    public void Restart_and_install_asks_first_while_something_is_being_installed()
    {
        _closing.With(ClosingBench.Row("My Comfy", DiffusionNexus.Studio.Electron.Services.Installs.ProgramState.Installing));
        _log.MarkAvailable("0.5.0");
        _log.MarkUpdateReady("0.5.0");

        RestartButtonOf(Render<UpdatesPage>())!.Click();

        _shell.Calls.Should().BeEmpty();
        _closing.Sut.Question!.IsRestart.Should().BeTrue();
        _closing.Later();
        _closing.Sut.CloseAllTheSame();
        _shell.Calls.Should().Equal("quitAndInstall");
    }

    private AngleSharp.Dom.IElement? RestartButtonOf(IRenderedComponent<UpdatesPage> page) =>
        page.FindAll("button").SingleOrDefault(b => b.TextContent.Trim() == RestartButton);

    /// <summary>A page on Preview with a Preview update on offer, and a check that has its turn and no answer yet.</summary>
    private async Task<(IRenderedComponent<UpdatesPage> Page, Task Running)> PreviewUpdateReadyWhileACheckRuns()
    {
        _channels.Channel = UpdateChannel.Preview;
        _log.MarkAvailable("0.5.0");
        _log.MarkUpdateReady("0.5.0");
        _shell.CheckGate = new TaskCompletionSource();
        var running = Services.GetRequiredService<AppUpdateChecker>().CheckAsync();
        // Not WaitForAssertion: it looks again only when the page renders, and a check that hangs at the gate renders nothing.
        await Wait.Until(() => _shell.Calls.LastOrDefault() == "check", "the check to start");
        var page = Render<UpdatesPage>();
        RestartButtonOf(page).Should().NotBeNull();
        return (page, running);
    }

    // #119: the check after the switch forgets the old download, but only when its turn comes, up to 90 seconds later.
    [Fact]
    public async Task The_old_channels_update_is_gone_at_the_switch_though_another_check_still_runs()
    {
        var (page, running) = await PreviewUpdateReadyWhileACheckRuns();

        page.Find(Radio(UpdateChannel.Stable)).Change("Stable");

        page.WaitForAssertion(() => RestartButtonOf(page).Should().BeNull());
        running.IsCompleted.Should().BeFalse("the button must not wait for that check");
        page.Find(".app-status").TextContent.Should().Be("Checking the app…", "the new channel's check is waiting its turn");

        // What the old check still finds is not Stable's either.
        _log.MarkAvailable("0.5.1");
        _log.MarkUpdateReady("0.5.1");
        page.WaitForAssertion(() => RestartButtonOf(page).Should().BeNull());

        _shell.CheckGate!.TrySetResult();
        await running;
        page.WaitForAssertion(() => page.Find(".check-for-updates").HasAttribute("disabled").Should().BeFalse());
        RestartButtonOf(page).Should().BeNull();
    }

    // #123: once the switch is over nothing is asked any more, and an error that did not count is not the new channel's.
    [Fact]
    public async Task After_a_switch_that_only_met_the_old_channels_error_the_row_says_not_checked_yet()
    {
        _channels.Channel = UpdateChannel.Preview;
        _shell.CheckGate = new TaskCompletionSource();
        _log.MarkUpToDate();
        var page = Render<UpdatesPage>();

        page.Find(Radio(UpdateChannel.Stable)).Change("Stable");
        await Wait.Until(() => _shell.Calls.LastOrDefault() == "check", "the check to start");
        page.Find(".app-status").TextContent.Should().Be("Checking the app…");

        _log.MarkFailed("net::ERR_CONNECTION_RESET");        // no "checking" since the switch

        page.WaitForAssertion(() => page.Find(".app-status").TextContent.Should().Be("Not checked yet."));
    }

    [Fact]
    public async Task A_click_on_the_channel_in_effect_keeps_its_update()
    {
        var (page, running) = await PreviewUpdateReadyWhileACheckRuns();

        page.Find(Radio(UpdateChannel.Preview)).Change("Preview");

        page.WaitForAssertion(() => _channels.Switches.Should().Equal(UpdateChannel.Preview));
        RestartButtonOf(page).Should().NotBeNull();
        _shell.CheckGate!.TrySetResult();
        await running;
        page.WaitForAssertion(() => page.Find(".check-for-updates").HasAttribute("disabled").Should().BeFalse());
        RestartButtonOf(page).Should().NotBeNull();
    }

    [Fact]
    public async Task A_switch_that_was_not_saved_keeps_the_update()
    {
        var (page, running) = await PreviewUpdateReadyWhileACheckRuns();
        _channels.SwitchFailure = new IOException("settings.json is locked");

        page.Find(Radio(UpdateChannel.Stable)).Change("Stable");

        page.WaitForAssertion(() => page.Markup.Should().Contain("The channel could not be saved"));
        RestartButtonOf(page).Should().NotBeNull();
        _shell.CheckGate!.TrySetResult();
        await running;
    }

    [Fact]
    public void Check_for_updates_runs_a_check_on_the_current_channel()
    {
        var page = Render<UpdatesPage>();

        page.Find(".check-for-updates").Click();

        page.WaitForAssertion(() => _shell.Calls.Should().Equal(["autoInstallOnAppQuit=False", "allowPrerelease=False", "check"]));
    }

    [Fact]
    public void Shows_the_updater_log()
    {
        _log.Append("Following Stable app releases.");

        var page = Render<UpdatesPage>();

        page.Find(".log").TextContent.Should().Contain("Following Stable app releases.");
    }

    [Fact]
    public void Stops_listening_when_the_page_goes_away()
    {
        var page = Render<UpdatesPage>();

        page.Instance.Should().BeAssignableTo<IDisposable>();
        ((IDisposable)page.Instance).Dispose();

        // Raising both after disposal must not touch the disposed component.
        var act = () =>
        {
            _log.Append("after");
            return _channels.SwitchAsync(UpdateChannel.Preview);
        };
        act.Should().NotThrowAsync();
    }

    // Review of PR #2: the page must open whatever reading the settings does.
    [Fact]
    public void A_channel_that_cannot_be_resolved_still_opens_the_page_and_says_so()
    {
        _channels.ResolveFailure = new ArgumentException("An item with the same key has already been added.");

        var page = Render<UpdatesPage>();

        page.Find(".update-channel").TextContent.Should().Contain("The update channel could not be read");
        page.FindAll("input[name='update-channel']").Should().HaveCount(2);
    }
}
