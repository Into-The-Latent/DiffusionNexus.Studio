using System.Runtime.InteropServices;

namespace DiffusionNexus.Studio.Downloads;

/// <summary>
/// How much room a folder really has, and on which drive. A LoRA folder is often a junction to another drive: the drive of
/// the path's text is then the wrong one. Windows answers for the folder itself (its nearest folder that is there), which
/// follows junctions and mount points.
/// </summary>
internal static partial class DriveSpace
{
    /// <summary>How Windows is asked for a folder that is there; tests replace it to see which folder is asked.</summary>
    internal static Func<string, long?> Ask { get; set; } = AskWindows;

    private static long? AskWindows(string existing)
    {
        var probe = existing.EndsWith('\\') ? existing : existing + '\\';
        return GetDiskFreeSpaceEx(probe, out var available, out _, out _) ? (long)Math.Min(available, long.MaxValue) : null;
    }

    /// <summary>The free bytes for this user where the folder really is; null when they cannot be read.</summary>
    public static long? FreeBytes(string folder)
    {
        try
        {
            // The real folder (junctions followed), then the nearest folder of it that is there.
            if (!OperatingSystem.IsWindows() || NearestExisting(RealFolder(folder)) is not { } existing)
                return null;

            return Ask(existing);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// The folder with every junction or link on its way resolved to its final target (the part that is not there yet kept
    /// as it is); the path itself when nothing on its way is a link, or when that cannot be found out.
    /// </summary>
    public static string RealFolder(string folder)
    {
        string full;
        try
        {
            full = Path.GetFullPath(folder);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return folder;
        }

        try
        {
            for (var current = NearestExisting(full); current is not null; current = Path.GetDirectoryName(current))
            {
                if (new DirectoryInfo(current).LinkTarget is null)
                    continue;

                var target = Directory.ResolveLinkTarget(current, returnFinalTarget: true)?.FullName;
                if (target is null)
                    return full;

                var rest = full[current.Length..].TrimStart('\\', '/');
                return rest.Length == 0 ? target : Path.Combine(target, rest);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }

        return full;
    }

    /// <summary>
    /// Whether the drive or share a file lies on can be reached now: some folder on the way to it is there (junctions followed,
    /// so a link to a share that is offline counts as not there). Only then may a file that is not found be called gone: a
    /// USB drive or a NAS share that mounts later must not close anything for good. False when it cannot be found out.
    /// </summary>
    public static bool IsReachable(string filePath)
    {
        try
        {
            return Path.GetDirectoryName(Path.GetFullPath(filePath)) is { } folder && NearestExisting(RealFolder(folder)) is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>The root (drive or share) a file really lies on, for a sentence: "E:\", "\\nas\share".</summary>
    public static string RootOf(string filePath)
    {
        try
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? filePath;
            return Path.GetPathRoot(RealFolder(folder)) ?? folder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Path.GetPathRoot(filePath) ?? filePath;
        }
    }

    /// <summary>The folder itself, or the nearest folder above it that is there; null when none is.</summary>
    private static string? NearestExisting(string full)
    {
        for (var current = full; current is not null; current = Path.GetDirectoryName(current))
        {
            if (Directory.Exists(current))
                return current;
        }

        return null;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDiskFreeSpaceEx(string directory, out ulong freeBytesAvailable, out ulong totalBytes, out ulong totalFreeBytes);
}
