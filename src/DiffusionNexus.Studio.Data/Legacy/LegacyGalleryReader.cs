using Microsoft.Data.Sqlite;

namespace DiffusionNexus.Studio.Data.Legacy;

/// <summary>What the old app's tagger found for one gallery picture.</summary>
/// <param name="FileLastWriteUtc">Null: a text that is no date.</param>
internal sealed record LegacyGalleryRating(
    int Id, string FilePath, long FileSize, DateTimeOffset? FileLastWriteUtc, string RatingLabel, double RatingScore, DateTimeOffset? IndexedAt);

/// <summary>One tag of one rating.</summary>
internal sealed record LegacyGalleryTag(int RatingId, string Name, double Confidence);

/// <summary>What the user himself said about a gallery file in the old app.</summary>
internal sealed record LegacyGalleryMark(string FilePath, bool IsNsfw);

/// <summary>
/// Reads the old app's gallery tables from a snapshot copy (#75): the tagger's ratings with their tags, and the user's
/// overrides. By hand and not through <see cref="LegacyDbContext"/>, on purpose: the probe calls a database "too old" when a
/// column of that context is missing, and these tables are optional. An old app that has them not simply has nothing to
/// bring over here.
/// </summary>
internal sealed class LegacyGalleryReader : IAsyncDisposable
{
    private readonly ReadOnlyDatabase _database;

    private LegacyGalleryReader(ReadOnlyDatabase database, bool hasRatings, bool hasMarks)
    {
        _database = database;
        HasRatings = hasRatings;
        HasMarks = hasMarks;
    }

    /// <summary>The three tables of the tagger are there. One migration of the old app made them.</summary>
    public bool HasRatings { get; }

    /// <summary>The table of the user's overrides is there. A later migration made it.</summary>
    public bool HasMarks { get; }

    /// <param name="snapshotCopy">A copy made by <see cref="LegacySnapshot"/>, never the old app's own file.</param>
    public static async Task<LegacyGalleryReader> OpenAsync(string snapshotCopy, CancellationToken ct)
    {
        var database = await ReadOnlyDatabase.OpenAsync(snapshotCopy, ct);
        try
        {
            var names = await ListAsync(database.Connection, "SELECT name FROM sqlite_master WHERE type = 'table';", r => r.GetString(0), [], ct);
            var tables = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
            return new LegacyGalleryReader(
                database,
                tables.IsSupersetOf(["ImageMediaTagIndexes", "ImageTags", "ImageMediaTagAssignments"]),
                tables.Contains("ImageRatingOverrides"));
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    public ValueTask DisposeAsync() => _database.DisposeAsync();

    public async Task<int> CountRatingsAsync(CancellationToken ct) =>
        (await ListAsync("SELECT COUNT(*) FROM \"ImageMediaTagIndexes\";", r => r.GetInt32(0), [], ct))[0];

    /// <summary>The next <paramref name="count"/> ratings after the one with the id <paramref name="afterId"/>, by id.</summary>
    public Task<List<LegacyGalleryRating>> ReadRatingsAsync(int afterId, int count, CancellationToken ct) => ListAsync(
        """
        SELECT "Id", "FilePath", "FileSizeBytes", "FileLastWriteTimeUtc", "RatingLabel", "RatingScore", "IndexedAtUtc"
        FROM "ImageMediaTagIndexes" WHERE "Id" > $after ORDER BY "Id" LIMIT $count;
        """,
        r => new LegacyGalleryRating(r.GetInt32(0), r.GetString(1), r.GetInt64(2), Date(r, 3), r.GetString(4), r.GetDouble(5), Date(r, 6)),
        [("$after", afterId), ("$count", count)],
        ct);

    /// <summary>The tags of the ratings with an id from <paramref name="firstId"/> to <paramref name="lastId"/>.</summary>
    public Task<List<LegacyGalleryTag>> ReadTagsAsync(int firstId, int lastId, CancellationToken ct) => ListAsync(
        """
        SELECT a."ImageMediaTagIndexId", t."Name", a."Confidence"
        FROM "ImageMediaTagAssignments" a JOIN "ImageTags" t ON t."Id" = a."ImageTagId"
        WHERE a."ImageMediaTagIndexId" BETWEEN $first AND $last;
        """,
        r => new LegacyGalleryTag(r.GetInt32(0), r.GetString(1), r.GetDouble(2)),
        [("$first", firstId), ("$last", lastId)],
        ct);

    public Task<List<LegacyGalleryMark>> ReadMarksAsync(CancellationToken ct) => ListAsync(
        "SELECT \"FilePath\", \"IsNsfw\" FROM \"ImageRatingOverrides\" ORDER BY \"Id\";",
        r => new LegacyGalleryMark(r.GetString(0), r.GetBoolean(1)), [], ct);

    private static DateTimeOffset? Date(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : LegacyDbContext.LegacyDateConverter.Parse(reader.GetString(column));

    private Task<List<T>> ListAsync<T>(string sql, Func<SqliteDataReader, T> row, (string Name, object Value)[] parameters, CancellationToken ct) =>
        ListAsync(_database.Connection, sql, row, parameters, ct);

    private static async Task<List<T>> ListAsync<T>(
        SqliteConnection connection, string sql, Func<SqliteDataReader, T> row, (string Name, object Value)[] parameters, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);

        var rows = new List<T>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) rows.Add(row(reader));
        return rows;
    }
}
