using System.Security.Cryptography;

namespace DiffusionNexus.Studio.Downloads;

/// <summary>Where a download may land, and whether a file already there is byte-identical to it (no transfer needed).</summary>
public sealed record CollisionResolution(string TargetPath, bool ExistingContentMatches)
{
    /// <summary>
    /// The job's own stored name holds a file that cannot be read right now (another program holds it): it is neither passed
    /// over for a new name nor fetched into. <see cref="TargetPath"/> is that name.
    /// </summary>
    public bool InUse { get; init; }
}

/// <summary>
/// The one collision rule for every download, ported from the old app's <c>DownloadCollisionPolicy</c>. Civitai file names
/// are often generic ("V1.safetensors"), so two unrelated models routed to one folder collide. A name is used when it is
/// free; a file there with the expected SHA-256 IS this download and is reused; otherwise the next name is tried:
/// <c>{stem}_{suffix}{ext}</c> (the Civitai version id: unique per version, stable across retries), then
/// <c>{stem}_2</c>, <c>_3</c>, … (the old <c>LoraPathBuilder.EnumerateCandidateNames</c> order).
/// <para>
/// Stricter than the old policy in one place: the old one handed out the suffixed name even when it held other bytes,
/// trusting they were this version's earlier attempt, and overwrote them. Here a name that holds a file we cannot prove is
/// ours is never returned. A name another job of the queue is downloading into counts as taken.
/// </para>
/// </summary>
public static class CollisionPolicy
{
    /// <summary>How often a file that is there but held by another program is read before it counts as in use (#53 review).</summary>
    internal const int HeldReads = 10;

    /// <param name="fileName">Already safe (<see cref="DownloadNames.Safe"/>).</param>
    /// <param name="suffix">The version id; null or blank skips that candidate.</param>
    /// <param name="reserved">Whether another download holds the path.</param>
    /// <param name="ownPath">
    /// The job's own stored name, when it has one: a lone <c>&lt;name&gt;.part.json</c> beside it is the leftover of a kill
    /// between the transport's rename and its state delete, and does not make that name taken.
    /// </param>
    /// <param name="ownRetry">
    /// When above zero: the pause between reads of the job's own file while another program holds it (read up to
    /// <see cref="HeldReads"/> times before it counts as in use). Zero reads it once.
    /// </param>
    public static async Task<CollisionResolution> ResolveAsync(
        string targetDir, string fileName, string? suffix, string? expectedSha256, Func<string, bool> reserved, CancellationToken ct,
        string? ownPath = null, TimeSpan ownRetry = default)
    {
        ArgumentNullException.ThrowIfNull(reserved);

        // A transfer may write there: a name another job holds, one with an unfinished part (the transport would cut a foreign
        // "<name>.part" to nothing), a folder.
        bool Busy(string path) => reserved(path) || File.Exists(path + ".part") || Directory.Exists(path);

        // Taken for a new download: also a lone state file, except beside the job's own name (a kill's leftover there).
        bool Taken(string path)
        {
            var own = ownPath is not null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(ownPath), StringComparison.OrdinalIgnoreCase);
            return Busy(path) || (!own && File.Exists(path + ".part.json"));
        }

        // The files whose content was compared and is not this download's: each is read once (a 6 GB checkpoint takes
        // seconds, and every other download waits for the naming meanwhile).
        var notThis = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sha = string.IsNullOrWhiteSpace(expectedSha256) ? null : expectedSha256.Trim();

        // The job's own stored name first: its complete file may lie there (a kill in the transport's rename window). One that
        // cannot be read right now (another program holds it) is neither passed over for a new name nor fetched into.
        if (sha is not null && ownPath is not null && DownloadNames.LiesDirectlyIn(ownPath, targetDir) && File.Exists(ownPath) && !Taken(ownPath))
        {
            var hash = await HashPatientlyAsync(ownPath, ownRetry, ct).ConfigureAwait(false);
            if (hash is null && File.Exists(ownPath))
                return new CollisionResolution(ownPath, false) { InUse = true };

            if (string.Equals(hash, sha, StringComparison.OrdinalIgnoreCase))
                return new CollisionResolution(ownPath, true);

            notThis.Add(Path.GetFullPath(ownPath));
        }

