namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>The one match rule of the search box's list and the Datasets page, so their numbers agree.</summary>
public static class DatasetSearch
{
    /// <summary>The text is in the dataset's name or in the description of a version the content mode shows.</summary>
    public static bool Matches(Dataset dataset, IReadOnlyList<DatasetVersion> visible, string text)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(visible);
        ArgumentNullException.ThrowIfNull(text);

        return MatchesName(dataset, text) || visible.Any(v => v.Description.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Matches by name come first in the search box's list.</summary>
    public static bool MatchesName(Dataset dataset, string text)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(text);

        return dataset.Name.Contains(text, StringComparison.OrdinalIgnoreCase);
    }
}
