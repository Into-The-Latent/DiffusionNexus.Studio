namespace DiffusionNexus.Studio.Downloads;

/// <summary>A file of one of Studio's own tools has arrived (#82): nothing is left to do. The tool asks the queue where it is.</summary>
public sealed class StudioToolHandler : IDownloadKindHandler
{
    public DownloadKind Kind => DownloadKind.StudioTool;

    public Task<string?> ArrivedAsync(DownloadJob job, string finalPath, string? sha256, CancellationToken ct) => Task.FromResult<string?>(null);
}
