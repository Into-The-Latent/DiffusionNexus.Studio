namespace DiffusionNexus.Studio.Downloads.Civitai;

/// <summary>
/// A page's category from its tags, ported from the old app's <c>SorterCategoryResolver</c> (the one helper its sorter and
/// its downloader share, so a sorted library and a fresh download land in the same folder): the first tag that names a
/// category (spaces to underscores, case ignored), as a folder name; null when no tag does.
/// </summary>
public static class CivitaiCategories
{
    // The old app's CivitaiCategory names, which are its folder names (BaseModel's is "Base Model").
    private static readonly string[] Names =
    [
        "Character", "Style", "Celebrity", "Concept", "Clothing", "BaseModel", "Poses", "Background", "Tool", "Buildings",
        "Vehicle", "Objects", "Animal", "Assets", "Action",
    ];

    public static string? InferFolderName(IEnumerable<string?> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        foreach (var tag in tags)
        {
            if (string.IsNullOrWhiteSpace(tag))
                continue;

            // Enum.TryParse would also take "5" or "character,style": a tag that does not start with a letter or holds a
            // comma is no category (the old resolver's guard). Exact names only, case ignored.
            var normalized = tag.Replace(" ", "_").Trim();
            if (normalized.Length == 0 || !char.IsLetter(normalized[0]) || normalized.Contains(','))
                continue;

            var name = Names.FirstOrDefault(n => string.Equals(n, normalized, StringComparison.OrdinalIgnoreCase));
            if (name is not null)
                return name == "BaseModel" ? "Base Model" : name;
        }

        return null;
    }
}
