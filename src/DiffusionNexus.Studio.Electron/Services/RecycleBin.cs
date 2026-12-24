using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>
/// The Recycle Bin through Electron. Electron refuses an item the bin cannot take instead of deleting it for good,
/// which the Windows call .NET offers does without a word.
/// </summary>
public sealed class ElectronRecycleBin : IRecycleBin
{
    private readonly Func<string, Task<bool>> _trash;
    private readonly ILogger _log;

    // Whoever deletes 5,000 files while Electron does not answer would fill the log with one sentence.
    private readonly FirstOfARow _broken = new();

    // One item at a time: Electron.NET's answer does not say which item it is for, so two calls at once could get each
    // other's, and Studio would report a file as deleted that is still there.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ElectronRecycleBin(ILogger<ElectronRecycleBin>? logger = null)
        : this(path => ElectronNET.API.Electron.Shell.TrashItemAsync(path), logger)
    {
    }

    internal ElectronRecycleBin(Func<string, Task<bool>> trash, ILogger<ElectronRecycleBin>? logger = null) =>
        (_trash, _log) = (trash, logger ?? NullLogger<ElectronRecycleBin>.Instance);

    public async Task<bool> MoveAsync(string path, CancellationToken ct = default)
    {
        if (!DesktopShellRules.IsShowablePath(path))
            return false;

        await _gate.WaitAsync(ct);
        try
        {
            // Windows' shell refuses forward slashes.
            var isTaken = await _trash(Path.GetFullPath(path));
            _broken.Worked();

            // Whoever asked counts them and says it once.
            if (!isTaken) _log.Debug("The Recycle Bin did not take something", path);
            return isTaken;
        }
        catch (Exception ex)
        {
            // The bridge to Electron failed: the caller says "not deleted", which is the safe thing to believe.
            if (_broken.Failed()) _log.Warning("The Recycle Bin could not be asked.", path, ex);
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
