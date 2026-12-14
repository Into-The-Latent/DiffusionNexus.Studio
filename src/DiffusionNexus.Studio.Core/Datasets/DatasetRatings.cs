using System.Text.Json;
using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Selection;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>
/// The ratings of a version's pictures: <c>.ratings.json</c> in its folder, by file name. The rules are the old app's
/// (<c>ImageRatingStore</c>), because both apps write the file:
/// <list type="bullet">
/// <item>Once the file is there, it alone decides.</item>
/// <item>Without it, the older <c>picture.rating</c> files count. The first change of a rating converts the folder.</item>
/// <item>A damaged file means "no ratings" and is set aside on the next change; one that cannot be read is never replaced.</item>
/// </list>
/// </summary>
public static class DatasetRatings
{
    internal const string FileName = ".ratings.json";
    internal const string OldExtension = ".rating";

    private const string ReadyWord = "Approved";
    private const string TrashWord = "Rejected";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    internal enum FileState
    {
        Missing,
        Valid,
        Damaged,
        Unreadable
    }

    /// <summary>
    /// Changes the ratings of some pictures, by file name; None removes one. The file is read again first, so a change the
    /// old app made meanwhile stays. Throws <see cref="DatasetFileException"/> and changes nothing when it cannot.
    /// </summary>
    public static void Set(string versionFolder, IReadOnlyDictionary<string, ImageRating> ratings)
    {
        ArgumentNullException.ThrowIfNull(ratings);

        var changes = ratings.Where(r => DatasetFiles.IsMedia(r.Key)).ToList();
        if (changes.Count == 0) return;

        var loaded = Load(versionFolder);
        if (loaded.State == FileState.Unreadable)
            throw new DatasetFileException("The ratings of this version are in use by another program, so they were not changed.");

        try
        {
            // Clearing a picture that has no rating is no change, so it converts nothing either.
            if (changes.All(c => c.Value == ImageRating.None && !loaded.Ratings.ContainsKey(c.Key)
                                 && !(loaded.State == FileState.Missing && File.Exists(OldPath(versionFolder, c.Key)))))
            {
                return;
            }

            var entries = new Dictionary<string, ImageRating>(loaded.Ratings, StringComparer.OrdinalIgnoreCase);
            var names = new DirectoryInfo(versionFolder).EnumerateFiles().Select(f => f.Name).ToList();
            if (changes.Where(c => c.Value != ImageRating.None).Select(c => c.Key).Except(names, StringComparer.OrdinalIgnoreCase).FirstOrDefault() is { } missing)
                throw new DatasetFileException($"{missing} is no longer there, so the rating was not saved.");

            var oldFiles = loaded.State == FileState.Missing ? TakeOverOldFiles(versionFolder, names, entries) : [];

            var changed = false;
            foreach (var (name, rating) in changes)
            {
                if (rating == ImageRating.None)
                {
                    changed |= entries.Remove(name);
                }
                else
                {
                    changed |= !entries.TryGetValue(name, out var before) || before != rating;
                    entries[name] = rating;
                }
            }

            if (!changed && oldFiles.Count == 0 && loaded.State == FileState.Valid) return;

            // Entries of pictures that are gone would rate the next picture of that name.
            var present = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var gone in entries.Keys.Where(n => !present.Contains(n)).ToList()) entries.Remove(gone);

            var path = Path.Combine(versionFolder, FileName);
            if (loaded.State == FileState.Damaged) File.Move(path, path + ".bad", overwrite: true);
            Write(path, entries);

            // Last: should one stay, it no longer counts.
            foreach (var file in oldFiles) AtomicFile.TryDelete(file);
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            throw new DatasetFileException($"The rating could not be saved: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// The pictures were deleted: their ratings go too. Never throws, because the pictures are gone either way, and a
    /// stale entry is dropped by the next change. Deleting does not convert a folder with older rating files.
    /// </summary>
    public static void Forget(string versionFolder, IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        var gone = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            var loaded = Load(versionFolder);
            if (loaded.State == FileState.Valid && loaded.Ratings.Keys.Any(gone.Contains))
            {
                Write(Path.Combine(versionFolder, FileName),
                    loaded.Ratings.Where(r => !gone.Contains(r.Key)).ToDictionary(r => r.Key, r => r.Value));
            }

            // "a.rating" belongs to a.png and a.jpg alike: it goes with the last of them.
            var inUse = new DirectoryInfo(versionFolder).EnumerateFiles()
                .Where(f => DatasetFiles.IsMedia(f.Name) && !gone.Contains(f.Name))
                .Select(f => DatasetFiles.BaseName(f.Name))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var name in gone.Where(n => !inUse.Contains(DatasetFiles.BaseName(n))))
                AtomicFile.TryDelete(OldPath(versionFolder, name));
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            // See above.
        }
    }

