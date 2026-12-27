using System.Globalization;
using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Electron.Updates;

/// <summary>Where the app self-update stands, in the order a check normally moves through it.</summary>
public enum AppUpdateStatus
{
    NotChecked,

    /// <summary>Not running inside Electron (plain <c>dotnet run</c>, tests): there is no updater.</summary>
    Unavailable,

    /// <summary>Inside Electron but unpackaged: electron-updater skips the check without a single event.</summary>
    NotInstalledBuild,

    Checking,
    UpToDate,

    /// <summary>Found; electron-updater downloads it straight away.</summary>
    Downloading,

    /// <summary>Downloaded and waiting for "Restart and install".</summary>
    Ready,

    Failed,
}

/// <summary>
/// Process-wide sink for auto-updater activity: the log lines, and the state the top bar and
/// /updates read.
/// </summary>
/// <remarks>
/// Electron's <c>AutoUpdater</c> is a singleton owned by the main process, and its events do not
/// arrive on a Blazor circuit: ElectronNET (0.7.0 too) runs each listener in a <c>Task.Run</c> of its
/// own, so two events can run at the same time or in the other order, and both alongside a check on yet
/// another thread. That is what the state lock below is for. Subscribing to it directly from a component
/// leaks: the component cannot detach its handlers again (each lambda is a distinct delegate instance, so
/// <c>-=</c> silently removes nothing), and after a Blazor reconnect the old handlers keep firing
/// against a dead circuit.
///
/// So the Electron events are wired exactly once at startup into this service, and components
/// subscribe to <see cref="Changed"/> — a plain <see cref="Action"/> they CAN unsubscribe.
/// </remarks>
public sealed class UpdaterLog
{
    private readonly List<string> _lines = new();

    // Guards the lines only.
    private readonly Lock _gate = new();

    // Guards the state: Status, Version, DownloadPercent, Error and the four fields about switches and
    // checks below. Each mark reads, decides and writes them in one go, because the events overlap (see
    // the remarks): a ForgetDownload between MarkUpdateReady's test and its write would offer the old
    // channel's download. No event is raised and no line written while it is held, so no handler ever
    // runs under it.
    private readonly Lock _state = new();

    // True while the last line is the up-to-date entry. A repeated check that comes to the same answer
    // then moves that entry's time on instead of writing two more lines (#68); any other line ends it.
    private bool _lastIsUpToDate;

    // The versions a check on the current channel found since the last channel switch; null until the
    // first switch. After a switch only these may be offered: electron-updater runs one download at a
    // time and hands a new check the running one, so a download that finishes may still be the old
    // channel's. One set rather than one dropped version, because several switches can happen during
    // one download (review rounds 1-3 of PR #2 each found a sequence a single version missed).
    private HashSet<string>? _foundSinceSwitch;

    // Whether electron-updater started a check since the last channel switch. It emits "checking" only
    // when it really starts one, never when it hands a new check the one still running (a check the
    // checker gave up on after its limit runs on in Electron). Until then an answer is the old channel's
    // (#116, the installer's PR #85).
    // The rule trusts "checking" to be handled before the answer of the same check. ElectronNET does
    // not promise that order (each event has its own Task.Run), but the two are a network round trip
    // apart; should they ever swap, the answer is refused once and "Check for updates" gets it.
    private bool _checkedSinceSwitch;

    // The version whose download was reported finished since the last "checking"; null when none was.
    // With the version on disk already, electron-updater sends "available" and "downloaded" almost at the
    // same moment, and either can be handled first (#112). MarkAvailable goes straight to Ready for this
    // version: no further event would come to end a "Downloading".
    private string? _finishedSinceChecking;

    // "Checking" came and its answer has not. Until it does, a finished download this channel has not
    // found may be the very one the answer names, so MarkUpdateReady leaves the decision to the answer.
    // Trusts the same order.
    private bool _awaitingAnswer;

    /// <summary>Raised after every mutation. Handlers must marshal to their own sync context.</summary>
    public event Action? Changed;

    /// <summary>
    /// The updater answered a check: up to date, found, or failed. Not read from <see cref="Status"/>, which
    /// holds on to a download whatever a later check says. Raised before <see cref="Changed"/>: a check's
    /// turn hangs on it, and a throwing subscriber to that must not lose it.
    /// </summary>
    public event Action? CheckAnswered;

