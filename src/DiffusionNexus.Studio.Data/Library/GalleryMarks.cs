using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DiffusionNexus.Studio.Data.Library;

/// <summary>
/// What Studio knows about the gallery's files beyond the files themselves (#75): the tagger's ratings and tags, and the
/// user's own NSFW and safe marks. A stateless singleton: every method makes its own database context and disposes it before it
/// returns. What a rating means is <see cref="GalleryNsfwRules"/>' answer, never this class'.
/// </summary>
public interface IGalleryMarks
{
    /// <summary>The ratings or the marks changed (an import, a mark). Raised on any thread, after the change is saved.</summary>
    event Action? Changed;

    /// <summary>
    /// Everything Studio knows, read in one read transaction. Throws <see cref="LibraryNotOpenException"/> while the library is
    /// not ready: "nothing is known" would show NSFW pictures in SFW mode.
    /// </summary>
    Task<GalleryKnowledge> GetAsync(CancellationToken ct = default);

    /// <summary>
    /// Sets the user's mark for these paths; null takes it back. One transaction: all of them or none. Raises
    /// <see cref="Changed"/> when something changed. Throws <see cref="LibraryNotOpenException"/> while the library is not ready.
    /// </summary>
    Task SetMarkAsync(IReadOnlyCollection<string> paths, bool? isNsfw, CancellationToken ct = default);

    /// <summary>
    /// The tags of the rating that is stored for the path, strongest first; empty when there is none. Throws
    /// <see cref="LibraryNotOpenException"/> while the library is not ready.
    /// </summary>
    Task<IReadOnlyList<GalleryTag>> GetTagsAsync(string path, CancellationToken ct = default);

    /// <summary>
    /// The tags of every rating that was stored after the one with this number, 0 for all of them, read in one read transaction (#83). A file
    /// that was rated again has a new, higher number, so it comes again with its new tags. Throws <see cref="LibraryNotOpenException"/> while
    /// the library is not ready.
    /// </summary>
    Task<GalleryTagsRead> GetTagsAfterAsync(int afterCheckId, CancellationToken ct = default);

    /// <summary>
    /// Saves what Studio's tagger found (#82): each path's rating and tags take the place of those that were there. One transaction: all
    /// of them or none. They are ratings of still pictures: the tagger is shown no others (#101). The user's marks are
    /// never touched. Raises <see cref="Changed"/> once. Throws <see cref="LibraryNotOpenException"/> while the library is not ready.
    /// </summary>
    Task SaveChecksAsync(IReadOnlyCollection<PictureCheck> checks, CancellationToken ct = default);

    /// <summary>
    /// Notes which rated pictures are still (#101): only on a rating of that very size and time, and only where nobody has noted it yet. The
    /// rating, its tags and its number stay as they are, and so do the user's marks. One transaction: all of them or none. Raises
    /// <see cref="Changed"/> once, and only when something was noted. Throws <see cref="LibraryNotOpenException"/> while the library is not ready.
    /// </summary>
    Task SetStillAsync(IReadOnlyCollection<StillFound> found, CancellationToken ct = default);

    /// <summary>
    /// Which ratings nobody has looked at (#101), in two numbers and one question that reads no rating: for whoever only has to know whether they are
    /// still the same. Throws <see cref="LibraryNotOpenException"/> while the library is not ready.
    /// </summary>
    Task<RatingsNotLookedAt> GetNotLookedAtAsync(CancellationToken ct = default);
}

/// <inheritdoc />
internal sealed class GalleryMarks(IDbContextFactory<StudioDbContext> factory, IStudioDatabase database, UserWrites userWrites) : IGalleryMarks
{
    // Per question to the database: far below the number of values SQLite takes in one statement.
    private const int PathsAtOnce = 500;

    public event Action? Changed;

    /// <summary>For the import, which writes the same tables.</summary>
    internal void RaiseChanged() => StudioDatabase.Raise(Changed);

    public async Task<GalleryKnowledge> GetAsync(CancellationToken ct = default)
    {
        LibraryNotOpenException.ThrowUnlessReady(database);

        await using var context = await factory.CreateDbContextAsync(ct);
        await using var read = await LoraCards.BeginReadAsync(context, ct);

        // Keyed as the pages compare paths. The unique keys of the tables make a second row for a path impossible; a file
        // somebody edited by hand must still not break the page.
        var checks = new Dictionary<string, GalleryCheck>(StringComparer.OrdinalIgnoreCase);
        await foreach (var c in context.GalleryChecks.AsNoTracking()
                           .Select(c => new { c.FilePath, c.RatingLabel, c.RatingScore, c.FileSize, c.FileLastWriteUtcTicks, c.IsStill })
                           .AsAsyncEnumerable().WithCancellation(ct))
        {
            checks.TryAdd(c.FilePath, new GalleryCheck(c.RatingLabel, c.RatingScore, c.FileSize, new DateTime(c.FileLastWriteUtcTicks, DateTimeKind.Utc), c.IsStill));
        }

        var marks = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        await foreach (var m in context.GalleryMarks.AsNoTracking().Select(m => new { m.FilePath, m.IsNsfw }).AsAsyncEnumerable().WithCancellation(ct))
            marks.TryAdd(m.FilePath, m.IsNsfw);

        return new GalleryKnowledge(checks, marks);
    }

