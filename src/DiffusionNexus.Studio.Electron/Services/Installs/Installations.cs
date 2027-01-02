using System.Collections.Concurrent;
using System.Text;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Engine.Programs;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <inheritdoc cref="IInstallations"/>
/// <remarks>Whether a program runs is Windows' answer at every look and never remembered as a fact: it may have been started by a Studio that is closed by now, and ended while none was open.</remarks>
public sealed partial class Installations : IInstallations, IDisposable
{
    // AddressIn needs the start of the output.
    private const int MostRead = 900_000;

    // What the console shows, which reads it every second while the program runs: a thousand lines are seldom more.
    private const int MostShown = 300_000;

    // For the last line alone, every second.
    private const int LastRead = 16_000, LongestLine = 300, LongestKey = 1_000;

    private static readonly TimeSpan WhileStarting = TimeSpan.FromSeconds(1), WhileRunning = TimeSpan.FromSeconds(5), SaidFor = TimeSpan.FromSeconds(10), AtOnce = TimeSpan.FromSeconds(10), Going = TimeSpan.FromMinutes(2), ForTheAddress = TimeSpan.FromMilliseconds(500);

    private readonly IStudioSettingsStore _store;
    private readonly IStartedPrograms _programs;
    private readonly ILocalPages _pages;
    private readonly IAiToolkit _toolkit;
    private readonly IInstallationUpdater _updater;
    private readonly IProgramInstaller _installer;
    private readonly PendingInstalls _pending;
    private readonly GalleryFolderChanges _gallery;
    private readonly LogSecrets _secrets;
    private readonly string _outputs;
    private readonly Func<string, bool> _isInPath;
    private readonly Func<string, FolderFacts> _lookAtFolder;
    private readonly ILogger _log;
    private readonly TimeProvider _clock;
    private readonly ITimer _timer;

    // Looks, starts, stops and saves, one after the other: a look that began before a stop must not say afterwards that it runs.
    private readonly SemaphoreSlim _turn = new(1, 1);

    // For everything below. Nothing slow and no event under it.
    private readonly Lock _gate = new();
    private readonly Dictionary<string, ProgramState> _asked = [];
    private readonly Dictionary<string, string> _said = [];

    // Since when it is said, for what is only true for a moment.
    private readonly Dictionary<string, long> _saidAt = [];

    // When Studio has ended them.
    private readonly Dictionary<string, long> _ended = [];

    // Those that run because of Studio; the value is their page once it has answered, "" when that is at an address Studio does not open. A program that is busy may not answer later on, and runs all the same.
    private readonly Dictionary<string, string?> _mine = [];

    // Started by this very Studio, and not there yet: nobody can have begun anything in them.
    private readonly HashSet<string> _new = [];
    private readonly HashSet<string> _elsewhere = [];
    private readonly HashSet<string> _written = [];
    private readonly HashSet<string> _failed = [];
    private readonly ConcurrentDictionary<string, FirstOfARow> _unread = [];

    // When this Studio started them, and what is known of a start that goes on.
    private readonly Dictionary<string, long> _startedAt = [];
    private readonly Dictionary<string, string?> _lastLines = [];

    // How much they have written, and since when it is not more.
    private readonly Dictionary<string, (long Bytes, long Since)> _sizes = [];

    // By the folder, which may be on a drive that does not answer: it is asked beside everything else, and once at a time.
    private readonly Dictionary<string, FolderFacts> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _lookedAt = new(StringComparer.OrdinalIgnoreCase);
    private long _looks;
    private readonly Dictionary<string, Task> _foldersAsked = new(StringComparer.OrdinalIgnoreCase);

    // Asked for again while they were looked at: what that look finds may be over by then.
    private readonly HashSet<string> _foldersAgain = new(StringComparer.OrdinalIgnoreCase);

    // Between their end and their new start.
    private readonly HashSet<string> _restarting = [];
    private IReadOnlyList<Installation> _list = [];
    private string? _problem;
    private bool _isKnown, _isDisposed, _isGoing;
    private InstallationsState _current = InstallationsState.Empty;
    private Task _work = Task.CompletedTask;

