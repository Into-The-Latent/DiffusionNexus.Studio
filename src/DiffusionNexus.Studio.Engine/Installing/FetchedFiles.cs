using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Catalog;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Engine.Installing;

/// <summary>
/// Which files in the engine's model folder Studio has fetched itself: only these are ever offered for deletion. A file it only found there is the user's, whatever its name
/// and whatever the engine does with it.
/// </summary>
internal static class FetchedFiles
{
    /// <summary>The note with what is true now: without files that are gone or were replaced, and with those that have arrived since it was written.</summary>
    /// <returns><see cref="EngineNote.Fetched"/> is never null in it.</returns>
    public static async Task<EngineNote> SettleAsync(ICaptionModel model, string folder, EngineNote note, ILogger log)
    {
        IReadOnlyList<string> arrived = [];
        if (note.Fetched?.Any(f => f.WrittenUtc is null) == true)
        {
            try
            {
                arrived = await model.ArrivedAsync(folder, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // What is not known to be Studio's stays where it is.
                log.Warning("Studio could not find out which files of the model it has fetched.", folder, ex);
            }
        }

        return note with { Fetched = await Task.Run(() => Of(folder, note, arrived)).ConfigureAwait(false) };
    }

    private static IReadOnlyList<FetchedFile> Of(string folder, EngineNote note, IReadOnlyList<string> arrived)
    {
        var asked = (note.Fetched ?? []).Where(f => f.WrittenUtc is null).ToList();
        var models = new DirectoryInfo(EngineFolder.Models(folder));
        if (!models.Exists) return asked;

        // An older Studio has noted none. Then its own model, which it writes with, is what there is.
        string?[] used = note is { Fetched: null, IsOwnModel: false } ? [note.Model, note.Projector] : [];

        // Its size alone proves nothing: whoever brings the same file by hand, after a download that failed, has one of that size.
        var came = models.EnumerateFiles().Where(f => arrived.Contains(f.FullName, StringComparer.OrdinalIgnoreCase) && asked.Any(a => a.IsAskedFor(f))).ToList();
        var there = models.EnumerateFiles().Where(f => note.Fetched?.Any(n => n.Is(f)) == true || used.Contains(f.FullName, StringComparer.OrdinalIgnoreCase));
        return [.. there.Concat(came).Select(FetchedFile.Of).Distinct(), .. asked.Where(a => !came.Any(a.IsAskedFor)).Distinct()];
    }

    /// <summary>Has fetched what is missing of a model, and notes what becomes Studio's by that.</summary>
    /// <param name="note">Settled (<see cref="SettleAsync"/>).</param>
    /// <param name="write">Notes it. Before the first byte too: Studio may be closed meanwhile, and the queue goes on at the next start.</param>
    public static async Task<ModelFiles> FetchAsync(
        ICaptionModel model, ModelAnswer answer, EngineNote note, Action<IReadOnlyList<FetchedFile>> write, Action<long, long> progress, CancellationToken ct)
    {
        var before = note.Fetched ?? [];
        write([.. before, .. answer.ToFetch.Where(r => r.SizeBytes is not null).Select(r => new FetchedFile(r.FileName, r.SizeBytes!.Value, null))]);
        var files = await model.FetchAsync(answer, progress, ct).ConfigureAwait(false);
        if (answer.ToFetch.Count == 0) return files;

        string?[] arrived = [answer.FetchModel is null ? null : files.Model, answer.FetchProjector is null ? null : files.Projector];
        write([.. before, .. arrived.OfType<string>().Select(f => new FileInfo(f)).Where(f => f.Exists).Select(FetchedFile.Of)]);
        return files;
    }
}
