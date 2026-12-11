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
/// first (<c>studio.db.before-&lt;migration id&gt;.bak</c>) and the file is put back from that copy when the
/// migration throws. Nothing is ever stamped and no column is added by hand.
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
            Error = ex.Message;
            Status = DatabaseStatus.Unavailable;
        }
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
            var backup = existed ? $"{_file}.before-{pending[0]}.bak" : null;
            if (backup is not null)
                await CopyDatabaseAsync(_file, backup, ct);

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

        await using var wal = await factory.CreateDbContextAsync(ct);
        await wal.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
    }

    /// <summary>Puts the file back from the backup. Not cancellable: a half-done restore is worse than a late one.</summary>
    private async Task RestoreAsync(string backup)
    {
        // The pool still holds the failed migration's connection, which keeps the file open.
        SqliteConnection.ClearAllPools();        await CopyDatabaseAsync(backup, _file, CancellationToken.None);
    }

    /// <summary>
    /// A consistent copy through SQLite's backup API (it reads the source's write-ahead log too). It goes into a
    /// fresh file that then replaces <paramref name="to"/>, so a failed copy leaves <paramref name="to"/> as it
    /// was, and the replaced file's <c>-wal</c> / <c>-shm</c> are removed so they cannot be applied to the copy.
    /// </summary>
    private static async Task CopyDatabaseAsync(string from, string to, CancellationToken ct)
    {
        var fresh = $"{to}.tmp";
        DeleteWithSideFiles(fresh);

        // Pooling off: both files must be closed the moment the copy is done.
        await using (var source = await OpenAsync(from, SqliteOpenMode.ReadOnly, ct))
        await using (var target = await OpenAsync(fresh, SqliteOpenMode.ReadWriteCreate, ct))
            source.BackupDatabase(target);

        DeleteSideFiles(to);
        File.Move(fresh, to, overwrite: true);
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

    private static void DeleteWithSideFiles(string file)
    {
        File.Delete(file);
        DeleteSideFiles(file);
    }

    private static void DeleteSideFiles(string file)
    {
        File.Delete($"{file}-wal");
        File.Delete($"{file}-shm");
        File.Delete($"{file}-journal");
    }
}
