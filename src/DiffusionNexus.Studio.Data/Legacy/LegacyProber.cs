using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Store;
using Microsoft.Data.Sqlite;

namespace DiffusionNexus.Studio.Data.Legacy;

/// <summary>
/// Looks at the old app's database before anything is imported: is it there, can the import read it, and how much
/// does it hold. It opens the file read-only and runs <c>PRAGMA table_info</c> and <c>COUNT</c> queries only, so the
/// old app is never changed or kept waiting, and no thumbnail bytes are read.
/// </summary>
internal static class LegacyProber
{
    /// <summary>
    /// <see cref="LegacyProbeOutcome.TooOld"/> when a column of <see cref="LegacyDbContext.RequiredColumns"/> is missing;
    /// <see cref="LegacyProbeOutcome.Unreadable"/>, with the message, for anything that fails. Only a cancellation of
    /// <paramref name="ct"/> throws.
    /// </summary>
    public static async Task<LegacyProbe> ProbeAsync(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new LegacyProbe(LegacyProbeOutcome.NotFound, path, 0, 0, null);

        try
        {
            await using var database = await ReadOnlyDatabase.OpenAsync(path, ct);

            var missing = await MissingColumnsAsync(database.Connection, ct);
            if (missing.Count > 0)
                return new LegacyProbe(LegacyProbeOutcome.TooOld, path, 0, 0, $"Missing columns: {string.Join(", ", missing)}.");

            var models = await CountAsync(database.Connection, "Models", ct);
            var pictures = await CountAsync(database.Connection, "ModelImages", ct);
            return new LegacyProbe(LegacyProbeOutcome.Found, path, models, pictures, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new LegacyProbe(LegacyProbeOutcome.Unreadable, path, 0, 0, StudioDatabase.Describe(ex));
        }
    }

    /// <summary>The required columns the file lacks, as <c>Table.Column</c>. A missing table lacks all of its columns.</summary>
    private static async Task<List<string>> MissingColumnsAsync(SqliteConnection connection, CancellationToken ct)
    {
        var missing = new List<string>();

        foreach (var table in LegacyDbContext.RequiredColumns.GroupBy(c => c.Table))
        {
            var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT name FROM pragma_table_info($table);";
            command.Parameters.AddWithValue("$table", table.Key);
            await using (var reader = await command.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                    present.Add(reader.GetString(0));
            }

            // SQLite compares column names without case, so the check does too.
            missing.AddRange(table.Where(c => !present.Contains(c.Column)).Select(c => $"{c.Table}.{c.Column}"));
        }

        return missing;
    }

    private static async Task<int> CountAsync(SqliteConnection connection, string table, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM \"{table}\";";
        return Convert.ToInt32(await command.ExecuteScalarAsync(ct));
    }
}
