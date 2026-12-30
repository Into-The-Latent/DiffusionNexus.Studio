using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

/// <summary>What <see cref="DatasetPreviews.ReadDimensions"/> found out.</summary>
/// <param name="Size">Null: the file is no picture, or it was not read.</param>
/// <param name="WasRead">False: the file could not be read right now.</param>
internal readonly record struct PictureSize((int Width, int Height)? Size, bool WasRead);

/// <summary>
/// The small previews of dataset pictures, made when a tile first asks and kept as files. The pictures are 2 to 3 MB
/// each: without previews a version of 160 would read and decode 400 MB.
/// </summary>
/// <param name="folder">Studio's cache folder for them. May be deleted at any time.</param>
/// <param name="logger">Of whoever owns the folder: its lines have that name. Null: nothing is written.</param>
/// <param name="videos">Where the picture of a video comes from that the old app made none of (#93). Null: such a video has no preview.</param>
/// <param name="clock">For <see cref="VideoLimit"/>.</param>
public sealed class DatasetPreviews(string folder, ILogger? logger = null, IVideoPictures? videos = null, TimeProvider? clock = null)
{
    /// <summary>How many videos Windows is asked for at a time. One that hangs keeps its place, so no more than these ever hang.</summary>
    internal const int VideosAtOnce = 3;

    /// <summary>
    /// How long a tile waits for a video's picture, its turn included. The window loads six pictures at a time from Studio: slow videos would
    /// keep all the others waiting.
    /// </summary>
    internal static readonly TimeSpan VideoLimit = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _log = logger ?? NullLogger.Instance;
    private const int LongSide = 480;
    private const int Quality = 82;
    private static readonly TimeSpan Unused = TimeSpan.FromDays(90);

    // Each decode needs the whole picture in memory: a few at a time, however many tiles ask.
    private readonly SemaphoreSlim _decodes = new(4, 4);

    // Apart from the pictures, which do not wait for a video that hangs.
    private readonly SemaphoreSlim _videoReads = new(VideosAtOnce, VideosAtOnce);
    private readonly FirstOfARow _videoFaults = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _running = new();
    private readonly ConcurrentDictionary<string, PictureSize> _dimensions = new();
    private int _made;

    /// <summary>For the tests: how many previews were made.</summary>
    internal int Made => Volatile.Read(ref _made);

    /// <summary>
    /// The preview's file. Null when there is none: the file is gone, another one or no picture, or a video that neither the old app nor
    /// Windows has a picture of, or whose picture takes longer than <see cref="VideoLimit"/>: that one is there for a later look. Never throws
    /// for the file.
    /// </summary>
    public async Task<string?> GetAsync(DatasetMedia media)
    {
        ArgumentNullException.ThrowIfNull(media);

        // Null: a video the old app made no preview of.
        var source = media.IsVideo ? media.VideoPreviewPath : media.Path;
        if (source is null && videos is null) return null;

        var key = DatasetMediaKeys.KeyOf(media);
        var target = Path.Combine(folder, key + ".webp");
        if (File.Exists(target))
        {
            MarkUsed(target);
            return target;
        }

        // Several tiles, or a tile and the search, may ask for one picture at once.
        var work = _running.GetOrAdd(key, _ => new Lazy<Task<string?>>(() => RunAsync(key, media, source, target)));
        if (source is not null) return await work.Value;

        try
        {
            var made = await work.Value.WaitAsync(VideoLimit, _clock);
            if (made is not null) _videoFaults.Worked();
            return made;
        }
        catch (TimeoutException)
        {
            // Nothing can stop Windows. The work goes on, and whoever asks meanwhile waits for the same one.
            if (_videoFaults.Failed()) _log.Warning("Making the preview picture of a video takes too long.", media.Path);
            return null;
        }
    }

