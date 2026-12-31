using System.Security.Cryptography;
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

    // Of an earlier Studio, which ended while it copied. One that is still being written is younger.
    private static readonly TimeSpan Forgotten = TimeSpan.FromHours(1);

    private IReadOnlyList<string> Made { get; init; } = [];

    /// <summary>Why the picture that was asked for is not there; null: it is, or none was.</summary>
    public string? PictureProblem { get; private init; }

    /// <summary>
    /// Copies the files under this name, with a number when another file has it. The very same file that is there already is taken as the copy, and of a pair only the half that is missing is
    /// put there. Throws <see cref="DatasetFileException"/> or the caller's cancel, and leaves nothing then.
    /// </summary>
    /// <param name="picture">Becomes "{name}.preview.jpg" beside them, or "{name}.preview_2.jpg" beside another picture. One that cannot be copied is left out.</param>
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
            ClearAway(folder, nowUtc);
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

    private static void ClearAway(string folder, DateTime nowUtc)
    {
        foreach (var part in new DirectoryInfo(folder).EnumerateFiles(".studio-*.part").Where(f => nowUtc - f.LastWriteTimeUtc > Forgotten).ToList()) AtomicFile.TryDelete(part.FullName);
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
            if (!SafetensorsHeader.IsWhole(from)) throw new DatasetFileException($"{before.Name} is not whole. AI-Toolkit may still be writing it: try again in a moment.");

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

    private static LoraCopy Place(List<(string Part, string End, string Sha256, long Size)> files, string? picture, string folder, string name)
    {
        for (var n = 1; ; n++)
        {
            var stem = Path.Combine(folder, n == 1 ? name : $"{name}_{n}");
            var targets = files.ConvertAll(f =>
            {
                var file = new OwnLoraFile(stem + f.End + Extension, f.Sha256, f.Size);
                return file with { IsNew = !IsThere(file) };
            });
            var missing = targets.FindAll(t => t.IsNew);
            if (missing.Exists(t => File.Exists(t.Path))) continue;

            // A picture alone may be of a LoRA that was deleted: other programs would show it for this one. Unless it is the very one that belongs here.
            if (missing.Count == targets.Count && PictureOf(stem) is { } lone && !IsSame(lone, picture)) continue;
            if (!TryMove([.. files.Where((_, i) => targets[i].IsNew).Select(f => f.Part)], missing.ConvertAll(t => t.Path))) continue;

            var (there, isCopied, problem) = PictureFor(picture, stem);
            return new LoraCopy(targets, there) { PictureProblem = problem, Made = [.. missing.Select(t => t.Path), .. isCopied ? [there!] : Array.Empty<string>()] };
        }
    }

    // The one that was asked for, wherever it is by now. Another one that is there may be the user's: it stays, under its name.
    private static (string? Path, bool IsCopied, string? Problem) PictureFor(string? picture, string stem)
    {
        if (picture is null) return (PictureOf(stem), false, null);

        for (var n = 1; ; n++)
        {
            var pattern = stem + (n == 1 ? ".preview" : $".preview_{n}");
            if (PictureLike(pattern) is { } there)
            {
                if (IsSame(there, picture)) return (there, false, null);
                continue;
            }

            var target = pattern + Path.GetExtension(picture).ToLowerInvariant();
            try
            {
                AtomicFile.Copy(picture, target);
                return (target, true, null);
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                // One that cannot be read is no other picture either: the LoRA keeps what it has.
                return (null, false, ex.Message);
            }
        }
    }

    private static bool IsSame(string there, string? picture)
    {
        if (picture is null) return false;

        try
        {
            return new FileInfo(there).Length == new FileInfo(picture).Length && AtomicFile.ReadAllBytes(there).AsSpan().SequenceEqual(AtomicFile.ReadAllBytes(picture));
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return false;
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
                for (var back = 0; back < i; back++) TakeBack(to[back], from[back]);
                if (File.Exists(to[i])) return false;
                throw;
            }
        }

        return true;
    }

    // Half a pair must not stay under its name: it looks like a LoRA. What goes is only a copy.
    private static void TakeBack(string from, string to)
    {
        try
        {
            File.Move(from, to);
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            AtomicFile.TryDelete(from);
        }
    }

    private static string? PictureOf(string stem) => PictureLike(stem + ".preview");

    private static string? PictureLike(string path) =>
        Directory.EnumerateFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".*").FirstOrDefault(DatasetFiles.IsImage);
}
