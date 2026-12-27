using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

/// <summary>How a page asks Studio's library what is NSFW: the Gallery (#75) and the Image Comparer (#113) in the same way.</summary>
internal static class GalleryKnowledgeReader
{
    /// <summary>The waits before a failed read of an open library is tried again, as Browse Civitai does.</summary>
    internal static readonly TimeSpan[] RetryWaits = [TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1)];

    /// <summary>What is true before anybody has asked: the library opens, could not be opened, or has not been read.</summary>
    internal static GalleryKnowledgeState WithoutAnAnswer(IStudioDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        var status = database.Status;
        return status.IsOpening() ? new GalleryKnowledgeState(GalleryKnowledgeStatus.Opening)
            : status == DatabaseStatus.Ready ? new GalleryKnowledgeState(GalleryKnowledgeStatus.NotRead)
            : new GalleryKnowledgeState(GalleryKnowledgeStatus.Unavailable, database.Error);
    }

    /// <summary>
    /// What the library knows now. A failed read of an open one is tried again by itself: no event would ever ask again. Never throws.
    /// </summary>
    /// <param name="onRead">Called right before each read.</param>
    /// <param name="wait"><see cref="Task.Delay(TimeSpan, CancellationToken)"/>; a test's own.</param>
    /// <param name="ct">The window went: the next try ends it.</param>
    internal static async Task<(GalleryKnowledgeState State, GalleryKnowledge? Known)> AskAsync(
        IGalleryMarks marks, IStudioDatabase database, Action onRead, Func<TimeSpan, CancellationToken, Task> wait, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var without = WithoutAnAnswer(database);
            if (without.Status != GalleryKnowledgeStatus.NotRead) return (without, null);

            onRead();
            try
            {
                return (new GalleryKnowledgeState(GalleryKnowledgeStatus.Known), await marks.GetAsync(ct));
            }
            catch (Exception ex) when (attempt >= RetryWaits.Length || ct.IsCancellationRequested)
            {
                return (new GalleryKnowledgeState(GalleryKnowledgeStatus.Unreadable, ex.GetBaseException().Message), null);
            }
            catch (Exception)
            {
                // Tried again below.
            }

            try
            {
                await wait(RetryWaits[attempt], ct);
            }
            catch (OperationCanceledException)
            {
                // The next try ends it.
            }
        }
    }
}
