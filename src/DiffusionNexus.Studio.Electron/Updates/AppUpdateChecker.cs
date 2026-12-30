using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Updates;

/// <summary>
/// The app self-update check, on the channel <see cref="IUpdateChannelService"/> says.
///
/// Copied from the installer (DiffusionNexus.Installer.Electron/Services/AppUpdateChecker.cs,
/// 2026-12-07) with the catalog coupling replaced by the channel service. A fix to one belongs in
/// the other. Two additions: install-on-quit is turned off on every check, and a channel switch
/// forgets an update downloaded on the old channel (see <see cref="UpdaterLog.ForgetDownload"/>).
///
/// Stable is electron-updater's default: GitHub's <c>releases/latest</c>, which never names a
/// pre-release. Preview sets <c>allowPrerelease</c>, which makes it take the FIRST entry of the
/// releases feed instead, pre-release or not. That holds only while app versions stay plain
/// <c>X.Y.Z</c>: a version with a suffix (<c>3.1.0-beta.1</c>) switches electron-updater to
/// matching releases by that suffix, and an app built with one allows pre-releases by default.
/// Scripts/New-Release.ps1 refuses such a version for that reason; a Preview build is a plain
/// version published as a GitHub pre-release, and promoting it is un-ticking "pre-release" on
/// GitHub -- no rebuild.
///
/// "First entry" is the most recently CREATED release, not the highest version. Cut a Stable
/// hotfix 3.0.8 the day after pre-release 3.1.0 and the hotfix is first: testers would be handed
/// 3.0.8 and never offered 3.1.0 again until another pre-release came out. So on Preview this
/// reads the same feed first, and when the highest version is not the first entry it pins the
/// updater to that release through <c>updateConfigPath</c> (see <see cref="AppUpdateConfig.PinnedTo"/>).
/// Only then: the pinned path downloads in full, without electron-updater's differential
/// download, and the unpinned path is the one every other electron-updater app exercises. Any
/// failure on the way falls back to the plain check.
///
/// Downgrades stay off. A machine switched back to Stable while on a newer Preview build keeps
/// that build until Stable overtakes it, rather than reinstalling an older app over itself.
/// </summary>
public sealed class AppUpdateChecker
{
    /// <summary>The line of every check that came to nothing (#99): the PC is offline, mostly.</summary>
    internal const string CheckFailedText = "The check for an update failed.";

    private readonly IUpdateChannelService channels;
    private readonly IAppUpdaterShell shell;
    private readonly UpdaterLog log;
    private readonly IAppReleaseFeed feed;
    private readonly ILogger _studioLog;
    private readonly string _pinnedConfigPath;

    // A check is under way: an error the updater reports by itself is taken for that check's.
    private volatile bool _checking;

    // This check has its warning already: offline, the release list of the Preview channel fails first and the check right after it.
    private volatile bool _isWarned;

    // How long a check may hold its turn with no answer of any kind. Longer than electron-updater's own
    // 60 s request timeout: a slow or stalled GitHub then answers with an error first. Let go sooner, the
    // check runs on in Electron's main process, and the next one, perhaps on another channel, would
    // overlap it (see _oneAtATime).
    private readonly TimeSpan _answerLimit;

    /// <param name="logger">Studio's log; null: nothing is written. <paramref name="log"/> is the Updates page's own list.</param>
    public AppUpdateChecker(
        IUpdateChannelService channels,
        IAppUpdaterShell shell,
        UpdaterLog log,
        IAppReleaseFeed feed,
        string? pinnedConfigPath = null,
        TimeSpan? answerLimit = null,
        ILogger<AppUpdateChecker>? logger = null)
    {
        (this.channels, this.shell, this.log, this.feed) = (channels, shell, log, feed);
        _studioLog = logger ?? NullLogger<AppUpdateChecker>.Instance;
        _pinnedConfigPath = pinnedConfigPath ?? Path.Combine(Path.GetTempPath(), "DiffusionNexus.Studio-app-update.yml");
        _answerLimit = answerLimit ?? TimeSpan.FromSeconds(90);

        // Offline, electron-updater answers with an error event and the call itself never fails. Never unsubscribed: both live as long as the app.
        log.ErrorReported += error =>
        {
            if (_checking) WarnCheckFailed(error, null);
            else _studioLog.Warning("The update of Studio failed.", error);
        };
    }