    // Every older rating file of the folder goes into the entries, for each picture of its base name. Throws when one
    // cannot be read: its rating would be lost.
    private static List<string> TakeOverOldFiles(string versionFolder, List<string> names, Dictionary<string, ImageRating> entries)
    {
        var media = names.Where(DatasetFiles.IsMedia).ToLookup(DatasetFiles.BaseName, StringComparer.OrdinalIgnoreCase);
        var files = new List<string>();
        foreach (var name in names.Where(n => string.Equals(Path.GetExtension(n), OldExtension, StringComparison.OrdinalIgnoreCase)))
        {
            var path = Path.Combine(versionFolder, name);
            files.Add(path);
            if (Parse(AtomicFile.ReadAllText(path)) is not { } rating) continue;

            foreach (var picture in media[DatasetFiles.BaseName(name)]) entries.TryAdd(picture, rating);
        }

        return files;
    }

    private static void Write(string path, IReadOnlyDictionary<string, ImageRating> entries)
    {
        var ratings = new JsonObject();
        foreach (var (name, rating) in entries.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase))
            ratings[name] = Word(rating);

        AtomicFile.WriteAllText(path, new JsonObject { ["version"] = 1, ["ratings"] = ratings }.ToJsonString(Indented));
    }

    private static string OldPath(string versionFolder, string name) =>
        Path.Combine(versionFolder, Path.ChangeExtension(name, OldExtension));

    internal sealed record Loaded(FileState State, IReadOnlyDictionary<string, ImageRating> Ratings, string? Error = null);

    internal static Loaded Load(string versionFolder)
    {
        var none = new Dictionary<string, ImageRating>(StringComparer.OrdinalIgnoreCase);
        var path = Path.Combine(versionFolder, FileName);
        if (!File.Exists(path)) return new Loaded(FileState.Missing, none);

        try
        {
            using var document = AtomicFile.Parse(path, text => JsonDocument.Parse(text));
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("ratings", out var ratings)
                || ratings.ValueKind != JsonValueKind.Object)
            {
                return new Loaded(FileState.Damaged, none);
            }

            foreach (var entry in ratings.EnumerateObject())
            {
                if (entry.Value.ValueKind == JsonValueKind.String && Parse(entry.Value.GetString()) is { } rating)
                    none[entry.Name] = rating;
            }

            return new Loaded(FileState.Valid, none);
        }
        catch (JsonException)
        {
            return new Loaded(FileState.Damaged, none);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Loaded(FileState.Unreadable, none, $"The ratings of this version cannot be read: {ex.Message}");
        }
    }

    /// <summary>The rating in a picture's older file; None when there is none or it cannot be read.</summary>
    internal static ImageRating ReadOld(string mediaPath)
    {
        try
        {
            var path = Path.ChangeExtension(mediaPath, OldExtension);
            return File.Exists(path) ? Parse(AtomicFile.ReadAllText(path)) ?? ImageRating.None : ImageRating.None;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ImageRating.None;
        }
    }

    internal static ImageRating? Parse(string? word) => word?.Trim().ToUpperInvariant() switch
    {
        "APPROVED" => ImageRating.Ready,
        "REJECTED" => ImageRating.Trash,
        _ => null
    };

    internal static string Word(ImageRating rating) => rating == ImageRating.Ready ? ReadyWord : TrashWord;
}
