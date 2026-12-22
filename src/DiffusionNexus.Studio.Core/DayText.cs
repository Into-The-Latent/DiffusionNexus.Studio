using System.Globalization;

namespace DiffusionNexus.Studio.Core;

/// <summary>
/// A day as the pages write it, with the invariant culture whatever the PC's locale. Moved here from the Recipes page's
/// <c>RecipeDateGrouper</c> when the Gallery's day groups needed the same words (#76).
/// </summary>
public static class DayText
{
    public const string Today = "Today";

    public const string Yesterday = "Yesterday";

    /// <summary>"Dec 20" for a day of <paramref name="currentYear"/>, "Dec 20, 2025" for one of any other year.</summary>
    public static string Of(DateTime day, int currentYear) =>
        day.ToString(day.Year == currentYear ? "MMM d" : "MMM d, yyyy", CultureInfo.InvariantCulture);
}
