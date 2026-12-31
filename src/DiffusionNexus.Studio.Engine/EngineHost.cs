using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Running;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Engine;

/// <inheritdoc cref="IEngine" />
internal sealed class EngineHost : IEngine, IDisposable
{
    internal const string NotFoundText = "The engine's folder cannot be found.";
    internal const string NoNoteText = "Studio's engine is not in its folder any more.";
    internal const string ClosedText = "Studio was closed in the middle of the installation.";
    internal const string InstallingText = "The engine is being installed. Stop that first.";
    internal const string ChangingText = "Another model is being tried out for the engine. Wait for it, or stop that first.";
    internal const string NotRemovedModelText = "The old model could not be deleted. The Console says why.";
    internal const string AtWorkText = "The engine is at work. Wait for it, or stop that first.";
    internal const string FolderTakenText = "There is something in this folder now. Choose another one.";
    internal const string FolderNotMadeText = "The folder for the engine could not be made. The Console says why.";
    internal const string NotRemovedText = "The engine could not be removed. The Console says why.";

    private readonly EngineCheck _check;
    private readonly EngineInstaller _installer;
    private readonly EngineRemoval _removal;
    private readonly ModelChanger _changer;
    private readonly IEngineProcess _process;
    private readonly IStudioSettingsStore _settings;
    private readonly string _inputFolder;
    private readonly TimeProvider _clock;
    private readonly ILogger _log;

    // Guards the state and the start of an installation or of a change of the model: _run is set while one goes.
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _looking = new(1, 1);
    private EngineState _current = new(EngineStage.NotLooked, EnginePower.Off, null, null, null, null, null);
    private CancellationTokenSource? _run;
    private Task _running = Task.CompletedTask;
    private EngineNote? _note;

    // The old model is being deleted.
    private bool _isTidying;

    // How many installations have begun.
    private int _runs;
    private volatile bool _isEnding;

    public EngineHost(
        EngineCheck check, EngineInstaller installer, EngineRemoval removal, ModelChanger changer, IEngineProcess process, IStudioSettingsStore settings, string inputFolder,
        TimeProvider clock, ILogger<EngineHost>? logger = null)
    {
        (_check, _installer, _removal, _changer, _process, _settings, _inputFolder, _clock, _log) =
            (check, installer, removal, changer, process, settings, inputFolder, clock, logger ?? NullLogger<EngineHost>.Instance);
        _process.Changed += PowerChanged;
    }

    public EngineState Current => Volatile.Read(ref _current);

    public event Action? Changed;

    /// <param name="change">Under the lock. Null: nothing changes, and nobody is told.</param>
    /// <returns>Whether it is another one now.</returns>
    private bool Set(Func<EngineState, EngineState?> change)
    {
        lock (_gate)
        {
            if (change(_current) is not { } next) return false;
            Volatile.Write(ref _current, next);
        }

        Changed?.Invoke();
        return true;
    }

    // In an installation its steps are the news, and a start that fails there is told as the reason of its end.
    private void PowerChanged() => Set(s =>
    {
        var isOver = _process.Power == EnginePower.Starting || (s.RemovalProblem == AtWorkText && !_process.HasWork);
        var next = s with
        {
            Power = _process.Power, Problem = s.Stage == EngineStage.Ready ? ProblemOf(s.Card) : s.Problem, RemovalProblem = isOver ? null : s.RemovalProblem,
        };
        return next == s ? null : next;
    });

    // Of an engine that is ready: why it did not start, or cannot.
    private string? ProblemOf(CardVerdict? card) => _process.Problem ?? (card is { Card: null } ? card.Problem : null);

    public async Task StartAsync(CancellationToken ct = default)
    {
        await Task.Run(ForgetPictures, ct).ConfigureAwait(false);
        await LookAsync(goesOn: true, ct).ConfigureAwait(false);
    }

