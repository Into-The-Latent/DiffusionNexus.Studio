using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>
/// The Recycle Bin through Electron. Electron refuses an item the bin cannot take instead of deleting it for good,
/// which the Windows call .NET offers does without a word.
/// </summary>
public sealed class ElectronRecycleBin : IRecycleBin
{
    private readonly Func<string, Task<bool>> _trash;

    // One item at a time: Electron.NET's answer does not say which item it is for, so two calls at once could get each
    // other's, and Studio would report a file as deleted that is still there.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ElectronRecycleBin()
        : this(path => ElectronNET.API.Electron.Shell.TrashItemAsync(path))
    {
    }

    internal ElectronRecycleBin(Func<string, Task<bool>> trash) => _trash = trash;

    public async Task<bool> MoveAsync(string path, CancellationToken ct = default)
    {
        if (!DesktopShellRules.IsShowablePath(path))
            return false;

        await _gate.WaitAsync(ct);
        try
        {
            // Windows' shell refuses forward slashes.
            return await _trash(Path.GetFullPath(path));
        }
        catch (Exception)
        {
            // The bridge to Electron failed: the caller says "not deleted", which is the safe thing to believe.
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>Outside Electron there is no Recycle Bin to reach, so nothing is ever deleted.</summary>
public sealed class NullRecycleBin : IRecycleBin
{
    public Task<bool> MoveAsync(string path, CancellationToken ct = default) => Task.FromResult(false);
}
