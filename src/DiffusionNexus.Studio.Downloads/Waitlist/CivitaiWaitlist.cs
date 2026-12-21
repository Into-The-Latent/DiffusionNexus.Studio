using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads.Civitai;

namespace DiffusionNexus.Studio.Downloads.Waitlist;

/// <summary>Where the waitlist keeps its file, its clock, and where the old app's list is.</summary>
/// <param name="File">The waitlist's own file (<see cref="StudioPaths.WaitlistFile"/> in the app; a temp file in tests).</param>
internal sealed record WaitlistOptions(string File)
{
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>
    /// The old app's list (<c>civitai-waitlist.json</c>), asked once, at the first start whose file says it was not read yet;
    /// null (or a null answer) reads nothing. The app derives it from the old database the library import would read
    /// (<see cref="CivitaiWaitlist.OldAppFile"/>), so a test run whose settings name a scratch database never reads the
    /// owner's real list.
    /// </summary>
    public Func<CancellationToken, Task<string?>>? OldAppFile { get; init; }

    /// <summary>Called right before each write of the list; an I/O exception from it fails that write (tests refuse saves).</summary>
    public Action<string>? BeforeSave { get; init; }
}

/// <summary>
/// The waitlist (<see cref="IWaitlist"/>, #47): a port of the old app's <c>CivitaiWaitlist</c> with two differences: the file
/// is written whole or not at all, and a download from the list goes through <see cref="ICivitaiOffers.RequestsAsync(IReadOnlyList{OfferPick}, string?, bool, string, CancellationToken)"/>
/// and <see cref="IDownloads.AddAsync"/> like every other download.
/// </summary>
/// <remarks>
/// Dates are captured from what the page already holds when an entry is added ("check once"), and asked of Civitai again only
/// by "Check dates" and before a download; the countdown and the footer's count come from the clock. Every change of the list
/// happens under one lock, is saved, and only then is <see cref="Changed"/> raised.
/// </remarks>
public sealed class CivitaiWaitlist : IWaitlist, IDisposable
{
    /// <summary>The old app's list, beside its <c>Data</c> folder.</summary>
    public const string OldAppFileName = "civitai-waitlist.json";

    /// <summary>Who asked, on the queue's rows.</summary>
    public const string AskedBy = "Waitlist";

    // The gateway paces every request and shares a 429 cooldown, but that bounds the interval between calls, not how many
    // checks this list fires at once. At most three at once (the old s_refreshGate), so a long list does not queue dozens of
    // calls behind the pacer in one burst.
    private const int ChecksAtOnce = 3;

    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    // The notes (copy).
    private const string FollowedPrefix = "The creator published this file again as ";
    private const string OldAppFollowedPrefix = "This version is gone; the same file is now on Civitai as ";
    private const string GoneTooSuffix = " That one is gone too.";
    private const string HashFailedNote = "This version is no longer on Civitai, and looking for its file elsewhere failed.";

    // The list's problems (copy for the read problems is not in the plan; see the report of #47).
    private const string UnreadableText = "The waitlist could not be read. Its file is kept.";
    private const string SetAsideText = "The waitlist could not be read and was set aside.";

    private readonly ICivitaiClient _civitai;
    private readonly ICivitaiApiCache _cache;
    private readonly ICivitaiOffers _offers;
    private readonly IDownloads _downloads;
    private readonly IApiKeys _keys;
    private readonly WaitlistOptions _options;
    private readonly TimeProvider _clock;

    private readonly Lock _gate = new();
    private List<WaitlistEntry> _entries = [];
    private bool _oldAppRead;
    private bool _setAsidePending;
    private string? _readProblem;
    private string? _saveProblem;
    private bool _checking;
    private Task? _start;
    private Task? _check;
    private readonly Dictionary<int, Task<WaitlistDownload>> _downloading = [];
    private IReadOnlyList<(int VersionId, WaitState State, string? Left)> _seen = [];
    private ITimer? _timer;