    // Copies of the user's pictures, left when Studio was ended in the middle of a run. No engine outlives Studio, so nobody looks at them any more.
    private void ForgetPictures()
    {
        try
        {
            if (!Directory.Exists(_inputFolder)) return;
            foreach (var copy in Directory.GetFiles(_inputFolder, "studio-*")) File.Delete(copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next start of the engine empties the folder.
            _log.Debug("The copy of a picture could not be deleted.", ex.Message);
        }
    }

    public Task LookAgainAsync(CancellationToken ct = default) => LookAsync(goesOn: false, ct);

    private async Task LookAsync(bool goesOn, CancellationToken ct)
    {
        await _looking.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            int runs;
            lock (_gate)
            {
                if (_run is not null) return;
                runs = _runs;
            }

            var folder = (await _settings.LoadAsync(ct).ConfigureAwait(false)).Settings.EngineFolder;
            var (card, count) = await _check.CardAsync(ct).ConfigureAwait(false);
            if (folder is null)
            {
                Show(EngineStage.None, null, null, null);
                return;
            }

            if (!Directory.Exists(folder))
            {
                var cutOff = await Task.Run(() => EngineRemoval.CutOff(folder), ct).ConfigureAwait(false);
                if (cutOff.Count == 0)
                {
                    Show(EngineStage.FolderGone, folder, null, NotFoundText);
                    return;
                }

                await _settings.SaveEngineFolderAsync(null, ct).ConfigureAwait(false);
                Show(EngineStage.None, null, null, null);
                await _removal.FinishAsync(folder, cutOff).ConfigureAwait(false);
                return;
            }

            var note = await Task.Run(() => EngineNote.Read(folder), ct).ConfigureAwait(false);
            if (note is null)
            {
                Show(EngineStage.FolderGone, folder, null, NoNoteText);
                return;
            }

            if (note.End == NoteEnd.Done)
            {
                if (card.Card is { } it)
                    _process.Use(new EngineStart(EngineFolder.Python(folder), EngineFolder.Comfy(folder), _inputFolder, it.Index, count));

                // Once, not at every look: nothing has changed since.
                if (card.Card is null && Current is not { Stage: EngineStage.Ready, Card.Card: null }) _log.Warning("The graphics card does not answer.", card.Problem);
                Show(EngineStage.Ready, folder, note, ProblemOf(card));
                return;
            }

            Show(EngineStage.Stopped, folder, note, note.End == NoteEnd.Running ? ClosedText : note.Reason);
            if (goesOn && note is { End: NoteEnd.Running, Step: 6 }) TryAgain();

            // Nothing of it holds any more when an installation began meanwhile: the card's driver may take seconds to answer.
            void Show(EngineStage stage, string? at, EngineNote? note, string? problem) => Set(s =>
            {
                if (_runs != runs) return null;
                _note = note;
                return StateOf(s, stage, at, note, problem) with { Card = card };
            });
        }
        finally
        {
            _looking.Release();
        }
    }

    private EngineState StateOf(EngineState now, EngineStage stage, string? folder, EngineNote? note, string? problem) => now with
    {
        Stage = stage, Power = _process.Power, Folder = folder, Problem = problem,
        Install = stage == EngineStage.Stopped && note is not null
            ? now.Install is { } known && known.Step == note.Step ? known with { IsStopping = false }
                : new InstallState(note.Step, new TimeSpan?[InstallState.Steps], _clock.GetUtcNow(), 0, 0, IsStopping: false)
            : null,
        Installed = stage == EngineStage.Ready && note?.ModelFiles is { } files
            ? new EngineInstalled(folder!, note.Bytes, note.ComfyVersion, files, note.ModelName ?? "", File.Exists(files.Model) && File.Exists(files.Projector)) { IsOwnModel = note.IsOwnModel }
            : null,
    };

    public Task<EngineOffer> OfferAsync(string? folder, CancellationToken ct = default) => _check.OfferAsync(folder, ct);

    public void Install(EngineOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);

