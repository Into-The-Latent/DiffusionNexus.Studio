using Microsoft.Data.Sqlite;

namespace DiffusionNexus.Studio.Data.Legacy;

/// <summary>
/// Copies the old app's database before the import reads it, so the old app is never locked or slowed by the import
/// and the import sees one consistent state even while the old app writes.
/// </summary>
internal static class LegacySnapshot
{
    /// <summary>
    /// Copies <paramref name="sourcePath"/> into a new file in <paramref name="tempFolder"/> with SQLite's backup API
    /// and returns the copy's path; the caller deletes it. The source is opened read-only and is left as it was, with
    /// no new side file beside it. The copy is a single file in rollback-journal mode, so reading it leaves nothing
    /// else behind. A failed copy is deleted before the error is passed on.
    /// </summary>
    public static async Task<string> CopyAsync(string sourcePath, string tempFolder, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        Directory.CreateDirectory(tempFolder);
        var copy = Path.Combine(tempFolder, $"legacy-snapshot-{Guid.NewGuid():N}.db");

        try
        {
            await SqliteFiles.BackupAsync(sourcePath, copy, ct);

            // The copy carries the source's WAL flag; opening it would create -wal and -shm beside it.
            await using (var connection = await SqliteFiles.OpenAsync(copy, SqliteOpenMode.ReadWrite, ct))
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA journal_mode=DELETE;";
                await command.ExecuteNonQueryAsync(ct);
            }

            SqliteFiles.DeleteSideFiles(copy);
            return copy;
        }
        catch
        {
            try
            {
                SqliteFiles.DeleteWithSideFiles(copy);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The copy's own error is the one worth passing on; the temp folder is cleaned up later.
            }

            throw;
        }
    }
}
