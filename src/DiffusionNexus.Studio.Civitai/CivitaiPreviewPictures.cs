using System.Net;
using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Civitai;

/// <inheritdoc cref="ICivitaiPreviewPictures" />
/// <remarks>
/// It asks for the address the picture endpoint sends a browser to, over the site client's download (no key, Civitai's own domains only, at every
/// redirect). The pacer and the cooldown are the gateway's: a 429 drawn here pauses the gateway too, and the other way round.
/// </remarks>
public sealed class CivitaiPreviewPictures(ICivitaiSiteClient site, ICivitaiRequestPacer pacer, CivitaiRateLimitCooldown cooldown)
    : ICivitaiPreviewPictures
{
    /// <summary>The largest picture taken: the answer is held in memory. A small still has about 50 KB.</summary>
    public const long MaxBytes = 4 * 1024 * 1024;

    public async Task<PreviewFetch> FetchAsync(string pictureUrl, bool isVideo, CancellationToken ct = default)
    {
        var address = isVideo ? CivitaiImageUrls.ToVideoPosterUrl(pictureUrl) : CivitaiImageUrls.ToThumbnailUrl(pictureUrl);
        if (address is null || !CivitaiSiteClient.IsPictureAddress(address))
            return new PreviewFetch(PreviewFetchOutcome.NotCivitai, Reason: CivitaiSiteClient.NotAPictureAddressText);

        try
        {
            // Cooldown first, then spacing, as the gateway does it: no point pacing into a wall.
            await cooldown.WaitAsync(ct).ConfigureAwait(false);
            await pacer.WaitAsync(CivitaiApiGateway.BackgroundInterval * cooldown.IntervalMultiplier, ct).ConfigureAwait(false);

            await using var buffer = new LimitedBuffer();
            await site.DownloadImageAsync(address, buffer, ct).ConfigureAwait(false);
            return buffer.Length > 0
                ? new PreviewFetch(PreviewFetchOutcome.Fetched, buffer.ToArray())
                : new PreviewFetch(PreviewFetchOutcome.Gone, Reason: "Civitai answered with an empty file.");
        }
        catch (TooLargeException)
        {
            return new PreviewFetch(PreviewFetchOutcome.TooLarge, Reason: "The picture is larger than 4 MB.");
        }
        catch (HttpRequestException ex)
        {
            if (ex.StatusCode == HttpStatusCode.TooManyRequests) cooldown.OnRateLimited(null);
            return new PreviewFetch(MayPass(ex.StatusCode) ? PreviewFetchOutcome.NotReachable : PreviewFetchOutcome.Gone, Reason: ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            // The site client's own refusals: sent on to another site, or too many times.
            return new PreviewFetch(PreviewFetchOutcome.Gone, Reason: ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Too slow, broken off, or anything nobody thought of: never said to be gone for good.
            return new PreviewFetch(PreviewFetchOutcome.NotReachable, Reason: ex.Message);
        }
    }

    /// <summary>No status: there was no answer at all.</summary>
    private static bool MayPass(HttpStatusCode? status) =>
        status is null or HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError;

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
