using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DiffusionNexus.Studio.Data.Store;

/// <summary>Whether Studio's library database can be used.</summary>
public enum DatabaseStatus
{
    /// <summary><see cref="IStudioDatabase.InitializeAsync"/> has not run yet.</summary>
    NotInitialized,

    /// <summary>Created or migrated; the library can be used.</summary>
    Ready,

    /// <summary>It could not be opened or migrated; <see cref="IStudioDatabase.Error"/> says why.</summary>
    Unavailable,
}

/// <summary>Creates and migrates Studio's library database once at startup.</summary>
public interface IStudioDatabase
{
    DatabaseStatus Status { get; }

    /// <summary>Why the database is <see cref="DatabaseStatus.Unavailable"/>; null otherwise.</summary>
    string? Error { get; }

    /// <summary>
    /// Creates the file, or backs it up and migrates it, then sets WAL. Never throws for a broken or locked
    /// database, so the app still starts: it sets <see cref="DatabaseStatus.Unavailable"/> instead. Only a
    /// cancellation of <paramref name="ct"/> propagates.
    /// </summary>
    Task InitializeAsync(CancellationToken ct = default);
}

/// <summary>
/// The startup flow: nothing pending only sets WAL; a pending migration on an existing file is backed up
/// first (<c>studio.db.before-&lt;migration id&gt;.bak</c>, or <c>.2.bak</c>, <c>.3.bak</c>, … when that name is
/// taken) and the file is put back from this run's copy when the migration throws. A backup never replaces
/// another, and nothing is pruned. Nothing is ever stamped and no column is added by hand.
/// </summary>
internal sealed class StudioDatabase(IDbContextFactory<StudioDbContext> factory, StudioDataOptions options) : IStudioDatabase
{
    private readonly string _file = Path.GetFullPath(options.DatabaseFile);

    public DatabaseStatus Status { get; private set; } = DatabaseStatus.NotInitialized;

    public string? Error { get; private set; }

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

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        try
        {
            await CreateOrMigrateAsync(ct);
            Error = null;
            Status = DatabaseStatus.Ready;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // The app still starts; the pages that need the library show this message instead.
            Error = Describe(ex);
            Status = DatabaseStatus.Unavailable;
        }
    }

    /// <summary>
    /// The message and every inner message that adds something, without stack traces. The app has no log, so
    /// this text is all that is left of a failure in the field.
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
            // A brand-new file has nothing worth keeping, so it gets no backup.
            var backup = existed ? NewBackupPath(pending[0]) : null;
            if (backup is not null)
                await CopyDatabaseAsync(_file, backup, overwrite: false, ct);

            try
            {
                // Disposed before the catch runs, so its connection is back in the pool when the restore clears it.
                await using var ctx = await factory.CreateDbContextAsync(ct);
                await ctx.Database.MigrateAsync(ct);
            }
            catch (Exception migrateError) when (backup is not null)
            {
                try
                {
                    // This run's backup, never an older one: that may hold an even older state.
                    await RestoreAsync(backup);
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
        }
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
        DeleteWithSideFiles(fresh);

        // A copy carries the source's WAL flag, and opening a WAL file, even read-only, creates -wal and -shm
        // beside it. Those this connection creates are removed after it is closed; those already there belong
        // to another connection and stay.
        var createdHere = SideFiles(from).Where(f => !File.Exists(f)).ToList();

        // Pooling off: both files must be closed the moment the copy is done.
        await using (var source = await OpenAsync(from, SqliteOpenMode.ReadOnly, ct))
        await using (var target = await OpenAsync(fresh, SqliteOpenMode.ReadWriteCreate, ct))
            source.BackupDatabase(target);

        foreach (var file in createdHere)
            File.Delete(file);

        // Side files without their database (or of the file being replaced) would be applied to the copy the
        // next time it is opened.
        DeleteSideFiles(to);
        File.Move(fresh, to, overwrite);
    }

    private static async Task<SqliteConnection> OpenAsync(string file, SqliteOpenMode mode, CancellationToken ct)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = file,
            Mode = mode,
            Pooling = false,
            DefaultTimeout = 30,
        }.ToString());

        await connection.OpenAsync(ct);
        return connection;
    }

    private static string[] SideFiles(string file) => [$"{file}-wal", $"{file}-shm", $"{file}-journal"];

    private static void DeleteWithSideFiles(string file)
    {
        File.Delete(file);
        DeleteSideFiles(file);
    }

    private static void DeleteSideFiles(string file)
    {
        foreach (var side in SideFiles(file))
            File.Delete(side);
    }
}