        // With a hash, every name that may hold this download already (the plain one, the suffixed one, and the numbered
        // ones up to the first gap) is looked at before a free one is taken: an earlier copy is reused, never fetched again.
        // A complete file with a lone state file beside it is one too: a transfer always has its part and never writes over a
        // file that is there, so that state is what a kill between the transport's rename and its state delete left (#53:
        // also when the list never learned the job's name, because its save was refused).
        if (sha is not null)
        {
            foreach (var candidate in ExistingCandidateNames(targetDir, fileName, suffix))
            {
                var path = Path.Combine(targetDir, candidate);
                if (!File.Exists(path) || Busy(path) || notThis.Contains(Path.GetFullPath(path)))
                    continue;

                if (await MatchesAsync(path, sha, ct).ConfigureAwait(false))
                    return new CollisionResolution(path, true);

                notThis.Add(Path.GetFullPath(path));
            }
        }

        foreach (var candidate in CandidateNames(fileName, suffix))
        {
            var path = Path.Combine(targetDir, candidate);
            if (Taken(path))
                continue;

            if (!File.Exists(path))
                return new CollisionResolution(path, false);

            if (!notThis.Contains(Path.GetFullPath(path)) && await MatchesAsync(path, sha, ct).ConfigureAwait(false))
                return new CollisionResolution(path, true);
        }

        // CandidateNames never ends, so the loop above always returns.
        throw new InvalidOperationException("The collision-name sequence ended, which cannot happen.");
    }

    /// <summary>The plain and the suffixed name, then the numbered ones as long as a file is there under them.</summary>
    private static IEnumerable<string> ExistingCandidateNames(string targetDir, string fileName, string? suffix)
    {
        var index = 0;
        foreach (var candidate in CandidateNames(fileName, suffix))
        {
            var numbered = index++ >= (DownloadNames.SafeSuffix(suffix) is null ? 1 : 2);
            if (numbered && !File.Exists(Path.Combine(targetDir, candidate)))
                yield break;

            yield return candidate;
        }
    }

    /// <summary>The name, then the suffixed name, then the numbered ones, without end.</summary>
    public static IEnumerable<string> CandidateNames(string fileName, string? suffix)
    {
        yield return fileName;

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);

        // The suffix is made safe like a name, and dropped when nothing safe is left of it.
        if (DownloadNames.SafeSuffix(suffix) is { } safeSuffix)
            yield return $"{stem}_{safeSuffix}{extension}";

        for (var i = 2; ; i++)
            yield return $"{stem}_{i}{extension}";
    }

    /// <summary>Whether the file there has the SHA-256; false when none is given or the file cannot be read.</summary>
    internal static async Task<bool> MatchesAsync(string path, string? expectedSha256, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256))
            return false;

        // Unreadable, locked or access-denied: we cannot prove it is ours, so it is not.
        return await HashOfAsync(path, ct).ConfigureAwait(false) is { } actual
            && string.Equals(actual, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The file's SHA-256, read again while it is there but cannot be read (another program holds it a moment): up to
    /// <see cref="HeldReads"/> reads, <paramref name="retry"/> apart (zero: one read). Null when it is gone or still held.
    /// </summary>
    internal static async Task<string?> HashPatientlyAsync(string path, TimeSpan retry, CancellationToken ct)
    {
        for (var read = 1; ; read++)
        {
            if (await HashOfAsync(path, ct).ConfigureAwait(false) is { } hash)
                return hash;

            if (retry <= TimeSpan.Zero || read >= HeldReads || !File.Exists(path))
                return null;

            await Task.Delay(retry, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Raised before each file is read for its hash (tests count the reads of their own folder).</summary>
    internal static event Action<string>? Hashing;

    /// <summary>The file's SHA-256, upper-case hex; null when it cannot be read (not there, locked, access denied).</summary>
    internal static async Task<string?> HashOfAsync(string path, CancellationToken ct)
    {
        Hashing?.Invoke(path);
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
            return Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
