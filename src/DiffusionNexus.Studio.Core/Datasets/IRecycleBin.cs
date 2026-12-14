namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>The one way Studio deletes a user's file. The seam tests and non-Electron runs replace.</summary>
public interface IRecycleBin
{
    /// <summary>
    /// Moves a file, or a folder with everything in it, to the Recycle Bin. False: <b>nothing was deleted</b>, because
    /// the item is in use, its drive has no Recycle Bin, or the path is not a full one. Never throws for those.
    /// </summary>
    Task<bool> MoveAsync(string path, CancellationToken ct = default);
}