    // One write of the file at a time; each writes the list as it is then, so a newer list is never followed by an older.
    private readonly SemaphoreSlim _saving = new(1, 1);
    private readonly SemaphoreSlim _checks = new(ChecksAtOnce, ChecksAtOnce);

    // Ends the checks and downloads that run on their own when the app closes; a caller's token only ends its own wait.
    private readonly CancellationTokenSource _closing = new();

    internal CivitaiWaitlist(
        ICivitaiClient civitai,
        ICivitaiApiCache cache,
        ICivitaiOffers offers,
        IDownloads downloads,
        IApiKeys keys,
        WaitlistOptions options)
    {
        _civitai = civitai;
        _cache = cache;
        _offers = offers;
        _downloads = downloads;
        _keys = keys;
        _options = options;
        _clock = options.Clock;
    }

    public event Action? Changed;

    public event Action? Ticked;

    /// <summary>
    /// Where the old app's list is (review rounds 1 and 2 of #47). In a normal run always its usual place,
    /// <c>%LocalAppData%\DiffusionNexus</c>: the old app writes its list there whatever its database's place. In a run with a
    /// data folder of its own (<see cref="StudioPaths.HasOwnDataFolder"/>, a test run) only the folder above a database that
    /// lies in a folder named <c>Data</c> (a scratch <c>…\oldapp\Data\…</c>), never that usual place, and nothing for a path
    /// that is not a plain local one (a share or a device or long-path prefix: two separators at its start; relative; blank),
    /// which could hide the usual place from the comparison. A junction that leads to the usual place is accepted as it is:
    /// only someone writing a test run's settings can make one.
    /// </summary>
    /// <param name="localAppData">The user's local application data folder (a seam for tests).</param>
    public static string? OldAppFile(string databasePath, bool ownDataFolder, string localAppData)
    {
        var usual = Path.Combine(localAppData, "DiffusionNexus");
        if (!ownDataFolder)
            return Path.Combine(usual, OldAppFileName);

        if (!IsPlainLocal(databasePath))
            return null;

        var data = Path.GetDirectoryName(databasePath);
        if (string.IsNullOrEmpty(data)
            || !string.Equals(Path.GetFileName(data), "Data", StringComparison.OrdinalIgnoreCase)
            || Path.GetDirectoryName(data) is not { Length: > 0 } folder)
        {
            return null;
        }

        return SameFolder(folder, usual) ? null : Path.Combine(folder, OldAppFileName);
    }

    /// <summary>A full local path: not blank, not relative, not starting with two separators (a share, <c>\\?\</c>, <c>\\.\</c>).</summary>
    private static bool IsPlainLocal(string path) =>
        !string.IsNullOrWhiteSpace(path)
        && Path.IsPathFullyQualified(path)
        && !(path.Length >= 2 && IsSeparator(path[0]) && IsSeparator(path[1]));

    private static bool IsSeparator(char c) => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar;

