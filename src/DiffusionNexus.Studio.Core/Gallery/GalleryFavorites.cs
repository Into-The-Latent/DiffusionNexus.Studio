using System.Text.Json;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Gallery;

/// <summary>
/// The favorites of a gallery folder (#77): <c>.favorites.json</c> in it, a list of file names. The format is the old app's
/// (<c>ImageFavoritesService</c>), because both apps write the file. What Studio does more carefully:
/// <list type="bullet">
/// <item>The file is read again right before each change; the old app keeps what it read once.</item>
/// <item>A damaged file means "no favorites" and is set aside on the next change; one that cannot be read is never replaced.</item>
/// </list>
/// Names compare without regard to case.
/// </summary>
public static class GalleryFavorites
{
    public const string FileName = ".favorites.json";

    // Entries the listing does not hold are looked for one by one up to here; for more, another listing is quicker.
    private const int LookedForSingly = 16;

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
    public static IReadOnlySet<string> Set(string folder, IReadOnlyCollection<string> names, bool favorite) =>
        Set(folder, names, favorite, static f => Directory.EnumerateFiles(f).Select(p => Path.GetFileName(p)));

    /// <param name="namesIn">Lists the names of a folder's files. Tests write into the folder meanwhile, and count the listings.</param>
    internal static IReadOnlySet<string> Set(string folder, IReadOnlyCollection<string> names, bool favorite, Func<string, IEnumerable<string>> namesIn)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(names);

        try
        {
            // First of all. A folder that cannot be listed (its drive was unplugged) would lose every entry, and with thousands of
            // files this takes long enough for the old app to write its list meanwhile. Between the read and the write only a few files
            // are asked for, or, in a list with many entries of gone files, the folder is listed once more; the next change finds none.
            var present = namesIn(folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (favorite && names.FirstOrDefault(n => !present.Contains(n)) is { } missing)
                throw new GalleryFileException($"{missing} is no longer there, so it was not made a favorite.");

            var loaded = Load(folder);
            if (loaded.Error is { } unreadable) throw new GalleryFileException(unreadable.Message, unreadable);

            var entries = new HashSet<string>(loaded.Names, StringComparer.OrdinalIgnoreCase);
            var isChanged = false;
            foreach (var name in names) isChanged |= favorite ? entries.Add(name) : entries.Remove(name);

            // Asked for again: a picture that came after the listing may have got its star from the old app already. An entry with a
            // path in it is no file of this folder.
            var unlisted = entries.Where(n => !present.Contains(n)).ToList();
            var now = unlisted.Count > LookedForSingly ? namesIn(folder).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
            foreach (var name in unlisted)
            {
                if (now?.Contains(name) ?? (Path.GetFileName(name) == name && File.Exists(Path.Join(folder, name)))) continue;

                entries.Remove(name);
                isChanged = true;
            }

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
