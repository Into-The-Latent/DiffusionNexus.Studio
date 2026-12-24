using System.Globalization;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Downloads.Recipes;

/// <summary>What bringing the old app's recipes over did.</summary>
/// <param name="Copied">Recipe folders copied into Studio's store.</param>
/// <param name="AlreadyThere">Recipes Studio already had: never overwritten.</param>
/// <param name="Skipped">Recipe folders without a <c>recipe.json</c>, deleted or saved in Studio meanwhile, or whose files could
/// not be read right now (owed).</param>
public sealed record OldAppRecipesResult(int Copied, int AlreadyThere, int Skipped)
{
    /// <summary>The picture ids copied, so the page can be told.</summary>
    public IReadOnlyList<long> CopiedIds { get; init; } = [];

    /// <summary>The picture ids whose copy failed for a passing reason: tried again at the next start.</summary>
    public IReadOnlyList<long> OwedIds { get; init; } = [];

    /// <summary>Why, for each of <see cref="OwedIds"/>: for the log.</summary>
    public IReadOnlyList<string> OwedReasons { get; init; } = [];
}

/// <summary>What <see cref="OldAppRecipes.KeepAway"/> did.</summary>
/// <param name="Kept">The ids that might still come over: a list could not be read or changed right now.</param>
/// <param name="Reason">Why, without a path; null when <paramref name="Kept"/> is empty.</param>
internal sealed record KeptAway(IReadOnlySet<long> Kept, string? Reason)
{
    /// <summary>Nothing to do: no list names the ids.</summary>
    public static KeptAway Nothing { get; } = new(new HashSet<long>(), null);

    /// <summary>The ids it took off the marker.</summary>
    public IReadOnlyList<long> TakenOff { get; init; } = [];

    /// <summary>The ids it added to the not-wanted list (no marker yet).</summary>
    public IReadOnlyList<long> Listed { get; init; } = [];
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
/// marker) the ids of the old folder Studio does not have and does not want (<see cref="NotWantedName"/>) go on it, and only
/// then the copy begins; a first marker that cannot be written copies nothing in this start. So "no marker" always means
/// "nothing was copied yet".
/// </para>
/// <para>
/// Each id leaves the marker the moment it is settled: copied, already there, without a <c>recipe.json</c>, or gone from the
/// old folder. One whose copy failed for a passing reason (a file another program held, an I/O error) stays on it and is tried
/// again at the next start. An interrupted run (the app closed, a crash) therefore leaves a marker that names exactly what is
/// left. A delete in Studio, and a save of Studio's own copy, keep their ids away first (<see cref="KeepAway"/>): off the
/// marker, or while there is no marker yet on the list <see cref="NotWantedName"/>, which the first marker leaves out (review
/// round 2). So a recipe the user deleted never comes back, also one still owed and pasted in Studio meanwhile, and also one
/// deleted after a first start that failed before its marker. A save of a new recipe that then fails gives its id back
/// (<see cref="PutBack"/>, review round 3): the one way an id returns to the marker after the first one.
/// </para>
/// <para>
/// One lock (<see cref="MarkerGate"/>) guards every read-change-write of the marker and of the not-wanted list in this
/// process, the importer's, the delete's and the save's; a lock file (<see cref="LockName"/>, opened sharing nothing) guards
/// the same steps across processes (review round 2: the stable build and a dev build share the folder). Always the gate
/// first, then the file. The importer's "is this id still on the marker? is the target there? move the staged folder into
/// place, take the id off" is one step under both, so a delete or a save that ran in between wins. Files are never copied
/// under them. A delete or a save first reads the marker under the gate alone and asks for the file only when a list
/// concerns its ids (<see cref="KeepAway"/>, review round 3). Both files are written durably: a power loss never leaves an
/// empty marker that reads as "nothing to bring over".
/// </para>
/// </remarks>
public static class OldAppRecipes
{
    /// <summary>The marker in Studio's recipes folder: what of the old app's recipes is still to bring over, one id per line.</summary>
    public const string MarkerName = "old-app-recipes-read";

    /// <summary>
    /// The ids deleted or saved in Studio while there is no marker yet, one per line (review round 2 of #49): the first marker
    /// leaves them out, then the list goes. With a marker it is neither read nor written.
    /// </summary>
    public const string NotWantedName = "old-app-recipes-not-wanted";

    /// <summary>
    /// The lock file across processes, opened sharing nothing for the length of one step on the two lists. It stays in place;
    /// it is no folder, so it is never listed or counted as a recipe.
    /// </summary>
    public const string LockName = "old-app-recipes.lock";

