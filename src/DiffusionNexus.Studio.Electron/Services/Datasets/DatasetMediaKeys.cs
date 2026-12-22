using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

public enum MediaSize
{
    /// <summary>The small preview a tile shows.</summary>
    Thumb,

    /// <summary>The file itself.</summary>
    Full
}

/// <summary>
/// Gives out the addresses of dataset pictures. An address holds a key instead of a path, and only a key that was given
/// out here finds a file: a request can never name one. The key is made from the path, the size and the time of the
/// last change, so a changed file has another address and the browser may keep what it got for good.
/// </summary>
public sealed class DatasetMediaKeys
{
    /// <summary>Not "datasets/…": that is where the pages are.</summary>
    internal const string BasePath = "datasets-media";

    private readonly ConcurrentDictionary<string, DatasetMedia> _media = new();

    /// <summary>The picture's address, relative to the app's root.</summary>
    public string Url(DatasetMedia media, MediaSize size)
    {
        ArgumentNullException.ThrowIfNull(media);

        var key = KeyOf(media);
        _media[key] = media;
        return $"{BasePath}/{key}?size={(size == MediaSize.Thumb ? "thumb" : "full")}";
    }

    /// <summary>The file behind a key; null for one that was never given out.</summary>
    public DatasetMedia? Find(string key) => _media.GetValueOrDefault(key);

    /// <summary>
    /// Whether the file on the disk is still the one the address was made for: the same size and time as when it was listed. False too when
    /// it is gone. Asked for the path's own attributes, as a folder's listing gives them, so also of a file another program holds.
    /// </summary>
    internal static bool IsAsListed(DatasetMedia media)
    {
        try
        {
            var now = new FileInfo(media.Path);
            return now.Exists && now.Length == media.Length && now.LastWriteTimeUtc == media.LastWriteUtc;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static string KeyOf(DatasetMedia media)
    {
        var identity = string.Create(CultureInfo.InvariantCulture,
            $"{media.Path.ToUpperInvariant()}|{media.Length}|{media.LastWriteUtc.Ticks}|{media.VideoPreviewPath}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)).AsSpan(0, 16));
    }
}
