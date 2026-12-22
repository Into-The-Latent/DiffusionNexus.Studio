using System.Text.Json;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Gallery;

/// <summary>
/// The favorites of a gallery folder (#77): <c>.favorites.json</c> in it, a list of file names. The format is the old app's
/// (<c>ImageFavoritesService</c>), because both apps write the file. What Studio does more carefully:
/// <list type="bullet">
/// <item>The file is read again before each change; the old app keeps what it read once.</item>
/// <item>A damaged file means "no favorites" and is set aside on the next change; one that cannot be read is never replaced.</item>
/// </list>
/// Names compare without regard to case.
/// </summary>
public static class GalleryFavorites
{
    public const string FileName = ".favorites.json";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public enum FileState
    {
        Missing,
        Valid,
        Damaged,
        Unreadable
    }

    /// <param name="Names">Empty unless the file is <see cref="FileState.Valid"/>.</param>
    /// <param name="Error">Why it is <see cref="FileState.Unreadable"/>.</param>
    public sealed record Loaded(FileState State, IReadOnlySet<string> Names, Exception? Error = null);

    /// <summary>The favorites of a folder. Never throws for the file.</summary>
    public static Loaded Load(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var document = AtomicFile.Parse(Path.Join(folder, FileName), text => JsonDocument.Parse(text));
            if (document.RootElement.ValueKind != JsonValueKind.Array) return new Loaded(FileState.Damaged, names);

            names.UnionWith(document.RootElement.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!));
            return new Loaded(FileState.Valid, names);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new Loaded(FileState.Missing, names);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // The latter: half a character written as \ud800, which is no text.
            return new Loaded(FileState.Damaged, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return new Loaded(FileState.Unreadable, names, ex);
        }
    }

    /// <summary>
    /// Makes files of a folder favorites, or takes that back. The file is read again first, so a change the old app made meanwhile
    /// stays. Entries whose file is gone are dropped with it: the next file of that name would be born a favorite.
    /// </summary>
    /// <returns>The names that are in the file now.</returns>
    /// <exception cref="GalleryFileException">It could not be done; the favorites are as they were.</exception>
    public static IReadOnlySet<string> Set(string folder, IReadOnlyCollection<string> names, bool favorite)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(names);

        var loaded = Load(folder);
        if (loaded.Error is { } unreadable) throw new GalleryFileException(unreadable.Message, unreadable);

        try
        {
            // Before anything is written: a folder that cannot be listed (its drive was unplugged) would lose every entry.
            var present = Directory.EnumerateFiles(folder).Select(f => Path.GetFileName(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (favorite && names.FirstOrDefault(n => !present.Contains(n)) is { } missing)
                throw new GalleryFileException($"{missing} is no longer there, so it was not made a favorite.");

            var entries = new HashSet<string>(loaded.Names, StringComparer.OrdinalIgnoreCase);
            var isChanged = false;
            foreach (var name in names) isChanged |= favorite ? entries.Add(name) : entries.Remove(name);
            isChanged |= entries.RemoveWhere(n => !present.Contains(n)) > 0;
            if (!isChanged) return entries;

            var path = Path.Join(folder, FileName);
            if (entries.Count == 0)
            {
                AtomicFile.Patiently(() => File.Delete(path));
                return entries;
            }

            // As text and at once: these are the old app's bytes.
            var text = JsonSerializer.Serialize(entries.Order(StringComparer.OrdinalIgnoreCase), Indented);
            if (loaded.State == FileState.Damaged) File.Move(path, path + ".bad", overwrite: true);
            AtomicFile.WriteAllText(path, text);
            return entries;
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            throw new GalleryFileException(ex.Message, ex);
        }
    }
}
