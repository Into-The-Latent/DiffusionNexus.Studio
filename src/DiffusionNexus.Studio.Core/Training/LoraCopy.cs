using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Core.Training;

/// <summary>A saved step of a training, copied into a LoRA folder. AI-Toolkit's own file stays: going on with the training needs it.</summary>
/// <param name="Files">Where they are now.</param>
/// <param name="Picture">Beside them; null: none, or it could not be copied.</param>
public sealed record LoraCopy(IReadOnlyList<OwnLoraFile> Files, string? Picture)
{
    private const string Extension = ".safetensors";

    // Whoever writes a file may not have begun with the next part of it. AI-Toolkit writes in place.
    private static readonly TimeSpan Settled = TimeSpan.FromSeconds(10);

    private IReadOnlyList<string> Made { get; init; } = [];

    /// <summary>
    /// Copies the files under this name, with a number when another file has it. The very same file that is there already is taken as the copy. Throws <see cref="DatasetFileException"/> or the
    /// caller's cancel, and leaves nothing then.
    /// </summary>
    /// <param name="picture">Becomes "{name}.preview.jpg" beside them. One that cannot be copied is left out.</param>
    /// <param name="folder">Made when it is not there.</param>
    /// <param name="progress">In percent.</param>
    public static async Task<LoraCopy> MakeAsync(SavedStep step, string? picture, string folder, string name, DateTime nowUtc, IProgress<FileProgress>? progress, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(name);
        if (DatasetNames.WhyNot(name, []) is { } problem) throw new DatasetFileException(problem);

        var parts = new List<string>();
        try
        {
            Directory.CreateDirectory(folder);
            var files = new List<(string Part, string End, string Sha256, long Size)>();
            var all = step.Files.Sum(f => Source(f, nowUtc).Length);
            var done = 0L;
            foreach (var source in step.Files)
            {
                var part = Path.Combine(folder, $".studio-{Guid.NewGuid():N}.part");
                parts.Add(part);
                var before = done;
                var (sha256, size) = await CopyAsync(source, part, nowUtc, bytes => progress?.Report(new FileProgress((int)((before + bytes) * 100 / Math.Max(1, all)), 100)), ct).ConfigureAwait(false);
                done += size;
                files.Add((part, EndOf(source), sha256, size));
            }

            return await Task.Run(() => Place(files, picture, folder, name), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex) || ex is NotSupportedException)
        {
            throw new DatasetFileException($"The LoRA could not be copied: {ex.Message}", ex);
        }
        finally
        {
            parts.ForEach(AtomicFile.TryDelete);
        }
    }

    /// <summary>Deletes what was copied, and nothing that was there before.</summary>
    public void TakeBack()
    {
        foreach (var path in Made) AtomicFile.TryDelete(path);
    }

