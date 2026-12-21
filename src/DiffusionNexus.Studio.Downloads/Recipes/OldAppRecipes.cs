using System.Globalization;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Downloads.Recipes;

/// <summary>What bringing the old app's recipes over did.</summary>
/// <param name="Copied">Recipe folders copied into Studio's store.</param>
/// <param name="AlreadyThere">Recipes Studio already had: never overwritten.</param>
/// <param name="Skipped">Recipe folders without a <c>recipe.json</c>, deleted in Studio meanwhile, or whose files could not be
/// read right now (owed).</param>
public sealed record OldAppRecipesResult(int Copied, int AlreadyThere, int Skipped)
{
    /// <summary>The picture ids copied, so the page can be told.</summary>
    public IReadOnlyList<long> CopiedIds { get; init; } = [];

    /// <summary>The picture ids whose copy failed for a passing reason: tried again at the next start.</summary>
    public IReadOnlyList<long> OwedIds { get; init; } = [];
}

/// <summary>
/// The old app's recipes, brought over once (#49). Its store has the same layout and JSON as Studio's (#48), so each recipe
/// folder Studio does not have yet is copied as it is: the JSON unread, so "kept" comes with it, and an unreadable one stays
/// an unreadable card. The old folder is only read: nothing in it is written, moved or deleted, and its files are opened
/// sharing read and write, so the old app can go on with them.
/// </summary>
/// <remarks>
/// <para>
/// The marker <see cref="MarkerName"/> in Studio's folder is the one truth of what is still to bring over (review round 1 of
/// #49): one id per line, empty when nothing is. It is written <b>before</b> anything is copied. At the first start (no
/// marker) the ids of the old folder Studio does not have go on it, and only then the copy begins; a first marker that cannot
/// be written copies nothing in this start. So "no marker" always means "nothing was copied yet".
/// </para>
/// <para>
/// Each id leaves the marker the moment it is settled: copied, already there, without a <c>recipe.json</c>, or gone from the
/// old folder. One whose copy failed for a passing reason (a file another program held, an I/O error) stays on it and is tried
/// again at the next start. An interrupted run (the app closed, a crash) therefore leaves a marker that names exactly what is
/// left. A delete in Studio takes its ids off the marker first (<see cref="RecipeStore.Delete(IEnumerable{long}, out IReadOnlyList{string})"/>),
/// so a recipe the user deleted never comes back, also one still owed and pasted in Studio meanwhile.
/// </para>
/// <para>
/// One lock (<see cref="MarkerGate"/>) guards every read-change-write of the marker, the importer's and the delete's; the
/// importer's "is this id still on the marker? is the target there? move the staged folder into place, take the id off" is
/// one step under it, so a delete that ran in between wins. Files are never copied under it.
/// </para>
/// </remarks>
public static class OldAppRecipes
{
    /// <summary>The marker in Studio's recipes folder: what of the old app's recipes is still to bring over, one id per line.</summary>
    public const string MarkerName = "old-app-recipes-read";

    /// <summary>The old app's recipes, beside its <c>Data</c> folder.</summary>
    public const string FolderName = "Recipes";

    private const string JsonName = "recipe.json";

    /// <summary>Every read-change-write of a marker, the importer's and a delete's (any store, any root).</summary>
    internal static readonly object MarkerGate = new();

    /// <summary>
    /// Where the old app's recipes are: the folder <see cref="FolderName"/> in the old app's folder
    /// (<see cref="OldAppFolder.Find"/>, the waitlist's rule); null when this run reads none.
    /// </summary>
    public static string? OldRoot(string databasePath, bool ownDataFolder, string localAppData) =>
        OldAppFolder.Find(databasePath, ownDataFolder, localAppData) is { } folder ? Path.Combine(folder, FolderName) : null;

