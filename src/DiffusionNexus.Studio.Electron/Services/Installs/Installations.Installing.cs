using System.Text;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Engine.Programs;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>Programs that are being installed, and those whose installation did not work (#190). They are rows of the list, but not in the settings before they are finished.</summary>
/// <remarks>
/// What is deleted here is deleted for good, so three things hold: only a folder this installation has made (its Windows identity is in the note), only while it was never finished, and only by the Studio
/// that holds the note. One that is finished is put into the settings, and if that fails again and again it stays as it is.
/// </remarks>
public sealed partial class Installations
{
    private static readonly TimeSpan AtWorkEvery = TimeSpan.FromSeconds(15);

    // A Studio that was killed has said that it is at work up to 15 seconds before, and its programs end a moment later.
    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(1);

    // All of it under _gate.
    private readonly Dictionary<string, InstallRun> _installs = [];

    // Those this Studio is taking something away of, or asks whether it may. True: it is being deleted.
    private readonly Dictionary<string, bool> _removing = [];
    private readonly HashSet<string> _installedElsewhere = [];

    // Those that were finished while this Studio runs: their cards stay where they stood among the others.
    private readonly Dictionary<string, DateTimeOffset> _begun = [];
    private readonly HashSet<string> _fresh = [];

    // Removals that were cut off and that this Studio has gone on with. Once: what does not work would be tried at every look.
    private readonly HashSet<string> _goneOnWith = [];

    // Ends that could not be written yet: the file still says that there is none.
    private readonly Dictionary<string, PendingInstall> _unwritten = [];
    private readonly FirstOfARow _unsaved = new(), _notesUnread = new(), _notInList = new(), _notForgotten = new();
    private IReadOnlyList<PendingInstall> _pendings = [];
    private bool _isEnding;

    // ---------- begin and end ----------

    public async Task<string> InstallAsync(InstallDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        Check(draft.Name);
        if (!Path.IsPathFullyQualified(draft.Folder)) throw new InstallationException("This is no folder Studio can install into.");

        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(draft.Folder));
        var id = Guid.NewGuid().ToString("N");
        await InTurnAsync(async () =>
        {
            await AskAsync(isWhole: true).ConfigureAwait(false);
            string? owner, trainer;
            lock (_gate) trainer = _list.Where(i => i.Kind == InstallationKind.AiToolkit).OrderByDescending(i => i.IsForTraining).FirstOrDefault()?.Id;
            lock (_gate) owner = _list.FirstOrDefault(i => FolderPaths.Same(i.Folder, folder) || FolderPaths.IsInside(i.Folder, folder) || FolderPaths.IsInside(folder, i.Folder))?.Name;
            if ((owner ?? WhoHas(folder)) is { } name) throw new InstallationException($"This folder belongs to “{name}” in your list. Choose another one.");

            Begin(new PendingInstall(id, draft.Name.Trim(), draft.Kind, draft.ProgramId, folder, draft.IsForProcessor, draft.IsForTraining && draft.Kind == InstallationKind.AiToolkit) { Begun = _clock.GetUtcNow(), InsteadOf = trainer }, null);
        }).ConfigureAwait(false);
        return id;
    }

    /// <param name="held">The note, when this Studio has it already. It is the run's from here on, or given back.</param>
    private void Begin(PendingInstall install, IDisposable? held)
    {
        var id = install.Id;
        InstallRun run;
        try
        {
            lock (_gate)
            {
                if (_isEnding) throw new InstallationException("Studio is closing.");
            }

            held ??= _pending.Hold(id) ?? throw new IOException("another Studio has it");
            _pending.Write(install);
            run = new InstallRun(install, held);
        }
        catch (Exception ex)
        {
            held?.Dispose();
            if (ex is InstallationException) throw;

            _log.Warning("An installation could not be noted, so it was not begun.", install.Folder, ex);
            throw new InstallationException($"Studio could not note it down, so nothing was installed: {ex.Message}", ex);
        }

        // What the last try wrote.
        TakeAway(FileOf(id));
        lock (_gate)
        {
            _installs[id] = run;
            _pendings = [.. _pendings.Where(p => p.Id != id), install];
            _said.Remove(id);
            _unwritten.Remove(id);
            _removing.Remove(id);
            _sizes.Remove(id);
            _written.Add(id);

            // Under the lock: whoever finds the run finds its work.
            run.Work = Task.Run(() => InstallAloneAsync(run));
        }

        Publish();
        LookLater();
    }

    // Never throws: a page waits for it after "Stop", and nobody otherwise.
    private async Task InstallAloneAsync(InstallRun run)
    {
        try
        {
            var id = run.Install.Id;
            ProgramEnd end;
            var output = OpenOutput(id);
            try
            {
                end = await _installer.RunAsync(new ProgramOrder(run.Install.ProgramId, run.Install.Name, run.Install.Folder, run.Install.IsForProcessor), ReportsOf(run, output), run.Stop.Token).ConfigureAwait(false);
            }
            finally
            {
                await CloseAsync(output).ConfigureAwait(false);
            }

            await InTurnAsync(async () =>
            {
                PendingInstall install;
                lock (_gate)
                {
                    install = run.Install = run.Install with
                    {
                        At = _clock.GetUtcNow(), Reason = end.Reason, Missing = end.Missing.Count > 0 ? end.Missing : null,
                        End = end.Outcome switch { ProgramOutcome.Done => PendingEnd.Done, ProgramOutcome.Stopped => PendingEnd.Stopped, ProgramOutcome.Failed => PendingEnd.Failed, _ => PendingEnd.None }
                    };
                }

                // First that it is finished: from here on nothing deletes it any more, whatever becomes of the list.
                if (!Note(install)) lock (_gate) _unwritten[id] = install;
                if (install.End == PendingEnd.Done) await CompleteAsync(install).ConfigureAwait(false);
                lock (_gate) _installs.Remove(id);
                run.Held.Dispose();
                await AskAsync(isWhole: true).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Error("An installation could not be brought to its end.", ex, run.Install.Folder);
            lock (_gate) _installs.Remove(run.Install.Id);
            run.Held.Dispose();
            Publish();
        }
    }

    private ProgramReports ReportsOf(InstallRun run, TextWriter? output)
    {
        return new ProgramReports
        {
            IsAppEnding = () => run.IsAppEnding,
            Line = Write,
            WaitsFor = name =>
            {
                lock (_gate) run.WaitsFor = name;
                Write($"It waits until {name} is installed.");
                Publish();
            },
            Made = identity =>
            {
                PendingInstall install;
                lock (_gate) install = run.Install = run.Install with { Made = identity };

                // Throws when it cannot be written: nothing may be put into a folder nobody would know again.
                _pending.Write(install);
            },
            Step = step =>
            {
                PendingInstall install;
                lock (_gate)
                {
                    (run.Step, run.WaitsFor) = (step, null);
                    run.Since ??= _clock.GetTimestamp();
                    install = run.Install = run.Install with { Step = step.Words, IsLastStep = step.Number == step.Of };
                }

                Note(install);
                Publish();
            }
        };

        // Several programs print at once.
        void Write(string line)
        {
            if (output is null) return;

            try
            {
                lock (output) output.WriteLine(_secrets.Redact(line));
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // It is installed all the same.
            }
        }
    }

    // Shared with whoever shows it. Null: it goes on without.
    private StreamWriter? OpenOutput(string id)
    {
        try
        {
            Directory.CreateDirectory(_outputs);
            return new StreamWriter(new FileStream(FileOf(id), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false)) { AutoFlush = true };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning("What an installation writes cannot be kept.", FileOf(id), ex);
            return null;
        }
    }

    // What could not be written is still in it, and closing it tries once more: a full drive must not cost the answer of the installation.
    private static async Task CloseAsync(StreamWriter? output)
    {
        try
        {
            if (output is not null) await output.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It is installed all the same.
        }
    }

    private bool Note(PendingInstall install)
    {
        try
        {
            _pending.Write(install);
            _unsaved.Worked();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_unsaved.Failed()) _log.Warning("How an installation goes could not be noted.", install.Folder, ex);
            return false;
        }
    }

    /// <summary>Puts one that is finished into the user's list, at its beginning, where it stood while it was installed. In the turn.</summary>
    /// <returns>False: the settings could not be saved. The note stays, and the next look tries it again.</returns>
    private async Task<bool> CompleteAsync(PendingInstall install)
    {
        var (id, isNew, missing) = (install.Id, false, install.Missing ?? []);
        string? trains = null;
        try
        {
            var look = InstallationFolder.Look(install.Folder);
            var setting = new InstallationSetting(id, install.Name, install.Folder, install.Kind.ToString(), look.CanStartDirectly ? null : look.Best, install.IsForTraining);
            await _store.EditInstallationsAsync(list =>
            {
                isNew = list.All(i => i.Id != id);
                if (!isNew) return null;

                // That was an hour ago, maybe: one the user has marked since stays the one.
                trains = install.IsForTraining && list.FirstOrDefault(i => i.IsForTraining) is { } marked && !IsToGiveWay(marked.Id, install) ? marked.Name : null;
                if (trains is not null) return [setting with { IsForTraining = false }, .. list];
                if (install.IsForTraining) return [setting, .. list.Select(i => i with { IsForTraining = false })];

                // Without a mark it would be the first AI-Toolkit that trains, and that would be this one from now on.
                var first = list.FirstOrDefault(i => KindOf(i.Kind) == InstallationKind.AiToolkit);
                var isMarkNeeded = install.Kind == InstallationKind.AiToolkit && first is not null && !list.Any(i => i.IsForTraining);
                return [setting, .. isMarkNeeded ? list.Select(i => i.Id == first!.Id ? i with { IsForTraining = true } : i) : list];
            }).ConfigureAwait(false);

            lock (_gate)
            {
                _unwritten.Remove(id);
                _pendings = [.. _pendings.Where(p => p.Id != id)];
                if (isNew)
                {
                    _list = [new Installation(id, setting.Name, setting.Folder, install.Kind, setting.Script, setting.IsForTraining && trains is null), .. _list.Where(i => i.Id != id)];
                    _fresh.Add(id);
                    _said.Remove(id);
                    _begun[id] = install.Begun;
                    string?[] says =
                    [
                        missing.Count > 0 ? $"{string.Join(", ", missing)} could not be installed. It can be started without {(missing.Count == 1 ? "it" : "them")}." : null,
                        trains is not null ? $"“{trains}” stays the one for training, because it was chosen meanwhile." : null
                    ];
                    if (says.Any(s => s is not null)) _said[id] = string.Join(" ", says.OfType<string>());
                }
            }

            if (isNew) _log.Info("A program that was installed is in the list.", $"{install.Name}\n{install.Folder}");
            _notInList.Worked();
        }
        catch (Exception ex)
        {
            if (_notInList.Failed()) _log.Warning("A program is installed and could not be put into the list.", $"{install.Name}\n{install.Folder}", ex);
            lock (_gate) _said[id] = $"It is installed, but the list could not be saved: {ex.Message}";
            return false;
        }

        Forget(id);
        return true;
    }

    // The one it was to follow, or another new one that was begun before it.
    private bool IsToGiveWay(string id, PendingInstall install)
    {
        lock (_gate) return id == install.InsteadOf || _begun.TryGetValue(id, out var begun) && begun < install.Begun;
    }

    private bool Forget(string id)
    {
        try
        {
            _pending.Forget(id);
            _notForgotten.Worked();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_notForgotten.Failed()) _log.Warning("The note of an installation could not be deleted.", exception: ex);
            return false;
        }
    }

    private async Task StopInstallingAsync(string id)
    {
        Task work;
        lock (_gate)
        {
            // Of another Studio: that one stops it.
            if (!_installs.TryGetValue(id, out var run)) return;

            run.IsStopping = true;
            _ = run.Stop.CancelAsync();
            work = run.Work;
        }

        Publish();
        await work.ConfigureAwait(false);
    }

    public Task EndInstallingAsync()
    {
        lock (_gate)
        {
            _isEnding = true;
            foreach (var run in _installs.Values)
            {
                run.IsAppEnding = true;
                _ = run.Stop.CancelAsync();
            }

            return Task.WhenAll(_installs.Values.Select(r => r.Work));
        }
    }

    // ---------- what one left that did not work ----------

    public async Task<ProgramLeftover?> LookAtLeftoverAsync(string id)
    {
        PendingInstall? install;
        lock (_gate) install = _pendings.FirstOrDefault(p => p.Id == id);
        if (install is not { Made: { } made, End: not PendingEnd.Done }) return null;

        try
        {
            return await LookAtAsync(install, made).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warning("Studio could not look at what an installation has left.", install.Folder, ex);
            Print(id, ex.Message);
            return new ProgramLeftover(install.Folder, 0, 0, [], Unknown: NotDone);
        }
    }

    private const string NotDone = "That did not work, and nothing was deleted. The Console shows why.";

    private async Task<ProgramLeftover?> LookAtAsync(PendingInstall install, Core.Files.FileIdentity made)
    {
        // An end that has not come yet: the clock was ahead and was put right since, so no date says what is the user's. Then all of it is asked about.
        var end = install.At > _clock.GetUtcNow() + Margin ? DateTimeOffset.MinValue : install.At + Margin;
        var left = await _installer.LookAsync(install.Folder, made, end).ConfigureAwait(false);

        // Its end may have been the last thing that could not be noted. What starts it is there after its first step, mostly.
        return left is { Unknown: null } && install is { End: PendingEnd.None, IsLastStep: true } && await Task.Run(() => InstallationFolder.Look(install.Folder).CanStart).ConfigureAwait(false) ? left with { IsComplete = true } : left;
    }

    public async Task<ProgramLeftover?> TryAgainAsync(string id, ProgramLeftover? agreed = null)
    {
        if (Take(id) is not var (install, held)) return null;

        IDisposable? mine = held;
        try
        {
            // It is only the list it is not in yet; the look at the end does that.
            if (install.End == PendingEnd.Done) return null;

            if (install.Made is { } made)
            {
                var left = await LookAtAsync(install, made).ConfigureAwait(false);
                if (left is { Unknown: { } unknown })
                {
                    lock (_gate) _said[id] = unknown;
                    return null;
                }

                if (left is { NewerFiles: > 0 } or { IsComplete: true } && IsMoreThan(agreed, left)) return left;
                if (left is not null && await DeleteAsync(install, made).ConfigureAwait(false) is { } why)
                {
                    lock (_gate) _said[id] = why;
                    return null;
                }
            }

            await InTurnAsync(() =>
            {
                var given = mine;
                mine = null;
                Begin(new PendingInstall(id, install.Name, install.Kind, install.ProgramId, install.Folder, install.IsForProcessor, install.IsForTraining) { Begun = install.Begun, InsteadOf = install.InsteadOf }, given);
                return Task.CompletedTask;
            }).ConfigureAwait(false);
            return null;
        }
        catch (InstallationException ex)
        {
            lock (_gate) _said[id] = ex.Message;
            return null;
        }
        catch (Exception ex)
        {
            _log.Warning("An installation could not be tried again.", install.Folder, ex);
            Print(id, ex.Message);
            lock (_gate) _said[id] = NotDone;
            return null;
        }
        finally
        {
            await GiveBackAsync(id, mine).ConfigureAwait(false);
        }
    }

    public async Task<ProgramLeftover?> RemoveLeftoverAsync(string id, ProgramLeftover? agreed)
    {
        if (Take(id) is not var (install, held)) return null;

        try
        {
            if (install.End == PendingEnd.Done) return null;

            var left = install.Made is { } made ? await LookAtAsync(install, made).ConfigureAwait(false) : null;
            if (left is { Unknown: { } unknown })
            {
                lock (_gate) _said[id] = unknown;
                return null;
            }

            if (left is not null && IsMoreThan(agreed, left)) return left;

            await RemoveTakenAsync(install, left is not null).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex)
        {
            _log.Warning("Studio could not look at what an installation has left.", install.Folder, ex);
            Print(id, ex.Message);
            lock (_gate) _said[id] = NotDone;
            return null;
        }
        finally
        {
            await GiveBackAsync(id, held).ConfigureAwait(false);
        }
    }

    // The question was open for as long as the user liked. Something that was moved into a folder which counted already is only seen by the size.
    private static bool IsMoreThan(ProgramLeftover? agreed, ProgramLeftover left) => agreed is null || left.NewerFiles > agreed.NewerFiles || left.Bytes > agreed.Bytes || left.IsComplete && !agreed.IsComplete;

    /// <summary>A Studio was closed in the middle of a removal.</summary>
    internal async Task GoOnRemovingAsync(string id)
    {
        if (Take(id) is not var (install, held)) return;

        try
        {
            // The user may have thought better of it since the note was read.
            if (install is not { IsToGo: true, End: not PendingEnd.Done }) return;

            // Or gone on with the folder by hand, when that Studio had not come to the deleting yet. What is half deleted has its other name, and nothing in it counts.
            if (install.Made is { } made && await LookAtAsync(install, made).ConfigureAwait(false) is { NewerFiles: > 0 } or { IsComplete: true })
            {
                Note(install with { IsToGo = false });
                lock (_gate) _said[id] = "Studio was closed before its files were deleted, and something has come into its folder since. Nothing was deleted.";
                return;
            }

            await RemoveTakenAsync(install, install.Made is not null).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warning("Studio could not look at what an installation has left.", install.Folder, ex);
            Print(id, ex.Message);
            lock (_gate) _said[id] = NotDone;
        }
        finally
        {
            await GiveBackAsync(id, held).ConfigureAwait(false);
        }
    }

    // Never throws: the row says what went wrong.
    private async Task RemoveTakenAsync(PendingInstall install, bool isThere)
    {
        var id = install.Id;
        try
        {
            if (isThere)
            {
                // Should Studio be closed in the middle, the next one goes on.
                Note(install with { IsToGo = true });
                if (await DeleteAsync(install, install.Made!.Value).ConfigureAwait(false) is { } why)
                {
                    Note(install with { IsToGo = false });
                    lock (_gate) _said[id] = why;
                    return;
                }
            }

            if (!Forget(id))
            {
                lock (_gate) _said[id] = "Nothing of it is there any more, but it could not be taken off the list. Try it again in a moment.";
                return;
            }

            TakeAway(FileOf(id));
            lock (_gate)
            {
                _pendings = [.. _pendings.Where(p => p.Id != id)];
                _said.Remove(id);
                _unwritten.Remove(id);
            }

            _log.Info("An installation that did not come to its end was taken off the list.", $"{install.Name}\n{install.Folder}");
        }
        catch (Exception ex)
        {
            _log.Warning("What an installation has left could not be taken away.", install.Folder, ex);
            Print(id, ex.Message);
            Note(install with { IsToGo = false });
            lock (_gate) _said[id] = "That did not work, so a part of it may still be there. The Console shows why.";
        }
    }

    public async Task KeepLeftoverAsync(string id)
    {
        if (Take(id) is not var (install, held)) return;

        try
        {
            if (install.End == PendingEnd.Done) return;

            if (!Forget(id))
            {
                lock (_gate) _said[id] = "It could not be taken off the list. Try it again in a moment.";
                return;
            }

            TakeAway(FileOf(id));
            lock (_gate)
            {
                _pendings = [.. _pendings.Where(p => p.Id != id)];
                _said.Remove(id);
                _unwritten.Remove(id);
            }

            _log.Info("An installation that did not come to its end was taken off the list, and its folder stays.", $"{install.Name}\n{install.Folder}");
        }
        finally
        {
            await GiveBackAsync(id, held).ConfigureAwait(false);
        }
    }

    private async Task<string?> DeleteAsync(PendingInstall install, Core.Files.FileIdentity made)
    {
        lock (_gate)
        {
            _removing[install.Id] = true;
            _said.Remove(install.Id);
        }

        Publish();
        return await WhyNotDeleteAsync(install).ConfigureAwait(false) ?? await _installer.RemoveAsync(install.Folder, made, line => Print(install.Id, line)).ConfigureAwait(false);
    }

    // Another Studio, or the user by hand, may have put it into the list since.
    private async Task<string?> WhyNotDeleteAsync(PendingInstall install)
    {
        IReadOnlyList<InstallationSetting> list;
        try
        {
            var load = await _store.LoadAsync().ConfigureAwait(false);
            if (load.IsUnread) throw new IOException("the settings file is in use");

            list = load.Settings.Installations;
        }
        catch (Exception ex)
        {
            _log.Warning("Nothing was deleted: the list of installations could not be read.", install.Folder, ex);
            return "Studio could not read your list right now, so nothing was deleted. Try it again in a moment.";
        }

        var name = await Task.Run(() => list.FirstOrDefault(i => FolderPaths.Same(i.Folder, install.Folder) || FolderPaths.IsInside(i.Folder, install.Folder) || Core.Files.FileIdentity.HoldsFolder(install.Folder, i.Folder) == true)?.Name).ConfigureAwait(false);
        return name is null ? null : $"“{name}” in your list is in its folder, so nothing was deleted. “Take it off the list, keep the files…” in its menu (⋮) leaves both as they are.";
    }

    /// <summary>Where the card's "Console" leads: after what the installation itself wrote.</summary>
    private void Print(string id, string line)
    {
        try
        {
            Directory.CreateDirectory(_outputs);
            using var output = new StreamWriter(new FileStream(FileOf(id), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false));
            output.WriteLine(_secrets.Redact(line));
            lock (_gate) _written.Add(id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The log has it.
        }
    }

    /// <summary>Takes one that does not work for this Studio and this click. Null: somebody else has it, or there is none.</summary>
    private (PendingInstall Install, IDisposable Held)? Take(string id)
    {
        lock (_gate)
        {
            if (_isEnding || _installs.ContainsKey(id) || !_pendings.Any(p => p.Id == id) || !_removing.TryAdd(id, false)) return null;
        }

        IDisposable? held = null;
        PendingInstall? install = null;
        try
        {
            held = _pending.Hold(id);

            // As it is now: another Studio may have worked on it since the last look.
            if (held is not null) install = _pending.Read().FirstOrDefault(p => p.Id == id);
            lock (_gate)
            {
                if (install is not null) install = AsItEnded(install);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning("The note of an installation could not be read.", exception: ex);
        }

        if (held is not null && install is not null)
        {
            // The look at a big folder takes its time, and the card says so.
            Publish();
            return (install, held);
        }

        held?.Dispose();
        lock (_gate) _removing.Remove(id);
        _ = LookAsync();
        return null;
    }

    // With the end this Studio knows and could not write. Not when another Studio has gone on with it since: then the file is right. In the lock.
    private PendingInstall AsItEnded(PendingInstall file)
    {
        if (!_unwritten.TryGetValue(file.Id, out var end)) return file;
        if (file.End == PendingEnd.None && file.Made == end.Made) return end;

        _unwritten.Remove(file.Id);
        return file;
    }

    private async Task GiveBackAsync(string id, IDisposable? held)
    {
        held?.Dispose();
        lock (_gate) _removing.Remove(id);
        await LookAsync().ConfigureAwait(false);
    }

    // ---------- how they stand ----------

    /// <summary>Reads the notes; one that is finished goes into the list. In the turn.</summary>
    private async Task ReadPendingAsync()
    {
        IReadOnlyList<PendingInstall> read;
        try
        {
            read = _pending.Read();
            _notesUnread.Worked();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_notesUnread.Failed()) _log.Warning("The notes of unfinished installations could not be read.", exception: ex);
            return;
        }

        List<PendingInstall> now = [];
        List<string> elsewhere = [], written = [], toGo = [];
        foreach (var file in read)
        {
            var install = file;
            bool isOurs;
            lock (_gate)
            {
                isOurs = _removing.ContainsKey(install.Id);
                if (_installs.TryGetValue(install.Id, out var run)) (install, isOurs) = (run.Install, true);
                else install = AsItEnded(install);
            }

            if (!isOurs)
            {
                if (_pending.IsHeld(install.Id)) elsewhere.Add(install.Id);
                else
                {
                    if (!ReferenceEquals(install, file) && Note(install)) lock (_gate) _unwritten.Remove(install.Id);
                    if (install.End == PendingEnd.Done && await CompleteAsync(install).ConfigureAwait(false)) continue;
                    if (install is { IsToGo: true, End: not PendingEnd.Done })
                    {
                        lock (_gate)
                        {
                            if (_goneOnWith.Add(install.Id)) toGo.Add(install.Id);
                        }
                    }
                }
            }

            if (File.Exists(FileOf(install.Id))) written.Add(install.Id);
            now.Add(install);
        }

        lock (_gate)
        {
            // Of one that is begun in this moment the file may not have been there yet.
            _pendings = [.. now, .. _installs.Values.Select(r => r.Install).Where(i => now.TrueForAll(p => p.Id != i.Id))];
            _installedElsewhere.Clear();
            _installedElsewhere.UnionWith(elsewhere);
            _written.ExceptWith(now.Select(p => p.Id));
            _written.UnionWith(written);
        }

        foreach (var id in toGo) _ = Task.Run(() => GoOnRemovingAsync(id));
    }

    private void SayStillAtWork()
    {
        List<string> due = [];
        lock (_gate)
        {
            foreach (var (id, run) in _installs)
            {
                if (run.SaidAt is { } at && _clock.GetElapsedTime(at) < AtWorkEvery) continue;

                run.SaidAt = _clock.GetTimestamp();
                due.Add(id);
            }
        }

        foreach (var id in due) _pending.StillAtWork(id);
    }

    /// <summary>The name of the unfinished one whose folder this is, or holds, or lies in.</summary>
    private string? WhoHas(string folder)
    {
        IReadOnlyList<PendingInstall> all;
        lock (_gate) all = [.. _pendings];
        return all.FirstOrDefault(p => FolderPaths.Same(p.Folder, folder) || FolderPaths.IsInside(p.Folder, folder) || FolderPaths.IsInside(folder, p.Folder) || Core.Files.FileIdentity.HoldsFolder(p.Folder, folder) == true)?.Name;
    }

    // Under _gate.
    private InstallationRow PendingRowOf(PendingInstall install)
    {
        var (id, run) = (install.Id, _installs.GetValueOrDefault(install.Id));
        var isElsewhere = _installedElsewhere.Contains(id);
        var state = run is { IsStopping: true } ? ProgramState.Stopping
            : run is { WaitsFor: not null } ? ProgramState.Waiting
            : run is not null || isElsewhere ? ProgramState.Installing
            : _removing.TryGetValue(id, out var isDeleting) ? isDeleting ? ProgramState.Removing : ProgramState.Checking
            : ProgramState.NotInstalled;
        var said = run is not null || state is ProgramState.Removing or ProgramState.Checking ? null
            : isElsewhere ? "Another Studio on this PC is at work on it."
            : _said.GetValueOrDefault(id) ?? install.End switch
            {
                PendingEnd.Stopped => "The installation was stopped.",
                PendingEnd.Failed => install.Reason ?? "The installation did not work.",
                PendingEnd.Done => "It is installed, but not in the list yet.",
                _ => $"Studio was closed while it was installed{(install.Step is { } step ? $", at “{step}”" : null)}."
            };
        return new InstallationRow(
            new Installation(id, install.Name, install.Folder, install.Kind, null, install.IsForTraining), state, Said: said, HasOutput: _written.Contains(id),
            HasFailed: state == ProgramState.NotInstalled && install.End == PendingEnd.Failed,
            Installing: new InstallProgress(run?.Since is { } since ? (int)_clock.GetElapsedTime(since).TotalSeconds : null, run?.Step?.Words, run?.Step?.Number ?? 0, run?.Step?.Of ?? 0, run?.WaitsFor, run is null && install.End == PendingEnd.Done, (run?.Install ?? install).Made is not null));
    }

    private sealed class InstallRun(PendingInstall install, IDisposable held)
    {
        public PendingInstall Install { get; set; } = install;

        public IDisposable Held => held;

        public CancellationTokenSource Stop { get; } = new();

        public Task Work { get; set; } = Task.CompletedTask;

        public ProgramStep? Step { get; set; }

        public string? WaitsFor { get; set; }

        /// <summary>When its own work began.</summary>
        public long? Since { get; set; }

        /// <summary>When it was said last that it is at work.</summary>
        public long? SaidAt { get; set; }

        public bool IsStopping { get; set; }

        public bool IsAppEnding { get; set; }
    }
}
