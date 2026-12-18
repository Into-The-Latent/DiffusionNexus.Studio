using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Downloads.Civitai.Browse;

/// <summary>
/// A loaded model as its card shows it. The flags are those of its newest version, judged by the offers' rule
/// (<see cref="CivitaiOffers.StateOf"/>), so a badge, a tick and the dialog never disagree. Early access and Paid are
/// disjoint: a version paid for good is Paid only.
/// </summary>
/// <param name="IsLinked">The model came from a pasted link or id ("Your link").</param>
public sealed record BrowseResult(CivitaiModel Model, bool IsNsfw, bool IsInstalled, bool IsEarlyAccess, bool IsPaid, bool IsLinked);

/// <param name="Loaded">Every model the search loaded.</param>
/// <param name="HiddenByFilter">Hidden by the three ticks and not by SFW mode: exactly what "Show them" brings back.</param>
/// <param name="HiddenBySfw">Hidden by SFW mode, whatever the ticks say.</param>
/// <param name="Unreadable">Models Civitai sent in a shape that could not be read.</param>
public sealed record BrowseCounts(int Loaded, int HiddenByFilter, int HiddenBySfw, int Unreadable);

/// <summary>What the page shows of a search.</summary>
/// <param name="Note">For a text search, what Civitai does with the filters then; null otherwise.</param>
public sealed record BrowseView(IReadOnlyList<BrowseResult> Visible, BrowseCounts Counts, bool HasMore, bool IsLinkLookup, string? Problem, string? Note = null);

/// <summary>What the filter's ticks and the content mode hide, with the numbers the page says.</summary>
public static class BrowseVisibility
{
    /// <summary>
    /// Civitai ignores <c>sort</c>, <c>period</c> and <c>baseModels</c> as soon as <c>query</c> is set (see
    /// <see cref="BrowseSorter"/>); the sort is applied here, the other two cannot be.
    /// </summary>
    public const string TextNote = "With a search text Civitai ignores the period and the base models; the sort order is applied here.";

    private static readonly IReadOnlySet<string> NothingQueued = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>A model as its card shows it.</summary>
    public static BrowseResult Judge(CivitaiModel model, InstalledLoras installed, bool isLinked)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(installed);

        var state = CivitaiOffers.NewestFirst(model).FirstOrDefault() is { } newest
            ? CivitaiOffers.StateOf(newest, installed, NothingQueued)
            : OfferState.NoFile;

        return new BrowseResult(
            model,
            CivitaiNsfw.IsCardNsfw(model),
            state == OfferState.Installed,
            state == OfferState.EarlyAccess,
            state == OfferState.Paid,
            isLinked);
    }

    /// <summary>Hidden by one of the ticks. A linked model never is: the user pasted it to see it, installed or not.</summary>
    public static bool IsHiddenByFilter(BrowseResult result, BrowseFilter filter) =>
        !result.IsLinked
        && ((!filter.ShowInstalled && result.IsInstalled)
            || (!filter.ShowEarlyAccess && result.IsEarlyAccess)
            || (!filter.ShowPaid && result.IsPaid));

    /// <summary>Whether its card is shown; the content mode applies to a linked model too.</summary>
    public static bool IsShown(BrowseResult result, BrowseFilter filter, ContentMode mode) =>
        ContentRules.IsVisible(result.IsNsfw, mode) && !IsHiddenByFilter(result, filter);

    public static BrowseView View(
        IReadOnlyList<CivitaiModel> models,
        BrowseFilter filter,
        ContentMode mode,
        InstalledLoras installed,
        bool hasMore,
        bool isLink,
        int unreadable,
        string? problem,
        string? text = null)
    {
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(filter);

        var visible = new List<BrowseResult>(models.Count);
        int hiddenByFilter = 0, hiddenBySfw = 0;
        foreach (var model in models)
        {
            var result = Judge(model, installed, isLink);
            if (!ContentRules.IsVisible(result.IsNsfw, mode)) hiddenBySfw++;
            else if (IsHiddenByFilter(result, filter)) hiddenByFilter++;
            else visible.Add(result);
        }

        return new BrowseView(
            visible,
            new BrowseCounts(models.Count, hiddenByFilter, hiddenBySfw, unreadable),
            hasMore,
            isLink,
            problem,
            !isLink && !string.IsNullOrWhiteSpace(text) ? TextNote : null);
    }
}