    // The work itself ends its entry, not whoever asked: they may have given up before.
    private async Task<string?> RunAsync(string key, DatasetMedia media, string? source, string target)
    {
        try
        {
            return source is null ? await MakeOfVideoAsync(media, target) : await MakeAsync(media, source, target);
        }
        finally
        {
            _running.TryRemove(key, out _);
        }
    }

    /// <summary>Width and height as the picture is shown; null for a video or a file that is no picture. Reads only its header.</summary>
    /// <remarks>One try per file, whatever it brought: the dataset viewer asks on every render, on the window's thread.</remarks>
    public (int Width, int Height)? Dimensions(DatasetMedia media)
    {
        ArgumentNullException.ThrowIfNull(media);
        if (media.IsVideo) return null;

        return _dimensions.GetOrAdd(DatasetMediaKeys.KeyOf(media), _ => Measure(media)).Size;
    }

    /// <summary>
    /// <see cref="Dimensions"/> for a caller that may wait (the Gallery reads off the window's thread): a file that could not be
    /// read, because another program is writing it, is read again.
    /// </summary>
    internal PictureSize ReadDimensions(DatasetMedia media)
    {
        ArgumentNullException.ThrowIfNull(media);
        if (media.IsVideo) return new PictureSize(null, WasRead: true);

        var key = DatasetMediaKeys.KeyOf(media);
        if (_dimensions.TryGetValue(key, out var known) && known.WasRead) return known;

        var answer = Measure(media);

        // Kept only under the key of the very file it is of (#89): the one that was listed may come back. A video's preview picture never is
        // that file; whoever asks for its size keeps it.
        if (answer.WasRead && DatasetMediaKeys.IsAsListed(media)) _dimensions[key] = answer;
        return answer;
    }

    private static PictureSize Measure(DatasetMedia media)
    {
        try
        {
            using var stream = Open(media.Path);
            using var codec = SKCodec.Create(stream);
            if (codec is null) return new PictureSize(null, WasRead: true);
            return new PictureSize(
                IsTurned(codec.EncodedOrigin) ? (codec.Info.Height, codec.Info.Width) : (codec.Info.Width, codec.Info.Height), WasRead: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new PictureSize(null, WasRead: false);
        }
    }

    /// <summary>Deletes the previews nobody asked for in 90 days. Never throws.</summary>
    public Task SweepAsync() => Task.Run(() =>
    {
        try
        {
            if (!Directory.Exists(folder)) return;

            var kept = new List<string>();
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
            {
                if (DateTime.UtcNow - file.LastWriteTimeUtc > Unused && TryDelete(file.FullName) is { } why) kept.Add($"{file.FullName}: {why}");
            }

            if (kept.Count > 0) _log.Warning($"{LogText.Count(kept.Count, "old preview", "old previews")} could not be deleted.", LogText.List(kept));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Next start.
            _log.Warning("The old previews could not be tidied.", folder, ex);
        }
    });

    private async Task<string?> MakeAsync(DatasetMedia media, string source, string target)
    {
        await _decodes.WaitAsync();
        try
        {
            // Again: the one before may have just finished it.
            return File.Exists(target) ? target : await Task.Run(() => Make(media, source, target));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            _decodes.Release();
        }
    }

    private async Task<string?> MakeOfVideoAsync(DatasetMedia media, string target)
    {
        await _videoReads.WaitAsync();
        try
        {
            // A thread of its own: one that hangs is missing nowhere else.
            return await Task.Factory.StartNew(
                () => MakeOfVideo(media, target), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or InvalidCastException)
        {
            if (_videoFaults.Failed()) _log.Warning("The preview picture of a video could not be made.", media.Path, ex);
            return null;
        }
        finally
        {
            _videoReads.Release();
        }
    }

    private string? MakeOfVideo(DatasetMedia media, string target)
    {
        // Again: the one before may have just finished it.
        if (File.Exists(target)) return target;

        // It was replaced or deleted while it waited for its turn.
        if (!DatasetMediaKeys.IsAsListed(media)) return null;

        using var picture = videos!.Read(media.Path, LongSide);
        if (picture is null) return null;

        var scale = Math.Min(1f, (float)LongSide / Math.Max(picture.Width, picture.Height));
        if (scale == 1f) return Keep(picture, media, target);

        using var small = Shrink(picture, picture.Width, picture.Height, scale);
        return small is null ? null : Keep(small, media, target);
    }

    private string? Make(DatasetMedia media, string source, string target)
    {
        using var stream = Open(source);
        using var codec = SKCodec.Create(stream);
        if (codec is null) return null;

        // A JPEG can be decoded at a fraction of its size, which saves most of the time. Twice the needed size, so the
        // final step still has enough to work with.
        var scale = Math.Min(1f, (float)LongSide / Math.Max(codec.Info.Width, codec.Info.Height));
        var decodeSize = codec.GetScaledDimensions(Math.Min(1f, scale * 2));
        using var decoded = new SKBitmap(new SKImageInfo(decodeSize.Width, decodeSize.Height, SKImageInfo.PlatformColorType, SKAlphaType.Premul));

        // Incomplete: a file that is cut off shows the part that is there, as the browser does.
        if (codec.GetPixels(decoded.Info, decoded.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) return null;

        using var small = Shrink(decoded, codec.Info.Width, codec.Info.Height, scale);
        if (small is null) return null;

        using var upright = Upright(small, codec.EncodedOrigin);
        return Keep(upright ?? small, media, target);
    }

    /// <param name="bitmap">The pixels, maybe fewer than the picture has.</param>
    /// <param name="width">The picture's own width.</param>
    /// <param name="height">The picture's own height.</param>
    /// <param name="scale">Of the picture's own size.</param>
    private static SKBitmap? Shrink(SKBitmap bitmap, int width, int height, float scale) => bitmap.Resize(
        new SKImageInfo(
            Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)),
            SKImageInfo.PlatformColorType, SKAlphaType.Premul),
        new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));

