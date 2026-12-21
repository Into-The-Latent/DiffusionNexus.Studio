using DiffusionNexus.Studio.Civitai.Models;

namespace DiffusionNexus.Studio.Downloads.Civitai.Browse;

/// <summary>
/// The sort applied here for a text search. The REST API silently ignores <c>sort=</c> whenever <c>query=</c> is present
/// (results arrive in Meilisearch relevance order), and the tag query's models are merged in at the end, so the loaded
/// models are re-sorted with the data each one already carries. A port of the old app's <c>CivitaiSearchResultSorter</c>.
/// </summary>
public static class BrowseSorter
{
    /// <summary>
    /// Ties keep the incoming (relevance) order: OrderByDescending is a stable sort.
    /// </summary>
    public static IReadOnlyList<CivitaiModel> Sort(IEnumerable<CivitaiModel> models, BrowseSort sort) => sort switch
    {
        BrowseSort.MostDownloaded => [.. models.OrderByDescending(m => m.Stats?.DownloadCount ?? 0)],
        BrowseSort.HighestRated => [.. models.OrderByDescending(m => m.Stats?.ThumbsUpCount ?? 0)],
        _ => [.. models.OrderByDescending(LatestPublishedAt)],
    };

    /// <summary>The newest of all its versions, not the first listed; a model without any date sorts last.</summary>
    private static DateTimeOffset LatestPublishedAt(CivitaiModel model)
    {
        var latest = DateTimeOffset.MinValue;
        foreach (var version in model.ModelVersions)
        {
            if (version.PublishedAt is { } published && published > latest) latest = published;
        }

        return latest;
    }
}
