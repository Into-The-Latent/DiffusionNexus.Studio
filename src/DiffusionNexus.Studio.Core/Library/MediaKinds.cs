namespace DiffusionNexus.Studio.Core.Library;

/// <summary>What kind of media a preview picture row describes. Copied from the old <c>ModelImage.IsVideoLike</c>.</summary>
public static class MediaKinds
{
    /// <summary>
    /// Whether a preview described by <paramref name="mediaType"/> and <paramref name="url"/> is a video. A
    /// recorded media type is the answer and the URL does not get to argue with it; the extension only counts
    /// for rows that carry no media type, such as rows imported from a sidecar without a <c>type</c> field.
    /// A URL that cannot be parsed is not known to be a video (<see cref="Uri.TryCreate(string?, UriKind, out Uri?)"/>,
    /// never the throwing constructor: nothing guarantees the stored URLs are well formed).
    /// </summary>
    public static bool IsVideoLike(string? mediaType, string? url)
    {
        if (string.Equals(mediaType, "video", StringComparison.OrdinalIgnoreCase)) return true;

        if (mediaType is not null || string.IsNullOrEmpty(url)) return false;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;

        var extension = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        return extension is ".mp4" or ".webm" or ".mov" or ".avi" or ".mkv";
    }
}
