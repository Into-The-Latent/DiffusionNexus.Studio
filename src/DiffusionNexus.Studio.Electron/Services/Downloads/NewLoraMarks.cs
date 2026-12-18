using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Downloads;

namespace DiffusionNexus.Studio.Electron.Services.Downloads;

/// <summary>
/// The LoRA cards whose file arrived in this session carry "New" (#43), until the card is opened or the LoRA Viewer is
/// left. Kept in memory only. It learns of arrivals from the queue: a LoRA job done since Studio started and added to the
/// library (no sentence from its handler) marks the card whose file it is.
/// </summary>
public sealed class NewLoraMarks
{
    private readonly IDownloads _downloads;
    private readonly DateTimeOffset _since;
    private readonly object _gate = new();
    private readonly HashSet<Guid> _counted = [];
    private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);

    // The Civitai pages a LoRA arrived for, with where the file went: a version that joins a card without being its shown
    // one marks that card, when the file lies in the card's own LoRA folder.
    private readonly List<(int Page, string Path)> _pageFiles = [];

    /// <summary>The session is the process: the marks are made when the LoRA Viewer is first opened, often after a LoRA arrived.</summary>
    public NewLoraMarks(IDownloads downloads)
        : this(downloads, () => new DateTimeOffset(System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime(), TimeSpan.Zero))
    {
    }

    /// <param name="sessionStart">When this session began; a job finished before it is not new.</param>
    internal NewLoraMarks(IDownloads downloads, Func<DateTimeOffset> sessionStart)
    {
        _downloads = downloads;
        _since = sessionStart();

        // Singletons both: never unsubscribed. What arrived before these marks were made counts as well.
        downloads.Changed += OnDownloadsChanged;
        OnDownloadsChanged();
    }

    /// <summary>A mark came or went. Raised on any thread.</summary>
    public event Action? Changed;

    public bool IsNew(LoraCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        lock (_gate)
            return _paths.Contains(card.FilePath)
                || (card.CivitaiPageId is { } page && _pageFiles.Any(f => f.Page == page && InCardsFolder(f.Path, card)));
    }

    /// <summary>The card was opened.</summary>
    public void Seen(LoraCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        bool removed;
        lock (_gate)
        {
            removed = _paths.Remove(card.FilePath);
            if (card.CivitaiPageId is { } page)
                removed |= _pageFiles.RemoveAll(f => f.Page == page && InCardsFolder(f.Path, card)) > 0;
        }

        if (removed)
            Changed?.Invoke();
    }

    /// <summary>The LoRA Viewer was left: the next opening shows no mark from before.</summary>
    public void ForgetAll()
    {
        bool had;
        lock (_gate)
        {
            had = _paths.Count > 0 || _pageFiles.Count > 0;
            _paths.Clear();
            _pageFiles.Clear();
        }

        if (had)
            Changed?.Invoke();
    }

    /// <summary>
    /// Whether the file lies in the card's LoRA folder (the one that claims the card's file; "" when no folders are set, which
    /// claims every file).
    /// </summary>
    private static bool InCardsFolder(string path, LoraCard card) =>
        card.FolderPath.Length == 0 || DiffusionNexus.Studio.Core.Library.FolderPaths.IsInside(path, card.FolderPath);

    private void OnDownloadsChanged()
    {
        var added = false;
        foreach (var job in _downloads.Current.Jobs)
        {
            if (job is not { State: DownloadState.Done, Message: null, FinalPath: { } path, FinishedAt: { } at }
                || job.Request.Kind != DownloadKind.Lora
                || at < _since)
            {
                continue;
            }

            lock (_gate)
            {
                // Each job once: a mark taken away by opening the card does not come back with the next event.
                if (_counted.Add(job.Id))
                {
                    added |= _paths.Add(path);
                    if (job.Request.CivitaiModelId is { } page)
                    {
                        _pageFiles.Add((page, path));
                        added = true;
                    }
                }
            }
        }

        if (added)
            Changed?.Invoke();
    }
}
