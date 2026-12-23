using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Data.Legacy;

/// <summary>
/// The one import from the old app that the LoRA grid and Settings both show: its state, its start and its cancel.
/// A singleton; an interface so page tests can fake it.
/// </summary>
public interface ILegacyImportService
{
    /// <summary>Where the import stands. Safe to read from any thread.</summary>
    ImportProgress Current { get; }

    /// <summary>
    /// Raised after every change of <see cref="Current"/>, from the import's background thread: handlers marshal to
    /// their own sync context (a page through <c>InvokeAsync</c>).
    /// </summary>
    event Action? Changed;

    /// <summary>Raised after a batch of models is saved, from the background thread, so the grid can reload its cards.</summary>
    event Action? BatchCommitted;

    /// <summary>The old app's database: the <c>legacyDatabasePath</c> setting when it is set, else the default path.</summary>
    Task<string> ResolveSourcePathAsync(CancellationToken ct = default);

    /// <summary>Looks at the old app's database (<see cref="ResolveSourcePathAsync"/>) without importing anything.</summary>
    Task<LegacyProbe> ProbeAsync(CancellationToken ct = default);

    /// <summary>
    /// Starts an import on a background thread and returns at once. Ignored while one runs; after one ended (completed,
    /// failed or cancelled) it starts a fresh run. Never throws: a failure ends in <see cref="ImportPhase.Failed"/>.
    /// </summary>
    void Start();

    /// <summary>
    /// Asks the running import to stop. The batches already saved stay; one not yet committed is rolled back with its
    /// thumbnail files. Does nothing when none runs.
    /// </summary>
    void Cancel();

    /// <summary>The newest run from Studio's <c>LegacyImports</c> table; null when there is none or the library is not open.</summary>
    Task<ImportRunSummary?> GetLastRunAsync(CancellationToken ct = default);
}

/// <summary>
/// Holds the import's state and runs <see cref="LegacyImporter"/>, one run at a time. Follows the pattern of the
/// updater's <c>UpdaterLog</c>: a singleton with a state and a <see cref="Changed"/> event that pages subscribe to.
/// It keeps no database context: each run and each query makes its own.
/// </summary>
public sealed class LegacyImportService : ILegacyImportService
{
    private static readonly ImportProgress Idle = new(ImportPhase.Idle, 0, 0, null);

    private readonly IDbContextFactory<StudioDbContext> _factory;
    private readonly StudioDataOptions _options;
    private readonly IStudioSettingsStore _settings;
    private readonly IStudioDatabase _database;
    private readonly int _batchSize;
    private readonly Action _galleryChanged;
    private readonly UserWrites _userWrites;
    private readonly ILogger _log;

    // Guards the start of a run and its end: _run is set while a run is active, so only one starts.
    private readonly Lock _gate = new();
    private CancellationTokenSource? _run;
    private ImportProgress _current = Idle;

    /// <param name="galleryChanged">Called when gallery ratings or marks were saved: <see cref="IGalleryMarks.Changed"/>.</param>
    /// <param name="userWrites">The app's one, so a write of the user goes before the next batch.</param>
    internal LegacyImportService(
        IDbContextFactory<StudioDbContext> factory,
        StudioDataOptions options,
        IStudioSettingsStore settings,
        IStudioDatabase database,
        int batchSize = 100,
        Action? galleryChanged = null,
        UserWrites? userWrites = null,
        ILogger<LegacyImportService>? logger = null)
    {
        _factory = factory;
        _options = options;
        _settings = settings;
        _database = database;
        _batchSize = batchSize;
        _galleryChanged = galleryChanged ?? (() => { });
        _userWrites = userWrites ?? new UserWrites();
        _log = logger ?? NullLogger<LegacyImportService>.Instance;
    }

    public ImportProgress Current => Volatile.Read(ref _current);

    public event Action? Changed;

    public event Action? BatchCommitted;

