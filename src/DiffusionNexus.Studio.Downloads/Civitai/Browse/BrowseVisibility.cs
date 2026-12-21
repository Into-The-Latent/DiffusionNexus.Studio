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
public sealed record BrowseResult(CivitaiModel Model, bool IsNsfw, bool IsInstalled, bool IsEarlyAccess, bool IsPaid, bool IsLinked)
{
    /// <summary>
    /// The model came from a pasted Civitai address, not from a typed bare number (review round 2 of #63): only then does SFW
    /// mode show it though it is NSFW (<see cref="BrowseVisibility.IsShownThoughNsfw"/>). A bare number is looked up as a
    /// model id and as a version id, so it can find a model nobody asked for.
    /// </summary>
    public bool IsPastedAddress { get; init; }
}

/// <param name="Loaded">Every model the search loaded.</param>
/// <param name="HiddenByFilter">Hidden by the three ticks and not by SFW mode: exactly what "Show them" brings back.</param>
/// <param name="HiddenBySfw">Hidden by SFW mode, whatever the ticks say; never a pasted address's model, which SFW mode shows (#63).</param>
/// <param name="Unreadable">Models Civitai sent in a shape that could not be read.</param>
public sealed record BrowseCounts(int Loaded, int HiddenByFilter, int HiddenBySfw, int Unreadable);

/// <summary>What the page shows of a search.</summary>
/// <param name="Note">For a text search, what Civitai does with the filters then; null otherwise.</param>
public sealed record BrowseView(IReadOnlyList<BrowseResult> Visible, BrowseCounts Counts, bool HasMore, bool IsLinkLookup, string? Problem, string? Note = null);

/// <summary>What the filter's ticks and the content mode hide, with the numbers the page says.</summary>
public static class BrowseVisibility
{
    /// <summary>
    /// With <c>query</c> set Civitai answers in relevance order (see <see cref="BrowseSorter"/>): the chosen sort is applied
    /// here, to what has loaded. (Review round 1: the plan's sentence said Civitai ignores the period and the base models;
    /// the measurement on <see cref="BrowseSearch.PageSize"/> shows it filters each page by base model.)
    /// </summary>
    public const string TextNote = "With a search text Civitai orders by relevance. The sort order you chose is applied here, to what has loaded.";

    /// <summary>
    /// Added when base models are ticked as well: Civitai filters each relevance page by base model afterwards, so a page
    /// can bring few results (<see cref="BrowseSearch.PageSize"/>).
    /// </summary>
    public const string BaseModelsNote = "Base models are filtered page by page, so a page can bring few results.";

    private static readonly IReadOnlySet<string> NothingQueued = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// A model as its card shows it; null for one that cannot be judged (a list the client should have made whole is null):
    /// such a model is not shown and is counted as unreadable, never a crash of the page. A checkpoint or a VAE (#46) is
    /// installed when <paramref name="finished"/> (the queue's finished jobs' keys) holds its newest version's own file, or
    /// the snapshot <paramref name="installed"/> holds it (review round 1).
    /// </summary>
    /// <param name="isPastedAddress">The link lookup is a Civitai address, not a bare number (review round 2 of #63); only with <paramref name="isLinked"/>.</param>
    public static BrowseResult? Judge(
        CivitaiModel model, InstalledLoras installed, bool isLinked, IReadOnlySet<string>? finished = null, bool isPastedAddress = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(installed);

        try
        {
            var state = CivitaiOffers.NewestFirst(model).FirstOrDefault() is { } newest
                ? CivitaiOffers.IsModelType(model.Type)
                    ? CivitaiOffers.ModelStateOf(model.Type, newest, installed, NothingQueued, finished ?? NothingQueued)
                    : CivitaiOffers.StateOf(newest, installed, NothingQueued)
                : OfferState.NoFile;

            return new BrowseResult(
                model,
                CivitaiNsfw.IsCardNsfw(model),
                state == OfferState.Installed,
                state == OfferState.EarlyAccess,
                state == OfferState.Paid,
                isLinked)
            {
                IsPastedAddress = isLinked && isPastedAddress,
            };
        }
        catch (Exception ex) when (ex is NullReferenceException or ArgumentNullException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Hidden by one of the ticks. A linked model never is: the user pasted it to see it, installed or not.</summary>
    public static bool IsHiddenByFilter(BrowseResult result, BrowseFilter filter) =>
        !result.IsLinked
        && ((!filter.ShowInstalled && result.IsInstalled)
            || (!filter.ShowEarlyAccess && result.IsEarlyAccess)
            || (!filter.ShowPaid && result.IsPaid));

    /// <summary>
    /// SFW mode shows it though it is NSFW: a model the user pasted the address of (#63, the owner on 2026-12-21: "The user
    /// should be in control of the app"); an address, never a bare number (review round 2). Its card shows the safe picture,
    /// else its picture blurred, and an "NSFW" badge. The one place for the exception: the card and the page ask it. A text
    /// search's and a bare number's NSFW models stay hidden and counted.
    /// </summary>
    public static bool IsShownThoughNsfw(BrowseResult result, ContentMode mode)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.IsPastedAddress && result.IsNsfw && mode == ContentMode.Sfw;
    }

    /// <summary>
    /// Whether its card is shown. The content mode hides an NSFW model in SFW mode, except one from a pasted address
    /// (<see cref="IsShownThoughNsfw"/>); the ticks never hide a linked one (a bare number's too).
    /// </summary>
    public static bool IsShown(BrowseResult? result, BrowseFilter filter, ContentMode mode) =>
        result is not null && !IsHiddenBySfw(result, mode) && !IsHiddenByFilter(result, filter);

    // What SFW mode really hides: never a pasted address's model, so "hidden by SFW mode" counts only what is not on screen.
    private static bool IsHiddenBySfw(BrowseResult result, ContentMode mode) =>
        !result.IsPastedAddress && !ContentRules.IsVisible(result.IsNsfw, mode);

    public static BrowseView View(
        IReadOnlyList<CivitaiModel> models,
        BrowseFilter filter,
        ContentMode mode,
        InstalledLoras installed,
        bool hasMore,
        bool isLink,
        int unreadable,
        string? problem,
        string? text = null,
        IReadOnlySet<string>? finished = null,
        bool isAddress = false)
    {
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(filter);

        var visible = new List<BrowseResult>(models.Count);
        int hiddenByFilter = 0, hiddenBySfw = 0, unjudged = 0;
        foreach (var model in models)
        {
            if (model is null || Judge(model, installed, isLink, finished, isAddress) is not { } result)
            {
                unjudged++;
                continue;
            }

            if (IsHiddenBySfw(result, mode)) hiddenBySfw++;
            else if (IsHiddenByFilter(result, filter)) hiddenByFilter++;
            else visible.Add(result);
        }

        return new BrowseView(
            visible,
            new BrowseCounts(models.Count, hiddenByFilter, hiddenBySfw, unreadable + unjudged),
            hasMore,
            isLink,
            problem,
            isLink || string.IsNullOrWhiteSpace(text) ? null
            : filter.BaseModels.Count > 0 ? $"{TextNote} {BaseModelsNote}"
            : TextNote);
    }
}
