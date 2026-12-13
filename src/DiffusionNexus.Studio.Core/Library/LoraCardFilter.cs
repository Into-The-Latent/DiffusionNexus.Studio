namespace DiffusionNexus.Studio.Core.Library;

/// <summary>The LoRA Viewer's sort orders.</summary>
public enum LoraSort
{
    /// <summary>Name A–Z, case ignored. The default.</summary>
    NameAsc,

    /// <summary>Newest <see cref="LoraCard.AddedAt"/> first.</summary>
    RecentlyAdded,

    /// <summary>Newest <see cref="LoraCard.PublishedAt"/> first; cards never published last.</summary>
    RecentlyPublished,
}

/// <summary>
/// The LoRA Viewer's search, base-model filter and sort. Pure, so it is tested without a page. It runs on the cards
/// the page already passed through <c>ContentRules</c>, so a hidden card never reaches it.
/// </summary>
public static class LoraCardFilter
{
    /// <summary>The base model of a version Civitai did not name; the Data project's card rule writes this one.</summary>
    public const string UnknownBaseModel = "Unknown";

    /// <summary>
    /// The cards that match <paramref name="query"/> (name, any trigger word or file name, case ignored) and have any of
    /// <paramref name="baseModels"/> (an empty set means all), in <paramref name="sort"/> order.
    /// </summary>
    public static IReadOnlyList<LoraCard> Apply(IEnumerable<LoraCard> cards, string? query, IReadOnlySet<string> baseModels, LoraSort sort)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(baseModels);

        var matching = cards.Where(c =>
            Matches(c, query)
            && (baseModels.Count == 0 || BaseModels(c).Any(baseModels.Contains)));

        // The name, then the key, after every sort: equal values must not swap places from one render to the next.
        var sorted = sort switch
        {
            LoraSort.RecentlyAdded => matching.OrderByDescending(c => c.AddedAt).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase),
            LoraSort.RecentlyPublished => matching
                .OrderByDescending(c => c.PublishedAt.HasValue)
                .ThenByDescending(c => c.PublishedAt)
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase),
            _ => matching.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase),
        };

        return [.. sorted.ThenBy(c => c.Key, StringComparer.Ordinal)];
    }

    /// <summary>The distinct base models of the cards, sorted with case ignored, <see cref="UnknownBaseModel"/> last.</summary>
    public static IReadOnlyList<string> BaseModelsOf(IEnumerable<LoraCard> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);

        return
        [
            .. cards.SelectMany(BaseModels)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(b => b == UnknownBaseModel)
                .ThenBy(b => b, StringComparer.OrdinalIgnoreCase)
                .ThenBy(b => b, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// Whether the text finds the card: in its name, any trigger word or its file name, case and surrounding spaces
    /// ignored. A blank text finds every card. The one rule for the page and for the search box's list (#29).
    /// </summary>
    public static bool Matches(LoraCard card, string? text)
    {
        ArgumentNullException.ThrowIfNull(card);

        var wanted = text.AsSpan().Trim();
        if (Contains(card.Name, wanted) || Contains(card.FileName, wanted))
            return true;

        foreach (var word in card.TriggerWords)
        {
            if (Contains(word, wanted))
                return true;
        }

        return false;
    }

    /// <summary>Whether the text is in the card's name: those matches come first in the search box's list.</summary>
    public static bool MatchesName(LoraCard card, string? text)
    {
        ArgumentNullException.ThrowIfNull(card);
        return Contains(card.Name, text.AsSpan().Trim());
    }

    private static bool Contains(string where, ReadOnlySpan<char> wanted) =>
        where.AsSpan().Contains(wanted, StringComparison.OrdinalIgnoreCase);

    // The card rule never leaves the list empty; if one ever is, it is still a card of an unnamed base model.
    private static IReadOnlyList<string> BaseModels(LoraCard card) =>
        card.BaseModels.Count > 0 ? card.BaseModels : [UnknownBaseModel];
}
