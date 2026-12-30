using DiffusionNexus.Studio.Electron.Updates;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Updates;

/// <summary>
/// Copied from the installer's AppUpdateCheckerTests (2026-12-07). The app follows the Stable/Preview
/// setting of IUpdateChannelService; every check tells Electron's updater the channel and turns
/// install-on-quit off again, because the updater keeps whatever it was last told.
/// </summary>
public class AppUpdateCheckerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dn-app-updates-{Guid.NewGuid():N}");
    private readonly FakeUpdateChannelService _channels = new();
    private readonly FakeAppUpdaterShell _shell = new();
    private readonly FakeFeed _feed = new();
    private readonly UpdaterLog _log = new();

    // Installed by default, as every released build is. A test about a build without
    // app-update.yml (dotnet run, a test build) clears UpdateConfigPath itself.
    public AppUpdateCheckerTests()
    {
        Directory.CreateDirectory(_dir);
        Installed();
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string PinnedPath => Path.Combine(_dir, "pinned.yml");

    private readonly DiffusionNexus.Studio.Tests.Support.TestLog _studioLog = new();

    private AppUpdateChecker Create(TimeSpan? answerLimit = null) =>
        new(_channels, _shell, _log, _feed, PinnedPath, answerLimit, _studioLog.For<AppUpdateChecker>());

    // ---------- Studio's log (#99): every way a check comes to nothing is one warning ----------

    [Fact]
    public async Task A_check_that_throws_is_a_warning_in_the_log()
    {
        _shell.CheckFailure = new InvalidOperationException("net::ERR_INTERNET_DISCONNECTED at https://x.test/secret");

        await Create().CheckAsync();

        _studioLog.Messages.Should().Equal("The check for an update failed.");
        _studioLog.Log.Lines[0].Should().Match<DiffusionNexus.Studio.Core.Logging.LogLine>(l => l.Level == DiffusionNexus.Studio.Core.Logging.LineLevel.Warning && l.Detail!.Contains("ERR_INTERNET_DISCONNECTED"));
        _studioLog.NoMessageHolds("secret");
    }

    // Offline, electron-updater says it with an event alone.
    [Fact]
    public async Task A_check_the_updater_reports_as_failed_is_a_warning_in_the_log()
    {
        _shell.CheckGate = new TaskCompletionSource();
        var check = Create().CheckAsync();
        SpinWait.SpinUntil(() => _shell.Calls.Contains("check"), PatientWaits.Guard).Should().BeTrue();

        _log.MarkFailed("net::ERR_INTERNET_DISCONNECTED");
        await check.WaitAsync(PatientWaits.Guard);

        _studioLog.Log.Lines.Select(l => (l.Level, l.Message, l.Detail)).Should().Equal((DiffusionNexus.Studio.Core.Logging.LineLevel.Warning, "The check for an update failed.", "net::ERR_INTERNET_DISCONNECTED"));

        _log.MarkFailed("the download broke off");
        _studioLog.Messages.Should().Equal("The check for an update failed.", "The update of Studio failed.");
    }

    [Fact]
    public async Task A_check_nobody_answers_is_a_warning_in_the_log()
    {
        _shell.CheckGate = new TaskCompletionSource();

        await Create(TimeSpan.FromMilliseconds(50)).CheckAsync().WaitAsync(PatientWaits.Guard);

        _studioLog.Line("The check for an update failed.").Detail.Should().Contain("did not answer");
    }

    // The Preview channel asks for the list of releases first: offline, both fail.
    [Theory]
    [InlineData("throws")]
    [InlineData("event")]
    [InlineData("no answer")]
    public async Task A_release_list_that_cannot_be_read_is_the_one_warning_of_its_check(string how)
    {
        _channels.Channel = UpdateChannel.Preview;
        _feed.Failure = new HttpRequestException("no such host x.test");
        if (how == "throws") _shell.CheckFailure = new InvalidOperationException("offline");
        else _shell.CheckGate = new TaskCompletionSource();
        var checker = Create(how == "no answer" ? TimeSpan.FromMilliseconds(50) : null);

        var check = checker.CheckAsync();
        if (how == "event")
        {
            SpinWait.SpinUntil(() => _shell.Calls.Contains("check"), PatientWaits.Guard).Should().BeTrue();
            _log.MarkFailed("offline");
        }

        await check.WaitAsync(PatientWaits.Guard);
        var line = _studioLog.Log.Lines.Should().ContainSingle().Subject;
        (line.Level, line.Message).Should().Be((DiffusionNexus.Studio.Core.Logging.LineLevel.Warning, "The list of releases could not be read: the check looks at the newest one only."));
        line.Detail.Should().Contain("no such host x.test");

        // The next check has its own.
        _feed.Failure = null;
        _shell.CheckGate = null;
        _shell.CheckFailure = new InvalidOperationException("offline");
        await checker.CheckAsync();
        _studioLog.Messages.Last().Should().Be("The check for an update failed.");
    }

    [Fact]
    public async Task A_check_that_works_writes_no_warning()
    {
        await Create().CheckAsync();

        _studioLog.Messages.Should().BeEmpty();
    }

    /// <summary>An installed app: electron-builder's app-update.yml is on disk next to it.</summary>
    private string Installed()
    {
        var shipped = Path.Combine(_dir, "app-update.yml");
        File.WriteAllText(shipped, "owner: Into-The-Latent\nrepo: DiffusionNexus.Studio\nprovider: github\nupdaterCacheDirName: dn-updater\n");
        _shell.UpdateConfigPath = shipped;
        return shipped;
    }

    [Fact]
    public async Task Preview_allows_pre_releases_before_the_check_runs()
    {
        _channels.Channel = UpdateChannel.Preview;

        await Create().CheckAsync();

        _shell.Calls.Should().Equal(["autoInstallOnAppQuit=False", "allowPrerelease=True", "check"]);
    }

    [Fact]
    public async Task Stable_turns_pre_releases_off_before_the_check_runs()
    {
        _channels.Channel = UpdateChannel.Stable;

        await Create().CheckAsync();

        _shell.Calls.Should().Equal(["autoInstallOnAppQuit=False", "allowPrerelease=False", "check"]);
    }

    // The updater lives in Electron's main process and keeps whatever it was last told, so a
    // switch back to Stable has to be sent, not assumed.
    [Fact]
    public async Task A_channel_switch_between_checks_is_sent_to_the_updater_again()
    {
        var checker = Create();
        _channels.Channel = UpdateChannel.Preview;
        await checker.CheckAsync();

        _channels.Channel = UpdateChannel.Stable;
        await checker.CheckAsync();

        _shell.Calls.Should().Equal(["autoInstallOnAppQuit=False", "allowPrerelease=True", "check", "autoInstallOnAppQuit=False", "allowPrerelease=False", "check"]);
    }

    [Fact]
    public async Task The_channel_is_resolved_inside_the_check()
    {
        await Create().CheckAsync();

        _channels.ChannelResolutions.Should().Be(1);
    }

    [Fact]
    public async Task Outside_electron_it_does_nothing()
    {
        _shell.IsAvailable = false;

        await Create().CheckAsync();

        _shell.Calls.Should().BeEmpty();
        _log.Lines.Should().BeEmpty();
        _log.Status.Should().Be(AppUpdateStatus.Unavailable);
    }

    [Fact]
    public async Task A_failing_check_is_logged_and_never_thrown()
    {
        _shell.CheckFailure = new InvalidOperationException("net::ERR_INTERNET_DISCONNECTED");

        await Create().Invoking(c => c.CheckAsync()).Should().NotThrowAsync();

        _log.Lines.Should().ContainSingle(l => l.Contains("net::ERR_INTERNET_DISCONNECTED"));
    }

    // Review round 5: the turn was given back while the App row kept reading "Checking the app…".
    [Fact]
    public async Task A_failing_check_shows_on_the_page()
    {
        Installed();
        _log.MarkChecking();
        _shell.CheckFailure = new InvalidOperationException("the bridge went away");

        await Create().CheckAsync();

        _log.Status.Should().Be(AppUpdateStatus.Failed);
        _log.Error.Should().Be("the bridge went away");
    }

    [Fact]
    public async Task A_failing_check_leaves_a_running_download_on_offer()
    {
        _log.MarkAvailable("3.0.12");
        _shell.CheckFailure = new InvalidOperationException("the bridge went away");

        await Create().CheckAsync();

        _log.Status.Should().Be(AppUpdateStatus.Downloading);
    }

    // Review round 5: a pinned Preview check ended by an event, not by its task, with a Stable check
    // queued behind it. The Stable check must still undo the pin before it runs.
    [Fact]
    public async Task A_pinned_check_answered_only_by_an_event_hands_over_to_the_next_channel_cleanly()
    {
        var shipped = Installed();
        _channels.Channel = UpdateChannel.Preview;
        _feed.Tags = ["v3.0.8", "v3.1.0"];
        _shell.CheckGate = new TaskCompletionSource();
        var checker = Create();

        var preview = checker.CheckAsync();
        SpinWait.SpinUntil(() => _shell.Calls.Contains("check"), PatientWaits.Guard).Should().BeTrue();
        _channels.Channel = UpdateChannel.Stable;
        var stable = checker.CheckAsync();
        _shell.Calls.Count(c => c == "check").Should().Be(1, "the Stable check waits its turn");

        _shell.CheckGate = null;
        _log.MarkAvailable("3.1.0");
        await Task.WhenAll(preview, stable).WaitAsync(PatientWaits.Guard);

        _shell.Calls.Should().Equal([
            "autoInstallOnAppQuit=False", "allowPrerelease=True", $"configPath={PinnedPath}", "check",
            "autoInstallOnAppQuit=False", "allowPrerelease=False", $"configPath={shipped}", "check"]);
    }

    // ----- a check that never answers must not hold the next one (#56 testing) -----

    // ElectronNET 0.5.2 never completes its task when a check fails (see AppUpdateChecker). Only the
    // updater's error event arrives. The next check used to wait behind it for good, and with it the
    // page's radios and its "Check for updates".
    [Fact]
    public async Task A_failure_reported_only_by_the_updaters_event_ends_the_check()
    {
        _shell.CheckGate = new TaskCompletionSource();   // never completed, like ElectronNET's task
        var checker = Create();

        var first = checker.CheckAsync();
        SpinWait.SpinUntil(() => _shell.Calls.Contains("check"), PatientWaits.Guard).Should().BeTrue();
        first.IsCompleted.Should().BeFalse("nothing has answered yet");

        _log.MarkFailed("HttpError: 404");

        (await Task.WhenAny(first, Task.Delay(PatientWaits.Guard))).Should().BeSameAs(first);

        _shell.CheckGate = null;
        var second = checker.CheckAsync();
        (await Task.WhenAny(second, Task.Delay(PatientWaits.Guard))).Should().BeSameAs(second, "the failed check gave its turn back");
        _shell.Calls.Count(c => c == "check").Should().Be(2);
    }

    // ----- #123: "checking" handled after the check's own answer -----

    // Offline, press "Check for updates": the error is handled first. The row stayed on "Checking the app…".
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Checking_handled_after_the_checks_own_error_leaves_the_failure_on_the_page(bool whileTheCheckEnds)
    {
        Installed();
        _shell.CheckGate = new TaskCompletionSource();   // never completed, like ElectronNET's task for a failed check
        _shell.Events = () =>
        {
            _log.MarkFailed("net::ERR_INTERNET_DISCONNECTED");
            if (whileTheCheckEnds) _log.MarkChecking();
        };

        await Create().CheckAsync().WaitAsync(PatientWaits.Guard);
        if (!whileTheCheckEnds) _log.MarkChecking();

        _log.Status.Should().Be(AppUpdateStatus.Failed);
        _log.Error.Should().Be("net::ERR_INTERNET_DISCONNECTED");
    }

    [Theory]
    [InlineData("threw")]
    [InlineData("not answered")]
    public async Task Checking_handled_after_the_check_was_given_up_leaves_the_failure_on_the_page(string end)
    {
        Installed();
        if (end == "threw") _shell.CheckFailure = new InvalidOperationException("the bridge went away");
        else _shell.CheckGate = new TaskCompletionSource();
        var checker = Create(TimeSpan.FromMilliseconds(50));

        await checker.CheckAsync().WaitAsync(PatientWaits.Guard);
        _log.MarkChecking();

        _log.Status.Should().Be(AppUpdateStatus.Failed);
    }

    // The check ended before any of its events was handled: its turn is over all the same.
    [Fact]
    public async Task Checking_handled_after_the_check_ended_without_an_event_does_not_stay_on_the_page()
    {
        Installed();

        await Create().CheckAsync().WaitAsync(PatientWaits.Guard);
        _log.MarkChecking();

        _log.Status.Should().NotBe(AppUpdateStatus.Checking);
    }

    // Studio only: the page leaves the old channel's error out, the log on disk does not.
    [Fact]
    public async Task An_error_of_the_old_channel_after_a_switch_is_still_a_warning_in_the_log()
    {
        Installed();
        _channels.Channel = UpdateChannel.Preview;
        var checker = Create();
        _shell.Events = () => { _log.MarkChecking(); _log.MarkAvailable("3.1.0"); };
        await checker.CheckAsync();

        _channels.Channel = UpdateChannel.Stable;
        _shell.CheckGate = new TaskCompletionSource();
        _shell.Events = () => _log.MarkFailed("net::ERR_CONNECTION_RESET");
        await checker.CheckAsync().WaitAsync(PatientWaits.Guard);

        _log.Status.Should().Be(AppUpdateStatus.NotChecked);
        _studioLog.Line("The check for an update failed.").Detail.Should().Be("net::ERR_CONNECTION_RESET");
    }

    // The next press opens a turn of its own, so its "checking" shows.
    [Fact]
    public async Task The_press_after_a_failed_check_shows_checking_again()
    {
        Installed();
        var checker = Create();
        _shell.Events = () => _log.MarkFailed("net::ERR_INTERNET_DISCONNECTED");
        await checker.CheckAsync();
        _log.MarkChecking();

        AppUpdateStatus? during = null;
        _shell.Events = () => { _log.MarkChecking(); during = _log.Status; _log.MarkUpToDate(); };
        await checker.CheckAsync();

        during.Should().Be(AppUpdateStatus.Checking);
        _log.Status.Should().Be(AppUpdateStatus.UpToDate);
    }

    // Review round 1: ElectronNET's completion message goes through the same unwatched Task.Run as the
    // failure, so an answer in the updater's events ends the check whatever becomes of that message.
    [Theory]
    [InlineData("up to date")]
    [InlineData("found")]
    public async Task Any_answer_in_the_updaters_events_ends_the_check(string answer)
    {
        _shell.CheckGate = new TaskCompletionSource();
        var checker = new AppUpdateChecker(_channels, _shell, _log, _feed, PinnedPath, answerLimit: PatientWaits.Hold);

        var check = checker.CheckAsync();
        await Wait.Until(() => _shell.Calls.Contains("check"), "the check to start");
        if (answer == "found") _log.MarkAvailable("3.0.12"); else _log.MarkUpToDate();

        await check.WaitAsync(PatientWaits.Guard); // the event answered it: the limit is longer than this wait
    }

    [Theory]
    [InlineData("up to date")]
    [InlineData("found")]
    public async Task An_answer_in_the_updaters_events_stays_on_the_page_when_the_limit_passes(string answer)
    {
        _shell.CheckGate = new TaskCompletionSource();
        var limit = TimeSpan.FromMilliseconds(50);
        var checker = new AppUpdateChecker(_channels, _shell, _log, _feed, PinnedPath, answerLimit: limit);

        // Answered before the limit begins to run: a thread that stands still for a moment cannot turn the two round.
        _shell.Events = () => { if (answer == "found") _log.MarkAvailable("3.0.12"); else _log.MarkUpToDate(); };

        await checker.CheckAsync().WaitAsync(PatientWaits.Guard);
        await Task.Delay(4 * limit);
        _log.Status.Should().Be(answer == "found" ? AppUpdateStatus.Downloading : AppUpdateStatus.UpToDate);
    }

    // Review round 1: the limit knows what it is about, unlike an error event: a check, never a download.
    [Fact]
    public async Task A_check_that_never_answers_leaves_a_running_download_on_offer()
    {
        _log.MarkAvailable("3.0.12");
        _shell.CheckGate = new TaskCompletionSource();
        var checker = new AppUpdateChecker(_channels, _shell, _log, _feed, PinnedPath, answerLimit: TimeSpan.FromMilliseconds(50));

        await checker.CheckAsync().WaitAsync(PatientWaits.Guard);

        _log.Status.Should().Be(AppUpdateStatus.Downloading);
        _log.Lines.Should().Contain(l => l.Contains("did not answer"));
    }

    // Review round 1: a page on a dead circuit is the realistic thrower; the coordinator's Raise guards
    // against it for its own subscribers.
    [Fact]
    public async Task A_throwing_page_does_not_keep_the_check_waiting()
    {
        _shell.CheckGate = new TaskCompletionSource();
        var check = Create().CheckAsync();
        SpinWait.SpinUntil(() => _shell.Calls.Contains("check"), PatientWaits.Guard).Should().BeTrue();
        _log.Changed += () => throw new InvalidOperationException("dead circuit");

        _log.Invoking(l => l.MarkFailed("offline")).Should().Throw<InvalidOperationException>();

        (await Task.WhenAny(check, Task.Delay(PatientWaits.Guard))).Should().BeSameAs(check);
    }

    [Fact]
    public async Task A_check_that_never_answers_gives_its_turn_back_and_says_so()
    {
        _shell.CheckGate = new TaskCompletionSource();
        var checker = new AppUpdateChecker(_channels, _shell, _log, _feed, PinnedPath, answerLimit: TimeSpan.FromMilliseconds(50));

        var check = checker.CheckAsync();

        (await Task.WhenAny(check, Task.Delay(PatientWaits.Guard))).Should().BeSameAs(check);
        _log.Status.Should().Be(AppUpdateStatus.Failed);
        _log.Error.Should().Contain("did not answer");
    }

    [Fact]
    public async Task A_failure_from_before_the_check_does_not_end_it()
    {
        _log.MarkFailed("an earlier download failed");
        _shell.CheckGate = new TaskCompletionSource();

        var check = Create().CheckAsync();
        SpinWait.SpinUntil(() => _shell.Calls.Contains("check"), PatientWaits.Guard).Should().BeTrue();

        (await Task.WhenAny(check, Task.Delay(200))).Should().NotBeSameAs(check, "this check has not been answered");

        _shell.CheckGate.SetResult();
        (await Task.WhenAny(check, Task.Delay(PatientWaits.Guard))).Should().BeSameAs(check);
    }

    [Fact]
    public async Task A_slow_check_that_answers_in_time_is_waited_for()
    {
        _shell.CheckGate = new TaskCompletionSource();

        var check = Create().CheckAsync();
        SpinWait.SpinUntil(() => _shell.Calls.Contains("check"), PatientWaits.Guard).Should().BeTrue();

        (await Task.WhenAny(check, Task.Delay(200))).Should().NotBeSameAs(check);

        _shell.CheckGate.SetResult();
        (await Task.WhenAny(check, Task.Delay(PatientWaits.Guard))).Should().BeSameAs(check);
        _log.Status.Should().NotBe(AppUpdateStatus.Failed);
    }

    // ----- Preview means the highest version, not the newest-created release (PR #21 review) -----

    // electron-updater's Preview path takes the first feed entry. A Stable hotfix cut after a
    // pre-release is that first entry, and would hide the pre-release from every tester.
    [Fact]
    public async Task A_stable_hotfix_published_after_a_pre_release_does_not_hide_it_from_preview()
    {
        Installed();
        _channels.Channel = UpdateChannel.Preview;
        _feed.Tags = ["v3.0.8", "v3.1.0", "v3.0.7"];

        await Create().CheckAsync();

        _shell.Calls.Should().Equal(["autoInstallOnAppQuit=False", "allowPrerelease=True", $"configPath={PinnedPath}", "check"]);
        File.ReadAllText(PinnedPath).Should().Contain("releases/download/v3.1.0").And.Contain("updaterCacheDirName: 'dn-updater'");
        _feed.UrlsRead.Should().Equal(["https://github.com/Into-The-Latent/DiffusionNexus.Studio/releases.atom"]);
    }

    // The common case stays on electron-updater's own GitHub path, which also keeps its
    // differential downloads; the pin is only for the case that path gets wrong.
    [Fact]
    public async Task When_the_newest_release_is_also_the_highest_the_updater_is_left_alone()
    {
        Installed();
        _channels.Channel = UpdateChannel.Preview;
        _feed.Tags = ["v3.1.0", "v3.0.8"];

        await Create().CheckAsync();

        _shell.Calls.Should().Equal(["autoInstallOnAppQuit=False", "allowPrerelease=True", "check"]);
    }

    [Fact]
    public async Task An_unreadable_feed_falls_back_to_the_plain_check()
    {
        Installed();
        _channels.Channel = UpdateChannel.Preview;
        _feed.Failure = new HttpRequestException("offline");

        await Create().Invoking(c => c.CheckAsync()).Should().NotThrowAsync();

        _shell.Calls.Should().Equal(["autoInstallOnAppQuit=False", "allowPrerelease=True", "check"]);
    }

    // Setting the path goes through ElectronNET internals (see ElectronAppUpdaterShell). If that
    // throws, the check still runs, and the next one puts the shipped config back in case the
    // message did land.
    [Fact]
    public async Task An_updater_that_refuses_the_pin_still_checks_and_is_reset_next_time()
    {
        var shipped = Installed();
        _channels.Channel = UpdateChannel.Preview;
        _feed.Tags = ["v3.0.8", "v3.1.0"];
        _shell.ConfigPathFailure = new InvalidOperationException("bridge socket was not found");
        var checker = Create();

        await checker.CheckAsync();

        _shell.Calls.Should().Contain("check");
        _log.Lines.Should().Contain(l => l.Contains("bridge socket was not found"));

        _shell.ConfigPathFailure = null;
        _feed.Tags = ["v3.1.0", "v3.0.8"];
        _shell.Calls.Clear();
        await checker.CheckAsync();

        _shell.Calls.Should().Equal(["autoInstallOnAppQuit=False", "allowPrerelease=True", $"configPath={shipped}", "check"]);
    }

    // The reflection target, resolved against the ElectronNET package this build references: a
    // bump that renames it fails here, not in a tester's update check.
    [Fact]
    public void The_electronnet_bridge_the_pin_is_sent_over_still_exists()
    {
        ElectronAppUpdaterShell.BridgeEmit().Should().NotBeNull();
    }

    [Fact]
    public async Task Stable_never_reads_the_feed()
    {
        Installed();

        await Create().CheckAsync();

        _feed.UrlsRead.Should().BeEmpty();
        _shell.Calls.Should().Equal(["autoInstallOnAppQuit=False", "allowPrerelease=False", "check"]);
    }

    // A pinned updater only ever sees one release, so leaving it pinned would freeze Stable.
    [Fact]
    public async Task Switching_to_stable_after_a_pin_puts_the_shipped_config_back()
    {
        var shipped = Installed();
        _channels.Channel = UpdateChannel.Preview;
        _feed.Tags = ["v3.0.8", "v3.1.0"];
        var checker = Create();
        await checker.CheckAsync();
        _shell.Calls.Clear();

        _channels.Channel = UpdateChannel.Stable;
        await checker.CheckAsync();

        _shell.Calls.Should().Equal(["autoInstallOnAppQuit=False", "allowPrerelease=False", $"configPath={shipped}", "check"]);
    }

    // #68 review round 1: the pin line came with every check, so on Preview behind a newer Stable hotfix
    // each press still added three lines and ended the up-to-date entry before the check began.
    [Fact]
    public async Task Ten_checks_pinned_to_the_same_release_leave_one_pin_line_and_one_entry()
    {
        Installed();
        _channels.Channel = UpdateChannel.Preview;
        _feed.Tags = ["v3.0.8", "v3.1.0"];
        var checker = Create();

        // During the check, as electron-updater does: a "checking" after its end is a late one (#123) and writes nothing.
        _shell.Events = () => { _log.MarkChecking(); _log.MarkUpToDate(); };

        for (var i = 0; i < 10; i++) await checker.CheckAsync();

        _log.Lines.Should().HaveCount(4);
        _log.Lines.Count(l => l.StartsWith("A newer release was published after v3.1.0", StringComparison.Ordinal)).Should().Be(1);
        _log.Lines[^1].Should().StartWith("No update available");
    }

    [Fact]
    public async Task A_pin_to_another_release_or_after_the_pin_was_lifted_is_written_again()
    {
        Installed();
        _channels.Channel = UpdateChannel.Preview;
        var checker = Create();

        _feed.Tags = ["v3.0.8", "v3.1.0"];
        await checker.CheckAsync();
        _feed.Tags = ["v3.0.9", "v3.1.1", "v3.0.8"];
        await checker.CheckAsync();
        _feed.Tags = ["v3.1.1", "v3.0.9"];      // in order again: the pin is lifted
        await checker.CheckAsync();
        _feed.Tags = ["v3.0.10", "v3.1.1"];     // the same tag pinned again after the lift
        await checker.CheckAsync();

        _log.Lines.Where(l => l.StartsWith("A newer release", StringComparison.Ordinal)).Should().Equal(
            "A newer release was published after v3.1.0; checking v3.1.0 directly.",
            "A newer release was published after v3.1.1; checking v3.1.1 directly.",
            "A newer release was published after v3.1.1; checking v3.1.1 directly.");
    }

    [Fact]
    public async Task A_pin_that_failed_is_written_again_when_the_same_release_is_pinned_next()
    {
        // Between the two lines the log says the check could not pin; without the second line it
        // would read as if the last check had not been pinned either.
        Installed();
        _channels.Channel = UpdateChannel.Preview;
        _feed.Tags = ["v3.0.8", "v3.1.0"];
        var checker = Create();

        await checker.CheckAsync();
        _shell.ConfigPathFailure = new InvalidOperationException("bridge socket was not found");
        await checker.CheckAsync();
        _shell.ConfigPathFailure = null;
        await checker.CheckAsync();

        _log.Lines.Count(l => l.StartsWith("A newer release was published after v3.1.0", StringComparison.Ordinal)).Should().Be(2);
    }

    [Fact]
    public async Task A_pin_is_lifted_once_the_feed_is_back_in_order()
    {
        var shipped = Installed();
        _channels.Channel = UpdateChannel.Preview;
        _feed.Tags = ["v3.0.8", "v3.1.0"];
        var checker = Create();
        await checker.CheckAsync();
        _shell.Calls.Clear();

        _feed.Tags = ["v3.1.1", "v3.0.8", "v3.1.0"];
        await checker.CheckAsync();

        _shell.Calls.Should().Equal(["autoInstallOnAppQuit=False", "allowPrerelease=True", $"configPath={shipped}", "check"]);
    }

    // `dotnet run` inside Electron: no packaged app, so no app-update.yml to learn the repo from.
    [Fact]
    public async Task Without_a_shipped_config_the_feed_is_not_read()
    {
        _shell.UpdateConfigPath = null;
        _channels.Channel = UpdateChannel.Preview;

        await Create().CheckAsync();

        _feed.UrlsRead.Should().BeEmpty();
        _shell.Calls.Should().Equal(["autoInstallOnAppQuit=False", "allowPrerelease=True"]);
    }

    // Studio differs from the installer here. Without app-update.yml there is nothing to check
    // against: under dotnet run electron-updater would skip silently, and a test build (packaged
    // without the config on purpose) would fail with ENOENT on every start. So no check goes out,
    // and the page says why.
    [Fact]
    public async Task Without_a_shipped_config_it_says_the_build_is_not_installed_and_checks_nothing()
    {
        _shell.UpdateConfigPath = null;

        await Create().CheckAsync();

        _log.Status.Should().Be(AppUpdateStatus.NotInstalledBuild);
        _log.Lines.Should().Contain("This build is not installed, so there is no app update to check for.");
        _shell.Calls.Should().NotContain("check");
    }

    [Fact]
    public async Task An_installed_build_is_not_called_uninstalled()
    {
        Installed();

        await Create().CheckAsync();

        _log.Status.Should().NotBe(AppUpdateStatus.NotInstalledBuild);
    }

    // The startup check and every button press used to log "Following Stable app releases."
    // again, so the log filled with the same line.
    [Fact]
    public async Task The_channel_is_logged_once_until_it_changes()
    {
        Installed();
        var checker = Create();

        await checker.CheckAsync();
        await checker.CheckAsync();
        _channels.Channel = UpdateChannel.Preview;
        await checker.CheckAsync();

        _log.Lines.Where(l => l.StartsWith("Following", StringComparison.Ordinal))
            .Should().Equal("Following Stable app releases.", "Following Preview app releases.");
    }

    // PR #23 review: a channel switch checks by itself, and the startup check is fire-and-forget,
    // so two checks can overlap. A Preview check parked on the feed read would resume AFTER a
    // Stable check finished, pin the updater to a pre-release and download it on Stable.
    [Fact]
    public async Task Overlapping_checks_run_one_at_a_time_so_the_last_channel_wins()
    {
        var shipped = Installed();
        _channels.Channel = UpdateChannel.Preview;
        _feed.Tags = ["v3.0.8", "v3.1.0"];
        _feed.Gate = new TaskCompletionSource();
        var checker = Create();

        var preview = checker.CheckAsync();

        // Awaited, not asserted at once: the shipped config is read from disk before the feed is.
        await _feed.ReadStarted.Task.WaitAsync(PatientWaits.Guard);

        _channels.Channel = UpdateChannel.Stable;
        var stable = checker.CheckAsync();
        _shell.Calls.Should().Equal(["autoInstallOnAppQuit=False", "allowPrerelease=True"], "the Stable check waits its turn");

        _feed.Gate.SetResult();
        await Task.WhenAll(preview, stable);

        _shell.Calls.Should().Equal([
            "autoInstallOnAppQuit=False", "allowPrerelease=True", $"configPath={PinnedPath}", "check",
            "autoInstallOnAppQuit=False", "allowPrerelease=False", $"configPath={shipped}", "check"]);
    }

    [Fact]
    public async Task The_log_names_the_channel_in_our_words()
    {
        _channels.Channel = UpdateChannel.Preview;

        await Create().CheckAsync();

        _log.Lines.Should().Contain(l => l.Contains("Preview"));
        _log.Lines.Should().NotContain(l => l.Contains("beta") || l.Contains("prerelease"));
    }

    [Fact]
    public async Task Install_on_quit_is_turned_off_before_every_check()
    {
        var checker = Create();

        await checker.CheckAsync();
        await checker.CheckAsync();

        _shell.Calls.Should().Equal([
            "autoInstallOnAppQuit=False", "allowPrerelease=False", "check",
            "autoInstallOnAppQuit=False", "allowPrerelease=False", "check"]);
    }

    [Fact]
    public async Task A_failure_to_turn_off_install_on_quit_is_logged_and_the_check_still_runs()
    {
        _shell.AutoInstallFailure = new InvalidOperationException("bridge gone");

        await Create().CheckAsync();

        _shell.Calls.Should().Equal(["allowPrerelease=False", "check"]);
        _log.Lines.Should().Contain(l => l.Contains("Install-on-close could not be turned off (bridge gone)"));
    }

    [Fact]
    public async Task A_channel_switch_between_checks_forgets_the_download()
    {
        var checker = Create();
        _channels.Channel = UpdateChannel.Preview;
        await checker.CheckAsync();
        _log.MarkAvailable("0.5.0");
        _log.MarkUpdateReady("0.5.0");

        _channels.Channel = UpdateChannel.Stable;
        await checker.CheckAsync();

        _log.UpdateReady.Should().BeFalse();
        _log.UpdateAvailable.Should().BeFalse();
    }

    [Fact]
    public async Task The_first_check_does_not_forget_a_download()
    {
        _log.MarkAvailable("0.5.0");
        _log.MarkUpdateReady("0.5.0");

        await Create().CheckAsync();

        _log.UpdateReady.Should().BeTrue();
    }

    [Fact]
    public async Task A_check_on_the_same_channel_keeps_the_download()
    {
        var checker = Create();
        await checker.CheckAsync();
        _log.MarkAvailable("0.5.0");
        _log.MarkUpdateReady("0.5.0");

        await checker.CheckAsync();

        _log.UpdateReady.Should().BeTrue();
    }

    private sealed class FakeFeed : IAppReleaseFeed
    {
        public string[] Tags { get; set; } = [];
        public Exception? Failure { get; set; }
        public List<string> UrlsRead { get; } = [];

        /// <summary>When set, a read parks here until the test completes it.</summary>
        public TaskCompletionSource? Gate { get; set; }

        /// <summary>Completes when the first read arrives.</summary>
        public TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<string> ReadAsync(string url, CancellationToken ct = default)
        {
            UrlsRead.Add(url);
            ReadStarted.TrySetResult();
            if (Gate is not null) await Gate.Task;
            return await ReadCoreAsync();
        }

        private Task<string> ReadCoreAsync()
        {
            if (Failure is not null) return Task.FromException<string>(Failure);
            return Task.FromResult(
                "<feed xmlns=\"http://www.w3.org/2005/Atom\">"
                + string.Concat(Tags.Select(t => $"<entry><link rel=\"alternate\" href=\"https://github.com/o/r/releases/tag/{t}\"/></entry>"))
                + "</feed>");
        }
    }
}