    /// <summary>The old app's recipes, beside its <c>Data</c> folder.</summary>
    public const string FolderName = "Recipes";

    /// <summary>Why a recipe was not deleted: the lists of what is still to bring over could not be changed. No path in it.</summary>
    internal const string ListProblemText = "Studio could not update its list of old recipes right now. Try again in a moment.";

    /// <summary>
    /// How often a delete or a save asks for the lock file, 60 ms apart (<see cref="AtomicFile.Patiently"/>): about a second
    /// (review round 3 of #49), so a delete is not refused while another Studio imports and takes the lock once per recipe.
    /// </summary>
    internal const int KeepAwayLockAttempts = 17;

    /// <summary>How often the importer asks for the lock file: a quarter of a second; an id it cannot settle stays owed.</summary>
    private const int ImportLockAttempts = 5;

    private const string JsonName = "recipe.json";

    /// <summary>Every read-change-write of a marker or a not-wanted list in this process (any store, any root).</summary>
    internal static readonly object MarkerGate = new();

    /// <summary>
    /// Where the old app's recipes are: the folder <see cref="FolderName"/> in the old app's folder
    /// (<see cref="OldAppFolder.Find"/>, the waitlist's rule); null when this run reads none.
    /// </summary>
    public static string? OldRoot(string databasePath, bool ownDataFolder, string localAppData) =>
        OldAppFolder.Find(databasePath, ownDataFolder, localAppData) is { } folder ? Path.Combine(folder, FolderName) : null;

    /// <summary>
    /// Brings over what the marker in <paramref name="newRoot"/> says is still to bring over; at the first start (no marker)
    /// first puts every recipe folder of <paramref name="oldRoot"/> whose picture id Studio neither has nor keeps away on it.
    /// A missing old root (or none) leaves nothing to bring over.
    /// </summary>
    /// <param name="copied">Called for each recipe that came over, after its id left the marker (not under any lock).</param>
    /// <param name="starting">Called once before the first copy, only when the marker names something to bring over.</param>
    /// <exception cref="IOException">The marker could not be read, the first one could not be written, or the lock file was
    /// held by another process: nothing was copied.</exception>
    public static Task<OldAppRecipesResult> CopyAsync(string? oldRoot, string newRoot, CancellationToken ct = default,
        Action<long>? copied = null, Action? starting = null) =>
        CopyAsync(oldRoot, newRoot, moving: null, ct, copied, starting);

    /// <inheritdoc cref="CopyAsync(string?, string, CancellationToken, Action{long}?, Action?)"/>
    /// <param name="moving">Test seam: runs before each try to move a copied folder into place, with the staging folder.</param>
    internal static async Task<OldAppRecipesResult> CopyAsync(string? oldRoot, string newRoot, Action<string>? moving, CancellationToken ct = default,
        Action<long>? copied = null, Action? starting = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(newRoot);
        var marker = MarkerPath(newRoot);
        var notWanted = NotWantedPath(newRoot);
        var oldThere = oldRoot is not null && Directory.Exists(oldRoot);

        int copiedCount = 0, alreadyThere = 0, skipped = 0;
        IReadOnlyList<long> owed;
        // Listed before the lock: a delete never waits for a look through the old folder.
        var found = !File.Exists(marker) && oldThere ? RecipeFolders(oldRoot!) : [];
        Directory.CreateDirectory(newRoot);
        lock (MarkerGate)
        {
            using var held = HoldLock(newRoot);
            if (File.Exists(marker))
            {
                owed = ReadIds(marker);
            }
            else
            {
                // The first start: everything still to bring over is on the marker before the first folder arrives. What
                // Studio has stays Studio's; what it deleted (or saved) before this marker stays away.
                var studioHas = found.Where(id => Directory.Exists(RecipeStore.FolderPath(newRoot, id))).ToHashSet();
                var unwanted = File.Exists(notWanted) ? ReadIds(notWanted).ToHashSet() : [];
                alreadyThere = studioHas.Count;
                skipped = found.Count(id => unwanted.Contains(id) && !studioHas.Contains(id));
                owed = [.. found.Where(id => !studioHas.Contains(id) && !unwanted.Contains(id))];
                WriteIds(marker, owed);
            }

            // With a marker the list is read no more. One that cannot go harms nothing: a later start tries again.
            if (File.Exists(notWanted))
                AtomicFile.TryDelete(notWanted);
        }

        if (owed.Count == 0)
            return new OldAppRecipesResult(0, alreadyThere, skipped);

        if (!oldThere)
        {
            // The old folder is gone: nothing of it can come over any more.
            TryTakeOff(newRoot, owed);
            return new OldAppRecipesResult(0, alreadyThere, skipped + owed.Count);
        }

        starting?.Invoke();
        var ids = new List<long>();
        var stillOwed = new List<long>();
        var reasons = new List<string>();
        foreach (var id in owed)
        {
            ct.ThrowIfCancellationRequested();
            switch (await CopyOneAsync(RecipeStore.FolderPath(oldRoot!, id), id, newRoot, ex => reasons.Add($"{id}: {ex.Message}"), moving, ct).ConfigureAwait(false))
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
                    // No recipe.json, the folder is gone, or deleted or saved in Studio meanwhile: nothing to owe.
                    skipped++;
                    break;
            }
        }