    private void WarnCheckFailed(string? detail, Exception? exception)
    {
        if (!_isWarned) _studioLog.Warning(CheckFailedText, detail, exception);
    }

    // Whether the updater in Electron's main process is reading our pinned config. It keeps what
    // it was last told, so every check that does not pin has to put the shipped config back.
    private bool _pinned;

    // One check at a time: the startup check is fire-and-forget and a channel switch checks by
    // itself, and every step here (allowPrerelease, the pin, the check) writes state the updater
    // keeps. A Preview check resuming after a Stable one would pin and download a pre-release
    // on Stable.
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    // The channel last written to the log. Every check used to repeat it.
    private UpdateChannel? _loggedChannel;

    // The tag the pin line last named. Every pinned check used to repeat it, and a line between two
    // checks ends the log's up-to-date entry, so each press still added three lines (#68).
    private string? _loggedPin;

    /// <summary>Never throws: a failed update check must not take the app down, which works fine on an older version.</summary>
    public async Task CheckAsync()
    {
        if (!shell.IsAvailable)
        {
            log.MarkUnavailable();
            return;
        }

        await _oneAtATime.WaitAsync().ConfigureAwait(false);
        _isWarned = false;
        try
        {
            // Resolved here, not read from the property: until something has read the settings
            // the property says Stable.
            // And inside the turn, so a check that waited behind another runs on the channel in
            // effect when it starts.
            var channel = await channels.ResolveAsync().ConfigureAwait(false);

            // An update is installed only on "Restart and install", never on close (owner decision,
            // design 2026-12-07). Sent on every check for the same reason as allowPrerelease below.
            // A failure costs at most this session's install-on-close, never the check.
            try
            {
                shell.SetAutoInstallOnAppQuit(false);
            }
            catch (Exception ex)
            {
                log.Append($"Install-on-close could not be turned off ({ex.Message}).");
                _studioLog.Warning("Installing an update on close could not be turned off.", exception: ex);
            }

            // Sent on every check. The updater lives in Electron's main process and keeps what it
            // was last told, so a switch back to Stable has to be said, not assumed.
            shell.SetAllowPrerelease(channel == UpdateChannel.Preview);
            if (_loggedChannel != channel)
            {
                // A switch, not the first check: whatever downloaded on the old channel is not this
                // channel's to offer, so the button goes. With install-on-close off it never installs.
                if (_loggedChannel is not null) log.ForgetDownload();
                _loggedChannel = channel;
                log.Append($"Following {channel} app releases.");
            }

            // No app-update.yml: nothing to check against. Unlike the installer, Studio does not send
            // the check anyway. Under dotnet run electron-updater would skip it without an event, and a
            // test build (packaged without the config on purpose, Scripts/Build-Package.ps1) would fail
            // with ENOENT on every start and every press. The page says why instead.
            if (shell.UpdateConfigPath is null)
            {
                log.MarkNotInstalledBuild();
                return;
            }

            var pinTo = channel == UpdateChannel.Preview ? await ReleaseHiddenByANewerOneAsync().ConfigureAwait(false) : null;
            await ApplyPinAsync(pinTo).ConfigureAwait(false);

            await CheckUntilAnsweredAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            log.MarkCheckFailed(ex.Message);
            WarnCheckFailed(null, ex);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    /// <summary>
    /// The check, until something answers it. ElectronNET 0.5.2 never completes its task for a check
    /// that fails: its bridge sends the failure as an Error object to a listener typed string, which
    /// throws on a pool thread nobody watches. The updater's events carry plain values and do arrive,
    /// so any answer in them ends the check too. The limit is for a check nothing answers at all. Without
    /// these the turn was never given back: every later check waited behind it, and with them the
    /// page's channel radios and its "Check for updates", until a restart.
    /// </summary>
    private async Task CheckUntilAnsweredAsync()
    {
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnAnswered() => answered.TrySetResult();

        // Before the check goes out, so that its answer cannot be missed. An answer logged before
        // this line belongs to an earlier check or download and says nothing about this one.
        log.CheckAnswered += OnAnswered;
        _checking = true;

        // Tells a "checking" of this check from one handled only after its check was over (#123).
        log.BeginCheckTurn();
        try
        {
            var check = shell.CheckForUpdatesAsync();
            var first = await Task.WhenAny(check, answered.Task, Task.Delay(_answerLimit)).ConfigureAwait(false);

            if (first == check) await check.ConfigureAwait(false);
            else if (first != answered.Task)
            {
                var unanswered = $"The update check did not answer within {_answerLimit.TotalSeconds:0} seconds.";
                log.MarkCheckFailed(unanswered);
                WarnCheckFailed(unanswered, null);
            }
        }
        finally
        {
            _checking = false;
            log.EndCheckTurn();
            log.CheckAnswered -= OnAnswered;
        }
    }

    /// <summary>The shipped config and the tag to pin it to, or null when the plain check already finds the highest version.</summary>
    private async Task<(AppUpdateConfig Config, string Tag)?> ReleaseHiddenByANewerOneAsync()
    {
        // No packaged app (dotnet run inside Electron): nothing says where the releases live.
        if (shell.UpdateConfigPath is not { } shippedPath) return null;

        try
        {
            var config = AppUpdateConfig.TryParse(await File.ReadAllTextAsync(shippedPath).ConfigureAwait(false));
            if (config is null) return null;

            var tags = AppReleaseTags.Parse(await feed.ReadAsync(config.FeedUrl).ConfigureAwait(false));
            return tags.Highest is { } highest && highest != tags.First ? (config, highest) : null;
        }
        catch (Exception ex)
        {
            // The plain check still runs, and is right whenever no hotfix was cut after a Preview build.
            log.Append($"The release list could not be read ({ex.Message}); checking the newest release only.");
            _studioLog.Warning("The list of releases could not be read: the check looks at the newest one only.", exception: ex);
            _isWarned = true;
            return null;
        }
    }

    private async Task ApplyPinAsync((AppUpdateConfig Config, string Tag)? pin)
    {
        // Every way out below but a pin that took means this check is not pinned: a pin later says so again.
        if (pin is null) _loggedPin = null;
        if (pin is { } p)
        {
            try
            {
                await File.WriteAllTextAsync(_pinnedConfigPath, p.Config.PinnedTo(p.Tag)).ConfigureAwait(false);

                // Set first: a send that threw part-way may still have landed, and then the next
                // check must put the shipped config back.
                _pinned = true;
                await shell.SetUpdateConfigPathAsync(_pinnedConfigPath).ConfigureAwait(false);
                if (_loggedPin != p.Tag)
                {
                    _loggedPin = p.Tag;
                    log.Append($"A newer release was published after {p.Tag}; checking {p.Tag} directly.");
                }
                return;
            }
            catch (Exception ex)
            {
                // A temp folder that cannot be written, or an updater that would not take the
                // path, costs this check the right answer -- not the check.
                _loggedPin = null;
                log.Append($"{p.Tag} could not be checked directly ({ex.Message}); checking the newest release only.");
                _studioLog.Warning("The highest release could not be checked directly: the check looks at the newest one only.", p.Tag, ex);
            }
        }

        if (_pinned && shell.UpdateConfigPath is { } shippedPath)
        {
            // A pinned updater only ever sees one release; left pinned it would freeze the channel.
            // Best effort all the same: _pinned stays set on a failure, so the next check tries
            // again, and this one still runs -- at worst against the one release it is pinned to.
            try
            {
                await shell.SetUpdateConfigPathAsync(shippedPath).ConfigureAwait(false);
                _pinned = false;
            }
            catch (Exception ex)
            {
                log.Append($"The updater could not be pointed back at its own config ({ex.Message}).");
                _studioLog.Warning("The updater could not be given its own settings back.", exception: ex);
            }
        }
    }
}