    private string? Keep(SKBitmap preview, DatasetMedia media, string target)
    {
        using var image = SKImage.FromBitmap(preview);
        using var data = image.Encode(SKEncodedImageFormat.Webp, Quality);
        if (data is null) return null;

        // Asked when it was read: another file's preview would be kept for good under this one's key (review round 1 of #89).
        if (!DatasetMediaKeys.IsAsListed(media)) return null;

        Directory.CreateDirectory(folder);
        var temp = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var file = File.Create(temp)) data.SaveTo(file);
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            TryDelete(temp);
        }

        Interlocked.Increment(ref _made);
        return target;
    }

    internal static bool IsTurned(SKEncodedOrigin origin) =>
        origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;

    /// <summary>
    /// A camera stores the pixels as the sensor lay and how to turn them. Null: they are the right way up already. The Gallery's tagger asks too (#82).
    /// </summary>
    internal static SKBitmap? Upright(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft) return null;

        float w = bitmap.Width, h = bitmap.Height;
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            _ => SKMatrix.Identity
        };
        var turned = IsTurned(origin)
            ? new SKBitmap(bitmap.Info.WithSize(bitmap.Height, bitmap.Width))
            : new SKBitmap(bitmap.Info);
        using var canvas = new SKCanvas(turned);
        canvas.Clear(SKColors.Transparent);
        canvas.SetMatrix(matrix);
        // Nearest sampling: a quarter turn or a flip puts every pixel exactly on a pixel, so nothing is blended.
        canvas.DrawBitmap(bitmap, 0, 0, SKSamplingOptions.Default);
        return turned;
    }

    /// <summary>Shared as far as possible: a picture being read must not stop the user from deleting or replacing it.</summary>
    internal static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    // Once a day is enough for a limit of 90.
    private static void MarkUsed(string path)
    {
        try
        {
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromDays(1)) File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It is made again should it go too early.
        }
    }

    /// <returns>Null: it is gone. Else why not.</returns>
    private static string? TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover goes with a later sweep.
            return ex.Message;
        }
    }
}