    /// <summary>What a file of a pair keeps of its name; empty: it is no pair.</summary>
    public static string EndOf(string source)
    {
        var name = Path.GetFileNameWithoutExtension(source);
        return new[] { "_high_noise", "_low_noise" }.FirstOrDefault(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase)) ?? "";
    }

    private static FileInfo Source(string path, DateTime nowUtc)
    {
        var file = new FileInfo(path);
        if (!file.Exists) throw new DatasetFileException($"{file.Name} is not there any more. AI-Toolkit keeps only the newest steps of a training.");
        if (nowUtc - file.LastWriteTimeUtc < Settled) throw new DatasetFileException($"{file.Name} was saved only a moment ago. Try again in a few seconds.");
        return file;
    }

    private static async Task<(string Sha256, long Size)> CopyAsync(string source, string part, DateTime nowUtc, Action<long> tell, CancellationToken ct)
    {
        var before = Source(source, nowUtc);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var size = 0L;
        using (var from = AtomicFile.OpenRead(source))
        {
            if (!await IsWholeAsync(from, ct).ConfigureAwait(false)) throw new DatasetFileException($"{before.Name} is not whole. AI-Toolkit may still be writing it: try again in a moment.");

            from.Position = 0;
            await using var to = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[1 << 20];
            int read;
            while ((read = await from.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                await to.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                tell(size += read);
            }

            await to.FlushAsync(ct).ConfigureAwait(false);
        }

        ct.ThrowIfCancellationRequested();
        var after = new FileInfo(source);
        if (after.Exists && (after.Length != before.Length || after.LastWriteTimeUtc != before.LastWriteTimeUtc) || size != before.Length)
            throw new DatasetFileException($"{before.Name} was changed while it was copied. Try again.");

        return (Convert.ToHexStringLower(hash.GetHashAndReset()), size);
    }

    // The format begins with the length of its header, and that says where the last number ends.
    private static async Task<bool> IsWholeAsync(FileStream file, CancellationToken ct)
    {
        var (all, length) = (file.Length, new byte[8]);
        if (await file.ReadAtLeastAsync(length, 8, throwOnEndOfStream: false, ct).ConfigureAwait(false) < 8) return false;

        var header = BinaryPrimitives.ReadInt64LittleEndian(length);
        if (header is <= 0 or > 100_000_000 || header > all - 8) return false;

        var text = new byte[header];
        await file.ReadExactlyAsync(text, ct).ConfigureAwait(false);
        try
        {
            using var json = JsonDocument.Parse(text);
            var end = json.RootElement.EnumerateObject().Where(p => p.Name != "__metadata__").Max(p => p.Value.GetProperty("data_offsets")[1].GetInt64());
            return all == 8 + header + end;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    private static LoraCopy Place(List<(string Part, string End, string Sha256, long Size)> files, string? picture, string folder, string name)
    {
        for (var n = 1; ; n++)
        {
            var stem = Path.Combine(folder, n == 1 ? name : $"{name}_{n}");
            var targets = files.ConvertAll(f => new OwnLoraFile(stem + f.End + Extension, f.Sha256, f.Size));
            if (targets.TrueForAll(IsThere)) return new LoraCopy(targets, PictureOf(stem));

            // A picture alone may be of a LoRA that was deleted: it would be shown for this one by other programs.
            if (targets.Exists(t => File.Exists(t.Path)) || PictureOf(stem) is not null) continue;
            if (!TryMove(files.ConvertAll(f => f.Part), targets.ConvertAll(t => t.Path))) continue;

            var copied = CopyPicture(picture, stem);
            return new LoraCopy(targets, copied) { Made = [.. targets.Select(t => t.Path), .. copied is null ? Array.Empty<string>() : [copied]] };
        }
    }

    private static bool IsThere(OwnLoraFile file)
    {
        try
        {
            var there = new FileInfo(file.Path);
            if (!there.Exists || there.Length != file.SizeBytes) return false;

            using var stream = AtomicFile.OpenRead(file.Path);
            return Convert.ToHexStringLower(SHA256.HashData(stream)) == file.Sha256;
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return false;
        }
    }

    // False: somebody else has taken one of the names meanwhile.
    private static bool TryMove(List<string> from, List<string> to)
    {
        for (var i = 0; i < from.Count; i++)
        {
            try
            {
                AtomicFile.Patiently(() => File.Move(from[i], to[i]));
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                for (var back = 0; back < i; back++) File.Move(to[back], from[back]);
                if (File.Exists(to[i])) return false;
                throw;
            }
        }

        return true;
    }

    private static string? PictureOf(string stem) =>
        Directory.EnumerateFiles(Path.GetDirectoryName(stem)!, Path.GetFileName(stem) + ".preview.*").FirstOrDefault(DatasetFiles.IsImage);

    private static string? CopyPicture(string? picture, string stem)
    {
        if (picture is null) return null;

        var target = stem + ".preview" + Path.GetExtension(picture).ToLowerInvariant();
        try
        {
            AtomicFile.Copy(picture, target);
            return target;
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return null;
        }
    }
}