    /// <param name="outputs">The folder for what the programs write.</param>
    /// <param name="isInPath">Whether Windows finds a program of this name.</param>
    /// <param name="lookAtFolder">For tests: what a look at a folder says.</param>
    public Installations(
        IStudioSettingsStore store, IStartedPrograms programs, ILocalPages pages, IAiToolkit toolkit, IInstallationUpdater updater, IProgramInstaller installer, PendingInstalls pending, GalleryFolderChanges gallery,
        TimeProvider clock, LogSecrets secrets, string outputs,
        Func<string, bool>? isInPath = null, ILogger<Installations>? logger = null, Func<string, FolderFacts>? lookAtFolder = null)
    {
        (_store, _programs, _pages, _toolkit, _updater, _gallery, _secrets, _outputs) = (store, programs, pages, toolkit, updater, gallery, secrets, outputs);
        (_installer, _pending) = (installer, pending);
        (_isInPath, _log) = (isInPath ?? IsInPath, logger ?? NullLogger<Installations>.Instance);
        _clock = clock;
        _lookAtFolder = lookAtFolder ?? (folder =>
        {
            if (!Directory.Exists(folder)) return new FolderFacts(false, null);

            var kind = KindAt(folder);
            return new FolderFacts(true, GitVersion.Of(folder, kind), UpdateState.IsUnfinished(new Installation("", "", folder, kind, null)));
        });
        _timer = clock.CreateTimer(_ => { lock (_gate) _work = LookAsync(_isGoing); }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public InstallationsState Current => Volatile.Read(ref _current);

    public event Action? Changed;

    public InstallationRow? ForTraining =>
        Current.Rows.Where(r => r.IsInstalled && r.Installation.Kind == InstallationKind.AiToolkit).OrderByDescending(r => r.Installation.IsForTraining).FirstOrDefault();

    /// <summary>For tests: the look the timer has begun is over.</summary>
    internal Task Settled
    {
        get { lock (_gate) return _work; }
    }

    /// <summary>For tests: the folders have been looked at.</summary>
    internal Task FoldersSettled
    {
        get { lock (_gate) return Task.WhenAll(_foldersAsked.Values); }
    }

    public Task LookAsync() => LookAsync(isWhole: true);

    public async Task<string> AddAsync(Installation draft, bool showPictures = false)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var id = Guid.NewGuid().ToString("N");
        var folder = draft.Folder.Trim();
        if (!Path.IsPathFullyQualified(folder) || !await Task.Run(() => Directory.Exists(folder)).ConfigureAwait(false)) throw new InstallationException("This folder is not there.");

        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        Check(draft.Name);

        // Another Studio may have begun one there a moment ago.
        await LookAsync(isWhole: true).ConfigureAwait(false);
        if (WhoHas(folder) is { } other) throw new InstallationException($"This folder belongs to “{other}”, which is not finished. If it works all the same, take that card off the list first and keep its files.");

        await SaveAsync(list =>
        {
            if (list.Any(i => FolderPaths.Same(i.Folder, folder))) throw new InstallationException("This folder is already in the list.");

            var isForTraining = draft.IsForTraining && draft.Kind == InstallationKind.AiToolkit;
            return [.. isForTraining ? list.Select(i => i with { IsForTraining = false }) : list, new InstallationSetting(id, draft.Name.Trim(), folder, draft.Kind.ToString(), draft.Script, isForTraining)];
        }).ConfigureAwait(false);
        _log.Info("An installation was added.", $"{draft.Name}\n{InstallationKinds.Name(draft.Kind)}\n{folder}");
        if (showPictures) await ShowPicturesAsync(folder).ConfigureAwait(false);
        return id;
    }

    public Task ChangeAsync(string id, string name, InstallationKind kind, string? script)
    {
        Check(name);
        if (script is null && kind != InstallationKind.AiToolkit) throw new InstallationException("Choose what it is started with.");

        return SaveAsync(list => [.. list.Select(i => i.Id != id ? i : i with
        {
            Name = name.Trim(), Script = script,

            // The name of a kind this build does not know stays, unless the user has said another one.
            Kind = KindOf(i.Kind) == kind ? i.Kind : kind.ToString(), IsForTraining = i.IsForTraining && kind == InstallationKind.AiToolkit
        })]);
    }

    public Task UseForTrainingAsync(string id) => SaveAsync(list => [.. list.Select(i => i with { IsForTraining = i.Id == id })]);

    public async Task RemoveAsync(string id)
    {
        if (await Task.Run(() => _programs.IsRunning(id)).ConfigureAwait(false)) throw new InstallationException("It is running. Stop it first.");
        if (StateOf(id) == ProgramState.Updating) throw new InstallationException("It is being updated. Stop that first, or wait for its end.");
        if (Current.Rows.Any(r => r.Installation.Id == id && !r.IsInstalled)) throw new InstallationException("It is not installed yet.");

        var output = OutputFileOf(id);

        // A note that was left over goes first: the look after the save would bring it back.
        if (!Forget(id)) throw new InstallationException("It could not be taken off the list. Try it again in a moment.");
        await SaveAsync(list => [.. list.Where(i => i.Id != id)]).ConfigureAwait(false);
        _log.Info("An installation was taken off the list.");
        try
        {
            if (output is not null) File.Delete(output);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning("What a program wrote could not be deleted.", output, ex);
        }
    }

    public async Task StartAsync(string id)
    {
        // Its drive may be back since the last look.
        if (Current.Rows.FirstOrDefault(r => r.Installation.Id == id) is { IsMissing: true, State: ProgramState.Off } missing) await Task.Run(() => LookNow(missing.Installation.Folder)).ConfigureAwait(false);

        Installation? installation;
        lock (_gate)
        {
            installation = _current.Rows.FirstOrDefault(r => r.Installation.Id == id && r.CanStart)?.Installation;
            if (installation is null || IsUpdated(installation) || !_asked.TryAdd(id, ProgramState.Starting)) return;

            _said.Remove(id);
            _looked.Remove(id);
            _mine.Remove(id);
            _failed.Remove(id);
            _fresh.Remove(id);
            _startedAt.Remove(id);
            _lastLines.Remove(id);
            _sizes.Remove(id);
        }

        Publish();
        await InTurnAsync(async () =>
        {
            string? why = null;
            var isStarted = false;
            try
            {
                // Should it not come to a start, what the last run wrote would look like the reason.
                if (!_programs.IsRunning(id)) TakeAway(FileOf(id));

                // Somebody may have started one since the last look, and a second one would not get its port. One that trains may be too busy to answer.
                isStarted = (installation.Kind != InstallationKind.AiToolkit || !_pages.IsTaken(AiToolkitClient.Address)) && _programs.Start(id, LaunchPlan.For(installation, _isInPath), FileOf(id));
                if (isStarted) _log.Info("A program was started.", $"{installation.Name}\n{installation.Folder}");
            }
            catch (Exception ex)
            {
                // The settings may hold anything, and nobody else would catch it.
                why = ex is InstallationException ? ex.Message : $"It could not be started: {ex.Message}";
                _log.Warning("A program could not be started.", $"{installation.Name}\n{installation.Folder}", ex);
            }

            lock (_gate)
            {
                _asked.Remove(id);
                if (why is not null)
                {
                    _said[id] = why;
                    _failed.Add(id);
                }

                // Known from here on, so that its end is noticed also when it comes before the first look.
                if (isStarted)
                {
                    _mine[id] = null;
                    _new.Add(id);
                    _startedAt[id] = _clock.GetTimestamp();
                    _sizes[id] = (0, _startedAt[id]);
                }
            }

            await AskAsync(isWhole: true).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    // That it cannot go is no reason not to start: the folder may not be there yet, or somebody has the file open.
    private static void TakeAway(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public Task StopAsync(string id) => StateOf(id) switch
    {
        ProgramState.Starting or ProgramState.Running => EndAsync(id),
        ProgramState.Updating => StopUpdateAsync(id),
        ProgramState.Waiting or ProgramState.Installing => StopInstallingAsync(id),
        _ => Task.CompletedTask
    };

    private async Task EndAsync(string id)
    {
        lock (_gate)
        {
            if (!_mine.ContainsKey(id) || !_asked.TryAdd(id, ProgramState.Stopping)) return;

            _said.Remove(id);
            _looked.Remove(id);
        }

        Publish();
        await InTurnAsync(async () =>
        {
            var hasEnded = _programs.End(id);
            lock (_gate)
            {
                _asked.Remove(id);
                if (hasEnded)
                {
                    _mine.Remove(id);
                    _new.Remove(id);
                    _ended[id] = _clock.GetTimestamp();
                }
                else (_said[id], _saidAt[id]) = ("It could not be ended. Try again in a moment.", _clock.GetTimestamp());
            }

            if (hasEnded) _log.Info("A program was stopped.");
            else _log.Warning("A program could not be stopped.");
            await AskAsync(isWhole: true).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    public async Task RestartAsync(string id)
    {
        if (Current.Rows.FirstOrDefault(r => r.Installation.Id == id) is not { State: ProgramState.Starting or ProgramState.Running, Installation: var installation }) return;

        lock (_gate)
        {
            if (!_restarting.Add(id)) return;
        }

        bool isTaken;
        try
        {
            Publish();

            // It would be ended, and could not be started any more.
            await Task.Run(() => LookNow(installation.Folder)).ConfigureAwait(false);
            bool isGone;
            lock (_gate)
            {
                isGone = _folders.GetValueOrDefault(installation.Folder) is { IsThere: false };
                if (isGone)
                {
                    (_said[id], _saidAt[id]) = ("It was not restarted: its folder is not there right now.", _clock.GetTimestamp());
                    _restarting.Remove(id);
                }
            }

            if (isGone)
            {
                _log.Warning("A program was not restarted: its folder is not there.", $"{installation.Name}\n{installation.Folder}");
                Publish();
                return;
            }

            await EndAsync(id).ConfigureAwait(false);

            // Right after its end its address may still be taken, and then it looks as if another one were running.
            for (var tries = 0; (isTaken = IsElsewhere(id)) && tries < 10; tries++)
            {
                await Task.Delay(ForTheAddress, _clock).ConfigureAwait(false);
                await LookAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            lock (_gate) _restarting.Remove(id);
        }

        if (isTaken)
        {
            var what = installation.Kind == InstallationKind.AiToolkit ? "something still uses its address" : "something still runs from its folder";
            lock (_gate) _said[id] = $"It was stopped and not started again: {what}. Try again in a moment.";
            _log.Warning($"A program was stopped and not started again: {what}.");
        }

        Publish();
        if (isTaken) LookLater();
        await StartAsync(id).ConfigureAwait(false);
    }

    private bool IsElsewhere(string id)
    {
        lock (_gate) return _elsewhere.Contains(id);
    }

    public async Task<bool?> TrainsAsync(string id)
    {
        lock (_gate)
        {
            if (_new.Contains(id)) return false;
        }

        try
        {
            return (await _toolkit.JobsAsync().ConfigureAwait(false)).Any(j => j.IsOnCard);
        }
        catch (ToolkitException)
        {
            return null;
        }
    }

    public string? OutputFileOf(string id) => Current.Rows.Any(r => r.Installation.Id == id) && File.Exists(FileOf(id)) ? FileOf(id) : null;

    public Task<ProgramText?> ReadOutputAsync(string id) => Task.Run(() =>
    {
        lock (_gate)
        {
            // What is there is of the run before.
            if (_asked.GetValueOrDefault(id) == ProgramState.Starting && !_mine.ContainsKey(id)) return new ProgramText(RunLogEnd.ToShow(""), 0, 0);
        }

        if (OutputFileOf(id) is not { } path) return null;

        try
        {
            var (text, isCut, length, written) = EndOf(path, MostShown, hasOneLine: true);
            var end = RunLogEnd.ToShow(text);
            _unread.GetOrAdd(id, _ => new FirstOfARow()).Worked();
            return new ProgramText(isCut && end.IsWhole ? end with { All = end.All + 1 } : end, length, QuietSince(id, length, written));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It is tried again every second.
            if (_unread.GetOrAdd(id, _ => new FirstOfARow()).Failed()) _log.Warning("What a program writes could not be read.", path, ex);
            return null;
        }
    });

    public void Dispose()
    {
        lock (_gate) _isDisposed = true;
        _timer.Dispose();
    }

    private static InstallationKind KindOf(string kind) => Enum.TryParse<InstallationKind>(kind, out var known) && Enum.IsDefined(known) ? known : InstallationKind.Other;

    private static void Check(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new InstallationException("Give it a name.");
    }

    private static bool IsInPath(string program) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Any(folder => folder.IndexOfAny(Path.GetInvalidPathChars()) < 0 && File.Exists(Path.Combine(folder.Trim('"'), program)));

    private ProgramState? StateOf(string id) => Current.Rows.FirstOrDefault(r => r.Installation.Id == id)?.State;

    private InstallationKind KindAt(string folder)
    {
        lock (_gate) return _list.FirstOrDefault(i => FolderPaths.Same(i.Folder, folder))?.Kind ?? InstallationKind.Other;
    }

    private void LookAtFolders(IReadOnlyList<Installation> list)
    {
        lock (_gate)
        {
            foreach (var folder in list.Select(i => i.Folder).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                if (_foldersAsked.ContainsKey(folder)) _foldersAgain.Add(folder);
                else _foldersAsked[folder] = Task.Run(() => LookAtFolder(folder));
            }
        }
    }

    private void LookAtFolder(string folder)
    {
        while (true)
        {
            LookNow(folder);
            lock (_gate)
            {
                if (_foldersAgain.Remove(folder)) continue;

                _foldersAsked.Remove(folder);
                return;
            }
        }
    }

    // Two of them may be under way. One that began earlier and answers later knows less: it would call a folder there that is gone.
    private void LookNow(string folder)
    {
        try
        {
            var number = Interlocked.Increment(ref _looks);
            var facts = _lookAtFolder(folder);
            lock (_gate)
            {
                if (_lookedAt.GetValueOrDefault(folder) > number) return;

                (_folders[folder], _lookedAt[folder]) = (facts, number);
            }

            Publish();
        }
        catch (Exception ex)
        {
            _log.Warning("The folder of an installation could not be looked at.", folder, ex);
        }
    }

    private string FileOf(string id) => Path.Combine(_outputs, $"{id}.txt");

    private async Task SaveAsync(Func<IReadOnlyList<InstallationSetting>, IReadOnlyList<InstallationSetting>?> edit) => await InTurnAsync(async () =>
    {
        try
        {
            await _store.EditInstallationsAsync(edit).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not InstallationException)
        {
            _log.Warning("The list of installations could not be saved.", exception: ex);
            throw new InstallationException($"The settings could not be saved: {ex.Message}", ex);
        }

        await AskAsync(isWhole: true).ConfigureAwait(false);
    }).ConfigureAwait(false);

    private async Task ShowPicturesAsync(string folder)
    {
        try
        {
            if (await Task.Run(() => InstallationFolder.Look(folder).Pictures).ConfigureAwait(false) is not { } pictures) return;

            var isNew = false;
            await _store.EditGalleryFoldersAsync(list => (isNew = FolderListEdit.CanAdd(list.Select(f => f.Path), pictures) == FolderRefusal.None) ? [.. list, new FolderSetting(pictures, true)] : null).ConfigureAwait(false);
            if (isNew) _gallery.Raise();
        }
        catch (Exception ex)
        {
            // The installation is in the list. Its pictures are one click in the settings away.
            _log.Warning("A folder of pictures could not be added to the gallery.", folder, ex);
        }
    }

    private Task LookAsync(bool isWhole) => InTurnAsync(() => AskAsync(isWhole));

    private async Task InTurnAsync(Func<Task> work)
    {
        // Off the caller's thread, which may be a page's: Windows and the disk are asked.
        await Task.Run(async () =>
        {
            await _turn.WaitAsync().ConfigureAwait(false);
            try
            {
                await work().ConfigureAwait(false);
            }
            finally
            {
                _turn.Release();
            }
        }).ConfigureAwait(false);
    }

    /// <param name="isWhole">Also the list, and what others have started: too much for every second.</param>
    private async Task AskAsync(bool isWhole)
    {
        try
        {
            if (isWhole)
            {
                await ReadPendingAsync().ConfigureAwait(false);
                await ReadListAsync().ConfigureAwait(false);
            }

            SayStillAtWork();
            IReadOnlyList<Installation> list;
            lock (_gate) list = _list;
            foreach (var installation in list) await AskAsync(installation).ConfigureAwait(false);
            if (isWhole)
            {
                LookElsewhere(list);
                LookAtFolders(list);
            }
        }
        catch (Exception ex)
        {
            // A look nobody waits for has nobody to tell.
            _log.Warning("Studio could not find out which programs run.", exception: ex);
        }

        Publish();
        LookLater();
    }

    private async Task ReadListAsync()
    {
        try
        {
            var load = await _store.LoadAsync().ConfigureAwait(false);
            if (load.IsUnread) throw new IOException("the settings file is in use");

            lock (_gate)
            {
                // The id is the name of a file and of a job: one that somebody has written there by hand may lead anywhere.
                _list = [.. load.Settings.Installations.Where(i => Guid.TryParseExact(i.Id, "N", out _) && !string.IsNullOrWhiteSpace(i.Name)).DistinctBy(i => i.Id, StringComparer.OrdinalIgnoreCase).Select(i => new Installation(i.Id, i.Name, i.Folder, KindOf(i.Kind), i.Script, i.IsForTraining))];
                (_isKnown, _problem) = (true, null);
            }
        }
        catch (Exception ex)
        {
            lock (_gate) _problem = $"The list could not be read: {ex.Message}";
        }
    }

    private async Task AskAsync(Installation installation)
    {
        var id = installation.Id;
        LookForUpdateLeft(installation);
        var (isRunning, hasOutput) = (_programs.IsRunning(id), File.Exists(FileOf(id)));
        string? page;
        lock (_gate)
        {
            if (hasOutput) _written.Add(id);
            else _written.Remove(id);
            if (!isRunning)
            {
                var isNew = _new.Remove(id);
                _saidAt.Remove(id);
                if (!_mine.Remove(id, out var was) || _asked.ContainsKey(id)) return;

                // One that an earlier Studio started may have been too busy to answer, for hours. A script Studio does not know has no page.
                var isEarly = isNew && was is null && installation.Kind != InstallationKind.Other;
                var isAtOnce = installation.Kind == InstallationKind.Other && _startedAt.TryGetValue(id, out var at) && _clock.GetElapsedTime(at) < AtOnce + WhileStarting;
                _said[id] = isEarly ? "It ended before its page was there." : isAtOnce ? "It ended right after its start." : "It has ended.";
                if (isEarly || isAtOnce) _failed.Add(id);
                _log.Info("A program has ended by itself.", installation.Name);
                return;
            }

            // The moment is over.
            if (_saidAt.TryGetValue(id, out var since) && _clock.GetElapsedTime(since) >= SaidFor && _saidAt.Remove(id)) _said.Remove(id);
            if (_mine.TryAdd(id, null))
            {
                // Another Studio has started it: what is known of the last run is not about this one.
                _said.Remove(id);
                _looked.Remove(id);
                _failed.Remove(id);
                _startedAt.Remove(id);
                _lastLines.Remove(id);
                _sizes.Remove(id);
            }

            page = _mine[id];
        }

        // "" is looked at again: the line may have been of something else in it.
        if (page is not (null or "")) return;

        if (page is null && hasOutput) ReadLastLine(id);

        var output = installation.Kind == InstallationKind.AiToolkit || !hasOutput ? "" : Read(FileOf(id), fromEnd: false, MostRead).Text;
        var address = ProgramOutput.AddressIn(output, installation.Kind);
        if (address is null)
        {
            // It listens for the network only, and Studio opens and asks no address but this PC's own.
            if (!ProgramOutput.SaysItIsThere(output)) return;

            address = "";
        }
        else if (!await _pages.AnswersAsync(address).ConfigureAwait(false)) return;

        lock (_gate)
        {
            _mine[id] = address;
            _new.Remove(id);
        }
    }

    private void ReadLastLine(string id)
    {
        try
        {
            var (text, _, length, written) = EndOf(FileOf(id), LastRead);
            var last = text.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
            QuietSince(id, length, written);

            // None in the part that was read: the one before it is still the last.
            lock (_gate) _lastLines[id] = (last is null ? _lastLines.GetValueOrDefault(id) : last.Length > LongestLine ? last[..LongestLine] : last)?.TrimEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next look comes in a second.
        }
    }

    // In seconds. The file says when it was written: nobody may have looked for hours. From then on the clock that nobody sets counts.
    private int QuietSince(string id, long length, DateTime written)
    {
        lock (_gate)
        {
            if (!_sizes.TryGetValue(id, out var known) || known.Bytes != length)
            {
                var ago = Math.Max(0, (_clock.GetUtcNow().UtcDateTime - written).TotalSeconds);
                _sizes[id] = known = (length, _clock.GetTimestamp() - (long)(ago * _clock.TimestampFrequency));
            }

            return (int)_clock.GetElapsedTime(known.Since).TotalSeconds;
        }
    }

    // As it is shown: cleaned, and without keys. What was cut may have been in the middle of one.
    /// <param name="hasOneLine">When all of it is one line, its end is shown too.</param>
    private (string Text, bool IsCut, long Length, DateTime Written) EndOf(string path, int most, bool hasOneLine = false)
    {
        var (text, isCut, length, written) = Read(path, fromEnd: true, most);
        if (isCut)
        {
            var at = text.IndexOfAny(['\n', '\r']);
            if (at >= 0 && at < text.Length - 2) text = text[(at + (text[at] == '\r' && text[at + 1] == '\n' ? 2 : 1))..];
            else text = hasOneLine && text.Length > LongestKey ? text[LongestKey..] : "";
        }

        return (_secrets.RedactUnfinished(ProgramOutput.Clean(text)), isCut, length, written);
    }

    private void LookElsewhere(IReadOnlyList<Installation> list)
    {
        List<Installation> others;
        bool isOurs;
        lock (_gate)
        {
            isOurs = list.Any(i => i.Kind == InstallationKind.AiToolkit && _mine.ContainsKey(i.Id));
            others = [.. list.Where(i => !_mine.ContainsKey(i.Id) && !IsUpdated(i))];
        }

        var toolkits = others.Where(i => i.Kind == InstallationKind.AiToolkit).Select(i => i.Id).ToList();
        var folders = _programs.RunningFrom([.. others.Where(i => i.Kind != InstallationKind.AiToolkit).SelectMany(InstallationFolder.ProgramFolders).Distinct(StringComparer.OrdinalIgnoreCase)]);

        // One of Studio's own has the address: then nobody else does.
        var isToolkitThere = toolkits.Count > 0 && !isOurs && _pages.IsTaken(AiToolkitClient.Address);
        lock (_gate)
        {
            HashSet<string> before = [.. _elsewhere];
            _elsewhere.Clear();
            _elsewhere.UnionWith(others.Where(i => i.Kind != InstallationKind.AiToolkit && InstallationFolder.ProgramFolders(i).Any(f => folders.Contains(f, StringComparer.OrdinalIgnoreCase))).Select(i => i.Id));
            
            // It is still that of the one which is being restarted.
            if (isToolkitThere) _elsewhere.UnionWith(toolkits.Any(_restarting.Contains) ? toolkits.Where(_restarting.Contains) : toolkits);

            // What was said of the last run is not about the one that somebody else has started.
            foreach (var id in _elsewhere.Except(before))
            {
                _said.Remove(id);
                _looked.Remove(id);
                _failed.Remove(id);
            }
        }
    }

    // Shared with the program, which goes on writing.
    private static (string Text, bool IsCut, long Length, DateTime Written) Read(string path, bool fromEnd, int most)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var length = file.Length;
        if (fromEnd && length > most) file.Position = length - most;
        var bytes = new byte[Math.Min(length, most)];
        var count = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        return (Encoding.UTF8.GetString(bytes, 0, count), length > most, length, File.GetLastWriteTimeUtc(file.SafeFileHandle));
    }

    private void LookLater()
    {
        lock (_gate)
        {
            if (_isDisposed) return;

            // What is left of one Studio has just ended looks as if somebody else had started it, and goes by itself.
            _isGoing = _current.Rows.Any(r => r.State == ProgramState.Elsewhere && _ended.TryGetValue(r.Installation.Id, out var since) && _clock.GetElapsedTime(since) < Going);
            _isGoing |= _installedElsewhere.Count > 0;
            var isStarting = _updates.Count > 0 || _installs.Count > 0 || _current.Rows.Any(r => r.State == ProgramState.Starting)

                // Whether it ended at once is told by the time at which its end is seen.
                || _list.Any(i => i.Kind == InstallationKind.Other && _mine.ContainsKey(i.Id) && _startedAt.TryGetValue(i.Id, out var at) && _clock.GetElapsedTime(at) < AtOnce);

            // All of it is too much for every second.
            _isGoing &= !isStarting;
            var next = isStarting ? WhileStarting : _mine.Count > 0 || _updatesLeft.Count > 0 || _isGoing ? WhileRunning : Timeout.InfiniteTimeSpan;

            // What a check has answered goes by itself, and nobody else may look by then.
            foreach (var (_, at) in _looked.Values)
            {
                if (LookedFor - _clock.GetElapsedTime(at) is var left && left > TimeSpan.Zero && (next == Timeout.InfiniteTimeSpan || left < next)) next = left;
            }

            _timer.Change(next, Timeout.InfiniteTimeSpan);
        }
    }

    private void Publish()
    {
        lock (_gate)
        {
            var toolkit = _list.FirstOrDefault(i => i.Kind == InstallationKind.AiToolkit && (_mine.ContainsKey(i.Id) || _asked.ContainsKey(i.Id)))?.Id;

            // The newest first, and it stays there when it is installed: a card that moves takes its buttons from under the mouse.
            var rows = _pendings.Where(p => _list.All(i => i.Id != p.Id)).Select(p => (p.Begun, Row: PendingRowOf(p)))
                .Concat(_list.Where(i => _begun.ContainsKey(i.Id)).Select(i => (Begun: _begun[i.Id], Row: RowOf(i, toolkit)))).OrderByDescending(r => r.Begun).Select(r => r.Row)
                .Concat(_list.Where(i => !_begun.ContainsKey(i.Id)).Select(i => RowOf(i, toolkit)));
            var next = new InstallationsState([.. rows], _isKnown, _problem);
            if (next.IsKnown == _current.IsKnown && next.Problem == _current.Problem && next.Rows.SequenceEqual(_current.Rows)) return;

            Volatile.Write(ref _current, next);
        }

        Changed?.Invoke();
    }

    private InstallationRow RowOf(Installation installation, string? toolkitThatRuns)
    {
        var id = installation.Id;
        var isMine = _mine.TryGetValue(id, out var page);
        var state = _asked.TryGetValue(id, out var asked) ? asked
            : isMine ? page is null && installation.Kind != InstallationKind.Other ? ProgramState.Starting : ProgramState.Running
            : _elsewhere.Contains(id) ? ProgramState.Elsewhere
            : ProgramState.Off;
        if (_restarting.Contains(id)) state = ProgramState.Stopping;
        if (_updates.TryGetValue(id, out var update)) state = update.IsStopping ? ProgramState.Stopping : ProgramState.Updating;
        else if (_updatesLeft.Contains(id)) state = ProgramState.Updating;
        var isToolkit = installation.Kind == InstallationKind.AiToolkit;
        var facts = _folders.GetValueOrDefault(installation.Folder);
        var isMissing = facts is { IsThere: false };
        var isUnfinished = facts is { IsUnfinished: true };
        var looked = state is ProgramState.Off or ProgramState.Running or ProgramState.Elsewhere && _looked.TryGetValue(id, out var look) && (_clock.GetElapsedTime(look.At) < LookedFor || _newsAsked.ContainsKey(id)) ? look.What : null;
        return new InstallationRow(
            installation, state, state == ProgramState.Running ? page is "" ? null : page : state == ProgramState.Elsewhere && isToolkit ? AiToolkitClient.Address : null,
            looked ?? _said.GetValueOrDefault(id) ?? (state is ProgramState.Off && isUnfinished ? "Its last update did not come to its end, so it may not start. Update it first." : state != ProgramState.Elsewhere ? state == ProgramState.Running && page is "" ? "Its page is not at this PC's own address. What it writes says where it is." : null
                : isToolkit && _list.Count(i => i.Kind == InstallationKind.AiToolkit) > 1 ? "An AI-Toolkit is running that was started outside Studio. Studio cannot tell which one it is." : null),
            isMissing ? "Its folder is not there right now."
                : state == ProgramState.Off && IsUpdated(installation) ? "A program in its folder is being updated."
                : !isToolkit && installation.Script is null ? "Say first what it is started with: click “⚙”."
                : isToolkit && toolkitThatRuns is not null && toolkitThatRuns != id ? "Another AI-Toolkit is running, and both use the same address." : null, _written.Contains(id), isMissing, facts?.Version,
            state == ProgramState.Starting ? StartOf(id) : null, state == ProgramState.Off && looked is null && _failed.Contains(id), _news.GetValueOrDefault(id) ?? (isUnfinished ? UpdateState.Unfinished : null),
            state == ProgramState.Updating ? new UpdateProgress(update is null ? null : (int)_clock.GetElapsedTime(update.Since).TotalSeconds, update?.Step) : null,
            IsNew: state == ProgramState.Off && _fresh.Contains(id));
    }

    // Whole seconds: rows are compared, and the same is not published twice.
    private StartProgress StartOf(string id)
    {
        var isKnown = _sizes.TryGetValue(id, out var size);
        return new StartProgress(_startedAt.TryGetValue(id, out var at) ? (int)_clock.GetElapsedTime(at).TotalSeconds : null,
            size.Bytes, isKnown ? (int)_clock.GetElapsedTime(size.Since).TotalSeconds : 0, _lastLines.GetValueOrDefault(id));
    }
}
