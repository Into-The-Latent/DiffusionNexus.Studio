using Microsoft.Data.Sqlite;

namespace DiffusionNexus.Studio.Data;

/// <summary>
/// File-level SQLite work shared by Studio's own database and the old app's: unpooled connections, consistent
/// copies, and the side files (<c>-wal</c>, <c>-shm</c>, <c>-journal</c>) that belong to a database file.
/// </summary>
internal static class SqliteFiles
{
    /// <summary>Opens a connection without pooling, so the file is closed the moment it is disposed.</summary>
    public static async Task<SqliteConnection> OpenAsync(string file, SqliteOpenMode mode, CancellationToken ct)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = file,
            Mode = mode,
            Pooling = false,
            DefaultTimeout = 30,
        }.ToString());

        try
        {
            await connection.OpenAsync(ct);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }

        return connection;
    }

    /// <summary>
    /// Copies <paramref name="from"/> into the new file <paramref name="to"/> with SQLite's backup API. The copy is
    /// consistent: it reads the source's write-ahead log too, inside one read transaction, so a write still going on
    /// is neither waited for nor copied half-done. The source is opened read-only (<see cref="ReadOnlyDatabase"/>), so
    /// it is not changed and keeps no side file this copy created. The copy carries the source's journal mode.
    /// </summary>
    public static async Task BackupAsync(string from, string to, CancellationToken ct)
    {
        await using var source = await ReadOnlyDatabase.OpenAsync(from, ct);
        await using var target = await OpenAsync(to, SqliteOpenMode.ReadWriteCreate, ct);
        source.Connection.BackupDatabase(target);
    }

    public static string[] SideFiles(string file) => [$"{file}-wal", $"{file}-shm", $"{file}-journal"];

    public static void DeleteWithSideFiles(string file)
    {
        File.Delete(file);
        DeleteSideFiles(file);
    }

    public static void DeleteSideFiles(string file)
    {
        foreach (var side in SideFiles(file))
            File.Delete(side);
    }
}
