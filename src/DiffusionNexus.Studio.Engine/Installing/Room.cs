using System.Globalization;
using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Downloads;

namespace DiffusionNexus.Studio.Engine.Installing;

/// <summary>Whether an installation fits into a folder: the rules the engine (#117) and the programs (#190) share.</summary>
internal static class Room
{
    // The longest path below an engine's folder, in Python's packages, has 157 characters (looked at on 2026-12-27), and Python itself stops at 260.
    private const int Longest = 90;

    /// <summary>What pip and uv need on Windows' drive for the packages they load.</summary>
    internal const long PipBytes = 4L << 30;

    /// <summary>
    /// A folder on a drive of this PC. "\\server\share" is none: Windows starts programs from there with other rights, and the job that ends them would not hold.
    /// </summary>
    public static bool IsOnADrive(string folder) =>
        Path.IsPathFullyQualified(folder) && !folder.StartsWith(@"\\", StringComparison.Ordinal) && !folder.StartsWith("//", StringComparison.Ordinal)
        && folder.IndexOfAny(['<', '>', '"', '|', '?', '*', '\0']) < 0 && folder.IndexOf(':', 2) < 0 && !folder.Any(char.IsControl);

    /// <param name="inner">The name of the folder the SDK makes in it.</param>
    public static string? TooLong(string folder, string inner)
    {
        var longest = Longest - (inner.Length - "ComfyUI".Length);
        return folder.Length > longest ? $"The path of this folder is too long for Python's packages. Choose one with at most {longest.ToString(CultureInfo.InvariantCulture)} characters." : null;
    }

    /// <summary>The sentence when it does not fit; null: it does, or Windows does not say.</summary>
    /// <param name="free">On the folder's drive.</param>
    /// <param name="pipFolder">Where pip keeps what it loads.</param>
    public static string? NoSpace(IFreeSpace space, string folder, long? free, long needed, string pipFolder)
    {
        var (drive, pipDrive) = (DriveSpace.RootOf(Path.Combine(folder, "x")), DriveSpace.RootOf(Path.Combine(pipFolder, "x")));
        const string ForPip = "for what Python downloads first";
        if (drive.Equals(pipDrive, StringComparison.OrdinalIgnoreCase)) return Compare(drive, needed + PipBytes, free, $", {SizeText.Of(PipBytes)} of them {ForPip};");
        return Compare(drive, needed, free, ",") ?? Compare(pipDrive, PipBytes, space.FreeBytes(pipFolder), $" there {ForPip},");

        static string? Compare(string drive, long needed, long? free, string what) =>
            free < needed ? $"There is not enough space on {drive.TrimEnd('\\')}. {SizeText.Of(needed)} are needed{what} {SizeText.Of(free)} are free." : null;
    }

    public static string BestDrive() =>
        DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true }).OrderByDescending(d => d.AvailableFreeSpace).Select(d => d.RootDirectory.FullName)
            .FirstOrDefault() ?? Path.GetPathRoot(Environment.SystemDirectory)!;
}
