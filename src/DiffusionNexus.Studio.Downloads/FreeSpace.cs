namespace DiffusionNexus.Studio.Downloads;

/// <summary>How much room a folder's drive has, for a page that says so before anything is queued (the download dialog).</summary>
public interface IFreeSpace
{
    /// <summary>The free bytes for this user; null when they cannot be read (a network share, a drive gone).</summary>
    long? FreeBytes(string folder);
}

/// <summary>The real drives (<see cref="DriveSpace"/>).</summary>
internal sealed class DriveFreeSpace : IFreeSpace
{
    public long? FreeBytes(string folder) => DriveSpace.FreeBytes(folder);
}