    public async Task SetMarkAsync(IReadOnlyCollection<string> paths, bool? isNsfw, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        LibraryNotOpenException.ThrowUnlessReady(database);
        if (paths.Count == 0) return;

        var asked = new Dictionary<string, string>(paths.Count, StringComparer.Ordinal);
        foreach (var path in paths) asked.TryAdd(GalleryPathKey.Of(path), path);

        // An import that runs lets this write go before its next batch.
        using (userWrites.Begin())
        await using (var context = await factory.CreateDbContextAsync(ct))
        // Takes the write lock at once, so what is read below is still true when it is written.
        await using (var transaction = await context.Database.BeginTransactionAsync(ct))
        {
            var known = new Dictionary<string, GalleryFileMark>(StringComparer.Ordinal);
            foreach (var keys in asked.Keys.Chunk(PathsAtOnce))
            {
                foreach (var mark in await context.GalleryMarks.Where(m => keys.Contains(m.PathKey)).ToListAsync(ct))
                    known.Add(mark.PathKey, mark);
            }

            var now = DateTimeOffset.UtcNow;
            var added = new List<GalleryFileMark>();
            var changed = 0;
            foreach (var (key, path) in asked)
            {
                var mark = known.GetValueOrDefault(key);
                if (mark?.IsNsfw == isNsfw) continue;

                changed++;
                if (isNsfw is not { } value)
                {
                    context.GalleryMarks.Remove(mark!);
                }
                else if (mark is null)
                {
                    added.Add(new GalleryFileMark { PathKey = key, FilePath = path, IsNsfw = value, MarkedAt = now });
                }
                else
                {
                    (mark.IsNsfw, mark.MarkedAt) = (value, now);
                }
            }

            if (changed == 0) return;

            context.GalleryMarks.AddRange(added);
            await context.SaveChangesAsync(ct);

            // Not cancellable: once it runs, the marks are saved, and the caller hears of it.
            await transaction.CommitAsync(CancellationToken.None);
        }

        RaiseChanged();
    }

    public async Task<IReadOnlyList<GalleryTag>> GetTagsAsync(string path, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        LibraryNotOpenException.ThrowUnlessReady(database);

        var key = GalleryPathKey.Of(path);
        await using var context = await factory.CreateDbContextAsync(ct);
        return await context.GalleryCheckTags
            .AsNoTracking()
            .Where(t => t.Check!.PathKey == key)
            .OrderByDescending(t => t.Confidence).ThenBy(t => t.Tag!.Name)
            .Select(t => new GalleryTag(t.Tag!.Name, t.Confidence))
            .ToListAsync(ct);
    }

    public async Task<GalleryTagsRead> GetTagsAfterAsync(int afterCheckId, CancellationToken ct = default)
    {
        LibraryNotOpenException.ThrowUnlessReady(database);

        await using var context = await factory.CreateDbContextAsync(ct);
        await using var read = await LoraCards.BeginReadAsync(context, ct);

        // SQLite has one writer at a time, and the numbers rise (AUTOINCREMENT): what is not in this snapshot gets a higher one.
        var checks = await context.GalleryChecks.AsNoTracking().Where(c => c.Id > afterCheckId).OrderBy(c => c.Id)
            .Select(c => new { c.Id, c.FilePath, c.FileSize, c.FileLastWriteUtcTicks }).ToListAsync(ct);
        if (checks.Count == 0) return new GalleryTagsRead([], new Dictionary<int, string>(), afterCheckId);

        // In the order of the key, so the tags of one rating are together and ascending.
        var files = new List<GalleryTaggedFile>(checks.Count);
        var tags = new List<int>();
        await foreach (var t in context.GalleryCheckTags.AsNoTracking().Where(t => t.CheckId > afterCheckId).OrderBy(t => t.CheckId).ThenBy(t => t.TagId)
                           .Select(t => new { t.CheckId, t.TagId }).AsAsyncEnumerable().WithCancellation(ct))
        {
            while (files.Count < checks.Count && checks[files.Count].Id < t.CheckId) Finish();

            // One without its rating is only in a file somebody edited by hand.
            if (files.Count < checks.Count && checks[files.Count].Id == t.CheckId) tags.Add(t.TagId);
        }

        while (files.Count < checks.Count) Finish();
        return new GalleryTagsRead(files, await context.GalleryTags.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name, ct), checks[^1].Id);