        return new OldAppRecipesResult(copiedCount, alreadyThere, skipped) { CopiedIds = ids, OwedIds = stillOwed, OwedReasons = reasons };
    }

    /// <summary>The marker of a recipes root.</summary>
    internal static string MarkerPath(string root) => Path.Combine(root, MarkerName);

    /// <summary>The not-wanted list of a recipes root.</summary>
    internal static string NotWantedPath(string root) => Path.Combine(root, NotWantedName);

    /// <summary>
    /// Keeps the ids from ever being brought over, before they are deleted in Studio or saved as Studio's own copy (under
    /// <see cref="MarkerGate"/> and the lock file): off the root's marker, or, while there is no marker yet, onto the
    /// not-wanted list (added, never twice). <see cref="KeptAway.Kept"/> holds the ids that might still come over because a
    /// list could not be read or changed right now (the lock file held, a file another program holds), with the reason; it is
    /// empty when the marker names none of them or the change worked. What was changed is in the answer too, so that a save
    /// that fails can give it back (<see cref="PutBack"/>, review round 3).
    /// </summary>
    /// <remarks>
    /// The marker is first read without the lock file (review round 3 of #49): when it is there and names none of the ids,
    /// nothing is to do and the lock file is not asked, so a program that holds it never stops a delete or a paste that no
    /// list names. That read is safe: an id is put on the marker only by the first marker (there is none before it) and by
    /// <see cref="PutBack"/> of a failed save, which is never for a recipe Studio holds. Otherwise (the marker names one,
    /// there is none, it cannot be read) the lock file is asked, <paramref name="lockAttempts"/> times 60 ms apart, and the
    /// decision is made again from a fresh read under it.
    /// </remarks>
    /// <param name="askingLock">Test seam: runs before each ask for the lock file.</param>
    internal static KeptAway KeepAway(string root, IReadOnlyCollection<long> ids, int lockAttempts = KeepAwayLockAttempts,
        Action? askingLock = null)
    {
        var marker = MarkerPath(root);
        lock (MarkerGate)
        {
            if (NamesNone(marker, ids))
                return KeptAway.Nothing;

            // Deleted while a list still names them (or before one leaves them out), they would come back at the next start.
            // A list that cannot be read might name any of them.
            var named = ids.ToHashSet();
            try
            {
                Directory.CreateDirectory(root);
                using var held = HoldLock(root, lockAttempts, askingLock);
                if (!File.Exists(marker))
                {
                    // No marker yet (the first start failed before it): the first marker leaves these out.
                    var notWanted = NotWantedPath(root);
                    var listed = File.Exists(notWanted) ? ReadIds(notWanted) : [];
                    var added = named.Where(id => !listed.Contains(id)).Order().ToList();
                    if (added.Count > 0)
                        WriteIds(notWanted, listed.Concat(added));
                    return KeptAway.Nothing with { Listed = added };
                }

                var owed = ReadIds(marker);
                named = [.. ids.Where(owed.Contains)];
                if (named.Count == 0)
                    return KeptAway.Nothing;

                WriteIds(marker, [.. owed.Where(id => !named.Contains(id))]);
                return KeptAway.Nothing with { TakenOff = [.. named.Order()] };
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                return new KeptAway(named, ListProblemText);
            }
        }
    }

