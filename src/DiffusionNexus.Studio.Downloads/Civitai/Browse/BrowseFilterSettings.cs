using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Downloads.Civitai.Browse;

/// <summary>
/// The saved filter as the settings file holds it (<see cref="BrowseFilterSetting"/>, words) and back. The words are the
/// enums' names, so a saved filter reads in every later build that keeps them.
/// </summary>
public static class BrowseFilterSettings
{
    public static BrowseFilterSetting ToSetting(BrowseFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return new BrowseFilterSetting(
            filter.Types.ToString(),
            [.. filter.BaseModels],
            filter.Sort.ToString(),
            filter.Period.ToString(),
            filter.ShowInstalled,
            filter.ShowEarlyAccess,
            filter.ShowPaid);
    }

    /// <summary>
    /// The filter, or null for none saved. An unknown type, sort or period word makes the whole saved filter unusable:
    /// half of it would search for something nobody saved. A base model Civitai no longer lists is kept.
    /// </summary>
    public static BrowseFilter? FromSetting(BrowseFilterSetting? setting)
    {
        if (setting is null) return null;
        if (!TryWord<BrowseTypes>(setting.Types, out var types)
            || !TryWord<BrowseSort>(setting.Sort, out var sort)
            || !TryWord<CivitaiPeriod>(setting.Period, out var period))
        {
            return null;
        }

        return new BrowseFilter(types, [.. setting.BaseModels], sort, period, setting.ShowInstalled, setting.ShowEarlyAccess, setting.ShowPaid);
    }

    // Exact names only: Enum.TryParse would also take "1" or "Newest, HighestRated" and turn them into a value.
    private static bool TryWord<T>(string word, out T value) where T : struct, Enum
    {
        value = default;
        if (!Enum.GetNames<T>().Contains(word, StringComparer.Ordinal)) return false;
        value = Enum.Parse<T>(word);
        return true;
    }
}
