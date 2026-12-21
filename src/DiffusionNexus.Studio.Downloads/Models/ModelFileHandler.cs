namespace DiffusionNexus.Studio.Downloads.Models;

/// <summary>
/// A model's file has arrived (#46): nothing is left to do. A model has no library entry; the file in its folder is all of
/// it. The queue needs a handler per kind (a kind without one ends with "nothing in this build takes this kind of file"),
/// so one of these is registered for every model kind.
/// </summary>
public sealed class ModelFileHandler : IDownloadKindHandler
{
    public ModelFileHandler(DownloadKind kind)
    {
        if (!ModelKinds.IsModel(kind))
            throw new ArgumentException($"{kind} is not a model.", nameof(kind));

        Kind = kind;
    }

    public DownloadKind Kind { get; }

    public Task<string?> ArrivedAsync(DownloadJob job, string finalPath, string? sha256, CancellationToken ct) =>
        Task.FromResult<string?>(null);
}