        void Finish()
        {
            var check = checks[files.Count];
            files.Add(new GalleryTaggedFile(check.FilePath, check.FileSize, new DateTime(check.FileLastWriteUtcTicks, DateTimeKind.Utc), [.. tags]));
            tags.Clear();
        }
    }

    public async Task SaveChecksAsync(IReadOnlyCollection<PictureCheck> checks, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(checks);
        LibraryNotOpenException.ThrowUnlessReady(database);
        if (checks.Count == 0) return;

        // The last one of a path counts.
        var asked = new Dictionary<string, PictureCheck>(checks.Count, StringComparer.Ordinal);
        foreach (var check in checks) asked[GalleryPathKey.Of(check.Path)] = check;

        // A mark the user has just set goes first, and an import that runs lets both go before its next batch.
        await userWrites.LetThemGoFirstAsync(ct);
        using (userWrites.Begin())
        {
            try
            {
                await ReplaceChecksAsync(asked, ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: SqliteConstraint })
            {
                // Another writer added one of the words meanwhile. It is read this time. A second refusal is the caller's.
                await ReplaceChecksAsync(asked, ct);
            }
        }

        RaiseChanged();
    }

    public async Task<RatingsNotLookedAt> GetNotLookedAtAsync(CancellationToken ct = default)
    {
        LibraryNotOpenException.ThrowUnlessReady(database);

        // Without such a rating there is no group, and both numbers are 0.
        await using var context = await factory.CreateDbContextAsync(ct);
        return await context.GalleryChecks.AsNoTracking().Where(c => c.IsStill == null)
            .GroupBy(_ => 1).Select(g => new RatingsNotLookedAt(g.Count(), g.Max(c => c.Id)))
            .SingleOrDefaultAsync(ct);
    }

    private const int SqliteConstraint = 19;

    private async Task ReplaceChecksAsync(Dictionary<string, PictureCheck> asked, CancellationToken ct)
    {
        await using var context = await factory.CreateDbContextAsync(ct);

        // Takes the write lock at once: the words read below are all there are until this is saved.
        await using var transaction = await context.Database.BeginTransactionAsync(ct);

        var words = new Dictionary<string, GalleryTagName>(StringComparer.Ordinal);
        foreach (var names in asked.Values.SelectMany(c => c.Said.Tags).Select(t => t.Name).Distinct(StringComparer.Ordinal).Chunk(PathsAtOnce))
        {
            foreach (var word in await context.GalleryTags.Where(t => names.Contains(t.Name)).ToListAsync(ct))
                words.Add(word.Name, word);
        }

        // Their tags go with them.
        foreach (var keys in asked.Keys.Chunk(PathsAtOnce))
            await context.GalleryChecks.Where(c => keys.Contains(c.PathKey)).ExecuteDeleteAsync(ct);

        var now = DateTimeOffset.UtcNow;
        foreach (var (key, check) in asked)
        {
            var row = new GalleryFileCheck
            {
                PathKey = key,
                FilePath = check.Path,
                FileSize = check.FileSize,
                FileLastWriteUtcTicks = check.FileLastWriteUtc.Ticks,
                RatingLabel = check.Said.RatingLabel,
                RatingScore = check.Said.RatingScore,

                // The run has just seen it, before the tagger did.
                IsStill = true,
                CheckedAt = now,
                Source = GalleryFileCheck.FromStudio,
            };
            foreach (var tag in check.Said.Tags.DistinctBy(t => t.Name, StringComparer.Ordinal))
            {
                if (!words.TryGetValue(tag.Name, out var word)) words[tag.Name] = word = new GalleryTagName { Name = tag.Name };
                row.Tags.Add(new GalleryFileCheckTag { Tag = word, Confidence = tag.Confidence });
            }

            context.GalleryChecks.Add(row);
        }

        await context.SaveChangesAsync(ct);

        // Not cancellable: once it runs, the checks are saved, and the caller hears of it.
        await transaction.CommitAsync(CancellationToken.None);
    }

    public async Task SetStillAsync(IReadOnlyCollection<StillFound> found, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(found);
        LibraryNotOpenException.ThrowUnlessReady(database);
        if (found.Count == 0) return;

        // The last one of a path counts.
        var asked = new Dictionary<string, StillFound>(found.Count, StringComparer.Ordinal);
        foreach (var one in found) asked[GalleryPathKey.Of(one.Path)] = one;

        // As a batch of checks: a mark the user has just set goes first, and an import that runs lets both go before its next batch.
        await userWrites.LetThemGoFirstAsync(ct);
        using (userWrites.Begin())
        await using (var context = await factory.CreateDbContextAsync(ct))
        // Takes the write lock at once: a rating that is replaced after this is asked is replaced after this is written, too.
        await using (var transaction = await context.Database.BeginTransactionAsync(ct))
        {
            var isChanged = false;
            foreach (var keys in asked.Keys.Chunk(PathsAtOnce))
            {
                foreach (var row in await context.GalleryChecks.Where(c => keys.Contains(c.PathKey) && c.IsStill == null).ToListAsync(ct))
                {
                    var one = asked[row.PathKey];
                    if (row.FileSize != one.FileSize || row.FileLastWriteUtcTicks != one.FileLastWriteUtc.Ticks) continue;

                    // The row itself, never a new one: by its number the filter by tags knows what it has read (#83).
                    row.IsStill = one.IsStill;
                    isChanged = true;
                }
            }

            if (!isChanged) return;

            await context.SaveChangesAsync(ct);

            // Not cancellable: once it runs, it is saved, and the caller hears of it.
            await transaction.CommitAsync(CancellationToken.None);
        }

        RaiseChanged();
    }
}
