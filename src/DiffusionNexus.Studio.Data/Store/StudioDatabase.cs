using DiffusionNexus.Studio.Core.Logging;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Data.Store;

/// <summary>Whether Studio's library database can be used.</summary>
public enum DatabaseStatus
{
    /// <summary><see cref="IStudioDatabase.InitializeAsync"/> has not run yet.</summary>
    NotInitialized,

    /// <summary>
    /// <see cref="IStudioDatabase.InitializeAsync"/> runs: the file may be mid-backup or mid-migration. Pages treat it and
    /// <see cref="NotInitialized"/> alike (<see cref="DatabaseStatusExtensions.IsOpening"/>).
    /// </summary>
    Opening,

    /// <summary>Created or migrated; the library can be used.</summary>
    Ready,

    /// <summary>It could not be opened or migrated; <see cref="IStudioDatabase.Error"/> says why.</summary>
    Unavailable,
}

/// <summary>What a page makes of a <see cref="DatabaseStatus"/>.</summary>
public static class DatabaseStatusExtensions
{
    /// <summary>
    /// Whether the library is still opening: <see cref="DatabaseStatus.NotInitialized"/> (the opening has not started
    /// yet) and <see cref="DatabaseStatus.Opening"/> alike. Pages say "Opening your library…" and wait for
    /// <see cref="IStudioDatabase.Changed"/>.
    /// </summary>
    public static bool IsOpening(this DatabaseStatus status) => status is DatabaseStatus.NotInitialized or DatabaseStatus.Opening;
}

/// <summary>
/// Creates and migrates Studio's library database once at startup, in the background: the window never waits for it
/// (owner's decision, 2026-12-11). Pages read <see cref="Status"/> and follow <see cref="Changed"/>.
/// </summary>
public interface IStudioDatabase
{
    /// <summary>Safe to read from any thread.</summary>
    DatabaseStatus Status { get; }

    /// <summary>Why the database is <see cref="DatabaseStatus.Unavailable"/>; null otherwise. Safe to read from any thread.</summary>
    string? Error { get; }

    /// <summary>
    /// Raised after every change of <see cref="Status"/>, on the thread the opening runs on: handlers marshal to their
    /// own sync context (a page through <c>InvokeAsync</c>). A handler that throws reaches neither the opening nor the
    /// other handlers.
    /// </summary>
    event Action? Changed;

    /// <summary>
    /// Creates the file, or backs it up and migrates it, then sets WAL. Runs once: a call while it runs gets the running
    /// call's task, a call after it ended a completed task. Never throws for a broken or locked database, so the app
    /// still starts: it sets <see cref="DatabaseStatus.Unavailable"/> instead. Only a cancellation of
    /// <paramref name="ct"/> propagates; a cancelled opening goes back to <see cref="DatabaseStatus.NotInitialized"/>
    /// and may be started again.
    /// </summary>
    Task InitializeAsync(CancellationToken ct = default);
}

