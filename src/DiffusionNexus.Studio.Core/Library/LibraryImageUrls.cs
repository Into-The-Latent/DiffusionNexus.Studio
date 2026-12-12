using System.Globalization;

namespace DiffusionNexus.Studio.Core.Library;

/// <summary>
/// The one place that builds the URLs of library pictures: <c>library/images/{id}?size=thumb|full&amp;v={version}</c>.
/// The endpoint's route is built from <see cref="BasePath"/> and reads the query names below, so the two cannot drift.
/// </summary>
/// <remarks>
/// The version token (<see cref="LoraCard.PictureVersion"/>, <see cref="LoraPictureDetail.Version"/>) is what makes a URL
/// name one picture for good: a library started over counts its picture ids from 1 again, and the browser keeps its
/// cache across restarts. Only an answer whose token matches the row is cached for good.
/// </remarks>
public static class LibraryImageUrls
{
    /// <summary>The endpoint's path without the id, relative to the app's base.</summary>
    public const string BasePath = "library/images";

    /// <summary>The query name of the size: <see cref="ThumbSize"/> or <see cref="FullSize"/>.</summary>
    public const string SizeQuery = "size";

    /// <summary>The query name of the version token.</summary>
    public const string VersionQuery = "v";

    public const string ThumbSize = "thumb";

    public const string FullSize = "full";

    /// <summary>The thumbnail of a picture; without a version (null) the answer is never cached for good.</summary>
    public static string Thumb(int id, string? version) => Build(id, ThumbSize, version);

    /// <summary>The full picture, for the image viewer.</summary>
    public static string Full(int id, string? version) => Build(id, FullSize, version);

    private static string Build(int id, string size, string? version) =>
        version is null
            ? string.Create(CultureInfo.InvariantCulture, $"{BasePath}/{id}?{SizeQuery}={size}")
            : string.Create(CultureInfo.InvariantCulture, $"{BasePath}/{id}?{SizeQuery}={size}&{VersionQuery}={Uri.EscapeDataString(version)}");
}
