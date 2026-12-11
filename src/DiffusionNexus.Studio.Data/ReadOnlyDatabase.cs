using Microsoft.Data.Sqlite;

namespace DiffusionNexus.Studio.Data;

/// <summary>
/// A database file opened only to be read: <c>Mode=ReadOnly</c>, so SQLite cannot write the file, and no pooling,
/// so the file is closed the moment this is disposed. Disposing also removes the empty side files this open created.
/// </summary>
/// <remarks>
/// <para>
/// Opening a WAL file, even read-only, creates a <c>-wal</c> and a <c>-shm</c> beside it, and a read-only connection
/// cannot remove them when it closes. Only those two are ever removed, and only when this open created them. Everything
/// else beside the file may be the old app's data and stays:
/// </para>
/// <list type="bullet">
/// <item>a <c>-journal</c>, always: a read-only connection never creates one, so one that appears is another
/// connection's (a commit the old app may have crashed in the middle of);</item>
/// <item>side files that were there before the open;</item>
/// <item>a <c>-wal</c> that holds data: the old app opened the file meanwhile and committed into it, and could not fold
/// those commits into the database while this open held it. Its <c>-shm</c> stays with it;</item>
/// <item>a file another process has open.</item>
/// </list>
/// <para>
/// The last rule leans on Windows refusing to delete a file another process holds. Elsewhere a delete
/// succeeds on an open file, so outside Windows nothing is removed at all (Studio is Windows-only; this keeps a port safe).
/// </para>
/// </remarks>
internal sealed class ReadOnlyDatabase : IAsyncDisposable
{
    private readonly string _file;
    private readonly bool _walCreatedHere;
    private readonly bool _shmCreatedHere;

    private ReadOnlyDatabase(SqliteConnection connection, string file, bool walCreatedHere, bool shmCreatedHere)
    {
        Connection = connection;
        _file = file;
        _walCreatedHere = walCreatedHere;
        _shmCreatedHere = shmCreatedHere;
    }

    public SqliteConnection Connection { get; }

    /// <summary><c>Data Source=&lt;file&gt;;Mode=ReadOnly;Pooling=False</c>, built so a quote or a semicolon in the path cannot break it.</summary>
    public static string ConnectionString(string file) => new SqliteConnectionStringBuilder
    {
        DataSource = file,
        Mode = SqliteOpenMode.ReadOnly,
        Pooling = false,
    }.ToString();

    /// <summary>Opens <paramref name="file"/> read-only. A missing file is an error, never created.</summary>
    public static async Task<ReadOnlyDatabase> OpenAsync(string file, CancellationToken ct)
    {
        // Asked before opening: the side files appear with the first read.
        var walCreatedHere = !File.Exists(WalOf(file));
        var shmCreatedHere = !File.Exists(ShmOf(file));

        var connection = new SqliteConnection(ConnectionString(file));
        try
        {
            await connection.OpenAsync(ct);
        }
        catch
        {
            await connection.DisposeAsync();
            RemoveCreatedSideFiles(file, walCreatedHere, shmCreatedHere);
            throw;
        }

        return new ReadOnlyDatabase(connection, file, walCreatedHere, shmCreatedHere);
    }

    public async ValueTask DisposeAsync()
    {
        await Connection.DisposeAsync();
        RemoveCreatedSideFiles(_file, _walCreatedHere, _shmCreatedHere);
    }

    /// <summary>
    /// How the cleanup's handle shares a side file: read, write and delete, so the handle itself never blocks the old
    /// app. The delete call does, for the one system call it takes: an open of the old app that lands in it gets a
    /// read-only <c>-wal</c> or fails on the <c>-shm</c> (SQLite does not retry an open that hits a sharing violation).
    /// </summary>
    internal const FileShare CleanupShare = FileShare.ReadWrite | FileShare.Delete;

    private static string WalOf(string file) => $"{file}-wal";

    private static string ShmOf(string file) => $"{file}-shm";

    private static void RemoveCreatedSideFiles(string file, bool walCreatedHere, bool shmCreatedHere)
    {
        // Only Windows refuses to delete a file another process holds, and that refusal is what makes this safe.
        if (!OperatingSystem.IsWindows())
            return;

        // A -wal with data holds another connection's commits, and one Windows refused to delete is held by another
        // process: either way nothing is deleted, not its -shm either.
        if (walCreatedHere && !TryDelete(WalOf(file), onlyIfEmpty: true))
            return;

        // A -shm is only removed together with its -wal (gone, or never there).
        if (shmCreatedHere && !File.Exists(WalOf(file)))
            TryDelete(ShmOf(file), onlyIfEmpty: false);
    }

    /// <summary>
    /// Deletes <paramref name="path"/> unless another process has it open or (<paramref name="onlyIfEmpty"/>) it holds
    /// data. Returns whether the file is gone.
    /// </summary>
    private static bool TryDelete(string path, bool onlyIfEmpty)
    {
        try
        {
            // The handle never blocks the old app (see CleanupShare); it only lets the length be read and the file be
            // deleted through one open.
            using var handle = new FileStream(path, FileMode.Open, FileAccess.Read, CleanupShare);
            if (onlyIfEmpty && handle.Length > 0)
                return false;

            // Still safe if another process opened the file after the length check: while it holds the file, Windows
            // refuses the delete (SQLite opens its files without delete sharing), and that refusal lands below. If it
            // opened and closed again as the last connection, its SQLite checkpointed and removed or emptied the -wal
            // itself, since this side's connection is already closed. What remains is a process that opens, commits and
            // dies between the check and this line: a window of a few system calls.
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another process has it open: it is that connection's file now.
            return false;
        }
    }
}