/// <summary>
/// The startup flow: nothing pending only sets WAL; a pending migration on an existing file is backed up
/// first (<c>studio.db.before-&lt;migration id&gt;.bak</c>, or <c>.2.bak</c>, <c>.3.bak</c>, … when that name is
/// taken) and the file is put back from this run's copy when the migration throws. A backup never replaces
/// another, and nothing is pruned. Nothing is ever stamped and no column is added by hand.
/// </summary>
internal sealed class StudioDatabase(
    IDbContextFactory<StudioDbContext> factory, StudioDataOptions options, ILogger<StudioDatabase>? logger = null) : IStudioDatabase
{
    private readonly ILogger _log = logger ?? NullLogger<StudioDatabase>.Instance;
    private readonly string _file = Path.GetFullPath(options.DatabaseFile);

    // Guards the start of the opening: _opening is set while one runs or after it ended, so only one runs.
    private readonly Lock _gate = new();
    private TaskCompletionSource? _opening;

    // Read by pages on their own threads while the opening writes them: the error is written before the status, so a
    // reader that sees Unavailable sees its message.
    private volatile DatabaseStatus _status = DatabaseStatus.NotInitialized;
    private volatile string? _error;

    public DatabaseStatus Status => _status;

    public string? Error => _error;

    public event Action? Changed;

    /// <summary>
    /// Tests only: runs right after a cancelled opening gave up its slot, so a test can start the next opening exactly
    /// there. Null in the app.
    /// </summary>
    internal Func<Task>? AfterCancelledOpeningReleased { get; set; }

    /// <summary>
    /// The design's connection string. Built, not concatenated, so a quote or a semicolon in the path cannot
    /// break it.
    /// </summary>
    internal static string ConnectionString(string databaseFile) => new SqliteConnectionStringBuilder
    {
        DataSource = Path.GetFullPath(databaseFile),
        Mode = SqliteOpenMode.ReadWriteCreate,
        DefaultTimeout = 30,
    }.ToString();

    public Task InitializeAsync(CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested)
            return Task.FromCanceled(ct);

        TaskCompletionSource opening;
        lock (_gate)
        {
            // Running or ended: the one opening's task. A second backup or migration of the same file must never start.
            if (_opening is { } started)
                return started.Task;

            _opening = opening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        // Outside the lock: the handlers of Changed run on this thread.
        _ = OpenAsync(opening, ct);
        return opening.Task;
    }

    /// <summary>The opening itself. Never throws: its end is the task of <paramref name="opening"/>.</summary>
    private async Task OpenAsync(TaskCompletionSource opening, CancellationToken ct)
    {
        var step = _log.Step("Opening the library", _file);
        SetStatus(DatabaseStatus.Opening, error: null);
        try
        {
            await CreateOrMigrateAsync(ct);
            step.Done();
            SetStatus(DatabaseStatus.Ready, error: null);
            opening.SetResult();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            step.Stopped();

            // Nothing was opened: a later call may start again. The status is set before the slot is given up, both under
            // the lock: an opening that starts in the slot must never have its status overwritten by this one's end.
            lock (_gate)
            {
                _error = null;
                _status = DatabaseStatus.NotInitialized;
                _opening = null;
            }

            if (AfterCancelledOpeningReleased is { } released)
                await released();

            // Outside the lock, like every raise: the handlers read the status as it is now.
            Raise(Changed, _log);
            opening.SetCanceled(ct);
        }
        catch (Exception ex)
        {
            // The app still starts; the pages that need the library show this message instead.
            step.Failed(ex, _file);
            SetStatus(DatabaseStatus.Unavailable, Describe(ex));
            opening.SetResult();
        }
    }

    private void SetStatus(DatabaseStatus status, string? error)
    {
        _error = error;
        _status = status;
        Raise(Changed, _log);
    }

    /// <summary>
    /// Calls each handler on its own: one that throws (a page that went away) must not stop the opening or keep the
    /// others from hearing about it. The pattern of <c>LegacyImportService.Raise</c>.
    /// </summary>
    internal static void Raise(Action? handlers, ILogger? log = null)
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
                // The opening goes on; the page that threw has its own error handling.
                log?.Warning("A page could not follow a change of the library.", exception: ex);
            }
        }
    }

    /// <summary>
    /// The message and every inner message that adds something, without stack traces: what a page shows. The stack is in the log (#99).
    /// </summary>
    internal static string Describe(Exception error)
    {
        var text = error.Message;
        for (var inner = error.InnerException; inner is not null; inner = inner.InnerException)
        {
            if (!text.Contains(inner.Message, StringComparison.Ordinal))
                text = $"{text.TrimEnd('.', ' ')}: {inner.Message}";
        }

        return text;
    }

    private async Task CreateOrMigrateAsync(CancellationToken ct)
    {
        // A fresh install has no folder for the file yet.
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);

        // Asked before EF opens the file, because opening it creates it.
        var existed = File.Exists(_file);

        List<string> pending;
        await using (var ctx = await factory.CreateDbContextAsync(ct))
            pending = [.. await ctx.Database.GetPendingMigrationsAsync(ct)];

        if (pending.Count > 0)
        {
            _log.Info($"The library needs {LogText.Count(pending.Count, "migration", "migrations")}", LogText.List(pending));

            // A brand-new file has nothing worth keeping, so it gets no backup.
            var backup = existed ? NewBackupPath(pending[0]) : null;
            if (backup is not null)
                await MeasuredAsync("Backing up the library before its migration", backup, () => CopyDatabaseAsync(_file, backup, overwrite: false, ct), ct);

            var migration = _log.Step("Migrating the library");
            try
            {
                // Disposed before the catch runs, so its connection is back in the pool when the restore clears it.
                await using var ctx = await factory.CreateDbContextAsync(ct);
                await ctx.Database.MigrateAsync(ct);
                migration.Done();
            }
            catch (Exception migrateError) when (Ended(migration, migrateError, ct) && backup is not null)
            {
                try
                {
                    // This run's backup, never an older one: that may hold an even older state.
                    await MeasuredAsync("Putting back the library's backup", backup, () => RestoreAsync(backup), CancellationToken.None);
                }
                catch (Exception restoreError)
                {
                    throw new InvalidOperationException(
                        $"{migrateError.Message} Putting back the backup {backup} failed too: {restoreError.Message}",
                        migrateError);
                }

                throw;
            }
        }

        try
        {
            await using var wal = await factory.CreateDbContextAsync(ct);
            await wal.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // WAL only lets reads run beside a write. Without it the migrated database still works, so it stays
            // Ready; the next start tries again.
            _log.Warning("The library works without its write-ahead log until the next start: a read may have to wait for a write.", _file, ex);
        }
    }

    private async Task MeasuredAsync(string name, string detail, Func<Task> work, CancellationToken ct)
    {
        var step = _log.Step(name, detail);
        try
        {
            await work();
            step.Done(detail: detail);
        }
        catch (Exception ex) when (Ended(step, ex, ct))
        {
            throw;
        }
    }

    /// <summary>Writes how a step ended that threw. Always true, for a filter: the exception goes on as it came.</summary>
    private static bool Ended(LogStep step, Exception error, CancellationToken ct)
    {
        if (error is OperationCanceledException && ct.IsCancellationRequested) step.Stopped();
        else step.Failed(error);
        return true;
    }

    /// <summary>
    /// <c>studio.db.before-&lt;id&gt;.bak</c>, or the lowest free <c>.before-&lt;id&gt;.&lt;n&gt;.bak</c> from 2 up when
    /// it is taken. An existing backup may be the only good copy (an earlier restore can have failed), so it is
    /// never replaced.
    /// </summary>
    private string NewBackupPath(string migrationId)
    {
        var first = $"{_file}.before-{migrationId}.bak";
        if (!File.Exists(first))
            return first;

        for (var n = 2; ; n++)
        {
            var next = $"{_file}.before-{migrationId}.{n}.bak";
            if (!File.Exists(next))
                return next;
        }
    }

    /// <summary>Puts the file back from the backup. Not cancellable: a half-done restore is worse than a late one.</summary>
    private async Task RestoreAsync(string backup)
    {
        // The pool still holds the failed migration's connection, which keeps the file open.
        SqliteConnection.ClearAllPools();

        await CopyDatabaseAsync(backup, _file, overwrite: true, CancellationToken.None);
    }

    /// <summary>
    /// A consistent copy through SQLite's backup API (it reads the source's write-ahead log too). It goes into a
    /// fresh file that is then moved to <paramref name="to"/>, so a failed copy leaves <paramref name="to"/> as it
    /// was. The folder is left clean: no side files of the copy, of the replaced file, or of the source that this
    /// copy created.
    /// </summary>
    private static async Task CopyDatabaseAsync(string from, string to, bool overwrite, CancellationToken ct)
    {
        // A file of this name is only ever an unfinished copy of an earlier run that crashed: a finished copy is
        // moved to its real name at once. Deleting it never destroys a backup.
        var fresh = $"{to}.tmp";
        SqliteFiles.DeleteWithSideFiles(fresh);

        // The source is opened read-only and keeps no -wal or -shm this copy created beside it.
        await SqliteFiles.BackupAsync(from, fresh, ct);

        // Side files without their database (or of the file being replaced) would be applied to the copy the
        // next time it is opened.
        SqliteFiles.DeleteSideFiles(to);
        File.Move(fresh, to, overwrite);
    }
}