    /// <summary>Two folders are the same: full paths, case ignored, trailing separators ignored.</summary>
    private static bool SameFolder(string a, string b) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            StringComparison.OrdinalIgnoreCase);

    public WaitlistSnapshot Current
    {
        get
        {
            lock (_gate)
                return Snapshot();
        }
    }

    /// <summary>Under the lock: the entries as the clock sees them now, in the list's order.</summary>
    private WaitlistSnapshot Snapshot()
    {
        var now = _clock.GetUtcNow();
        var entries = _entries
            .Select(e => e.At(now))
            .OrderBy(e => e.IsFree ? 0 : 1)
            .ThenBy(e => e.FreeAt is null ? 1 : 0)
            .ThenBy(e => e.FreeAt)
            .ThenBy(e => e.AddedAt)
            .ToList();
        return new WaitlistSnapshot(entries, _checking, _saveProblem ?? _readProblem);
    }

    // ---- Start ----

    public Task StartAsync(CancellationToken ct = default)
    {
        lock (_gate)
            return _start ??= Task.Run(() => StartCoreAsync(ct), CancellationToken.None);
    }

    private async Task StartCoreAsync(CancellationToken ct)
    {
        // The own file is read to its end whatever the token says: a start that stopped halfway would leave an empty list
        // that the next change writes over a good file.
        WaitlistDocument? document = null;
        var unreadable = false;
        try
        {
            document = await WaitlistFile.ReadAsync(_options.File, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Never emptied and written over: the file stays as it is until the list changes, and is then kept beside it.
            unreadable = true;
        }

        var entries = document?.Entries.ToList() ?? [];

        // A file Studio wrote was written after the old list was read: one that cannot be read counts as read, so the old
        // list does not bring back what the user removed since.
        var oldAppRead = document?.OldAppRead ?? unreadable;
        var save = false;
        if (!oldAppRead && await ReadOldAppAsync(ct).ConfigureAwait(false) is { } old)
        {
            foreach (var entry in old.Where(e => !entries.Any(x => x.VersionId == e.VersionId)))
                entries.Add(entry);

            oldAppRead = true;
            save = true;
        }

        lock (_gate)
        {
            _entries = entries;
            _oldAppRead = oldAppRead;
            _setAsidePending = unreadable;
            _readProblem = unreadable ? UnreadableText : null;
        }

        if (save)
            await SaveAsync().ConfigureAwait(false);

        // The clock: it asks nobody and saves nothing; it only says when a date has passed.
        lock (_gate)
        {
            if (!_closing.IsCancellationRequested)
                _timer = _clock.CreateTimer(_ => OnTick(), null, Tick, Tick);
        }

        Raise();
    }

    /// <summary>The old app's list, once; null when it could not be asked where it is (asked again at the next start).</summary>
    private async Task<IReadOnlyList<WaitlistEntry>?> ReadOldAppAsync(CancellationToken ct)
    {
        try
        {
            var path = _options.OldAppFile is { } find ? await find(ct).ConfigureAwait(false) : null;

            // Read whether or not a file is found there: either way the old list has been looked at.
            return path is null ? [] : await WaitlistFile.ReadOldAppAsync(path, ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Not asked to the end (the settings could not be read, or the start was cancelled): asked again next time.
            return null;
        }
    }

    /// <summary>
    /// Waits for the start (and begins it when nothing has), so a change never lands before the file was read: a list that
    /// was never read would be written over the file.
    /// </summary>
    private async Task ReadyAsync()
    {
        try
        {
            await StartAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The start catches what it expects; nothing it leaves behind is written over a good file (see StartCoreAsync).
        }
    }

    // ---- The clock ----

    // What the rows show of the clock: the state and the time left in words (review round 1: "Free in 3 days" must become
    // "Free in 2 days" while the panel is open). A tick that changes neither raises nothing.
    private IReadOnlyList<(int, WaitState, string?)> States()
    {
        var now = _clock.GetUtcNow();
        return [.. Snapshot().Entries.Select(e => (e.VersionId, e.State, WaitText.Left(e.FreeAt, now)))];
    }

    // Every tick raises Ticked (a "Wait …" for a version not on the list counts down on it, review round 2); Changed only
    // when what the rows show changed.
    private void OnTick()
    {
        bool changed;
        lock (_gate)
            changed = !States().SequenceEqual(_seen);

        Ticked?.Invoke();
        if (changed)
            Raise();
    }

    private void Raise()
    {
        lock (_gate)
            _seen = States();

        Changed?.Invoke();
    }

    // ---- Saving ----

    /// <summary>
    /// Writes the list as it is now. A save that fails keeps the change in memory and says so; the next change tries again.
    /// A file that could not be read at the start is first copied beside it under a new name, and when that fails nothing is
    /// written over it. The original stays where it is until the atomic write replaces it (review round 1): moved aside, a
    /// write that then failed left no file at all, and the next start read the old app's list again. Never cancelled: a
    /// change that was asked for is saved.
    /// </summary>
    private async Task SaveAsync()
    {
        await _saving.WaitAsync().ConfigureAwait(false);
        try
        {
            WaitlistDocument document;
            bool setAside;
            lock (_gate)
            {
                document = new WaitlistDocument([.. _entries], _oldAppRead);
                setAside = _setAsidePending;
            }

            try
            {
                _options.BeforeSave?.Invoke(_options.File);
                if (setAside)
                {
                    CopyAside();
                    lock (_gate)
                    {
                        _setAsidePending = false;
                        _readProblem = SetAsideText;
                    }
                }

                await WaitlistFile.WriteAsync(_options.File, document, CancellationToken.None).ConfigureAwait(false);
                lock (_gate)
                    _saveProblem = null;
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                lock (_gate)
                    _saveProblem = $"The waitlist could not be saved: {ex.Message}";
            }
        }
        finally
        {
            _saving.Release();
        }
    }

    /// <summary>
    /// Copies the unreadable file to <c>.unreadable</c>, or <c>.unreadable.2</c>, … (never over one); throws when it cannot.
    /// Once copied, it is not copied again: the next write replaces the original.
    /// </summary>
    private void CopyAside()
    {
        if (!File.Exists(_options.File))
            return;

        for (var n = 1; ; n++)
        {
            var target = n == 1 ? _options.File + ".unreadable" : $"{_options.File}.unreadable.{n}";
            if (File.Exists(target))
                continue;

            File.Copy(_options.File, target, overwrite: false);
            return;
        }
    }

    /// <summary>Applies a change under the lock; when it changed something, saves and then raises.</summary>
    private async Task ChangeAsync(Func<bool> change)
    {
        bool changed;
        lock (_gate)
            changed = change();

        if (!changed)
            return;

        await SaveAsync().ConfigureAwait(false);
        Raise();
    }

    // ---- Add, remove ----

    public async Task<WaitlistAdd> AddAsync(ModelOffer offer, int versionId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(offer);
        if (!offer.IsLora)
            throw new ArgumentException("Only a LoRA's version is waited for.", nameof(offer));

        var versionOffer = offer.Versions.FirstOrDefault(v => v.VersionId == versionId)
            ?? throw new ArgumentException("The version is not in the offer.", nameof(versionId));

        await ReadyAsync().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        var source = offer.Source?.ModelVersions.FirstOrDefault(v => v.Id == versionId);

        // For sale for good never becomes free: waiting for it is pointless.
        if (source.IsPermanentlyPaid() || versionOffer.State == OfferState.Paid)
            return WaitlistAdd.Paid;

        lock (_gate)
        {
            if (_entries.Any(e => e.VersionId == versionId))
                return WaitlistAdd.AlreadyThere;
        }

        if (versionOffer.State != OfferState.EarlyAccess)
            return WaitlistAdd.NotEarlyAccess;

        // Everything from what the page already holds: no call to Civitai.
        var file = source is null ? null : CivitaiVersionFiles.PickPrimary(source);
        var sha256 = file?.Hashes?.SHA256;
        var entry = new WaitlistEntry(
            offer.ModelId,
            versionId,
            offer.Name,
            versionOffer.Name,
            versionOffer.BaseModel,
            offer.Category,
            file?.Name ?? versionOffer.FileName,
            file is null ? versionOffer.SizeBytes : CivitaiLoraMapper.SizeBytes(file),
            string.IsNullOrWhiteSpace(sha256) ? null : sha256,
            offer.IsNsfw ? offer.PictureUrl : offer.SafePictureUrl,
            offer.IsNsfw,
            _clock.GetUtcNow(),
            source is null ? versionOffer.FreeAt : source.EarlyAccessDeadline ?? source.PaidAccess?.EndsAt,
            LastCheckedAt: null,
            WaitState.Waiting,
            Note: null);

        var added = false;
        await ChangeAsync(() =>
        {
            if (_entries.Any(e => e.VersionId == versionId))
                return false;

            _entries.Add(entry);
            return added = true;
        }).ConfigureAwait(false);

        return added ? WaitlistAdd.Added : WaitlistAdd.AlreadyThere;
    }

    public async Task RemoveAsync(int versionId, CancellationToken ct = default)
    {
        await ReadyAsync().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        await ChangeAsync(() => _entries.RemoveAll(e => e.VersionId == versionId) > 0).ConfigureAwait(false);
    }

    // ---- Checking with Civitai ----

    /// <summary>What a check made of an entry.</summary>
    /// <param name="Before">The entry as it was asked about (its version id finds it in the list).</param>
    /// <param name="After">The entry as Civitai's answer leaves it.</param>
    /// <param name="Failed">Civitai could not be reached: <paramref name="After"/> is CheckFailed with the old date.</param>
    /// <param name="FollowedTo">"{model} — {version}" when the check followed the file to a republished version.</param>
    private sealed record Checked(WaitlistEntry Before, WaitlistEntry After, bool Failed, string? FollowedTo = null);

    /// <summary>
    /// Asks Civitai about one entry (the old <c>RefreshEntryAsync</c>): still in early access → Waiting with the new date
    /// (creators extend early access); free → Free with Civitai's date; for sale for good → Paid (never removed by itself);
    /// gone → the same file republished under a new version is followed (<see cref="FindRepublishedAsync"/>), else Gone;
    /// a failure → CheckFailed with the old date and last check kept. Never throws but for a cancellation.
    /// </summary>
    /// <remarks>
    /// The only callers are "Check dates" and "Download", both pressed by the user, never a timer: so the gateway's cached
    /// version is dropped first. The point of pressing the button is to ask Civitai again whether the date moved, and the
    /// gateway's 15-minute cache would hand back the same stale answer.
    /// </remarks>
    private async Task<Checked> CheckAsync(WaitlistEntry entry, string? key, CancellationToken ct)
    {
        try
        {
            await _checks.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new Checked(entry, entry with { State = WaitState.CheckFailed }, Failed: true);
        }

        try
        {
            var now = _clock.GetUtcNow();
            _cache.InvalidateVersion(entry.VersionId);
            var version = await _civitai.GetModelVersionAsync(entry.VersionId, key, ct).ConfigureAwait(false);

            var current = entry;
            string? deadNote = null, followedTo = null;
            if (version is null)
                (version, current, deadNote, followedTo) = await FindRepublishedAsync(entry, key, ct).ConfigureAwait(false);

            // A followed entry keeps saying where its link points: the row shows the old names.
            var followed = FollowNoteOf(current.Note);
            var after = version switch
            {
                null => current with { State = WaitState.Gone, Note = deadNote ?? (followed is null ? WaitText.GoneText : followed + GoneTooSuffix) },
                _ when version.IsPermanentlyPaid() => current with { State = WaitState.Paid, Note = followed },
                _ when version.IsEarlyAccessActive(now) => current with
                {
                    State = WaitState.Waiting,
                    FreeAt = version.EarlyAccessDeadline ?? version.PaidAccess?.EndsAt,
                    Note = followed,
                },
                _ => current with { State = WaitState.Free, FreeAt = version.EarlyAccessDeadline, Note = followed },
            };

            // An entry without a picture (one from the old app that is not NSFW) gets one from the answer, by the rule of a
            // download's picture: never an NSFW one for an entry that is not NSFW (review round 1).
            if (after.PictureUrl is null && version is not null)
                after = after with { PictureUrl = CivitaiOffers.PictureOf(version, after.IsNsfw) };

            return new Checked(entry, after with { LastCheckedAt = now }, Failed: false, followedTo);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The old date and the last check stay: a flaky connection must not wipe a date the user relies on. "Too many
            // requests" is a failed check for this entry, like any other failure.
            return new Checked(entry, entry with { State = WaitState.CheckFailed }, Failed: true);
        }
        finally
        {
            _checks.Release();
        }
    }

    /// <summary>
    /// The version id answered nothing. Creators sometimes delete a version and publish the same file under a new version,
    /// even of another model (#617 of the old app), so before calling the entry gone its file is looked up by the SHA-256
    /// captured when it was added. A hit points the entry at the new version, which is then judged like any checked one.
    /// Returns the version to judge with the entry as followed, or null with an optional note for an entry that is gone.
    /// </summary>
    private async Task<(CivitaiModelVersion? Version, WaitlistEntry Entry, string? DeadNote, string? Where)> FindRepublishedAsync(
        WaitlistEntry entry, string? key, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(entry.Sha256))
            return (null, entry, null, null);

        CivitaiModelVersion? moved;
        try
        {
            _cache.InvalidateHash(entry.Sha256);
            moved = await _civitai.GetModelVersionByHashAsync(entry.Sha256, key, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The version itself is gone, so this is not CheckFailed: that turns free once the old date has passed. Gone
            // until the next check tries again.
            return (null, entry, HashFailedNote, null);
        }

        var file = CivitaiVersionFiles.FindBySha256(moved, entry.Sha256);

        // The same id from the hash index is no rescue: the id endpoint just said this version does not exist.
        if (moved is null || file is null || moved.Id == entry.VersionId)
            return (null, entry, null, null);

        var where = $"{moved.Model?.Name ?? $"model {moved.ModelId}"} — {moved.Name}";
        lock (_gate)
        {
            if (_entries.Any(e => e.VersionId == moved.Id))
                return (null, entry, AlreadyListedNote(where), null);
        }

        return (moved, entry with
        {
            ModelId = moved.ModelId,
            VersionId = moved.Id,
            FileName = file.Name,
            // Only ever raised: NSFW at add time came from the wider card rule (gallery levels), and a model-level
            // nsfw=false must not lower a known-NSFW entry.
            IsNsfw = entry.IsNsfw || moved.Model?.Nsfw == true,
            Note = $"{FollowedPrefix}\"{where}\". Studio follows that one.",
        }, null, where);
    }

    private static string AlreadyListedNote(string where) =>
        $"This version is gone. The same file is on Civitai as \"{where}\", which is already on your waitlist.";

    /// <summary>The note of a followed file, without what a later check added; null for any other note.</summary>
    private static string? FollowNoteOf(string? note)
    {
        if (note is null || !(note.StartsWith(FollowedPrefix, StringComparison.Ordinal) || note.StartsWith(OldAppFollowedPrefix, StringComparison.Ordinal)))
            return null;

        return note.EndsWith(GoneTooSuffix, StringComparison.Ordinal) ? note[..^GoneTooSuffix.Length] : note;
    }

    /// <summary>
    /// Under the lock: puts a check's result in place of the entry it asked about, when that is still on the list, and returns
    /// what is now in its place (null when it left the list meanwhile). A file followed to a version the list got meanwhile
    /// is gone instead, never a second entry.
    /// </summary>
    private WaitlistEntry? Apply(Checked result)
    {
        var index = _entries.FindIndex(e => e.VersionId == result.Before.VersionId);
        if (index < 0)
            return null;

        var after = result.After;
        if (result.FollowedTo is { } where && _entries.Any(e => e.VersionId == after.VersionId))
            after = result.Before with { State = WaitState.Gone, LastCheckedAt = after.LastCheckedAt, Note = AlreadyListedNote(where) };

        _entries[index] = after;
        return after;
    }

    public Task CheckDatesAsync(CancellationToken ct = default)
    {
        Task run;
        lock (_gate)
        {
            if (_check is { } running)
                return running.WaitAsync(ct);

            _checking = true;
            _check = run = Task.Run(CheckAllAsync, CancellationToken.None);
        }

        Raise();
        return run.WaitAsync(ct);
    }

    /// <summary>Every entry, at most three at once; one save at the end. Runs to its end: a caller's token ends only its wait.</summary>
    private async Task CheckAllAsync()
    {
        var anything = false;
        try
        {
            await ReadyAsync().ConfigureAwait(false);
            List<WaitlistEntry> entries;
            lock (_gate)
                entries = [.. _entries];

            if (entries.Count == 0)
                return;

            var key = await _keys.GetAsync(ApiKeyKind.Civitai, _closing.Token).ConfigureAwait(false);
            var results = await Task.WhenAll(entries.Select(e => CheckAsync(e, key, _closing.Token))).ConfigureAwait(false);
            lock (_gate)
            {
                foreach (var result in results)
                    anything |= Apply(result) is not null;
            }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            // The app closes: what was not checked stays as it was.
        }
        finally
        {
            lock (_gate)
            {
                _checking = false;
                _check = null;
            }
        }

        if (anything)
            await SaveAsync().ConfigureAwait(false);

        Raise();
    }

    // ---- Downloading ----

    public Task<WaitlistDownload> DownloadAsync(int versionId, CancellationToken ct = default)
    {
        TaskCompletionSource<WaitlistDownload>? started = null;
        Task<WaitlistDownload> run;
        lock (_gate)
        {
            // Two windows, or a double click: one call per version, and the second gets what the first returns.
            if (!_downloading.TryGetValue(versionId, out run!))
            {
                started = new TaskCompletionSource<WaitlistDownload>(TaskCreationOptions.RunContinuationsAsynchronously);
                _downloading[versionId] = run = started.Task;
            }
        }

        if (started is not null)
            _ = Task.Run(() => DownloadCoreAsync(versionId, started), CancellationToken.None);

        return run.WaitAsync(ct);
    }

    /// <summary>
    /// Runs one download call and ends its task. Every id the call is known under (its first, and the one a followed file
    /// got) is freed before the callers hear the answer, so a click after it is a call of its own.
    /// </summary>
    private async Task DownloadCoreAsync(int versionId, TaskCompletionSource<WaitlistDownload> done)
    {
        WaitlistDownload? answer = null;
        Exception? failure = null;
        try
        {
            answer = await DownloadOneAsync(versionId, done.Task, _closing.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        lock (_gate)
        {
            foreach (var id in _downloading.Where(d => d.Value == done.Task).Select(d => d.Key).ToList())
                _downloading.Remove(id);
        }

        if (failure is OperationCanceledException cancelled)
            done.TrySetCanceled(cancelled.CancellationToken);
        else if (failure is not null)
            done.TrySetException(failure);
        else
            done.TrySetResult(answer!);
    }

    /// <summary>
    /// Asks Civitai first (as a check does). Not free afterwards: it stays, and the answer says why. Free: the offer for its
    /// model, the request for its file (by its hash: a followed file need not be the primary), added to the queue; then it
    /// leaves the list. The library having it already removes it too, without a job. The answer names the entry's version id
    /// after the call: a followed file's new one.
    /// </summary>
    /// <param name="running">This call's task: a followed entry's new id joins it (review round 1).</param>
    private async Task<WaitlistDownload> DownloadOneAsync(int versionId, Task<WaitlistDownload> running, CancellationToken ct)
    {
        await ReadyAsync().ConfigureAwait(false);

        WaitlistEntry? entry;
        lock (_gate)
            entry = _entries.FirstOrDefault(e => e.VersionId == versionId);

        if (entry is null)
            return new WaitlistDownload(WaitlistDownloadResult.CouldNotCheck, "It is no longer on the waitlist.", versionId);

        var key = await _keys.GetAsync(ApiKeyKind.Civitai, ct).ConfigureAwait(false);
        var result = await CheckAsync(entry, key, ct).ConfigureAwait(false);
        WaitlistEntry? applied;
        lock (_gate)
        {
            applied = Apply(result);

            // Followed to a new version: a click on the new row (this or another window) joins this call, in the same step
            // that shows the new id.
            if (applied is { } followed && followed.VersionId != versionId)
                _downloading.TryAdd(followed.VersionId, running);
        }

        // Removed meanwhile (another window): nothing to download.
        if (applied is not { } after)
            return new WaitlistDownload(WaitlistDownloadResult.CouldNotCheck, "It is no longer on the waitlist.", versionId);

        if (result.Failed || after.State != WaitState.Free)
        {
            await SaveAsync().ConfigureAwait(false);
            Raise();
            return after.State switch
            {
                WaitState.Waiting => new(WaitlistDownloadResult.StillEarlyAccess, StillEarlyAccessText(after.FreeAt), after.VersionId),
                WaitState.Paid => new(WaitlistDownloadResult.Paid, "It is for sale for good now and will not become free.", after.VersionId),
                WaitState.Gone => new(WaitlistDownloadResult.Gone, after.Note ?? WaitText.GoneText, after.VersionId),
                _ => new(WaitlistDownloadResult.CouldNotCheck, "Civitai could not be reached. Nothing was downloaded.", after.VersionId),
            };
        }

        WaitlistDownload answer;
        var leaves = false;
        try
        {
            // A fresh page: the version may be new to it (a followed file), and the requests are made from it.
            _cache.InvalidateModel(after.ModelId);
            var found = await _offers.FindAsync(after.ModelId, ct).ConfigureAwait(false);
            if (found.Offer is not { } offer)
            {
                answer = CouldNotAdd(after.VersionId, found.Text ?? CivitaiOffers.NotFoundText);
            }
            else if (offer.Versions.FirstOrDefault(v => v.VersionId == after.VersionId) is not { } version)
            {
                answer = CouldNotAdd(after.VersionId, "Civitai no longer lists this version.");
            }
            else if (await _offers.TargetDirectoryAsync(offer, version, folder: null, sort: true, ct).ConfigureAwait(false) is null)
            {
                answer = new(WaitlistDownloadResult.NoLoraFolder, "No LoRA folder is set. Add one in Settings.", after.VersionId);
            }
            else
            {
                var made = await _offers.RequestsAsync(
                    [new OfferPick(offer, [after.VersionId]) { Sha256 = after.Sha256 }], folder: null, sort: true, AskedBy, ct).ConfigureAwait(false);
                if (made.Requests.Count == 0)
                {
                    answer = CouldNotAdd(after.VersionId, "Civitai lists no file for it.");
                }
                else
                {
                    await _downloads.AddAsync(made.Requests, ct).ConfigureAwait(false);
                    answer = new(WaitlistDownloadResult.Queued, $"{entry.ModelName} {entry.VersionName} is downloading.", after.VersionId);
                    leaves = true;
                }
            }
        }
        catch (OfferRefusedException ex) when (ex.Problem == OfferProblem.AlreadyInstalled)
        {
            // The entry's goal is met: the library has it.
            answer = new(WaitlistDownloadResult.AlreadyInLibrary, ex.Message, after.VersionId);
            leaves = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            answer = CouldNotAdd(after.VersionId, ex.Message);
        }

        // The entry leaves once its download is in the queue: from then on the Downloads panel shows it ("Try again" if it
        // fails). Saved before anyone is told.
        if (leaves)
        {
            lock (_gate)
                _entries.RemoveAll(e => e.VersionId == after.VersionId);
        }

        await SaveAsync().ConfigureAwait(false);
        Raise();
        return answer;
    }

    private static WaitlistDownload CouldNotAdd(int versionId, string reason) =>
        new(WaitlistDownloadResult.CouldNotCheck, $"The download could not be added: {reason}", versionId);

    private string StillEarlyAccessText(DateTimeOffset? freeAt) =>
        WaitText.Left(freeAt, _clock.GetUtcNow()) is { } left
            ? $"It is still in early access: free in {left}."
            : "It is still in early access: no end date named.";

    public async Task<IReadOnlyList<WaitlistDownload>> DownloadAllFreeAsync(CancellationToken ct = default)
    {
        await ReadyAsync().ConfigureAwait(false);
        var free = Current.Entries.Where(e => e.IsFree).Select(e => e.VersionId).ToList();
        var results = new List<WaitlistDownload>();
        foreach (var versionId in free)
            results.Add(await DownloadAsync(versionId, ct).ConfigureAwait(false));

        return results;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }

        _closing.Cancel();
    }
}