    public async Task<string> ResolveSourcePathAsync(CancellationToken ct = default)
    {
        var load = await _settings.LoadAsync(ct);
        var picked = load.Settings.LegacyDatabasePath;
        if (!string.IsNullOrWhiteSpace(picked))
            return picked;

        return string.IsNullOrWhiteSpace(_options.LegacyDefaultDatabaseFile)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiffusionNexus", "Data", "Diffusion_Nexus-core.db")
            : _options.LegacyDefaultDatabaseFile;
    }

    public async Task<LegacyProbe> ProbeAsync(CancellationToken ct = default) =>
        await LegacyProber.ProbeAsync(await ResolveSourcePathAsync(ct), ct);

    public void Start()
    {
        CancellationTokenSource run;
        lock (_gate)
        {
            if (_run is not null)
                return;

            _run = run = new CancellationTokenSource();

            // Set here, not on the background thread, so a caller sees the run at once and never a stale end state.
            Volatile.Write(ref _current, new ImportProgress(ImportPhase.CopyingDatabase, 0, 0, null));
        }

        _ = Task.Run(() => RunAsync(run));
    }

    public void Cancel()
    {
        CancellationTokenSource? run;
        lock (_gate)
            run = _run;

        // CancelAsync runs the token's callbacks on the thread pool, so the import never goes on on the caller's
        // thread (a page's), and the events stay on the background thread.
        _ = run?.CancelAsync();
    }

    public async Task<ImportRunSummary?> GetLastRunAsync(CancellationToken ct = default)
    {
        if (_database.Status != DatabaseStatus.Ready)
            return null;

        await using var context = await _factory.CreateDbContextAsync(ct);
        var row = await context.LegacyImports.AsNoTracking().OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct);