    /// <summary>
    /// Brings over what the marker in <paramref name="newRoot"/> says is still to bring over; at the first start (no marker)
    /// first puts every recipe folder of <paramref name="oldRoot"/> whose picture id Studio does not have on it. A missing old
    /// root (or none) leaves nothing to bring over.
    /// </summary>
    /// <param name="copied">Called for each recipe that came over, after its id left the marker (not under any lock).</param>
    /// <param name="starting">Called once before the first copy, only when the marker names something to bring over.</param>
    /// <exception cref="IOException">The marker could not be read, or the first one could not be written: nothing was copied.</exception>
    public static async Task<OldAppRecipesResult> CopyAsync(string? oldRoot, string newRoot, CancellationToken ct = default,
        Action<long>? copied = null, Action? starting = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(newRoot);
        var marker = MarkerPath(newRoot);
        var oldThere = oldRoot is not null && Directory.Exists(oldRoot);

        int copiedCount = 0, alreadyThere = 0, skipped = 0;
        IReadOnlyList<long> owed;
        // Listed before the lock: a delete never waits for a look through the old folder.
        var found = !File.Exists(marker) && oldThere ? RecipeFolders(oldRoot!) : [];
        lock (MarkerGate)
        {
            if (File.Exists(marker))
            {
                owed = ReadOwed(marker);
            }
            else
            {
                // The first start: everything still to bring over is on the marker before the first folder arrives.
                var studioHas = found.Where(id => Directory.Exists(RecipeStore.FolderPath(newRoot, id))).ToHashSet();
                alreadyThere = studioHas.Count;
                owed = [.. found.Where(id => !studioHas.Contains(id))];
                Directory.CreateDirectory(newRoot);
                WriteOwed(marker, owed);
            }
        }

        if (owed.Count == 0)
            return new OldAppRecipesResult(0, alreadyThere, 0);

        if (!oldThere)
        {
            // The old folder is gone: nothing of it can come over any more.
            TryTakeOff(marker, owed);
            return new OldAppRecipesResult(0, alreadyThere, owed.Count);
        }

        starting?.Invoke();
        var ids = new List<long>();
        var stillOwed = new List<long>();
        foreach (var id in owed)
        {
            ct.ThrowIfCancellationRequested();
            switch (await CopyOneAsync(RecipeStore.FolderPath(oldRoot!, id), id, newRoot, marker, ct).ConfigureAwait(false))
            {
                case Outcome.Copied:
                    copiedCount++;
                    ids.Add(id);
                    copied?.Invoke(id);
                    break;
                case Outcome.AlreadyThere:
                    alreadyThere++;
                    break;
                case Outcome.Owed:
                    skipped++;
                    stillOwed.Add(id);
                    break;
                default:
                    // No recipe.json, the folder is gone, or deleted in Studio meanwhile: nothing to owe.
                    skipped++;
                    break;
            }
        }

        return new OldAppRecipesResult(copiedCount, alreadyThere, skipped) { CopiedIds = ids, OwedIds = stillOwed };
    }

    /// <summary>The marker of a recipes root.</summary>
    internal static string MarkerPath(string root) => Path.Combine(root, MarkerName);

    /// <summary>
    /// Takes the ids off the root's marker before they are deleted in Studio, so they never come back (under
    /// <see cref="MarkerGate"/>). The ids the marker names but could not be taken off for, with the reason; empty when there is
    /// no marker, it names none of them, or the rewrite worked.
    /// </summary>
    internal static (IReadOnlySet<long> Kept, string? Reason) TakeOffBeforeDelete(string root, IReadOnlyCollection<long> ids)
    {
        var marker = MarkerPath(root);
        lock (MarkerGate)
        {
            // Deleted while the marker still names them, they would come back at the next start. A marker that cannot be
            // read might name any of them.
            var named = ids.ToHashSet();
            try
            {
                if (!File.Exists(marker))
                    return (new HashSet<long>(), null);

                var owed = ReadOwed(marker);
                named = [.. ids.Where(owed.Contains)];
                if (named.Count == 0)
                    return (named, null);

                WriteOwed(marker, [.. owed.Where(id => !named.Contains(id))]);
                return (new HashSet<long>(), null);
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                return (named, MarkerProblem(ex.Message));
            }
        }
    }

