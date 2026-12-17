namespace DiffusionNexus.Studio.Core.Library;

/// <summary>
/// The subfolder a downloaded LoRA goes into (#42): <c>{root}\{base model}\{category}</c>, each part only when its tick
/// is on. A port of the old app's <c>LoraPathBuilder</c> (folder name, placeholder base model, unresolved category and
/// the five-argument <c>BuildTargetDirectory</c>), so a download lands where the old app's would and its LoRA Sorter
/// leaves it there.
/// </summary>
public static class LoraFolderRule
{
    /// <summary>The folder for a LoRA whose base model is not known.</summary>
    public const string UnknownFolderName = "Unknown";

    /// <summary>
    /// A folder name from a base model or a category: characters a file name may not hold become <c>_</c>, trailing dots
    /// and blanks are cut (Windows drops them), and a name left empty is <c>_</c>.
    /// </summary>
    public static string SanitizeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string([.. name.Select(c => invalid.Contains(c) ? '_' : c)]).TrimEnd('.', ' ');
        return sanitized.Length == 0 ? "_" : sanitized;
    }

    /// <summary>
    /// The folder a LoRA goes into under <paramref name="root"/>. With <paramref name="byBaseModel"/> on, a base model
    /// that is no answer (none, blank, "???") still gets the <see cref="UnknownFolderName"/> folder: the base model is the
    /// top level and needs one. A category that is none, blank or "Unknown" adds no folder, as in the old app's
    /// downloader: otherwise its sorter and its downloader moved such files up and down a level for ever.
    /// </summary>
    public static string TargetDirectory(string root, string? baseModel, string? category, bool byBaseModel, bool byCategory)
    {
        var path = root;
        if (byBaseModel)
            path = Path.Combine(path, IsPlaceholderBaseModel(baseModel) ? UnknownFolderName : SanitizeFolderName(baseModel!));

        if (byCategory && !IsUnresolvedCategory(category))
            path = Path.Combine(path, SanitizeFolderName(category!));

        return path;
    }

    /// <summary>The old app's placeholder: no base model, a blank one, or its "???" for "not known yet".</summary>
    internal static bool IsPlaceholderBaseModel(string? baseModel) => string.IsNullOrWhiteSpace(baseModel) || baseModel == "???";

    /// <summary>No category, a blank one, or the Unknown bucket's name: no category folder.</summary>
    internal static bool IsUnresolvedCategory(string? category) =>
        string.IsNullOrWhiteSpace(category) || string.Equals(category.Trim(), UnknownFolderName, StringComparison.OrdinalIgnoreCase);
}
