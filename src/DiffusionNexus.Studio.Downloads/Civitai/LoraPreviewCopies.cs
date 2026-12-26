using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Downloads.Civitai;

/// <summary>
/// Keeps the pictures the LoRA Viewer's cards show on this PC (#51), so that a card has its picture without a connection too. In the background,
/// one picture at a time, and never in the way of a download: a picture that cannot be fetched is shown from Civitai as before. A singleton.
/// </summary>
public interface ILoraPreviewCopies
{
    /// <summary>
    /// From now on it follows the library by itself: one pass now, one when the library opens, one after every change of the cards or of the LoRA
    /// folders, which decide what cards there are. Only subscribes and asks; never throws; a second call does nothing.
    /// </summary>
    void Start();

    /// <summary>
    /// Ends with the pass that begins after this call: only that one is sure to know everything there is by now. For tests and for whoever wants to
    /// wait. Never throws for a picture, Civitai or the library.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/>: nobody waits any more; the pass goes on.</exception>
    Task RunAsync(CancellationToken ct = default);
}

/// <inheritdoc cref="ILoraPreviewCopies" />
/// <remarks>
/// One pass at a time, and at most one after it, however many changes arrive meanwhile. A pass that sees that another one is owed ends after the
/// picture it works on: the list is newest first, so a LoRA that has just arrived does not wait behind the hundreds of an older library.
/// <para>
/// <b>No answer of Civitai ends a pass without a note on its picture</b> (review round 2). What is noted is tried last the next time, so no picture
/// can end every pass at its place and keep all those behind it from being asked for. The one thing that ends a pass without a note is the library
/// refusing the write itself (a full disk, a busy database): that is about no picture, and the next pass begins where this one stood.
/// </para>
/// </remarks>
public sealed class LoraPreviewCopies(
    ILoraLibrary library, IStudioDatabase database, LoraFolderChanges folders, ICivitaiPreviewPictures pictures,
    ILogger<LoraPreviewCopies>? logger = null)
    : ILoraPreviewCopies, IDisposable
{
    /// <summary>
    /// After this many pictures in a row that did not come for a reason that may pass, a pass ends: it is the surroundings, and the rest would fare
    /// no better.
    /// </summary>
    internal const int GiveUpAfter = 3;

    /// <summary>
    /// After this many pictures that are gone or too large, with none kept between them, a pass ends: a picture server that answers 404 to everything,
    /// or sends every picture whole (review round 3), costs ten pictures their next 30 days, not the library.
    /// </summary>
    internal const int GoneInARow = 10;

    private readonly ILogger _log = logger ?? NullLogger<LoraPreviewCopies>.Instance;
    private readonly Lock _gate = new();

    // Never disposed: it holds nothing (no timer), and a pass may still look at it.
    private readonly CancellationTokenSource _life = new();

    // The pass that runs, and the one that is owed after it. Under the lock.
    private TaskCompletionSource? _running;
    private TaskCompletionSource? _next;
    private bool _isStarted;
    private bool _isDisposed;

    // Without a connection, or with a full disk, every pass ends the same way: only the first one is said.
    private readonly FirstOfARow _answers = new();
    private readonly FirstOfARow _keeps = new();

    public void Start()
    {
        lock (_gate)
        {
            if (_isStarted || _isDisposed) return;

            _isStarted = true;
            library.CardsChanged += Follow;
            database.Changed += Follow;
            folders.Changed += Follow;
        }

        // A library that is open already announces nothing.
        Follow();
    }

    public Task RunAsync(CancellationToken ct = default) => Ask().WaitAsync(ct);

    // On any thread.
    private void Follow() => _ = Ask();

    /// <summary>The pass that begins after this call.</summary>
    private Task Ask()
    {
        TaskCompletionSource pass;
        lock (_gate)
        {
            if (_isDisposed) return Task.CompletedTask;
            if (_running is not null) return (_next ??= NewPass()).Task;

            _running = pass = NewPass();
        }

        _ = Task.Run(() => RunPassesAsync(pass));
        return pass.Task;
    }

    private static TaskCompletionSource NewPass() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private bool IsAnotherOwed()
    {
        lock (_gate) return _next is not null;
    }

    private async Task RunPassesAsync(TaskCompletionSource? pass)
    {
        while (pass is not null)
        {
            try
            {
                await PassAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Whoever waits for it must not wait for ever.
                _log.Warning("Keeping the LoRA Viewer's pictures on this PC broke off.", exception: ex);
            }

            var ended = pass;
            lock (_gate) (_running, _next, pass) = (_next, null, _next);

            ended.TrySetResult();
        }
    }

    private async Task PassAsync()
    {
        if (_life.IsCancellationRequested || database.Status != DatabaseStatus.Ready) return;

        IReadOnlyList<PictureWithoutCopy> missing;
        try
        {
            missing = await library.GetCardPicturesWithoutCopyAsync(_life.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SayNotKept(ex);
            return;
        }

        if (missing.Count == 0)
        {
            _keeps.Worked();
            return;
        }

        var step = _log.Step("Keeping the LoRA Viewer's pictures on this PC", LogText.Count(missing.Count, "picture", "pictures"));
        var found = new Found();
        try
        {
            await FetchAsync(missing, found, step).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // What was not kept is on the next pass's list again.
            var isOld = !SayNotKept(ex) && !IsQuiet(ex);
            step.Stopped(found.Counts, found.Detail, isOld ? LogLevel.Debug : LogLevel.Information);
        }
    }

    private async Task FetchAsync(IReadOnlyList<PictureWithoutCopy> missing, Found found, LogStep step)
    {
        var inARow = new List<Miss>();
        var goneInARow = new List<Miss>();
        for (var i = 0; i < missing.Count; i++)
        {
            // Never before the first picture: under a stream of events every pass is followed by another one, and nothing would be fetched.
            if (i > 0 && IsAnotherOwed())
            {
                // That one begins with a new list, in which these are again.
                step.Stopped(found.Counts, found.Detail, LogLevel.Debug);
                return;
            }

            var picture = missing[i];
            var fetch = await pictures.FetchAsync(picture.Url, picture.IsVideo, _life.Token).ConfigureAwait(false);
            var (word, reason) = await KeepAsync(picture, fetch, found).ConfigureAwait(false);
            _keeps.Worked();

            var miss = new Miss(IsNews: !picture.FailedBefore, reason ?? word);
            if (fetch.Outcome == PreviewFetchOutcome.NoConnection)
            {
                GiveUp("Civitai's pictures could not be reached. The LoRA Viewer's pictures are fetched later.", [miss]);
                return;
            }

            if (fetch.Outcome == PreviewFetchOutcome.RateLimited)
            {
                GiveUp("Civitai asked to wait. The LoRA Viewer's pictures are fetched later.", [miss]);
                return;
            }

            // Only a picture that came says that all is well again. Not a "gone": under a picture server that answers 404 to everything,
            // each pass ends by ten of them, and each would warn anew (review round 2).
            if (word is null) _answers.Worked();

            if (PictureCopyFailure.MayPass(word)) inARow.Add(miss);
            else inARow.Clear();

            if (word is null) goneInARow.Clear();
            else if (word is PictureCopyFailure.Gone or PictureCopyFailure.TooLarge) goneInARow.Add(miss);

            if (inARow.Count == GiveUpAfter)
            {
                GiveUp("Civitai did not send three pictures in a row. The LoRA Viewer's pictures are fetched later.", inARow);
                return;
            }

            if (goneInARow.Count == GoneInARow)
            {
                GiveUp("Civitai says ten pictures in a row are gone or too large. The LoRA Viewer's pictures are fetched later.", goneInARow);
                return;
            }
        }

        step.Done(found.Counts, found.Detail);

        void GiveUp(string message, List<Miss> because)
        {
            // Pictures that have failed before fail again: no news, and nothing that a later warning would repeat.
            var isSaid = because.Any(m => m.IsNews) && _answers.Failed();
            if (isSaid) _log.Warning(message, LogText.List(because.Select(m => m.Why).OfType<string>()));
            step.Stopped(found.Counts, found.Detail, isSaid ? LogLevel.Information : LogLevel.Debug);
        }
    }

    /// <summary>A picture that did not come.</summary>
    /// <param name="IsNews">It had not failed before.</param>
    private readonly record struct Miss(bool IsNews, string? Why);

    /// <summary>Keeps the picture, or notes on its row why there is none.</summary>
    /// <returns>The word that was noted and the reason; null when a picture came.</returns>
    private async Task<(string? Word, string? Reason)> KeepAsync(PictureWithoutCopy picture, PreviewFetch fetch, Found found)
    {
        var type = fetch.Bytes is { } bytes ? PreviewPictureType.Of(bytes) : null;
        if (fetch.Outcome == PreviewFetchOutcome.Fetched && type is not null)
        {
            // False: the picture went, or has a copy by now. Nothing to say.
            if (await library.SavePictureCopyAsync(picture, fetch.Bytes, type, _life.Token).ConfigureAwait(false)) found.Kept++;
            return default;
        }

        var (word, reason) = fetch.Outcome switch
        {
            PreviewFetchOutcome.Fetched => (PictureCopyFailure.NotAPicture, "What came is not a picture."),
            PreviewFetchOutcome.Gone => (PictureCopyFailure.Gone, fetch.Reason),
            PreviewFetchOutcome.NotCivitai => (PictureCopyFailure.NotCivitai, fetch.Reason),
            PreviewFetchOutcome.TooLarge => (PictureCopyFailure.TooLarge, fetch.Reason),
            PreviewFetchOutcome.Refused => (PictureCopyFailure.Refused, fetch.Reason),
            _ => (PictureCopyFailure.NotNow, fetch.Reason),
        };
        await library.NotePictureCopyFailedAsync(picture, word, _life.Token).ConfigureAwait(false);
        found.Refused.Add($"{word}: {DownloadLog.WithoutQuery(picture.Url)}{(reason is null ? null : $" ({reason})")}");
        return (word, reason);
    }

    /// <summary>The library closed, or Studio ends: nothing went wrong.</summary>
    private bool IsQuiet(Exception ex) => ex is LibraryNotOpenException || _life.IsCancellationRequested;

    /// <summary>True: it was said. False: there is nothing to say, or it was said before.</summary>
    private bool SayNotKept(Exception ex)
    {
        if (IsQuiet(ex) || !_keeps.Failed()) return false;

        _log.Warning("A LoRA picture could not be kept on this PC. Studio tries again later.", exception: ex);
        return true;
    }

    /// <summary>What one pass came to.</summary>
    private sealed class Found
    {
        public int Kept { get; set; }

        /// <summary>"gone: https://… (why)", one per picture that was noted as failed.</summary>
        public List<string> Refused { get; } = [];

        /// <summary>"12 kept, 2 could not be fetched": only what there is.</summary>
        public string? Counts
        {
            get
            {
                var parts = new List<string>();
                if (Kept > 0) parts.Add(LogText.Count(Kept, "kept", "kept"));
                if (Refused.Count > 0) parts.Add(LogText.Count(Refused.Count, "could not be fetched", "could not be fetched"));
                return parts.Count == 0 ? null : string.Join(", ", parts);
            }
        }

        public string? Detail => LogText.List(Refused);
    }

    /// <summary>Ends a pass that runs, without waiting for it.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_isDisposed) return;

            _isDisposed = true;
            if (_isStarted)
            {
                library.CardsChanged -= Follow;
                database.Changed -= Follow;
                folders.Changed -= Follow;
            }
        }

        _life.Cancel();
    }
}
