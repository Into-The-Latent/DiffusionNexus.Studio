using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Legacy;

namespace DiffusionNexus.Studio.Electron.Services.Library;

/// <summary>
/// Tells a page that an import run has ended, once per run, however little of the run the page saw. A run's end is a
/// new end-state instance of <see cref="ILegacyImportService.Current"/>: the service writes a fresh record for every end
/// (<c>Current with { Phase = … }</c>), so the same instance means the same end, and a new one another run's end. A
/// running → ended transition is not enough: a short run can end before <c>Start()</c> returns, and a page may handle
/// all of a run's events only after it ended. One per page instance; it runs on the page's dispatcher only.
/// </summary>
public sealed class ImportRunWatcher
{
    private readonly ILegacyImportService _import;

    // The last end state already handled. The one current when the page opened counts as handled: the page's own first
    // load already shows it.
    private ImportProgress? _handledEnd;

    public ImportRunWatcher(ILegacyImportService import)
    {
        ArgumentNullException.ThrowIfNull(import);
        _import = import;

        var current = import.Current;
        if (IsEnd(current.Phase))
            _handledEnd = current;
    }

    /// <summary>Whether a run is going now.</summary>
    public bool IsRunning => IsRunningPhase(_import.Current.Phase);

    public static bool IsRunningPhase(ImportPhase phase) =>
        phase is ImportPhase.CopyingDatabase or ImportPhase.ImportingLoras or ImportPhase.ImportingSettings
            or ImportPhase.ImportingGalleryRatings;

    private static bool IsEnd(ImportPhase phase) =>
        phase is ImportPhase.Completed or ImportPhase.Failed or ImportPhase.Cancelled;

    /// <summary>
    /// The end state of a run that ended and was not reported yet, and marks it reported; null when there is none. Call
    /// it on every <see cref="ILegacyImportService.Changed"/> event the page handles.
    /// </summary>
    public ImportProgress? TakeEnded()
    {
        var current = _import.Current;
        if (!IsEnd(current.Phase) || ReferenceEquals(current, _handledEnd))
            return null;

        _handledEnd = current;
        return current;
    }
}