        return row is null
            ? null
            : new ImportRunSummary(
                row.StartedAt,
                row.FinishedAt,
                row.SourcePath,
                row.Added,
                row.Skipped,
                row.Pictures,
                row.Thumbnails,
                row.Outcome,
                row.Error,
                row.SettingsWritten?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [],
                row.GalleryChecks);
    }

    /// <summary>The background run. Catches everything: nothing may escape a fire-and-forget task.</summary>
    /// <remarks>
    /// The token source is not disposed: without a timer or linked tokens it holds nothing to release, and a dispose
    /// could race a <see cref="Cancel"/> that just read it.
    /// </remarks>
    private async Task RunAsync(CancellationTokenSource run)
    {
        ImportProgress end;
        try
        {
            Raise(Changed);
            end = await ImportAsync(run.Token);
        }
        catch (Exception ex)
        {
            // The importer reports its own failures; this is what it could not: a run whose log row could not be
            // written. That run failed, also when it was cancelled: its end is nowhere on record.
            end = Current with { Phase = ImportPhase.Failed, Message = StudioDatabase.Describe(ex) };
            _log.Error("The import from the old app ended, and its end could not be put on record.", ex);
        }

        // The end state and the free slot together: a Start() right after sees the end, and its own run's first
        // state is never overwritten by this one's end.
        lock (_gate)
        {
            Volatile.Write(ref _current, end);
            _run = null;
        }

        Raise(Changed);
    }

    private async Task<ImportProgress> ImportAsync(CancellationToken ct)
    {
        var startedAt = DateTimeOffset.UtcNow;

        // Read once: the library opens in the background and its status can change meanwhile.
        var status = _database.Status;

        // Still opening: the file may be mid-backup or mid-migration, or not created yet. The run writes no log row and
        // opens no context; it only says why it stopped.
        if (status.IsOpening())
        {
            _log.Warning("The import from the old app did not start: the library is still opening.");
            return Current with { Phase = ImportPhase.Failed, Message = "Studio's library is still opening." };
        }

        if (status != DatabaseStatus.Ready)
        {
            var message = $"Studio's library could not be opened: {_database.Error}";
            _log.Error("The import from the old app did not start: the library could not be opened.", detail: _database.Error);
            return await EndBeforeTheImporterAsync(startedAt, Current with { Phase = ImportPhase.Failed, Message = message });
        }

        string source;
        try
        {
            source = await ResolveSourcePathAsync(ct);
        }
        catch (Exception ex)
        {
            // A cancel right after Start, or a settings file that cannot be read.
            if (ct.IsCancellationRequested) _log.Info("The import from the old app was cancelled before it began");
            else _log.Error("The import from the old app did not start: the settings could not be read.", ex);
            var end = ct.IsCancellationRequested
                ? Current with { Phase = ImportPhase.Cancelled, Message = null }
                : Current with { Phase = ImportPhase.Failed, Message = StudioDatabase.Describe(ex) };
            return await EndBeforeTheImporterAsync(startedAt, end);
        }

        var importer = new LegacyImporter(_factory, _options, _settings, _batchSize) { UserWrites = _userWrites, Log = _log };
        var summary = await importer.RunAsync(source, new Reporter(this), () => Raise(BatchCommitted), _galleryChanged, ct);

        return summary.Outcome switch
        {
            ImportOutcomes.Completed => Current with { Phase = ImportPhase.Completed, Message = null },
            ImportOutcomes.Cancelled => Current with { Phase = ImportPhase.Cancelled, Message = null },
            _ => Current with { Phase = ImportPhase.Failed, Message = summary.Error },
        };
    }

    /// <summary>
    /// Logs a run that ended before the importer started, as the importer logs its own, so the Settings section's last
    /// run is never an older one. The source path is read again without the run's token, so a cancel cannot cost the row
    /// its source; when it cannot be read at all, the row's source is empty. When the row cannot be written, the run
    /// failed: a cancelled one with the write's error, a failed one keeps its own message (the cause, which a library
    /// that is not open also is for the write).
    /// </summary>
    private async Task<ImportProgress> EndBeforeTheImporterAsync(DateTimeOffset startedAt, ImportProgress end)
    {
        string source;
        try
        {
            source = await ResolveSourcePathAsync(CancellationToken.None);
        }
        catch (Exception)
        {
            source = string.Empty;
        }

        var outcome = end.Phase == ImportPhase.Cancelled ? ImportOutcomes.Cancelled : ImportOutcomes.Failed;
        try
        {
            await LegacyImporter.WriteRunAsync(
                _factory, new ImportRunSummary(startedAt, DateTimeOffset.UtcNow, source, 0, 0, 0, 0, outcome, end.Message, []));
            return end;
        }
        catch (Exception ex)
        {
            _log.Warning("The import's end could not be put on record.", exception: ex);
            return end.Phase == ImportPhase.Failed ? end : end with { Phase = ImportPhase.Failed, Message = StudioDatabase.Describe(ex) };
        }
    }

    /// <summary>A new state from the running import; an unchanged one raises nothing.</summary>
    private void Publish(ImportProgress progress)
    {
        if (Current == progress)
            return;

        Volatile.Write(ref _current, progress);
        Raise(Changed);
    }

    /// <summary>
    /// Calls each handler on its own: one that throws (a page that went away) must not stop the import or keep the
    /// others from hearing about it.
    /// </summary>
    private void Raise(Action? handlers)
    {
        if (handlers is null)
            return;

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception ex)
            {
                // The import goes on; the page that threw has its own error handling.
                _log.Warning("A page could not follow the import.", exception: ex);
            }
        }
    }

    /// <summary>
    /// Publishes progress at once, on the reporting thread. <see cref="Progress{T}"/> would post it to the thread
    /// pool, so states could arrive out of order or after the end.
    /// </summary>
    private sealed class Reporter(LegacyImportService owner) : IProgress<ImportProgress>
    {
        public void Report(ImportProgress value) => owner.Publish(value);
    }
}
