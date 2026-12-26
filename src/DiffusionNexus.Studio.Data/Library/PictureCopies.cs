using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;

namespace DiffusionNexus.Studio.Data.Library;

/// <summary>
/// The copies of the cards' pictures (#51): files in the thumbnail folder, named by their picture's row, as the import stores the old app's. Which
/// pictures lack one, keeping one, and noting that there will be none. Who fetches them is not known here.
/// </summary>
/// <remarks>
/// Between the list and the write a cleanup may remove the row, and a library started over may give its id to another picture. So a write names the
/// row by its id and its address, and only while it has no copy.
/// </remarks>
internal static class PictureCopies
{
    /// <summary>What the column of the failure holds.</summary>
    private const int FailureLength = 30;

    /// <summary>
    /// Of the given pictures the ones to fetch: no copy, a web address, and no noted failure that is still to be left alone
    /// (<see cref="PictureCopyFailure.RetryAfter"/>). First the ones without a noted failure, newest row first; after them the ones that are due
    /// again, the oldest try first. So a picture that fails every time keeps nothing behind it.
    /// </summary>
    /// <param name="pictureIds">The pictures the cards show; one that is named twice is listed once.</param>
    public static async Task<IReadOnlyList<PictureWithoutCopy>> ListAsync(
        IDbContextFactory<StudioDbContext> factory, IEnumerable<int> pictureIds, CancellationToken ct)
    {
        int[] ids = [.. pictureIds.Distinct()];
        if (ids.Length == 0)
            return [];

        await using var context = await factory.CreateDbContextAsync(ct);
        var rows = await context.ModelImages
            .AsNoTracking()
            .Where(i => EF.Parameter(ids).Contains(i.Id) && i.ThumbnailFile == null)
            .Select(i => new { i.Id, i.Url, i.MediaType, i.ThumbnailFailure, i.ThumbnailAttemptedAt })
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;
        return rows
            .Where(r => LoraNsfwRules.IsWebImage(r.Url)
                && (r.ThumbnailFailure is null || IsDue(r.ThumbnailAttemptedAt, r.ThumbnailFailure, now)))
            .OrderBy(r => r.ThumbnailFailure is not null)
            .ThenBy(r => r.ThumbnailFailure is null ? DateTimeOffset.MinValue : r.ThumbnailAttemptedAt ?? DateTimeOffset.MinValue)
            .ThenByDescending(r => r.Id)
            .Select(r => new PictureWithoutCopy(r.Id, r.Url, MediaKinds.IsVideoLike(r.MediaType, r.Url), FailedBefore: r.ThumbnailFailure is not null))
            .ToList();
    }

    /// <summary>A date in the future is no date: the PC's clock was ahead when it was noted.</summary>
    private static bool IsDue(DateTimeOffset? tried, string failure, DateTimeOffset now) =>
        tried is not { } at || at > now || now - at >= PictureCopyFailure.RetryAfter(failure);

    /// <summary>The file first, then the row that names it. False, and no file left, when there is no such row any more.</summary>
    public static async Task<bool> SaveAsync(
        IDbContextFactory<StudioDbContext> factory, string folder, PictureWithoutCopy picture, ReadOnlyMemory<byte> bytes, PreviewPictureType type,
        CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        var name = $"{Guid.NewGuid():N}.{type.Extension}";
        var path = Path.Combine(folder, name);
        var isNamed = false;
        try
        {
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0, useAsync: true))
            {
                await file.WriteAsync(bytes, ct);

                // On the disk before the row is: after a power cut no row names an empty file.
                file.Flush(flushToDisk: true);
            }

            await using var context = await factory.CreateDbContextAsync(ct);

            // Not cancellable: a cancel that comes back after the row was written would delete the file it names.
            isNamed = await WithoutCopy(context, picture).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.ThumbnailFile, name)
                .SetProperty(i => i.ThumbnailMimeType, type.MimeType)
                .SetProperty(i => i.ThumbnailAttemptedAt, (DateTimeOffset?)DateTimeOffset.UtcNow)
                .SetProperty(i => i.ThumbnailFailure, (string?)null), CancellationToken.None) > 0;
            return isNamed;
        }
        finally
        {
            if (!isNamed)
                Delete(path);
        }
    }

    public static async Task NoteFailedAsync(
        IDbContextFactory<StudioDbContext> factory, PictureWithoutCopy picture, string failure, CancellationToken ct)
    {
        var word = failure[..Math.Min(failure.Length, FailureLength)];

        await using var context = await factory.CreateDbContextAsync(ct);
        await WithoutCopy(context, picture).ExecuteUpdateAsync(s => s
            .SetProperty(i => i.ThumbnailAttemptedAt, (DateTimeOffset?)DateTimeOffset.UtcNow)
            .SetProperty(i => i.ThumbnailFailure, word), ct);
    }

    /// <summary>The row of that very picture, while it has no copy.</summary>
    private static IQueryable<ModelImage> WithoutCopy(StudioDbContext context, PictureWithoutCopy picture)
    {
        var (id, url) = (picture.PictureId, picture.Url);
        return context.ModelImages.Where(i => i.Id == id && i.Url == url && i.ThumbnailFile == null);
    }

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No row names it: it costs only disk space.
        }
    }
}
