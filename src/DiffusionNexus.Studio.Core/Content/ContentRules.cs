namespace DiffusionNexus.Studio.Core.Content;

/// <summary>What a list shows, and how many items the mode hid from it.</summary>
public sealed record VisibleSet<T>(IReadOnlyList<T> Items, int HiddenCount);

/// <summary>
/// The one rule for "visible or not". Every list, search and viewer in Studio filters through it; a
/// module only says what NSFW means for its own items, never what to do with them. SFW hides, it
/// never blurs: a hidden item can then not be selected, sent or opened either.
/// </summary>
public static class ContentRules
{
    public static bool IsVisible(bool isNsfw, ContentMode mode) => mode == ContentMode.Nsfw || !isNsfw;

    /// <summary>The visible items in their original order, and the count of hidden ones for the page's note.</summary>
    public static VisibleSet<T> Filter<T>(IEnumerable<T> items, Func<T, bool> isNsfw, ContentMode mode)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(isNsfw);

        var visible = new List<T>();
        var hidden = 0;
        foreach (var item in items)
        {
            if (IsVisible(isNsfw(item), mode)) visible.Add(item);
            else hidden++;
        }

        return new VisibleSet<T>(visible, hidden);
    }
}