    /// <summary>Whether the marker is there and names none of the ids, read without the lock file; false when it cannot be read.</summary>
    private static bool NamesNone(string marker, IReadOnlyCollection<long> ids)
    {
        try
        {
            return File.Exists(marker) && !ReadIds(marker).Any(ids.Contains);
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// Gives back what <see cref="KeepAway"/> changed for a save of a new recipe that then failed (review round 3 of #49): the
    /// ids it took off go back onto the marker, the ids it added leave the not-wanted list, under the same locks. Otherwise
    /// the old app's copy of a recipe Studio does not have would never come over. This is the one way an id returns to the
    /// marker after the first one. A failure is swallowed: the save's own failure is what the user is told.
    /// </summary>
    internal static void PutBack(string root, KeptAway change, int lockAttempts = KeepAwayLockAttempts, Action? askingLock = null)
    {
        if (change.TakenOff.Count == 0 && change.Listed.Count == 0)
            return;

        var marker = MarkerPath(root);
        var notWanted = NotWantedPath(root);
        lock (MarkerGate)
        {
            try
            {
                using var held = HoldLock(root, lockAttempts, askingLock);
                if (change.TakenOff.Count > 0 && File.Exists(marker))
                {
                    var owed = ReadIds(marker);
                    var back = change.TakenOff.Where(id => !owed.Contains(id)).ToList();
                    if (back.Count > 0)
                        WriteIds(marker, owed.Concat(back));
                }

                if (change.Listed.Count > 0 && File.Exists(notWanted))
                {
                    var listed = ReadIds(notWanted);
                    if (listed.Any(change.Listed.Contains))
                        WriteIds(notWanted, listed.Where(id => !change.Listed.Contains(id)));
                }
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                // Kept away as before the failed save: the old copy does not come over, as in round 2.
            }
        }
    }

    /// <summary>
    /// The lock across processes for one step on the lists, asked patiently (<see cref="AtomicFile.Patiently"/>: the
    /// importer a quarter of a second at most, a delete or a save about a second). Throws the I/O error when another process
    /// keeps it.
    /// </summary>
    private static FileStream HoldLock(string root, int attempts = ImportLockAttempts, Action? asking = null)
    {
        FileStream? held = null;
        AtomicFile.Patiently(() =>
        {
            asking?.Invoke();
            held = new FileStream(Path.Combine(root, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }, attempts);
        return held!;
    }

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

    /// <summary>The ids a list (the marker, the not-wanted list) holds; a line that is no id is left out.</summary>
    private static List<long> ReadIds(string list) =>
        [.. AtomicFile.ReadAllText(list)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => long.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : -1)
            .Where(id => id >= 0)
            .Distinct()];

    /// <summary>Written durably (review round 2): flushed to the disk before it takes the name.</summary>
    private static void WriteIds(string list, IEnumerable<long> ids) =>
        AtomicFile.WriteAllText(list, string.Concat(ids.Select(id => id.ToString(CultureInfo.InvariantCulture) + "\n")), durable: true);

    /// <summary>Settles ids: off the marker. One that cannot be taken off now is settled again at the next start.</summary>
    private static void TryTakeOff(string root, IReadOnlyCollection<long> ids)
    {
        var marker = MarkerPath(root);
        lock (MarkerGate)
        {
            try
            {
                using var held = HoldLock(root);
                var owed = ReadIds(marker);
                if (owed.Any(ids.Contains))
                    WriteIds(marker, owed.Where(id => !ids.Contains(id)));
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
    private static async Task<Outcome> CopyOneAsync(string folder, long id, string newRoot, Action<Exception> owing, Action<string>? moving,
        CancellationToken ct)
    {
        var marker = MarkerPath(newRoot);
        var target = RecipeStore.FolderPath(newRoot, id);
        var json = Path.Combine(folder, JsonName);
        if (!File.Exists(json))
        {
            TryTakeOff(newRoot, [id]);
            return Outcome.Skipped;
        }

        if (Directory.Exists(target))
        {
            TryTakeOff(newRoot, [id]);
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
                // Another process keeps the lock file: this throws, and the id stays owed for the next start.
                using var held = HoldLock(newRoot);

                // A delete or a save in Studio took it off meanwhile (an owed recipe pasted, perhaps deleted): it stays away.
                var owed = ReadIds(marker);
                if (!owed.Contains(id))
                    return Outcome.Skipped;

                // Studio may have saved the same picture meanwhile (pasted during the copy): its own folder wins.
                var outcome = Outcome.AlreadyThere;
                if (!Directory.Exists(target))
                {
                    // Patiently (#102): Windows moves no folder with an open file in it, and a virus scanner opens a new one.
                    AtomicFile.Patiently(() =>
                    {
                        moving?.Invoke(staging);
                        Directory.Move(staging, target);
                    });
                    outcome = Outcome.Copied;
                }

                try
                {
                    WriteIds(marker, owed.Where(other => other != id));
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
            // A file another program holds, a passing I/O error, the lock file held: owed, tried again at the next start.
            if (!Directory.Exists(target))
            {
                owing(ex);
                return Outcome.Owed;
            }

            TryTakeOff(newRoot, [id]);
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
