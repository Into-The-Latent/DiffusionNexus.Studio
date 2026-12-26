using System.Diagnostics.CodeAnalysis;
using System.Net;
using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Civitai;

/// <inheritdoc cref="ICivitaiPreviewPictures" />
/// <remarks>
/// It asks for the address the picture endpoint sends a browser to, over the site client's download (no key, Civitai's own domains only, at every
/// redirect). It waits for a cooldown the API drew, but draws none itself: a 429 of the picture server is no reason to stop a search.
/// <para>
/// <b>Its interval is waited outside the pacer</b> (review round 1). The pacer waits inside its one slot, so a picture that spent its 1.5 s there
/// would hold back the call a user waits for. It takes its turn in the slot with no wait, and leaves its time there: every API call keeps its own
/// interval from the last picture.
/// </para>
/// </remarks>
/// <param name="clock">Monotonic millisecond clock. Test seam, as <see cref="CivitaiRequestPacer"/>'s.</param>
/// <param name="delay">How to wait. Test seam, as <see cref="CivitaiRequestPacer"/>'s.</param>
public sealed class CivitaiPreviewPictures(
    ICivitaiSiteClient site, ICivitaiRequestPacer pacer, CivitaiRateLimitCooldown cooldown,
    Func<long>? clock = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    : ICivitaiPreviewPictures
{
    /// <summary>The largest picture taken: the answer is held in memory. A small still has about 50 KB.</summary>
    public const long MaxBytes = 4 * 1024 * 1024;

    /// <summary>The one host that makes the small picture. Another of Civitai's own would send the whole file.</summary>
    private const string PictureHost = "image.civitai.com";

    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    // One picture at a time waits for its turn; the download itself is not in it.
    private readonly SemaphoreSlim _turn = new(1, 1);

    /// <summary>Milliseconds at which the last picture was asked for; null before the first. In the turn.</summary>
    private long? _lastAsked;

    public async Task<PreviewFetch> FetchAsync(string pictureUrl, bool isVideo, CancellationToken ct = default)
    {
        var address = isVideo ? CivitaiImageUrls.ToVideoPosterUrl(pictureUrl) : CivitaiImageUrls.ToThumbnailUrl(pictureUrl);
        if (!IsOnThePictureServer(address))
            return new PreviewFetch(PreviewFetchOutcome.NotCivitai, Reason: CivitaiSiteClient.NotAPictureAddressText);

        try
        {
            await WaitForTheTurnAsync(ct).ConfigureAwait(false);

            await using var buffer = new LimitedBuffer();
            await site.DownloadImageAsync(address, buffer, ct).ConfigureAwait(false);
            return buffer.Length > 0
                ? new PreviewFetch(PreviewFetchOutcome.Fetched, buffer.ToArray())
                : new PreviewFetch(PreviewFetchOutcome.Refused, Reason: "Civitai answered with an empty file.");
        }
        catch (TooLargeException)
        {
            return new PreviewFetch(PreviewFetchOutcome.TooLarge, Reason: "The picture is larger than 4 MB.");
        }
        catch (HttpRequestException ex)
        {
            return new PreviewFetch(OutcomeOf(ex.StatusCode), Reason: ex.Message);
        }
        catch (IOException ex)
        {
            // The answer had begun and broke off: that is about this picture as much as about the line. When the line is really down,
            // the next picture gets no answer at all, and that ends the pass.
            return new PreviewFetch(PreviewFetchOutcome.Failed, Reason: ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            // The site client's own refusals: sent on to another site, or too many times.
            return new PreviewFetch(PreviewFetchOutcome.Refused, Reason: ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Too slow, or anything nobody thought of: never said to be gone.
            return new PreviewFetch(PreviewFetchOutcome.Failed, Reason: ex.Message);
        }
    }

    /// <summary>
    /// Never throws (review round 3): .NET does, for a host name it cannot read as an international one, and an exception from here ended every
    /// pass at that row without a note. An address that cannot be read is no address of the picture server.
    /// </summary>
    private static bool IsOnThePictureServer([NotNullWhen(true)] string? address)
    {
        try
        {
            return CivitaiSiteClient.IsPictureAddress(address)
                && string.Equals(new Uri(address!).IdnHost, PictureHost, StringComparison.OrdinalIgnoreCase);
        }
        catch (UriFormatException)
        {
            return false;
        }
    }

    private async Task WaitForTheTurnAsync(CancellationToken ct)
    {
        await _turn.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_lastAsked is { } last)
            {
                var remaining = CivitaiApiGateway.BackgroundInterval * cooldown.IntervalMultiplier - TimeSpan.FromMilliseconds(_clock() - last);
                if (remaining > TimeSpan.Zero) await _delay(remaining, ct).ConfigureAwait(false);
            }

            // After the door's own wait: a cooldown the API drew during it counts too (review round 2).
            await cooldown.WaitAsync(ct).ConfigureAwait(false);
            await pacer.WaitAsync(TimeSpan.Zero, ct).ConfigureAwait(false);
            _lastAsked = _clock();
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <param name="status">Null: there was no answer at all.</param>
    private static PreviewFetchOutcome OutcomeOf(HttpStatusCode? status) => status switch
    {
        null => PreviewFetchOutcome.NoConnection,
        HttpStatusCode.NotFound or HttpStatusCode.Gone => PreviewFetchOutcome.Gone,
        HttpStatusCode.TooManyRequests => PreviewFetchOutcome.RateLimited,
        HttpStatusCode.RequestTimeout => PreviewFetchOutcome.Failed,
        >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError => PreviewFetchOutcome.Refused,
        _ => PreviewFetchOutcome.Failed,
    };

    /// <summary>A type of its own, so that no refusal of the site client is taken for it.</summary>
    private sealed class TooLargeException : Exception;

    /// <summary>Takes <see cref="MaxBytes"/> and not one byte more.</summary>
    private sealed class LimitedBuffer : Stream
    {
        private readonly MemoryStream _bytes = new();

        public byte[] ToArray() => _bytes.ToArray();

        public override long Length => _bytes.Length;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Position { get => _bytes.Position; set => throw new NotSupportedException(); }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (_bytes.Length + buffer.Length > MaxBytes) throw new TooLargeException();
            _bytes.Write(buffer);
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Write(buffer.Span);
            return ValueTask.CompletedTask;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
