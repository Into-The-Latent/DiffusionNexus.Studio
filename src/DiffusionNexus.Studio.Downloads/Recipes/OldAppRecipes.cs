using System.Globalization;

namespace DiffusionNexus.Studio.Downloads.Recipes;

/// <summary>What bringing the old app's recipes over did.</summary>
/// <param name="Copied">Recipe folders copied into Studio's store.</param>
/// <param name="AlreadyThere">Recipes Studio already had: never overwritten.</param>
/// <param name="Skipped">Recipe folders without a <c>recipe.json</c>, or whose files could not be read.</param>
public sealed record OldAppRecipesResult(int Copied, int AlreadyThere, int Skipped)
{
    /// <summary>The picture ids copied, so the page can be told.</summary>
    public IReadOnlyList<long> CopiedIds { get; init; } = [];
}

/// <summary>
/// The old app's recipes, brought over once (#49). Its store has the same layout and JSON as Studio's (#48), so each recipe
/// folder Studio does not have yet is copied as it is: the JSON unread, so "kept" comes with it, and an unreadable one stays
/// an unreadable card. The old folder is only read: nothing in it is written, moved or deleted, and its files are opened
/// sharing read and write, so the old app can go on with them. A marker in Studio's folder says it was done, so a recipe the
/// user deletes afterwards does not come back.
/// </summary>
public static class OldAppRecipes
{
    /// <summary>The marker in Studio's recipes folder: the old app's recipes were looked at.</summary>
    public const string MarkerName = "old-app-recipes-read";

    /// <summary>The old app's recipes, beside its <c>Data</c> folder.</summary>
    public const string FolderName = "Recipes";

    private const string JsonName = "recipe.json";

    /// <summary>
    /// Where the old app's recipes are: the folder <see cref="FolderName"/> in the old app's folder
    /// (<see cref="OldAppFolder.Find"/>, the waitlist's rule); null when this run reads none.
    /// </summary>
    public static string? OldRoot(string databasePath, bool ownDataFolder, string localAppData) =>
        OldAppFolder.Find(databasePath, ownDataFolder, localAppData) is { } folder ? Path.Combine(folder, FolderName) : null;

    /// <summary>
    /// Copies each recipe folder of <paramref name="oldRoot"/> whose picture id Studio does not have, once. With the marker
    /// in <paramref name="newRoot"/> nothing is done; a missing old root (or none) only sets the marker.
    /// </summary>
    public static async Task<OldAppRecipesResult> CopyAsync(string? oldRoot, string newRoot, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(newRoot);
        var marker = Path.Combine(newRoot, MarkerName);
        if (File.Exists(marker)) return new OldAppRecipesResult(0, 0, 0);

        int copied = 0, alreadyThere = 0, skipped = 0;
        var ids = new List<long>();
        if (oldRoot is not null && Directory.Exists(oldRoot))
        {
            foreach (var folder in Directory.EnumerateDirectories(oldRoot))
            {
                ct.ThrowIfCancellationRequested();
                // Only a recipe folder: its name is a picture id in the store's form ("0042" and ".staging" are not).
                var name = Path.GetFileName(folder);
                if (!long.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                    || name != id.ToString(CultureInfo.InvariantCulture))
                {
                    continue;
                }

                var target = RecipeStore.FolderPath(newRoot, id);
                if (Directory.Exists(target))
                {
                    alreadyThere++;
                    continue;
                }

                switch (await CopyOneAsync(folder, id, newRoot, target, ct).ConfigureAwait(false))
                {
                    case Outcome.Copied:
                        copied++;
                        ids.Add(id);
                        break;
                    case Outcome.AlreadyThere:
                        alreadyThere++;
                        break;
                    default:
                        skipped++;
                        break;
                }
            }
        }

        Directory.CreateDirectory(newRoot);
        await File.WriteAllTextAsync(marker, string.Empty, ct).ConfigureAwait(false);
        return new OldAppRecipesResult(copied, alreadyThere, skipped) { CopiedIds = ids };
    }

    private enum Outcome { Copied, AlreadyThere, Skipped }

    /// <summary>
    /// The recipe's <c>recipe.json</c> and its <c>original.*</c> into a staging folder of the new root, then moved into place:
    /// never a half-copied recipe folder. Temp files (<c>.tmp</c>, <c>.download</c>) are not copied.
    /// </summary>
    private static async Task<Outcome> CopyOneAsync(string folder, long id, string newRoot, string target, CancellationToken ct)
    {
        var json = Path.Combine(folder, JsonName);
        if (!File.Exists(json)) return Outcome.Skipped;

        var staging = RecipeStore.NewStagingFolder(newRoot, id);
        try
        {
            Directory.CreateDirectory(staging);
            await CopyFileAsync(json, Path.Combine(staging, JsonName), ct).ConfigureAwait(false);
            if (RecipeStore.OriginalNames.Select(n => Path.Combine(folder, n)).FirstOrDefault(File.Exists) is { } original)
                await CopyFileAsync(original, Path.Combine(staging, Path.GetFileName(original)), ct).ConfigureAwait(false);

            // Studio may have saved the same picture meanwhile (pasted during the copy): its own folder wins.
            if (Directory.Exists(target)) return Outcome.AlreadyThere;
            Directory.Move(staging, target);
            return Outcome.Copied;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Directory.Exists(target) ? Outcome.AlreadyThere : Outcome.Skipped;
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The store removes a day-old staging folder at its next start.
            }
        }
    }

    /// <summary>Reads sharing read, write and delete, so the old app is never held up; the copy is a plain new file.</summary>
    private static async Task CopyFileAsync(string source, string target, CancellationToken ct)
    {
        await using var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 81920, useAsync: true);
        await using var to = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 81920, useAsync: true);
        await from.CopyToAsync(to, ct).ConfigureAwait(false);
    }
}
