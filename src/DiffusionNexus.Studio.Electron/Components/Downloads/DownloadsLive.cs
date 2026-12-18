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

    /// <summary>The jobs the content mode shows.</summary>
    protected IReadOnlyList<DownloadJob> Visible =>
        ContentRules.Filter(Downloads.Current.Jobs, j => j.Request.IsNsfw, ContentModes.Mode).Items;

    protected override void OnInitialized()
    {
        Downloads.Changed += OnChanged;
        Downloads.Progressed += OnChanged;

        // What they count depends on the mode: a switch renders them at once, as it does the list beside them.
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
