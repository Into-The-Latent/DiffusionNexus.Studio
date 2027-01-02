using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Electron.Updates;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Updates;

/// <summary>
/// Whole switch sequences, from review round 3 of PR #2: the real AppUpdateChecker with a shell that
/// plays electron-updater's events. electron-updater runs one download at a time and hands a new check
/// the running download, so "Restart and install" may only offer a version a check on the current
/// channel found.
/// </summary>
public class ChannelSwitchSequenceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dn-switch-seq-{Guid.NewGuid():N}");
    private readonly FakeUpdateChannelService _channels = new();
    private readonly UpdaterLog _log = new();
    private readonly ScriptedShell _shell = new();

    public ChannelSwitchSequenceTests()
    {
        Directory.CreateDirectory(_dir);
        // A non-github config: TryParse returns null, so Preview never pins. Plain checks only.
        var shipped = Path.Combine(_dir, "app-update.yml");
        File.WriteAllText(shipped, "provider: generic\nurl: https://example.invalid\n");
        _shell.UpdateConfigPath = shipped;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private AppUpdateChecker Create(TimeSpan? answerLimit = null) =>
        new(_channels, _shell, _log, new NoFeed(), Path.Combine(_dir, "pinned.yml"), answerLimit ?? TimeSpan.FromSeconds(5));

    private async Task CheckOn(AppUpdateChecker checker, UpdateChannel channel, Action answer)
    {
        _channels.Channel = channel;
        _shell.Next = answer;
        await checker.CheckAsync();
    }

    // Preview download P=0.5.0 runs through three switches; the middle Preview check fails.
    [Fact]
    public async Task Overwritten_dropped_version_offers_preview_build_on_stable_after_failed_middle_check()
    {
        var checker = Create();
        await CheckOn(checker, UpdateChannel.Preview, () => { _log.MarkChecking(); _log.MarkAvailable("0.5.0"); });
        _log.MarkProgress(10);

        // Stable finds 0.4.1; electron-updater hands back the running 0.5.0 download.
        await CheckOn(checker, UpdateChannel.Stable, () => { _log.MarkChecking(); _log.MarkAvailable("0.4.1"); });
        _log.MarkProgress(30);

        // Back to Preview; that check fails (network blip, 5xx, or the 90 s limit).
        await CheckOn(checker, UpdateChannel.Preview, () => { _log.MarkChecking(); _log.MarkFailed("net::ERR_CONNECTION_RESET"); });
        _log.MarkProgress(60);

        // Back to Stable; finds 0.4.1 again.
        await CheckOn(checker, UpdateChannel.Stable, () => { _log.MarkChecking(); _log.MarkAvailable("0.4.1"); });
        _log.MarkProgress(100);

        // The Preview download finishes.
        _log.MarkUpdateReady("0.5.0");

        _channels.Channel.Should().Be(UpdateChannel.Stable);
        _log.UpdateReady.Should().BeFalse("0.5.0 is the Preview download; the user is on Stable. Lines: " + string.Join(" | ", _log.Lines));
    }

    // Same, the last Stable check fails too: nothing found on Stable at all, still Ready 0.5.0.
    [Fact]
    public async Task Overwritten_dropped_version_offers_preview_build_on_stable_when_both_later_checks_fail()
    {
        var checker = Create();
        await CheckOn(checker, UpdateChannel.Preview, () => { _log.MarkChecking(); _log.MarkAvailable("0.5.0"); });
        await CheckOn(checker, UpdateChannel.Stable, () => { _log.MarkChecking(); _log.MarkAvailable("0.4.1"); });
        await CheckOn(checker, UpdateChannel.Preview, () => { _log.MarkChecking(); _log.MarkFailed("boom"); });
        await CheckOn(checker, UpdateChannel.Stable, () => { _log.MarkChecking(); _log.MarkFailed("boom"); });

        _log.MarkUpdateReady("0.5.0");

        _log.UpdateReady.Should().BeFalse("Lines: " + string.Join(" | ", _log.Lines));
    }

    // No failure at all: a new pre-release 0.5.1 is published during the 0.5.0 download.
    [Fact]
    public async Task Overwritten_dropped_version_without_any_failure()
    {
        var checker = Create();
        await CheckOn(checker, UpdateChannel.Preview, () => { _log.MarkChecking(); _log.MarkAvailable("0.5.0"); });
        await CheckOn(checker, UpdateChannel.Stable, () => { _log.MarkChecking(); _log.MarkAvailable("0.4.1"); });
        await CheckOn(checker, UpdateChannel.Preview, () => { _log.MarkChecking(); _log.MarkAvailable("0.5.1"); });
        await CheckOn(checker, UpdateChannel.Stable, () => { _log.MarkChecking(); _log.MarkAvailable("0.4.1"); });

        _log.MarkUpdateReady("0.5.0");

        _log.UpdateReady.Should().BeFalse("Lines: " + string.Join(" | ", _log.Lines));
    }

    // #116: the Preview check gets no answer in time and runs on in electron-updater, which hands it to the check after the switch
    // without a "checking" of its own. The late answer is Preview's.
    [Fact]
    public async Task A_late_preview_answer_after_the_switch_to_stable_is_not_offered()
    {
        var checker = Create(answerLimit: TimeSpan.FromMilliseconds(100));
        _shell.Running = new TaskCompletionSource().Task;
        await CheckOn(checker, UpdateChannel.Preview, () => _log.MarkChecking());
        _log.Status.Should().Be(AppUpdateStatus.Failed);

        await CheckOn(checker, UpdateChannel.Stable, () => _log.MarkAvailable("0.5.0"));
        _log.MarkProgress(50);
        _log.MarkUpdateReady("0.5.0");

        _log.UpdateAvailable.Should().BeFalse("0.5.0 is Preview's answer; the user is on Stable. Lines: " + string.Join(" | ", _log.Lines));

        // The next check is Stable's own.
        await CheckOn(checker, UpdateChannel.Stable, () => { _log.MarkChecking(); _log.MarkAvailable("0.4.1"); });
        _log.MarkUpdateReady("0.4.1");

        _log.UpdateReady.Should().BeTrue();
        _log.Version.Should().Be("0.4.1");
    }

    // #123: the same, but the check given up on fails. That is not Stable's failure.
    [Fact]
    public async Task A_check_given_up_on_that_fails_after_a_switch_does_not_fail_the_new_channel()
    {
        var checker = Create();
        await CheckOn(checker, UpdateChannel.Preview, () => _log.MarkChecking());

        await CheckOn(checker, UpdateChannel.Stable, () => _log.MarkFailed("net::ERR_CONNECTION_RESET"));
        _log.Status.Should().Be(AppUpdateStatus.NotChecked, "Lines: " + string.Join(" | ", _log.Lines));

        await CheckOn(checker, UpdateChannel.Stable, () => { _log.MarkChecking(); _log.MarkUpToDate(); });
        _log.Status.Should().Be(AppUpdateStatus.UpToDate);
    }

    // ---- What must keep working ----

    [Fact]
    public async Task Dead_download_then_switch_then_new_channel_version_is_offered()
    {
        var checker = Create();
        await CheckOn(checker, UpdateChannel.Preview, () => { _log.MarkChecking(); _log.MarkAvailable("0.5.0"); });
        _log.MarkProgress(10);
        _log.MarkFailed("download died");

        await CheckOn(checker, UpdateChannel.Stable, () => { _log.MarkChecking(); _log.MarkAvailable("0.4.1"); });
        _log.MarkProgress(10);
        _log.Status.Should().Be(AppUpdateStatus.Downloading);
        _log.MarkUpdateReady("0.4.1");

        _log.UpdateReady.Should().BeTrue();
        _log.Version.Should().Be("0.4.1");
    }

    [Fact]
    public async Task Dead_download_then_switch_away_and_back_offers_it_again()
    {
        var checker = Create();
        await CheckOn(checker, UpdateChannel.Preview, () => { _log.MarkChecking(); _log.MarkAvailable("0.5.0"); });
        _log.MarkFailed("download died");
        await CheckOn(checker, UpdateChannel.Stable, () => { _log.MarkChecking(); _log.MarkUpToDate(); });
        _log.Status.Should().Be(AppUpdateStatus.UpToDate);
        await CheckOn(checker, UpdateChannel.Preview, () => { _log.MarkChecking(); _log.MarkAvailable("0.5.0"); });
        _log.MarkProgress(50);
        _log.DownloadPercent.Should().Be(50);
        _log.MarkUpdateReady("0.5.0");

        _log.UpdateReady.Should().BeTrue();
    }

    // #112: both channels offer the version that is on disk already, and "downloaded" is handled before "available".
    [Fact]
    public async Task Switch_with_the_update_on_disk_offers_it_when_downloaded_is_handled_first()
    {
        var checker = Create();
        await CheckOn(checker, UpdateChannel.Preview, () => { _log.MarkChecking(); _log.MarkAvailable("0.5.0"); _log.MarkUpdateReady("0.5.0"); });

        await CheckOn(checker, UpdateChannel.Stable, () => { _log.MarkChecking(); _log.MarkUpdateReady("0.5.0"); _log.MarkAvailable("0.5.0"); });

        _log.UpdateReady.Should().BeTrue("Lines: " + string.Join(" | ", _log.Lines));
        _log.Version.Should().Be("0.5.0");
    }

    [Fact]
    public async Task Check_failed_by_limit_then_switch()
    {
        var checker = Create();
        await CheckOn(checker, UpdateChannel.Preview, () => { _log.MarkChecking(); _log.MarkAvailable("0.5.0"); });
        _log.MarkCheckFailed("did not answer");
        _log.Status.Should().Be(AppUpdateStatus.Downloading);
        await CheckOn(checker, UpdateChannel.Stable, () => { _log.MarkChecking(); _log.MarkUpToDate(); });
        _log.MarkUpdateReady("0.5.0");
        _log.UpdateReady.Should().BeFalse();
        _log.Status.Should().Be(AppUpdateStatus.UpToDate);
    }

    [Fact]
    public async Task Not_installed_build_switch_is_quiet()
    {
        _shell.UpdateConfigPath = null;
        var checker = Create();
        await CheckOn(checker, UpdateChannel.Preview, () => { });
        await CheckOn(checker, UpdateChannel.Stable, () => { });
        _log.Status.Should().Be(AppUpdateStatus.NotInstalledBuild);
        _log.Lines.Should().NotContain(l => l.Contains("no longer offered"));
    }

    private sealed class NoFeed : IAppReleaseFeed
    {
        public Task<string> ReadAsync(string url, CancellationToken ct = default) => throw new InvalidOperationException("not used");
    }

    private sealed class ScriptedShell : IAppUpdaterShell
    {
        public Action? Next { get; set; }

        /// <summary>What the check returns; a task that never ends is a check only an event can answer.</summary>
        public Task Running { get; set; } = Task.CompletedTask;
        public bool IsAvailable => true;
        public string? UpdateConfigPath { get; set; }
        public void SetAllowPrerelease(bool allow) { }
        public void SetAutoInstallOnAppQuit(bool install) { }
        public Task SetUpdateConfigPathAsync(string path) => Task.CompletedTask;
        public void QuitAndInstall() { }

        public Task CheckForUpdatesAsync()
        {
            var answer = Next;
            Next = null;
            answer?.Invoke();
            return Running;
        }
    }
}
