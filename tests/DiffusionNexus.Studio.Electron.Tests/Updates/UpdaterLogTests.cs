using DiffusionNexus.Studio.Electron.Updates;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Updates;

/// <summary>
/// The app updater's state, as the top bar and /updates read it. Electron's updater events are
/// wired into these methods once in Program.cs, so each one is what the user sees after that event.
/// </summary>
public class UpdaterLogTests
{
    private readonly ManualClock _clock = new();
    private readonly UpdaterLog _log;

    public UpdaterLogTests() => _log = new UpdaterLog { Time = _clock };

    /// <summary>A clock that stands at 12:00:00 UTC until a test moves it; local time is UTC here.</summary>
    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public void Advance(TimeSpan by) => _now += by;
    }

    [Fact]
    public void Starts_not_checked_with_nothing_waiting()
    {
        _log.Status.Should().Be(AppUpdateStatus.NotChecked);
        _log.UpdateAvailable.Should().BeFalse();
        _log.UpdateReady.Should().BeFalse();
    }

    [Fact]
    public void An_update_found_is_available_before_it_has_downloaded()
    {
        // The whole point of the top bar change: the user hears about an update when it is found,
        // not only minutes later when the download has finished.
        _log.MarkAvailable("3.0.8");

        _log.Status.Should().Be(AppUpdateStatus.Downloading);
        _log.Version.Should().Be("3.0.8");
        _log.UpdateAvailable.Should().BeTrue();
        _log.UpdateReady.Should().BeFalse();
        _log.Lines.Should().Equal("Update available: 3.0.8. Downloading...");
    }

    [Fact]
    public void Download_progress_is_kept_as_a_whole_percent()
    {
        _log.MarkAvailable("3.0.8");

        _log.MarkProgress(41.6);

        _log.DownloadPercent.Should().Be(42);
    }

    [Fact]
    public void A_downloaded_update_is_ready_and_still_available()
    {
        _log.MarkAvailable("3.0.8");

        _log.MarkUpdateReady("3.0.8");

        _log.Status.Should().Be(AppUpdateStatus.Ready);
        _log.UpdateReady.Should().BeTrue();
        _log.UpdateAvailable.Should().BeTrue();
        _log.Lines.Should().EndWith("Update 3.0.8 downloaded and ready to install.");
    }

    [Fact]
    public void Up_to_date_clears_nothing_waiting()
    {
        _log.MarkChecking();
        _log.Status.Should().Be(AppUpdateStatus.Checking);

        _log.MarkUpToDate();

        _log.Status.Should().Be(AppUpdateStatus.UpToDate);
        _log.UpdateAvailable.Should().BeFalse();
        _log.Lines.Should().Equal("Checking for updates...", "No update available - this is the latest version. Last checked at 12:00:00.");
    }

    // ----- #68: repeated checks do not fill the log -----

    [Fact]
    public void Ten_checks_while_up_to_date_leave_one_entry_with_the_time_of_the_last()
    {
        for (var i = 0; i < 10; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(7));
            _log.MarkChecking();
            _log.MarkUpToDate();
        }

        // 12:00:00 plus 10 x 7 s: the entry moved on with every press, so the button visibly did something.
        _log.Lines.Should().Equal("Checking for updates...", "No update available - this is the latest version. Last checked at 12:01:10.");
    }

    [Fact]
    public void A_check_under_way_after_an_up_to_date_entry_adds_no_line_of_its_own()
    {
        _log.MarkChecking();
        _log.MarkUpToDate();

        _log.MarkChecking();

        // The status reads Checking meanwhile; the entry gets its new time when the answer comes.
        _log.Status.Should().Be(AppUpdateStatus.Checking);
        _log.Lines.Should().HaveCount(2);
    }

    [Fact]
    public void An_error_between_two_up_to_date_checks_stays_visible()
    {
        _log.MarkChecking();
        _log.MarkUpToDate();
        _clock.Advance(TimeSpan.FromMinutes(1));
        _log.MarkChecking();
        _log.MarkCheckFailed("offline");
        _clock.Advance(TimeSpan.FromMinutes(1));
        _log.MarkChecking();
        _log.MarkUpToDate();

        _log.Lines.Should().Equal(
            "Checking for updates...",
            "No update available - this is the latest version. Last checked at 12:00:00.",
            "Updater error: offline",
            "Checking for updates...",
            "No update available - this is the latest version. Last checked at 12:02:00.");
    }

    [Fact]
    public void An_error_event_between_two_up_to_date_checks_stays_visible()
    {
        _log.MarkChecking();
        _log.MarkUpToDate();
        _log.MarkChecking();
        _log.MarkFailed("net::ERR_INTERNET_DISCONNECTED");
        _log.MarkChecking();
        _log.MarkUpToDate();

        _log.Lines.Should().HaveCount(5).And.Contain("Updater error: net::ERR_INTERNET_DISCONNECTED");
    }

    [Fact]
    public void A_channel_line_ends_the_entry_so_the_next_check_writes_its_own()
    {
        _log.MarkChecking();
        _log.MarkUpToDate();
        _log.Append("Following Preview app releases.");
        _log.MarkChecking();
        _log.MarkUpToDate();

        _log.Lines.Should().Equal(
            "Checking for updates...",
            "No update available - this is the latest version. Last checked at 12:00:00.",
            "Following Preview app releases.",
            "Checking for updates...",
            "No update available - this is the latest version. Last checked at 12:00:00.");
    }

    [Fact]
    public void An_update_found_after_an_up_to_date_entry_gets_its_own_line()
    {
        _log.MarkChecking();
        _log.MarkUpToDate();
        _log.MarkChecking();
        _log.MarkAvailable("3.1.0");

        _log.Lines.Should().EndWith("Update available: 3.1.0. Downloading...").And.HaveCount(3);
    }

    [Fact]
    public void An_up_to_date_answer_has_its_state_before_it_ends_the_checks_turn()
    {
        _log.MarkChecking();
        AppUpdateStatus? seen = null;
        _log.CheckAnswered += () => seen = _log.Status;

        _log.MarkUpToDate();

        seen.Should().Be(AppUpdateStatus.UpToDate);
    }

    [Fact]
    public void A_refreshed_entry_still_raises_changed()
    {
        _log.MarkChecking();
        _log.MarkUpToDate();
        _clock.Advance(TimeSpan.FromSeconds(30));
        var lastSeen = new List<string>();
        _log.Changed += () => lastSeen.Add(_log.Lines[^1]);

        _log.MarkChecking();
        _log.MarkUpToDate();

        // The page renders on Changed, so the last one must come after the new time was written.
        lastSeen[^1].Should().EndWith("Last checked at 12:00:30.");
    }

    [Fact]
    public void A_failure_keeps_its_message()
    {
        _log.MarkFailed("net::ERR_INTERNET_DISCONNECTED");

        _log.Status.Should().Be(AppUpdateStatus.Failed);
        _log.Error.Should().Be("net::ERR_INTERNET_DISCONNECTED");
        _log.Lines.Should().Equal("Updater error: net::ERR_INTERNET_DISCONNECTED");
    }

    // What electron-updater's createHttpError builds for a 404, line breaks included. Electron's net
    // module reports no status message, hence the space and nothing else on the first line.
    private const string Http404 =
        "404 \n\"method: GET url: https://github.com/Into-The-Latent/DiffusionNexus.Studio/releases.atom\\n\\n" +
        "Please double check that your authentication token is correct. Due to security reasons, actual status maybe not reported, but 404.\\n\"\n" +
        "Headers: { \"cache-control\": \"no-cache\", \"set-cookie\": [ \"_gh_sess=abc; path=/\" ] }";

    [Fact]
    public void An_http_failure_shows_the_status_and_the_address_and_logs_everything()
    {
        _log.MarkFailed(Http404);

        _log.Error.Should().Be("404 from https://github.com/Into-The-Latent/DiffusionNexus.Studio/releases.atom");
        _log.Lines.Should().Equal($"Updater error: {Http404}");
    }

    [Fact]
    public void A_status_message_stays_with_the_status()
    {
        _log.MarkFailed("500 Internal Server Error\n\"method: GET url: https://example.com/feed\\n\\n  Data:\\n  oops\"\nHeaders: {}");

        _log.Error.Should().Be("500 Internal Server Error from https://example.com/feed");
    }

    [Fact]
    public void Any_other_failure_shows_its_first_line()
    {
        _log.MarkFailed("ENOENT: no such file or directory, open 'app-update.yml'\n    at open (node:fs:1)");

        _log.Error.Should().Be("ENOENT: no such file or directory, open 'app-update.yml'");
        _log.Lines.Single().Should().Contain("at open (node:fs:1)");
    }

    [Fact]
    public void A_single_endless_line_is_cut()
    {
        _log.MarkFailed(new string('x', 500));

        _log.Error.Should().Be(new string('x', 200) + "…");
        _log.Lines.Single().Should().HaveLength("Updater error: ".Length + 500);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n  ")]
    [InlineData(null)]   // electron-updater can emit an error that is no Error object; its .message arrives as null
    public void A_failure_with_no_words_still_has_a_message(string? error)
    {
        _log.MarkFailed(error);

        _log.Error.Should().Be("No details were given.");
    }

    // A re-check fires "checking" again. Once a download is on disk that must not hide it: the
    // restart button would vanish for an update that is still waiting to be installed.
    [Fact]
    public void A_later_check_does_not_hide_an_update_that_is_ready()
    {
        _log.MarkUpdateReady("3.0.8");

        _log.MarkChecking();
        _log.MarkUpToDate();

        _log.Status.Should().Be(AppUpdateStatus.Ready);
        _log.UpdateReady.Should().BeTrue();
    }

    // PR #23 review: switching channel re-checks by itself, and that check answers "checking" then
    // "not available" while electron-updater is still downloading what the last one found. The
    // App row said "up to date" over a log still counting percent.
    [Fact]
    public void A_later_check_does_not_hide_a_running_download()
    {
        _log.MarkAvailable("3.1.0");

        _log.MarkChecking();
        _log.MarkUpToDate();

        _log.Status.Should().Be(AppUpdateStatus.Downloading);
        _log.UpdateAvailable.Should().BeTrue();
    }

    // An error is the only way a download ends other than Ready, so it must get through -- but
    // the error event does not say whether it was the download or an overlapping check that
    // failed. Progress that goes on afterwards proves the download is alive.
    [Fact]
    public void A_failure_ends_a_download_and_progress_that_goes_on_after_it_brings_the_download_back()
    {
        _log.MarkAvailable("3.1.0");

        _log.MarkFailed("offline");
        _log.Status.Should().Be(AppUpdateStatus.Failed);

        _log.MarkProgress(60);
        _log.Status.Should().Be(AppUpdateStatus.Failed, "one tick can be left over from a dead download (#123)");
        _log.MarkProgress(61);

        _log.Status.Should().Be(AppUpdateStatus.Downloading);
        _log.DownloadPercent.Should().Be(61);
    }

    // ----- #123: a download failed, and a tick that was still on its way is handled after the error. The row
    // read "Downloading… 41%" and stood still until a check found the update again -----

    [Fact]
    public void One_tick_handled_after_the_downloads_error_leaves_the_row_on_failed()
    {
        _log.MarkAvailable("3.1.0");
        _log.MarkProgress(40);
        _log.MarkFailed("net::ERR_CONNECTION_RESET");
        var raised = 0;
        _log.Changed += () => raised++;

        _log.MarkProgress(41);

        _log.Status.Should().Be(AppUpdateStatus.Failed);
        _log.Error.Should().Be("net::ERR_CONNECTION_RESET");
        _log.DownloadPercent.Should().Be(40);
        raised.Should().Be(0, "nothing on the page changed");
    }

    // 41.0 and 41.4 are both "41%": that says no more than one of them.
    [Fact]
    public void The_same_percent_twice_after_the_error_is_no_proof()
    {
        _log.MarkAvailable("3.1.0");
        _log.MarkFailed("net::ERR_CONNECTION_RESET");

        _log.MarkProgress(41);
        _log.MarkProgress(41.4);

        _log.Status.Should().Be(AppUpdateStatus.Failed);
    }

    // The first tick can repeat the percent shown before the error, and the second can be that percent.
    [Theory]
    [InlineData(40, 41)]
    [InlineData(39, 40)]
    public void The_percent_shown_before_the_error_counts_like_any_other(int first, int second)
    {
        _log.MarkAvailable("3.1.0");
        _log.MarkProgress(40);
        _log.MarkFailed("503 from GitHub");

        _log.MarkProgress(first);
        _log.Status.Should().Be(AppUpdateStatus.Failed);
        _log.MarkProgress(second);

        _log.Status.Should().Be(AppUpdateStatus.Downloading);
        _log.DownloadPercent.Should().Be(second);
    }

    [Fact]
    public void A_second_error_starts_the_count_again()
    {
        _log.MarkAvailable("3.1.0");
        _log.MarkFailed("503 from GitHub");
        _log.MarkProgress(41);
        _log.MarkFailed("net::ERR_CONNECTION_RESET");

        _log.MarkProgress(42);

        _log.Status.Should().Be(AppUpdateStatus.Failed);
    }

    // "Checking" and "up to date" say nothing about the download, and "up to date" would not take a "Downloading" away again.
    [Fact]
    public void A_late_tick_during_the_next_check_does_not_bring_the_dead_download_back()
    {
        _log.MarkAvailable("3.1.0");
        _log.MarkFailed("net::ERR_CONNECTION_RESET");

        _log.MarkChecking();
        _log.MarkProgress(41);
        _log.Status.Should().Be(AppUpdateStatus.Checking);
        _log.MarkUpToDate();

        _log.Status.Should().Be(AppUpdateStatus.UpToDate);
    }

    [Fact]
    public void After_the_update_is_found_again_the_first_tick_shows()
    {
        _log.MarkAvailable("3.1.0");
        _log.MarkFailed("net::ERR_CONNECTION_RESET");

        _log.MarkChecking();
        _log.MarkAvailable("3.1.0");
        _log.MarkProgress(3);

        _log.Status.Should().Be(AppUpdateStatus.Downloading);
        _log.DownloadPercent.Should().Be(3);
    }

    [Fact]
    public void An_error_that_was_not_the_downloads_still_ends_ready()
    {
        _log.MarkAvailable("3.1.0");
        _log.MarkFailed("503 from GitHub");
        _log.MarkProgress(100);

        _log.MarkUpdateReady("3.1.0");
        _log.MarkProgress(99);

        _log.Status.Should().Be(AppUpdateStatus.Ready);
    }

    // Outside Electron there is no updater at all; the page header already says so, so no line.
    [Fact]
    public void Unavailable_is_a_state_not_a_log_line()
    {
        _log.MarkUnavailable();

        _log.Status.Should().Be(AppUpdateStatus.Unavailable);
        _log.Lines.Should().BeEmpty();
    }

    // electron-updater skips an unpackaged app without firing a single event, which left the log
    // ending at "Following Stable app releases." as if the check had hung.
    [Fact]
    public void A_build_that_is_not_installed_says_why_nothing_was_checked()
    {
        _log.MarkNotInstalledBuild();

        _log.Status.Should().Be(AppUpdateStatus.NotInstalledBuild);
        _log.Lines.Should().Equal("This build is not installed, so there is no app update to check for.");
    }

    [Fact]
    public void The_not_installed_line_is_written_once()
    {
        _log.MarkNotInstalledBuild();
        _log.MarkNotInstalledBuild();

        _log.Lines.Should().ContainSingle();
    }

    [Fact]
    public void Every_state_change_raises_changed()
    {
        var raised = 0;
        _log.Changed += () => raised++;

        _log.MarkChecking();
        _log.MarkAvailable("3.0.8");
        _log.MarkProgress(10);
        _log.MarkUpdateReady("3.0.8");
        _log.MarkFailed("x");
        _log.MarkUnavailable();
        _log.MarkNotInstalledBuild();

        // Append raises it too, so a mark that also writes a line may raise it twice; what matters
        // is that none of them is silent.
        raised.Should().BeGreaterThanOrEqualTo(7);
    }

    [Fact]
    public void Forget_download_hides_the_ready_update()
    {
        _log.MarkAvailable("0.5.0");
        _log.MarkUpdateReady("0.5.0");

        _log.ForgetDownload();

        _log.UpdateReady.Should().BeFalse();
        _log.UpdateAvailable.Should().BeFalse();
        _log.Status.Should().Be(AppUpdateStatus.NotChecked);
        _log.Version.Should().BeNull();
        _log.Lines.Should().Contain("Channel switched: the 0.5.0 update is no longer offered.");
    }

    [Fact]
    public void Forget_download_while_downloading_stops_offering_it()
    {
        _log.MarkAvailable("0.5.0");
        _log.MarkProgress(40);

        _log.ForgetDownload();

        _log.UpdateAvailable.Should().BeFalse();
        _log.DownloadPercent.Should().BeNull();
    }

    [Fact]
    public void A_late_ready_for_the_forgotten_version_is_not_offered()
    {
        _log.MarkAvailable("0.5.0");
        _log.ForgetDownload();

        _log.MarkUpdateReady("0.5.0");

        _log.UpdateReady.Should().BeFalse();
        _log.Lines.Should().Contain("A download from the previous channel finished (0.5.0); it is not offered.");
    }

    [Fact]
    public void A_late_progress_tick_for_the_forgotten_version_does_not_bring_it_back()
    {
        _log.MarkAvailable("0.5.0");
        _log.ForgetDownload();

        _log.MarkProgress(90);

        _log.UpdateAvailable.Should().BeFalse();
    }

    [Fact]
    public void The_same_version_found_again_on_the_new_channel_is_offered()
    {
        _log.MarkAvailable("0.5.0");
        _log.MarkUpdateReady("0.5.0");
        _log.ForgetDownload();

        _log.MarkChecking();
        _log.MarkAvailable("0.5.0");
        _log.MarkUpdateReady("0.5.0");

        _log.UpdateReady.Should().BeTrue();
    }

    [Fact]
    public void Forget_download_with_nothing_downloaded_writes_no_line()
    {
        _log.MarkChecking();
        _log.MarkUpToDate();
        var lines = _log.Lines.Count;

        _log.ForgetDownload();

        _log.Lines.Should().HaveCount(lines);
    }

    // #116: "up to date", "the check failed" and "checking" are what the old channel's check came to. The new channel was
    // not asked yet.
    [Theory]
    [InlineData("up to date")]
    [InlineData("failed")]
    [InlineData("checking")]
    public void A_switch_does_not_keep_the_old_channels_result(string result)
    {
        _log.MarkChecking();
        if (result == "up to date") _log.MarkUpToDate();
        if (result == "failed") _log.MarkCheckFailed("The update check did not answer within 90 seconds.");
        AppUpdateStatus? shown = null;
        _log.Changed += () => shown = _log.Status;

        _log.ForgetDownload();

        _log.Status.Should().Be(AppUpdateStatus.NotChecked);
        _log.Error.Should().BeNull();
        shown.Should().Be(AppUpdateStatus.NotChecked, "the page renders on Changed");
    }

    // That is about the build, not about a channel.
    [Fact]
    public void A_switch_in_a_build_that_is_not_installed_says_so_only_once()
    {
        _log.MarkNotInstalledBuild();

        _log.ForgetDownload();
        _log.Status.Should().Be(AppUpdateStatus.NotInstalledBuild);
        _log.MarkNotInstalledBuild();

        _log.Lines.Should().ContainSingle();
    }

    [Fact]
    public void A_switch_outside_electron_still_says_there_is_no_updater()
    {
        _log.MarkUnavailable();

        _log.ForgetDownload();

        _log.Status.Should().Be(AppUpdateStatus.Unavailable);
    }

    // Review of PR #2: electron-updater does not start a second download while one runs; a check on
    // the new channel that finds another version gets the running download back. So the Preview
    // download finishes after Stable found 0.4.1, and must not be offered.
    [Fact]
    public void A_stale_download_that_finishes_after_another_version_was_found_is_not_offered()
    {
        _log.MarkAvailable("0.5.0");
        _log.ForgetDownload();
        _log.MarkChecking();
        _log.MarkAvailable("0.4.1");

        _log.MarkUpdateReady("0.5.0");

        _log.UpdateReady.Should().BeFalse();
        _log.Version.Should().BeNull();
        _log.Status.Should().Be(AppUpdateStatus.NotChecked);
        _log.Lines.Should().Contain(l => l.Contains("(0.5.0)") && l.Contains("Check for updates again"));
    }

    [Fact]
    public void After_the_stale_download_the_next_check_offers_the_new_channels_version()
    {
        _log.MarkAvailable("0.5.0");
        _log.ForgetDownload();
        _log.MarkChecking();
        _log.MarkAvailable("0.4.1");
        _log.MarkUpdateReady("0.5.0");

        _log.MarkChecking();
        _log.MarkAvailable("0.4.1");
        _log.MarkUpdateReady("0.4.1");

        _log.UpdateReady.Should().BeTrue();
        _log.Version.Should().Be("0.4.1");
    }

    // Review round 2: an overlapping check that fails sets Failed while the download keeps running.
    // A channel switch then must still drop it, or its progress brings it back as Ready on Stable.
    [Fact]
    public void A_switch_after_a_failed_overlapping_check_still_drops_the_running_download()
    {
        _log.MarkAvailable("1.1.0");
        _log.MarkProgress(10);
        _log.MarkFailed("503 from GitHub");

        _log.ForgetDownload();
        _log.MarkChecking();
        _log.MarkUpToDate();
        _log.MarkProgress(50);
        _log.MarkUpdateReady("1.1.0");

        _log.UpdateReady.Should().BeFalse();
        _log.UpdateAvailable.Should().BeFalse();
    }

    // ----- #112: "available" and "downloaded" of one check are sent almost at the same moment when the version is on disk
    // already, and ElectronNET runs each handler in a Task.Run of its own, so either can be handled first -----

    [Fact]
    public void Downloaded_handled_before_found_after_a_channel_switch_is_offered()
    {
        _log.MarkChecking();
        _log.MarkAvailable("3.0.19");
        _log.MarkUpdateReady("3.0.19");
        _log.ForgetDownload();

        _log.MarkChecking();
        _log.MarkUpdateReady("3.0.19");
        _log.UpdateReady.Should().BeFalse("this channel has not found it yet");
        _log.MarkAvailable("3.0.19");

        _log.Status.Should().Be(AppUpdateStatus.Ready);
        _log.Version.Should().Be("3.0.19");
        _log.Lines.Should().NotContain(l => l.Contains("it is not offered"));
        _log.Lines.Should().EndWith("Update available: 3.0.19. It is already downloaded and ready to install.");
    }

    [Fact]
    public void Downloaded_handled_before_found_on_a_repeated_check_stays_ready()
    {
        _log.MarkChecking();
        _log.MarkAvailable("3.0.19");
        _log.MarkUpdateReady("3.0.19");

        _log.MarkChecking();
        _log.MarkUpdateReady("3.0.19");
        _log.MarkAvailable("3.0.19");

        _log.Status.Should().Be(AppUpdateStatus.Ready);
        _log.Version.Should().Be("3.0.19");
        _log.Lines.Should().EndWith("Update available: 3.0.19. It is already downloaded and ready to install.");
    }

    // The real thing: two pool threads, both orders and everything between them. Without the state lock a run now and then lost
    // the "downloaded" to a NullReferenceException.
    [Fact]
    public async Task Found_and_downloaded_handled_at_the_same_time_always_end_ready()
    {
        for (var run = 0; run < 2000; run++)
        {
            var log = new UpdaterLog();
            log.MarkAvailable("3.0.19");
            log.ForgetDownload();
            log.MarkChecking();

            using var start = new Barrier(2);
            await Task.WhenAll(
                Task.Run(() => { start.SignalAndWait(); log.MarkAvailable("3.0.19"); }),
                Task.Run(() => { start.SignalAndWait(); log.MarkUpdateReady("3.0.19"); }));

            log.Status.Should().Be(AppUpdateStatus.Ready, "run {0} wrote: {1}", run, string.Join(" | ", log.Lines));
            log.Version.Should().Be("3.0.19");
            log.Lines.Should().NotContain(l => l.Contains("it is not offered"));
        }
    }

    // The old channel's download can also finish while the new channel's check is under way. The answer decides.
    [Fact]
    public void A_stale_download_that_finishes_during_the_check_is_not_offered_when_the_check_finds_nothing()
    {
        _log.MarkAvailable("0.5.0");
        _log.ForgetDownload();

        _log.MarkChecking();
        _log.MarkUpdateReady("0.5.0");
        _log.Status.Should().Be(AppUpdateStatus.Checking);
        _log.MarkUpToDate();

        _log.Status.Should().Be(AppUpdateStatus.UpToDate);
        _log.UpdateAvailable.Should().BeFalse();
        _log.Lines.Should().Contain("A download finished (0.5.0). It is offered only if the running check finds it.");
    }

    [Fact]
    public void A_stale_download_that_finishes_during_the_check_is_not_offered_when_the_check_finds_another_version()
    {
        _log.MarkAvailable("0.5.0");
        _log.ForgetDownload();

        _log.MarkChecking();
        _log.MarkUpdateReady("0.5.0");
        _log.MarkAvailable("0.4.1");

        _log.Status.Should().Be(AppUpdateStatus.Downloading);
        _log.Version.Should().Be("0.4.1");
    }

    // Once the answer is in, no check is under way to leave the decision to: the page would say "Checking" for ever.
    [Fact]
    public void A_stale_download_that_finishes_after_the_check_found_another_version_is_refused_at_once()
    {
        _log.MarkAvailable("0.5.0");
        _log.ForgetDownload();

        _log.MarkChecking();
        _log.MarkAvailable("0.4.1");
        _log.MarkUpdateReady("0.5.0");

        _log.Status.Should().Be(AppUpdateStatus.NotChecked);
        _log.Lines.Should().EndWith("A download from the previous channel finished (0.5.0); it is not offered. Check for updates again to download 0.4.1.");
    }

    // The switch ends the old channel's check too: its answer decides nothing here.
    [Fact]
    public void A_stale_download_that_finishes_between_the_switch_and_its_check_is_refused_at_once()
    {
        _log.MarkAvailable("0.5.0");
        _log.MarkChecking();
        _log.ForgetDownload();

        _log.MarkUpdateReady("0.5.0");

        _log.Status.Should().Be(AppUpdateStatus.NotChecked);
        _log.Lines.Should().EndWith("A download from the previous channel finished (0.5.0); it is not offered.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_stale_download_that_finishes_after_the_check_failed_is_refused_at_once(bool byAnErrorEvent)
    {
        _log.MarkAvailable("0.5.0");
        _log.ForgetDownload();

        _log.MarkChecking();
        if (byAnErrorEvent) _log.MarkFailed("offline"); else _log.MarkCheckFailed("offline");
        _log.MarkUpdateReady("0.5.0");

        _log.Status.Should().Be(AppUpdateStatus.Failed);
        _log.Lines.Should().EndWith("A download from the previous channel finished (0.5.0); it is not offered.");
    }

    // Stable found 0.4.1 but was handed the running 0.5.0 download, which finishes while the next check is under way.
    [Fact]
    public void A_stale_download_that_finishes_during_a_repeated_check_leaves_the_answer_to_that_check()
    {
        _log.MarkAvailable("0.5.0");
        _log.ForgetDownload();
        _log.MarkChecking();
        _log.MarkAvailable("0.4.1");

        _log.MarkChecking();
        _log.MarkUpdateReady("0.5.0");
        _log.Status.Should().Be(AppUpdateStatus.Checking);
        _log.Version.Should().BeNull();
        _log.MarkCheckFailed("offline");

        _log.Status.Should().Be(AppUpdateStatus.Failed, "0.4.1 never started downloading");
    }

    // ----- #116: a check given up on after 90 s still runs inside electron-updater, and a check after the switch is handed that
    // running one back without a "checking" of its own. Its answer is the old channel's -----

    [Fact]
    public void An_answer_from_a_check_started_before_the_switch_is_not_offered()
    {
        _log.MarkChecking();
        _log.ForgetDownload();
        var answered = 0;
        _log.CheckAnswered += () => answered++;

        _log.MarkAvailable("0.5.0");
        _log.UpdateAvailable.Should().BeFalse();
        answered.Should().Be(1, "the turn of the check after the switch must still end");
        _log.MarkProgress(50);
        _log.UpdateAvailable.Should().BeFalse();
        _log.MarkUpdateReady("0.5.0");

        _log.UpdateAvailable.Should().BeFalse();
        _log.UpdateReady.Should().BeFalse();
        _log.Version.Should().BeNull();
        _log.Lines.Should().Contain("A check from the previous channel answered (0.5.0); it is not offered. Check for updates again.");
    }

    // The same with the version on disk already, and "downloaded" handled first (#112).
    [Fact]
    public void An_answer_from_a_check_started_before_the_switch_is_not_offered_when_downloaded_is_handled_first()
    {
        _log.MarkChecking();
        _log.ForgetDownload();

        _log.MarkUpdateReady("0.5.0");
        _log.MarkAvailable("0.5.0");

        _log.UpdateAvailable.Should().BeFalse();
        _log.Version.Should().BeNull();
    }

    [Fact]
    public void After_such_an_answer_a_real_check_on_the_new_channel_is_offered()
    {
        _log.MarkChecking();
        _log.ForgetDownload();
        _log.MarkAvailable("0.5.0");
        _log.MarkProgress(50);
        _log.MarkUpdateReady("0.5.0");

        _log.MarkChecking();
        _log.MarkAvailable("0.5.0");
        _log.MarkUpdateReady("0.5.0");

        _log.UpdateReady.Should().BeTrue();
    }

    // The new channel was never asked, so the page must not say "up to date" for it.
    [Fact]
    public void A_no_update_answer_from_a_check_started_before_the_switch_does_not_count()
    {
        _log.MarkChecking();
        _log.MarkCheckFailed("The update check did not answer within 90 seconds.");
        _log.ForgetDownload();
        var answered = 0;
        _log.CheckAnswered += () => answered++;

        _log.MarkUpToDate();

        answered.Should().Be(1, "the turn of the check after the switch must still end");
        _log.Status.Should().Be(AppUpdateStatus.NotChecked);
        _log.Lines.Should().NotContain(l => l.StartsWith("No update available"));
        _log.Lines.Should().Contain(l => l.Contains("A check from the previous channel answered") && l.Contains("Check for updates again"));
    }

    [Fact]
    public void After_such_a_no_update_answer_a_real_check_on_the_new_channel_counts()
    {
        _log.MarkChecking();
        _log.ForgetDownload();
        _log.MarkUpToDate();

        _log.MarkChecking();
        _log.MarkUpToDate();

        _log.Status.Should().Be(AppUpdateStatus.UpToDate);
        _log.Lines.Should().Contain(l => l.StartsWith("No update available"));
    }

    // ----- #123: switch the channel, and the check or download of the old channel fails after it. The row said
    // "The app check failed" for the new channel -----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_error_of_the_old_channel_after_the_switch_does_not_count(bool ofADownload)
    {
        _log.MarkChecking();
        if (ofADownload) _log.MarkAvailable("3.1.0");
        _log.ForgetDownload();
        var answered = 0;
        _log.CheckAnswered += () => answered++;

        _log.MarkFailed("net::ERR_CONNECTION_RESET");

        answered.Should().Be(1, "the turn of the check after the switch must still end");
        _log.Status.Should().Be(AppUpdateStatus.NotChecked);
        _log.Error.Should().BeNull();
        _log.Lines.Should().EndWith("An error from the previous channel's check or download; it does not count for this channel: net::ERR_CONNECTION_RESET");
        _log.Lines.Should().NotContain(l => l.StartsWith("Updater error"));
    }

    // The new channel's own failure stands: a check that got no answer, then the old channel's error.
    [Fact]
    public void Such_an_error_does_not_replace_what_this_channels_check_came_to()
    {
        _log.MarkChecking();
        _log.ForgetDownload();
        _log.MarkCheckFailed("The update check did not answer within 90 seconds.");

        _log.MarkFailed("net::ERR_CONNECTION_RESET");

        _log.Status.Should().Be(AppUpdateStatus.Failed);
        _log.Error.Should().Be("The update check did not answer within 90 seconds.");
    }

    [Fact]
    public void An_error_after_a_check_of_the_new_channel_started_counts()
    {
        _log.MarkChecking();
        _log.ForgetDownload();
        _log.MarkFailed("net::ERR_CONNECTION_RESET");

        _log.MarkChecking();
        _log.MarkFailed("offline");

        _log.Status.Should().Be(AppUpdateStatus.Failed);
        _log.Error.Should().Be("offline");
        _log.Lines.Should().EndWith("Updater error: offline");
    }

    // ----- #123: offline, press "Check for updates", and the error is handled before the "checking" event of the
    // same check. The row stayed on "Checking the app…" until the next press. The checker opens and closes the turn -----

    // The answer closes the turn itself: the checker comes to closing it a moment later, and "checking" can be handled in between.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Checking_handled_after_its_own_error_leaves_the_row_on_failed(bool beforeTheCheckerClosedTheTurn)
    {
        _log.BeginCheckTurn();
        _log.MarkFailed("net::ERR_INTERNET_DISCONNECTED");

        if (beforeTheCheckerClosedTheTurn) _log.MarkChecking();
        _log.EndCheckTurn();
        if (!beforeTheCheckerClosedTheTurn) _log.MarkChecking();

        _log.Status.Should().Be(AppUpdateStatus.Failed);
        _log.Error.Should().Be("net::ERR_INTERNET_DISCONNECTED");
        _log.Lines.Should().Equal("Updater error: net::ERR_INTERNET_DISCONNECTED");
    }

    [Fact]
    public void Checking_handled_after_up_to_date_leaves_the_row_on_up_to_date()
    {
        _log.BeginCheckTurn();
        _log.MarkUpToDate();
        _log.MarkChecking();
        _log.EndCheckTurn();

        _log.Status.Should().Be(AppUpdateStatus.UpToDate);
        _log.Lines.Should().ContainSingle();
    }

    // The limit ran out. The checker says so first and closes the turn a moment later.
    [Fact]
    public void Checking_handled_after_the_check_was_given_up_leaves_the_row_on_failed()
    {
        _log.BeginCheckTurn();
        _log.MarkCheckFailed("The update check did not answer within 90 seconds.");
        _log.MarkChecking();
        _log.EndCheckTurn();

        _log.Status.Should().Be(AppUpdateStatus.Failed);
        _log.Lines.Should().ContainSingle();
    }

    // An error ends the turn, and "downloaded" of a version on disk already is handled before both "checking" and "found".
    // No further event would come to end a "Downloading" (#112).
    [Fact]
    public void A_late_checking_keeps_the_download_reported_finished_before_it()
    {
        _log.BeginCheckTurn();
        _log.MarkFailed("503 from GitHub");
        _log.MarkUpdateReady("3.1.0");

        _log.MarkChecking();
        _log.MarkAvailable("3.1.0");

        _log.Status.Should().Be(AppUpdateStatus.Ready);
    }

    [Fact]
    public void Checking_in_its_turn_shows_as_before()
    {
        _log.BeginCheckTurn();
        _log.MarkFailed("net::ERR_INTERNET_DISCONNECTED");
        _log.EndCheckTurn();

        _log.BeginCheckTurn();
        _log.MarkChecking();
        _log.Status.Should().Be(AppUpdateStatus.Checking);
        _log.Lines.Should().EndWith("Checking for updates...");
        _log.MarkUpToDate();
        _log.EndCheckTurn();

        _log.Status.Should().Be(AppUpdateStatus.UpToDate);
    }

    // The late "checking" waits for no answer: a stale download that finishes now must not bring "Checking" up either.
    [Fact]
    public void After_a_late_checking_a_stale_download_is_refused_at_once()
    {
        _log.MarkAvailable("3.1.0");
        _log.ForgetDownload();
        _log.BeginCheckTurn();
        _log.MarkFailed("net::ERR_INTERNET_DISCONNECTED");
        _log.EndCheckTurn();
        _log.MarkChecking();

        _log.MarkUpdateReady("3.1.0");

        _log.Status.Should().Be(AppUpdateStatus.NotChecked);
        _log.Lines.Should().EndWith("A download from the previous channel finished (3.1.0); it is not offered.");
    }

    // The old channel's download dies just after the new channel's check went out, before its "checking" is handled. The
    // error ends the turn, but the check is this channel's, so its answer must count.
    [Fact]
    public void A_late_checking_still_says_that_this_channel_was_asked()
    {
        _log.MarkAvailable("3.1.0");
        _log.ForgetDownload();
        _log.BeginCheckTurn();
        _log.MarkFailed("net::ERR_CONNECTION_RESET");
        _log.EndCheckTurn();

        _log.MarkChecking();
        _log.MarkAvailable("3.0.16");

        _log.Status.Should().Be(AppUpdateStatus.Downloading);
        _log.Version.Should().Be("3.0.16");
    }

    // The real thing: two pool threads, both orders and everything between them, with the checker's own closing after the error.
    [Fact]
    public async Task Checking_and_its_error_handled_at_the_same_time_always_end_failed()
    {
        for (var run = 0; run < 2000; run++)
        {
            var log = new UpdaterLog();
            log.BeginCheckTurn();

            using var start = new Barrier(2);
            await Task.WhenAll(
                Task.Run(() => { start.SignalAndWait(); log.MarkChecking(); }),
                Task.Run(() => { start.SignalAndWait(); log.MarkFailed("offline"); log.EndCheckTurn(); }));

            log.Status.Should().Be(AppUpdateStatus.Failed, "run {0} wrote: {1}", run, string.Join(" | ", log.Lines));
        }
    }

    // Only a finish reported since the last "checking" counts: the file may be gone by the next check.
    [Fact]
    public void A_download_finished_before_the_last_check_does_not_make_a_found_version_ready()
    {
        _log.MarkChecking();
        _log.MarkAvailable("3.0.19");
        _log.MarkUpdateReady("3.0.19");

        _log.MarkChecking();
        _log.MarkAvailable("3.0.19");

        _log.Status.Should().Be(AppUpdateStatus.Downloading);
    }

    [Fact]
    public void A_newer_version_found_after_another_finished_still_downloads()
    {
        _log.MarkChecking();
        _log.MarkUpdateReady("3.0.19");
        _log.MarkAvailable("3.0.20");

        _log.Status.Should().Be(AppUpdateStatus.Downloading);
        _log.Version.Should().Be("3.0.20");
    }
}
