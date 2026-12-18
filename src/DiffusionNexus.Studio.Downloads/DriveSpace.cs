namespace DiffusionNexus.Studio.Downloads;

/// <summary>How much room a folder's drive has.</summary>
internal static class DriveSpace
{
    /// <summary>The free bytes for this user on the folder's drive; null when they cannot be read (a network share, a drive gone).</summary>
    public static long? FreeBytes(string folder)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(folder));
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
                return null;

            var drive = new DriveInfo(root);
            return drive.IsReady ? drive.AvailableFreeSpace : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
