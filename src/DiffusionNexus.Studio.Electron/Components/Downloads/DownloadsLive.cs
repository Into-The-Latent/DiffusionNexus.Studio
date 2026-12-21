using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Downloads;
using Microsoft.AspNetCore.Components;

namespace DiffusionNexus.Studio.Electron.Components.Downloads;

/// <summary>
/// A part of the Downloads panel whose numbers move with every progress event (the queue's line, the drive lines): it
/// renders itself on the queue's events, so the panel does not.
/// </summary>
public abstract class DownloadsLive : ComponentBase, IDisposable
{
    private bool _disposed;

    [Inject] protected IDownloads Downloads { get; set; } = default!;

    [Inject] protected IContentModeService ContentModes { get; set; } = default!;

    /// <summary>
    /// Every job: the panel lists them all in either mode (#65: an NSFW job is masked in SFW mode, never hidden), so the
    /// lines count and sum them all.
    /// </summary>
    protected IReadOnlyList<DownloadJob> Jobs => Downloads.Current.Jobs;

    protected override void OnInitialized()
    {
        Downloads.Changed += OnChanged;
        Downloads.Progressed += OnChanged;

        // A switch renders them at once, as it does the list beside them, whose rows' words depend on the mode.
        ContentModes.Changed += OnChanged;
    }

    private void OnChanged()
    {
        if (_disposed)
            return;

        try { _ = InvokeAsync(StateHasChanged); }
        catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        _disposed = true;
        Downloads.Changed -= OnChanged;
        Downloads.Progressed -= OnChanged;
        ContentModes.Changed -= OnChanged;
        GC.SuppressFinalize(this);
    }
}
