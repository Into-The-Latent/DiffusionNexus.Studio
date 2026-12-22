namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>Which files in a version's folder are what. The old app's lists and names, because both apps read the same folders.</summary>
public static class DatasetFiles
{
    public const string CaptionExtension = ".txt";

    /// <summary>The subfolder the old app keeps its video previews in.</summary>
    internal const string ThumbnailFolder = ".thumbnails";

    private const string ThumbnailSuffix = "_thumb";

    public static IReadOnlyList<string> ImageExtensions { get; } = [".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif"];

    public static IReadOnlyList<string> VideoExtensions { get; } = [".mp4", ".mov", ".webm", ".avi", ".mkv", ".wmv", ".flv", ".m4v"];

    public static bool IsImage(string path) => HasExtension(path, ImageExtensions);

    public static bool IsVideo(string path) => HasExtension(path, VideoExtensions);

    /// <summary>A picture or video the pages show: not one of the old app's preview pictures.</summary>
    public static bool IsMedia(string path) => (IsImage(path) && !IsThumbnail(path)) || IsVideo(path);

    public static bool IsCaption(string path) => string.Equals(Path.GetExtension(path), CaptionExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What a Mac puts beside every file on a stick or in a ZIP file: "._cat.png" is named like a picture and is none.
    /// </summary>
    internal static bool IsMacExtra(string path)
    {
        var parts = path.Split('/', '\\');
        return parts[^1].StartsWith("._", StringComparison.Ordinal) || parts.Contains("__MACOSX", StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Where a picture's caption is: the same folder and base name.</summary>
    public static string CaptionPath(string mediaPath) => Path.ChangeExtension(mediaPath, CaptionExtension);

    /// <summary>Two files belong together (picture, caption, rating) when this is equal, ignoring case.</summary>
    public static string BaseName(string path) => Path.GetFileNameWithoutExtension(path);

    /// <summary>One of the old app's preview pictures of a video.</summary>
    internal static bool IsThumbnail(string path) =>
        BaseName(path).EndsWith(ThumbnailSuffix, StringComparison.OrdinalIgnoreCase)
        && Path.GetExtension(path).ToLowerInvariant() is (".webp" or ".jpg" or ".png");

    /// <summary>The preview picture the old app made of a video, in its current or its older place; null when there is none.</summary>
    internal static string? VideoPreview(string videoPath) => VideoPreviews(videoPath).FirstOrDefault(File.Exists);

    /// <summary>Another video has this name now: a preview that is there shows the one before it. The old app makes a new one.</summary>
    internal static void DeleteVideoPreviews(string videoPath)
    {
        foreach (var preview in VideoPreviews(videoPath)) AtomicFile.TryDelete(preview);
    }

    /// <summary>The places a video's preview picture may be in, the current one first.</summary>
    internal static string[] VideoPreviews(string videoPath)
    {
        var folder = Path.GetDirectoryName(videoPath)!;
        var name = BaseName(videoPath) + ThumbnailSuffix + ".webp";
        return [Path.Combine(folder, ThumbnailFolder, name), Path.Combine(folder, name)];
    }

    private static bool HasExtension(string path, IReadOnlyList<string> extensions) =>
        extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
}