    /// <summary>Why a recipe the marker names was not deleted.</summary>
    internal static string MarkerProblem(string reason) =>
        $"The list of old recipes still to bring over could not be changed ({reason.TrimEnd('.')}).";

    /// <summary>Every folder of the root whose name is a picture id in the store's form ("0042" and ".staging" are not), in id order.</summary>
    private static List<long> RecipeFolders(string root)
    {
        var ids = new List<long>();
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            var name = Path.GetFileName(folder);
            if (long.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                && name == id.ToString(CultureInfo.InvariantCulture))
            {
                ids.Add(id);
            }
        }

        ids.Sort();
        return ids;
    }

    /// <summary>The owed ids the marker lists; a line that is no id is left out.</summary>
    private static List<long> ReadOwed(string marker) =>
        [.. AtomicFile.ReadAllText(marker)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => long.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : -1)
            .Where(id => id >= 0)
            .Distinct()];

    private static void WriteOwed(string marker, IEnumerable<long> owed) =>
        AtomicFile.WriteAllText(marker, string.Concat(owed.Select(id => id.ToString(CultureInfo.InvariantCulture) + "\n")));

    /// <summary>Settles ids: off the marker. One that cannot be taken off now is settled again at the next start.</summary>
    private static void TryTakeOff(string marker, IReadOnlyCollection<long> ids)
    {
        lock (MarkerGate)
        {
            try
            {
                var owed = ReadOwed(marker);
                if (owed.Any(ids.Contains))
                    WriteOwed(marker, owed.Where(id => !ids.Contains(id)));
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                // Still on it: the next start finds it settled (already there, or nothing to copy) and takes it off then.
            }
        }
    }

    private enum Outcome { Copied, AlreadyThere, Owed, Skipped }

    /// <summary>
    /// The recipe's <c>recipe.json</c> and its <c>original.*</c> into a staging folder of the new root, then moved into place:
    /// never a half-copied recipe folder. Temp files (<c>.tmp</c>, <c>.download</c>) are not copied.
    /// </summary>
    private static async Task<Outcome> CopyOneAsync(string folder, long id, string newRoot, string marker, CancellationToken ct)
    {
        var target = RecipeStore.FolderPath(newRoot, id);
        var json = Path.Combine(folder, JsonName);
        if (!File.Exists(json))
        {
            TryTakeOff(marker, [id]);
            return Outcome.Skipped;
        }

        if (Directory.Exists(target))
        {
            TryTakeOff(marker, [id]);
            return Outcome.AlreadyThere;
        }

        var staging = RecipeStore.NewStagingFolder(newRoot, id);
        try
        {
            Directory.CreateDirectory(staging);
            await CopyFileAsync(json, Path.Combine(staging, JsonName), ct).ConfigureAwait(false);
            if (RecipeStore.OriginalNames.Select(n => Path.Combine(folder, n)).FirstOrDefault(File.Exists) is { } original)
                await CopyFileAsync(original, Path.Combine(staging, Path.GetFileName(original)), ct).ConfigureAwait(false);

            lock (MarkerGate)
            {
                // A delete in Studio took it off meanwhile (an owed recipe pasted and deleted): it stays away.
                var owed = ReadOwed(marker);
                if (!owed.Contains(id))
                    return Outcome.Skipped;

                // Studio may have saved the same picture meanwhile (pasted during the copy): its own folder wins.
                var outcome = Outcome.AlreadyThere;
                if (!Directory.Exists(target))
                {
                    Directory.Move(staging, target);
                    outcome = Outcome.Copied;
                }

                try
                {
                    WriteOwed(marker, owed.Where(other => other != id));
                }
                catch (Exception ex) when (AtomicFile.IsIo(ex))
                {
                    // The folder is there: the next start finds it there and takes the id off then.
                }

                return outcome;
            }
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            // A file another program holds, a passing I/O error: owed, tried again at the next start.
            if (!Directory.Exists(target))
                return Outcome.Owed;

            TryTakeOff(marker, [id]);
            return Outcome.AlreadyThere;
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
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
