using DiffusionNexus.Studio.Electron.Services;

namespace DiffusionNexus.Studio.Electron.Components.Layout;

/// <summary>One line of the search box's list that can be opened.</summary>
/// <param name="Entry">The match; null is the group's "Show all".</param>
public sealed record SearchRow(SearchGroup Group, SearchEntry? Entry)
{
    /// <summary>Whether both open the same thing: their group's number or picture may have changed in between.</summary>
    public bool IsSameAs(SearchRow other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Group.Kind == other.Group.Kind && Entry?.Href == other.Entry?.Href && Entry?.ItemKey == other.Entry?.ItemKey;
    }

    /// <summary>The rows in the order the arrow keys walk them.</summary>
    public static IReadOnlyList<SearchRow> Of(SearchResults results)
    {
        ArgumentNullException.ThrowIfNull(results);
        return [.. results.Groups.SelectMany(Of)];
    }

    public static IEnumerable<SearchRow> Of(SearchGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);

        foreach (var entry in group.Shown)
            yield return new SearchRow(group, entry);

        if (group.HasMore)
            yield return new SearchRow(group, null);
    }
}
