using Microsoft.Data.Sqlite;

namespace DiffusionNexus.Studio.Data;

/// <summary>
/// A database file opened only to be read: <c>Mode=ReadOnly</c>, so SQLite cannot write the file, and no pooling,
/// so the file is closed the moment this is disposed. Disposing also removes the side files this open created.
/// </summary>
/// <remarks>
/// Opening a WAL file, even read-only, creates a <c>-wal</c> and a <c>-shm</c> beside it, and a read-only connection
/// cannot remove them when it closes. Those that were there before belong to another connection and stay. A
/// created <c>-wal</c> that holds data is kept as well: another connection (the old app) opened the file meanwhile
/// and wrote to it, and deleting it would lose those commits. A file another process still has open cannot be
/// deleted on Windows; it is then that process's file and stays too.
/// </remarks>
internal sealed class ReadOnlyDatabase : IAsyncDisposable
{
    private readonly string[] _createdHere;

    private ReadOnlyDatabase(SqliteConnection connection, string[] createdHere)
    {
        Connection = connection;
        _createdHere = createdHere;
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
        var createdHere = SqliteFiles.SideFiles(file).Where(f => !File.Exists(f)).ToArray();

        var connection = new SqliteConnection(ConnectionString(file));
        try
        {
            await connection.OpenAsync(ct);
        }
        catch
        {
            await connection.DisposeAsync();
            RemoveCreatedSideFiles(createdHere);
            throw;
        }

        return new ReadOnlyDatabase(connection, createdHere);
    }

    public async ValueTask DisposeAsync()
    {
        await Connection.DisposeAsync();
        RemoveCreatedSideFiles(_createdHere);
    }

    private static void RemoveCreatedSideFiles(string[] createdHere)
    {
        // A read-only connection never writes to the -wal, so content in a created one is another connection's commits.
        var wal = createdHere.FirstOrDefault(f => f.EndsWith("-wal", StringComparison.Ordinal));
        if (wal is not null && File.Exists(wal) && new FileInfo(wal).Length > 0)
            return;

        foreach (var file in createdHere)
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Open in another process: it belongs to that connection now.
            }
            catch (UnauthorizedAccessException)
            {
                // Same, or a folder Studio may not write to: then the open could not have created it either.
            }
        }
    }
}