        // Nothing is there yet, or only one that cannot be found any more.
        if (Current.Stage is EngineStage.Ready or EngineStage.Stopped) return;
        Begin(offer.Folder, RetryPlan.Anew, async () =>
        {
            // The dialog may have been open for a while. Whatever lies here now would be deleted with the engine one day.
            if (EngineFolder.HoldsSomething(offer.Folder)) throw new EngineProblemException(FolderTakenText);
            Directory.CreateDirectory(offer.Folder);
            var note = new EngineNote { End = NoteEnd.Running };
            note.Write(offer.Folder);
            await _settings.SaveEngineFolderAsync(offer.Folder).ConfigureAwait(false);
            return note;
        });
    }

    public void TryAgain()
    {
        if (Current is { Stage: EngineStage.Stopped, Folder: { } folder } && _note is { } note)
            Begin(folder, RetryPlan.Of(note), () => Task.FromResult(note));
    }

    public void FetchModel()
    {
        // The user's own is his to bring back: another one must not come in its place without a word.
        if (Current is { Stage: EngineStage.Ready, Folder: { } folder } && _note is { IsOwnModel: false } note)
            Begin(folder, new RetryPlan(6, false, false), () => Task.FromResult(note));
    }

    // ---------- another model ----------

    public Task<ModelOffer> ModelOfferAsync(CancellationToken ct = default) =>
        Current.Folder is { } folder && _note is { } note ? _changer.OfferAsync(folder, note, ct) : Task.FromResult(new ModelOffer("", 0, null, EngineProcess.NotInstalled));

    public Task<OwnModel> LookAtModelAsync(string model, string projector, CancellationToken ct = default) => _changer.LookAsync(model, projector, ct);

    public void ChangeModel(ModelFiles? own)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (!IsFree || _current is not { Stage: EngineStage.Ready, Folder: { } folder } || _note is not { } note) return;

            // As an installation: a look that is under way finds nothing that still holds, nothing else begins, and the end of Studio waits for it.
            _run = new CancellationTokenSource();
            _runs++;
            var ct = _run.Token;
            _running = Task.Run(async () =>
            {
                await started.Task.ConfigureAwait(false);
                var (next, end) = await _changer.RunAsync(folder, note, own, change => Set(s => s with
                {
                    ModelChange = change with { IsStopping = s.ModelChange?.IsStopping == true },
                }), ct).ConfigureAwait(false);
                lock (_gate) (_run, _note) = (null, next);
                Set(s => StateOf(s, EngineStage.Ready, folder, next, ProblemOf(_check.LastCard)) with { Card = _check.LastCard ?? s.Card, ModelChange = end });
            }, CancellationToken.None);
        }

        // Before anything of it happens: whoever takes the engine from now on sees it.
        Set(s => s with { ModelChange = new ModelChange(own?.Name ?? "", IsFetching: own is null, 0, 0), RemovalProblem = null });
        started.SetResult();
    }

    public void StopChangingModel()
    {
        if (Set(s => s.IsChangingModel ? s with { ModelChange = s.ModelChange! with { IsStopping = true } } : null)) Cancel();
    }

    public void DismissModelChange() => Set(s => s.ModelChange is { IsOver: true } ? s with { ModelChange = null } : null);

    public Task<UnusedModel?> LookForUnusedModelAsync(CancellationToken ct = default) =>
        Current is { Stage: EngineStage.Ready, Folder: { } folder } && _note is { } note ? _removal.LookForUnusedAsync(folder, note, ct) : Task.FromResult<UnusedModel?>(null);

    public async Task<string?> RemoveUnusedModelAsync(CancellationToken ct = default)
    {
        await _looking.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string folder;
            EngineNote note;
            lock (_gate)
            {
                if (_current.IsChangingModel) return ChangingText;
                if (!IsFree || _current is not { Stage: EngineStage.Ready, Folder: { } at } || _note is not { } known) return InstallingText;
                (folder, note, _isTidying) = (at, known, true);
            }

            try
            {
                var problem = await _removal.RemoveUnusedAsync(folder, note).ConfigureAwait(false);
                await MeasureAsync(folder, note).ConfigureAwait(false);
                return problem;
            }
            catch (Exception ex)
            {
                _log.Error("The engine's old model could not be deleted.", ex, folder);
                return NotRemovedModelText;
            }
            finally
            {
                lock (_gate) _isTidying = false;
            }
        }
        finally
        {
            _looking.Release();
        }
    }

    // What the page says the engine takes. When that cannot be written it is only an old number.
    private async Task MeasureAsync(string folder, EngineNote note)
    {
        try
        {
            // A name whose file is gone says nothing about the next file that gets it.
            var next = await Task.Run(() => note with
            {
                Bytes = EngineFolder.Measure(folder), Fetched = EngineRemoval.FetchedBefore(folder, note) is { Count: > 0 } there ? there : null
            }).ConfigureAwait(false);
            next.Write(folder);
            lock (_gate) _note = next;
            Set(s => s.Installed is { } installed ? s with { Installed = installed with { Bytes = next.Bytes } } : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning("The engine's note could not be written.", folder, ex);
        }
    }

    // Under the lock: nothing is being done to the engine.
    private bool IsFree => _run is null && !_isTidying && !_current.IsRemoving && !_isEnding;

    private void Begin(string folder, RetryPlan plan, Func<Task<EngineNote>> prepare)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (!IsFree) return;

            _run = new CancellationTokenSource();
            _runs++;
            var ct = _run.Token;
            _running = Task.Run(async () =>
            {
                await started.Task.ConfigureAwait(false);
                await InstallAsync(folder, plan, prepare, ct).ConfigureAwait(false);
            }, CancellationToken.None);
        }

        // On the caller's thread, so the page shows it at once; and before the first report of the installation.
        Set(s => s with
        {
            Stage = EngineStage.Installing, Folder = folder, Problem = null, Installed = null, RemovalProblem = null, ModelChange = null,
            Install = new InstallState(plan.FromStep <= 2 ? 1 : plan.FromStep, new TimeSpan?[InstallState.Steps], _clock.GetUtcNow(), 0, 0, IsStopping: false),
        });
        started.SetResult();
    }

    private async Task InstallAsync(string folder, RetryPlan plan, Func<Task<EngineNote>> prepare, CancellationToken ct)
    {
        EngineNote? note = null;
        var problem = FolderNotMadeText;
        try
        {
            note = await prepare().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (ex is EngineProblemException) problem = ex.Message;
            _installer.CouldNotBegin(folder, problem, ex is EngineProblemException ? null : ex);
        }

        if (note is not null)
        {
            note = await _installer.RunAsync(folder, note, plan, state => Set(s => s with
            {
                Install = state with { IsStopping = s.Install?.IsStopping == true },
            }), () => _isEnding, ct).ConfigureAwait(false);
        }

        lock (_gate)
        {
            _run = null;
            _note = note;
        }

        // Its steps have asked the card: it may be awake since, or silent. That it is being installed is no reason any more.
        Set(s => note switch
        {
            null => StateOf(s, EngineStage.None, null, null, problem),
            { End: NoteEnd.Done } => StateOf(s, EngineStage.Ready, folder, note, null),
            _ => StateOf(s, EngineStage.Stopped, folder, note, note.End == NoteEnd.Running ? ClosedText : note.Reason),
        } with { Card = _check.LastCard ?? s.Card, RemovalProblem = null });
    }

    public void StopInstalling()
    {
        lock (_gate)
        {
            if (_run is null || _current.IsChangingModel) return;
        }

        Set(s => s.Install is { } install ? s with { Install = install with { IsStopping = true } } : s);
        Cancel();
    }

    // Never with Cancel: it ends programs on this thread, and one of them may be waiting for the lock with its last line.
    private void Cancel()
    {
        lock (_gate) _ = _run?.CancelAsync();
    }

    public Task<EngineContents> LookAtContentsAsync(CancellationToken ct = default) =>
        Current.Folder is { } folder ? _removal.LookAsync(folder, ct) : Task.FromResult(new EngineContents("", [], 0, 0));

    public async Task<string?> RemoveAsync(CancellationToken ct = default)
    {
        await _looking.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Under the lock: the end of what is in the way takes the sentence away again, and must not come before it.
            string? inTheWay = null;
            Set(s =>
            {
                inTheWay = s.IsChangingModel ? ChangingText : _run is not null ? InstallingText : _process.HasWork ? AtWorkText : null;
                return s with { IsRemoving = inTheWay is null, RemovalProblem = inTheWay };
            });
            if (inTheWay is not null) return inTheWay;

            string? problem = null;
            try
            {
                return problem = await RemoveItAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Error("The engine could not be removed.", ex, Current.Folder);
                return problem = NotRemovedText;
            }
            finally
            {
                Set(s => s with { IsRemoving = false, RemovalProblem = problem });
            }
        }
        finally
        {
            _looking.Release();
        }
    }

    private async Task<string?> RemoveItAsync(CancellationToken ct)
    {
        if (Current.Folder is not { } folder) return null;
        var note = _note;
        if (!EngineRemoval.IsStudios(folder, note)) return EngineRemoval.NotStudios;

        await _process.StopAsync(StopReason.Uninstall).ConfigureAwait(false);
        var (problem, isStillThere) = await _removal.RemoveAsync(folder, note, ct).ConfigureAwait(false);
        if (isStillThere) return problem;

        _process.Use(null);
        Set(s =>
        {
            _note = null;
            return StateOf(s, EngineStage.None, null, null, null) with { ModelChange = null };
        });
        try
        {
            await _settings.SaveEngineFolderAsync(null, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // It is gone all the same. The next start says that its folder cannot be found, and offers to set up a new one.
            _log.Warning("The settings still name the engine that was removed.", folder, ex);
        }

        return problem;
    }

    public async Task TurnOnAsync()
    {
        if (Current is not { Stage: EngineStage.Ready, IsRemoving: false }) return;

        // The card's driver did not answer when Studio looked: without it nobody knows which card to use.
        if (Current.Card?.Card is null) await LookAgainAsync().ConfigureAwait(false);
        if (Current is not { Stage: EngineStage.Ready, IsRemoving: false, Card.Card: not null }) return;

        try
        {
            await _process.NeedAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is EngineProblemException or OperationCanceledException)
        {
            // The state says it, and the start has written its line.
        }
    }

    public Task TurnOffAsync() => _process.StopAsync(StopReason.ByUser);

    public async Task EndAsync()
    {
        Task running;
        lock (_gate)
        {
            _isEnding = true;
            running = _running;
        }

        Cancel();
        await running.ConfigureAwait(false);
        await _process.StopAsync(StopReason.AppEnd).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _process.Changed -= PowerChanged;
        _isEnding = true;
        Cancel();
    }
}