    /// <summary>
    /// The updater reported an error by itself (<see cref="MarkFailed"/>), with its whole text: of a check, or of a download. Studio only,
    /// for its log (#99).
    /// </summary>
    public event Action<string?>? ErrorReported;

    /// <summary>The clock the up-to-date entry reads its time from. Tests set their own.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    // The getters below read without the state lock: each is one read, and a reader that renders on
    // Changed sees the value of that change or a later one.
    public AppUpdateStatus Status { get; private set; }

    /// <summary>The version found or downloaded. Null until an update is found.</summary>
    public string? Version { get; private set; }

    /// <summary>Whole percent of the running download. Null until progress is reported.</summary>
    public int? DownloadPercent { get; private set; }

    /// <summary>The updater's message for <see cref="AppUpdateStatus.Failed"/>, cut down for the page. <see cref="Lines"/> has all of it.</summary>
    public string? Error { get; private set; }

    /// <summary>True from the moment an update is found, through its download, until it is installed.</summary>
    public bool UpdateAvailable => Status is AppUpdateStatus.Downloading or AppUpdateStatus.Ready;

    /// <summary>True once an update has been downloaded and is waiting to be installed.</summary>
    public bool UpdateReady => Status == AppUpdateStatus.Ready;

    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_gate)
            {
                return _lines.ToArray();
            }
        }
    }

    public void Append(string message) => Write(message, LineKind.New);

    /// <summary>
    /// The channel changed. From now on only a version a check on the new channel finds is offered
    /// (<see cref="MarkAvailable"/> records it); a download from the old channel that finishes later is
    /// ignored by <see cref="MarkUpdateReady"/>. An update already found is no longer offered, and what the
    /// old channel's check came to is no longer shown.
    /// </summary>
    public void ForgetDownload()
    {
        string? dropped;
        lock (_state)
        {
            _foundSinceSwitch = new HashSet<string>(StringComparer.Ordinal);
            _checkedSinceSwitch = false;
            _finishedSinceChecking = null;
            _awaitingAnswer = false;

            // Whenever an update was found, not only while Downloading or Ready: an overlapping check that
            // failed sets Failed while the download runs on.
            dropped = Version;
            Version = null;
            DownloadPercent = null;

            // "Up to date" and "failed" too are the old channel's (#116): should this channel's check be handed
            // the old one, its answer is refused and would leave them standing. A build without an updater is
            // that on every channel.
            if (Status is not (AppUpdateStatus.Unavailable or AppUpdateStatus.NotInstalledBuild)) Status = AppUpdateStatus.NotChecked;
        }

        if (dropped is not null) Append($"Channel switched: the {dropped} update is no longer offered.");
        else Changed?.Invoke();
    }

    private enum LineKind
    {
        /// <summary>A line of its own, which also ends the up-to-date entry.</summary>
        New,

        /// <summary>"Checking for updates...": left out while the up-to-date entry is the last line.</summary>
        Checking,

        /// <summary>The up-to-date entry: replaces the last line when that is the entry already.</summary>
        UpToDate,
    }

    private void Write(string message, LineKind kind)
    {
        lock (_gate)
        {
            if (kind == LineKind.UpToDate && _lastIsUpToDate) _lines[^1] = message;
            else if (!(kind == LineKind.Checking && _lastIsUpToDate)) _lines.Add(message);

            // A check under way keeps the entry: the answer to it is what the entry is about.
            if (kind != LineKind.Checking) _lastIsUpToDate = kind == LineKind.UpToDate;
        }

        // Also to stdout, every time: updater problems are otherwise invisible unless someone is
        // watching the window, and the window is exactly what is unavailable when an update goes wrong.
        Console.WriteLine($"[updater] {message}");

        Changed?.Invoke();
    }

    public void MarkUnavailable() => Set(AppUpdateStatus.Unavailable);

    public void MarkNotInstalledBuild()
    {
        // Every check re-establishes this; the line says it once.
        bool first;
        lock (_state)
        {
            first = Status != AppUpdateStatus.NotInstalledBuild;
            KeepOrSet(AppUpdateStatus.NotInstalledBuild);
        }

        Changed?.Invoke();
        if (first) Append("This build is not installed, so there is no app update to check for.");
    }

    public void MarkChecking()
    {
        lock (_state)
        {
            _checkedSinceSwitch = true;
            _finishedSinceChecking = null;
            _awaitingAnswer = true;
            KeepOrSet(AppUpdateStatus.Checking);
        }

        Changed?.Invoke();
        Write("Checking for updates...", LineKind.Checking);
    }

    public void MarkUpToDate()
    {
        // As in MarkAvailable: after a switch, an answer before any "checking" is the previous
        // channel's. This channel was never asked, so it is not "up to date".
        bool fromPreviousChannel;
        lock (_state)
        {
            _awaitingAnswer = false;
            fromPreviousChannel = IsFromPreviousChannel();
            if (!fromPreviousChannel) KeepOrSet(AppUpdateStatus.UpToDate);
        }

        // After the state: it ends the check's turn, and a check waiting for that turn must not have its own state overwritten.
        CheckAnswered?.Invoke();
        if (fromPreviousChannel)
        {
            Append("A check from the previous channel answered (no update available); it does not count for this channel. Check for updates again.");
            return;
        }

        Changed?.Invoke();

        // The time is what shows a repeated press did something, now that it writes no new line.
        var checkedAt = Time.GetLocalNow().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        Write($"No update available - this is the latest version. Last checked at {checkedAt}.", LineKind.UpToDate);
    }

    public void MarkAvailable(string version)
    {
        // After a switch, an answer before any "checking" belongs to a check the previous channel
        // started (#116). It still answers: the new channel's check is waiting for it. Nothing here
        // records it, so MarkUpdateReady refuses its download when that finishes. Its progress is
        // ignored too, unless a real check has put a version of this channel on offer by then: the
        // ticks then show under that version until the finish sorts it out.
        string line;
        lock (_state)
        {
            _awaitingAnswer = false;
            if (IsFromPreviousChannel())
            {
                line = $"A check from the previous channel answered ({version}); it is not offered. Check for updates again.";
            }
            else
            {
                Version = version;
                DownloadPercent = null;

                // A version this channel offers. The running download may still be another channel's: only its
                // finish tells, by its version (MarkUpdateReady).
                _foundSinceSwitch?.Add(version);

                // Set directly, not through KeepOrSet: a newer release found after one already downloaded
                // replaces it, so Ready does not hold here. Unless it is this version that is on disk.
                if (_finishedSinceChecking == version)
                {
                    Status = AppUpdateStatus.Ready;
                    line = $"Update available: {version}. It is already downloaded and ready to install.";
                }
                else
                {
                    Status = AppUpdateStatus.Downloading;
                    line = $"Update available: {version}. Downloading...";
                }
            }
        }

        CheckAnswered?.Invoke();
        Append(line);
    }

    public void MarkProgress(double percent)
    {
        var whole = (int)Math.Round(percent, MidpointRounding.AwayFromZero);
        lock (_state)
        {
            // After a switch with nothing found on this channel, a tick can only be the old channel's download.
            if (Version is null && _foundSinceSwitch is not null) return;

            if (DownloadPercent == whole) return;

            DownloadPercent = whole;

            // Progress is proof the download is alive. A failure may have ended Downloading (see
            // MarkFailed) when it was an overlapping check that failed, not the download.
            if (Status != AppUpdateStatus.Ready && Version is not null) Status = AppUpdateStatus.Downloading;
        }

        Append($"Downloading... {whole}%");
    }

    public void MarkUpdateReady(string? version = null)
    {
        string line;
        lock (_state)
        {
            var finished = version ?? Version;
            _finishedSinceChecking = finished;

            // After a switch, a finished download is offered only when a check on this channel found its
            // version. Anything else is a download the old channel started.
            if (_foundSinceSwitch is not null && (finished is null || !_foundSinceSwitch.Contains(finished)))
            {
                var stale = finished ?? "an update";

                if (_awaitingAnswer)
                {
                    // Or the answer that names it is only handled after this (#112). MarkAvailable then offers
                    // it; any other answer, or none, leaves it out. A version found before never started
                    // downloading (see below), and the running check looks for it again.
                    Status = AppUpdateStatus.Checking;
                    Version = null;
                    DownloadPercent = null;
                    line = $"A download finished ({stale}). It is offered only if the running check finds it.";
                }
                // electron-updater does not start a second download while one runs: a check on the new
                // channel that found another version was handed the old download instead. So that version
                // never started downloading, and saying "Downloading" would be a lie for ever.
                else if (Version is { } waiting)
                {
                    Status = AppUpdateStatus.NotChecked;
                    Version = null;
                    DownloadPercent = null;
                    line = $"A download from the previous channel finished ({stale}); it is not offered. Check for updates again to download {waiting}.";
                }
                else
                {
                    line = $"A download from the previous channel finished ({stale}); it is not offered.";
                }
            }
            else
            {
                Version = finished;
                Status = AppUpdateStatus.Ready;
                line = $"Update {finished} downloaded and ready to install.";
            }
        }

        Append(line);
    }

    public void MarkFailed(string? error)
    {
        var shown = Shortened(error);
        lock (_state)
        {
            _awaitingAnswer = false;
            Error = shown;

            // An error is the only way a download ends other than Ready, and the event does not say
            // whether the download or an overlapping check failed -- so it must get through, or a
            // dead download would read "Downloading" for ever. MarkProgress undoes a false alarm.
            // A download already on disk is beyond any later error.
            if (Status != AppUpdateStatus.Ready) Status = AppUpdateStatus.Failed;
        }

        ErrorReported?.Invoke(error);
        CheckAnswered?.Invoke();
        Changed?.Invoke();
        Append($"Updater error: {error}");
    }

    /// <summary>
    /// A check that threw, or that nothing answered. Unlike an error event this knows it is about the
    /// check, so a download on disk or still running stays on offer (see <see cref="KeepOrSet"/>).
    /// </summary>
    public void MarkCheckFailed(string message)
    {
        var shown = Shortened(message);
        lock (_state)
        {
            _awaitingAnswer = false;
            Error = shown;
            KeepOrSet(AppUpdateStatus.Failed);
        }

        Changed?.Invoke();
        Append($"Updater error: {message}");
    }

    // electron-updater's HTTP failures: the status, then a quoted description naming the address, then
    // every response header. A 404's description also blames an authentication token nobody here has.
    private static readonly Regex HttpFailure = new(@"^(?<status>.*?)\s*""method: \w+ url: (?<url>[^\s\\""]+)", RegexOptions.Singleline);

    private const int ShownErrorLength = 200;

    /// <summary>What the page shows of a failure: the status and address of an HTTP failure, else the first line.</summary>
    private static string Shortened(string? error)
    {
        var text = error?.Trim();
        if (string.IsNullOrEmpty(text)) return "No details were given.";

        var http = HttpFailure.Match(text);
        var shown = http.Success
            ? $"{http.Groups["status"].Value.ReplaceLineEndings(" ")} from {http.Groups["url"].Value}"
            : text.ReplaceLineEndings("\n").Split('\n')[0];

        return shown.Length <= ShownErrorLength ? shown : shown[..ShownErrorLength] + "…";
    }

    private void Set(AppUpdateStatus status)
    {
        lock (_state)
        {
            KeepOrSet(status);
        }

        Changed?.Invoke();
    }

    /// <summary>Whether an answer that comes now is of a check started before the last channel switch. Only under the state lock.</summary>
    private bool IsFromPreviousChannel() => _foundSinceSwitch is not null && !_checkedSinceSwitch;

    /// <summary>Sets the status unless a download is on offer. Only under the state lock.</summary>
    private void KeepOrSet(AppUpdateStatus status)
    {
        // A download on disk, or still running, stays on offer whatever a later check on the same
        // channel says: re-checking fires "checking" and "not available" while the update found
        // earlier is still there, and neither the restart button nor "Update Available" may
        // disappear under the user. A channel switch is different: the old channel's update is not
        // the new one's to offer, and ForgetDownload drops it before the switch's check runs.
        if (Status is not (AppUpdateStatus.Ready or AppUpdateStatus.Downloading)) Status = status;
    }
}
