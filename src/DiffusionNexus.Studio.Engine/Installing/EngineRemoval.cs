using System.Globalization;
using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Files;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Catalog;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Engine.Installing;

/// <summary>
/// Deletes an engine's folder. Only one with Studio's note in it, and never a drive. It is renamed first: Windows refuses that when a program has a file in
/// it open or works in it, and then nothing is deleted at all. A program that only runs from it (its python.exe, from a folder elsewhere) does not keep
/// Windows from renaming: its files stay, and the page says so.
/// </summary>
internal sealed partial class EngineRemoval(IEngineSdk sdk, ICaptionModel model, TimeProvider clock, ILogger<EngineRemoval>? logger = null)
{
    internal const string NotStudios = "This folder is not one of Studio's. Nothing was deleted.";
    internal const string ModelIsHeld = "Another program uses a file of the old model. The Console says which one.";
    internal const string IsHeld = "Another program uses a file in the engine's folder. Nothing was deleted; the Console says which file.";

    private const string PartsName = "ComfyUI, Python and PyTorch", ModelName = "Caption model";

    private readonly ILogger _log = logger ?? NullLogger<EngineRemoval>.Instance;

    /// <summary>What lies in the folder, measured. Other programs' links are not followed.</summary>
    public async Task<EngineContents> LookAsync(string folder, CancellationToken ct)
    {
        var entry = await sdk.EntryAsync(ct).ConfigureAwait(false);
        return await Task.Run(() =>
        {
            var packs = entry is null ? null : EngineFolder.NodePacksOf(entry).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var models = EngineFolder.Models(folder);
            var note = EngineNote.Read(folder);
            var fetched = note is null ? [] : FetchedBefore(folder, note);
            var names = PartNames(entry, note);

            // The user's own model is his in every part of the folder, but for the files Studio has fetched.
            var own = note is { IsOwnModel: true, ModelFiles: { } his } ? new[] { FileIdentity.Of(his.Model), FileIdentity.Of(his.Projector) }.OfType<FileIdentity>().ToList() : [];
            long parts = 0, model = 0, others = 0;
            var count = 0;
            foreach (var file in EngineFolder.Files(folder))
            {
                ct.ThrowIfCancellationRequested();
                if (string.Equals(file.DirectoryName, models, StringComparison.OrdinalIgnoreCase)
                    && (fetched.Any(f => f.Is(file)) || CaptionModel.IsPart(file.Name, names) || (note?.Model is null && names.Any(n => CaptionModel.IsNameOrSuffixed(file.Name, n)))))
                {
                    model += EngineFolder.Bytes(file);
                }
                else if ((own.Count > 0 && FileIdentity.Of(file.FullName) is { } id && own.Contains(id)) || IsOther(Path.GetRelativePath(folder, file.FullName).Split(Path.DirectorySeparatorChar), file.Length, packs))
                {
                    others += EngineFolder.Bytes(file);
                    count++;
                }
                else
                {
                    parts += EngineFolder.Bytes(file);
                }
            }

            List<(string, long)> found = [(PartsName, parts)];
            if (model > 0) found.Add((ModelName, model));
            return new EngineContents(folder, found, count, others);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The files in the engine's model folder that Studio has fetched and that are still what it fetched. An engine of an older Studio has noted none: then its own model, which
    /// it writes with, is what there is.
    /// </summary>
    internal static IReadOnlyList<FetchedFile> FetchedBefore(string folder, EngineNote note)
    {
        var models = new DirectoryInfo(EngineFolder.Models(folder));
        if (!models.Exists) return [];

        var noted = note.Fetched ?? [];
        string?[] used = note.IsOwnModel ? [] : [note.Model, note.Projector];
        return [.. models.EnumerateFiles().Where(f => noted.Any(n => n.Is(f)) || used.Contains(f.FullName, StringComparer.OrdinalIgnoreCase)).Select(FetchedFile.Of)];
    }

    // Only for what the queue has begun: its parts have a name nobody else gives.
    private static List<string> PartNames(EngineEntry? entry, EngineNote? note) =>
        [.. entry is null ? [] : CaptionModel.FileNames(entry), .. (note?.Fetched ?? []).Select(f => f.Name)];

    /// <summary>What Studio has fetched into the engine's folder and the engine does not use, also what has arrived of a download that is not finished.</summary>
    public async Task<UnusedModel?> LookForUnusedAsync(string folder, EngineNote note, CancellationToken ct)
    {
        var entry = await sdk.EntryAsync(ct).ConfigureAwait(false);
        var files = await Task.Run(() => Unused(folder, note, entry), ct).ConfigureAwait(false);

        return files.Count == 0 ? null : new UnusedModel(NameOf(files), files.Sum(EngineFolder.Bytes));
    }

    // All of them, because all of them go. The part that sees belongs to its model, unless it is all there is.
    private static string NameOf(IReadOnlyList<FileInfo> files)
    {
        var names = files.Select(f => Path.GetFileNameWithoutExtension(CaptionModel.WithoutPart(f.Name) ?? f.Name)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var models = names.Where(n => !n.Contains("mmproj", StringComparison.OrdinalIgnoreCase)).ToList();
        return string.Join(", ", models.Count > 0 ? models : names);
    }

    /// <summary>Deletes it for good.</summary>
    /// <returns>Null: it is gone. Otherwise the sentence for the page.</returns>
    public async Task<string?> RemoveUnusedAsync(string folder, EngineNote note)
    {
        var step = _log.Step("Deleting the engine's old model", folder, clock);
        var entry = await sdk.EntryAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            // One that stayed in the list would bring the files back.
            await model.ForgetAsync(folder, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warning("The engine's downloads could not be taken out of the list.", folder, ex);
        }

        var (freed, gone, kept) = await Task.Run(() =>
        {
            long bytes = 0;
            List<string> deleted = [], stayed = [];
            foreach (var file in Unused(folder, note, entry))
            {
                var size = EngineFolder.Bytes(file);
                try
                {
                    file.Delete();
                    bytes += size;
                    deleted.Add(file.FullName);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    stayed.Add($"{file.FullName}: {ex.Message}");
                }
            }

            return (bytes, deleted, stayed);
        }).ConfigureAwait(false);

        if (kept.Count > 0)
        {
            step.Failed(detail: LogText.List(kept), result: $"{LogText.Count(kept.Count, "file", "files")} stayed");
            return ModelIsHeld;
        }

        step.Done(SizeText.Of(freed), LogText.List(gone));
        return null;
    }

    /// <summary>
    /// What Studio has fetched, in the one folder it fetches into. A file is kept when it is the engine's model by whatever path, or when Windows does not say
    /// which file it is; and a folder on the way that is a link leads to somebody's own files.
    /// </summary>
    private static List<FileInfo> Unused(string folder, EngineNote note, EngineEntry? entry)
    {
        var models = new DirectoryInfo(EngineFolder.Models(folder));
        for (var on = models; on is not null && on.FullName.Length > folder.Length; on = on.Parent)
        {
            if (!on.Exists || on.Attributes.HasFlag(FileAttributes.ReparsePoint)) return [];
        }

        FileIdentity?[] used = note.ModelFiles is { } it ? [FileIdentity.Of(it.Model), FileIdentity.Of(it.Projector)] : [];

        // The user's model is out of reach: it may be one of these files, by another path.
        if (note.IsOwnModel && used.Contains(null)) return [];

        var (names, fetched) = (PartNames(entry, note), FetchedBefore(folder, note));
        return
        [
            .. models.EnumerateFiles().Where(f => !f.Attributes.HasFlag(FileAttributes.ReparsePoint) && (fetched.Any(n => n.Is(f)) || CaptionModel.IsPart(f.Name, names))
                && !f.FullName.Equals(note.Model, StringComparison.OrdinalIgnoreCase) && !f.FullName.Equals(note.Projector, StringComparison.OrdinalIgnoreCase)
                && FileIdentity.Of(f.FullName) is { } id && !used.Contains(id))
        ];
    }

    /// <summary>
    /// What a user puts into a ComfyUI: models, node packs, pictures, workflows, or something beside it. What ComfyUI brings along in these folders are empty
    /// files, the configs, one example picture and two example nodes; the SDK leaves the llama.cpp package in the models' folder.
    /// </summary>
    private static bool IsOther(string[] path, long bytes, HashSet<string>? packs)
    {
        if (path.Length == 1) return !path[0].StartsWith(EngineNote.FileName, StringComparison.OrdinalIgnoreCase);
        if (path[0] != "ComfyUI") return true;
        if (path.Length < 3) return false;

        return path[1] switch
        {
            "models" => bytes > 0 && path[2] is not ("configs" or "wheels"),
            "output" => bytes > 0,
            "input" => bytes > 0 && path[2] != "example.png",
            "user" => path.Contains("workflows"),
            "custom_nodes" => path.Length == 3
                ? path[2] is not ("websocket_image_save.py" or "example_node.py.example")
                : packs is not null && path[2] != "__pycache__" && !packs.Contains(path[2]),
            _ => false,
        };
    }

    /// <summary>Whether it is an engine of Studio's that may be deleted.</summary>
    public static bool IsStudios(string folder, EngineNote? note) =>
        note is not null && Path.IsPathFullyQualified(folder) && Path.GetPathRoot(folder) != folder && EngineNote.Read(folder) is not null;

    /// <summary>Deletes it. Whoever calls has stopped the engine.</summary>
    /// <returns>
    /// Null: it is gone. Otherwise why not, in a sentence, and whether it is still an engine; it is none any more when only some files of it stayed.
    /// </returns>
    public async Task<(string? Problem, bool IsStillThere)> RemoveAsync(string folder, EngineNote? note, CancellationToken ct)
    {
        if (!IsStudios(folder, note)) return (NotStudios, true);

        var step = _log.Step("Uninstalling the engine", folder, clock);
        try
        {
            // A download that runs has its file open. Only paused: what has arrived must still be there when Windows refuses.
            await model.PauseAsync(folder, ct).ConfigureAwait(false);
            var bytes = await Task.Run(() => EngineFolder.Measure(folder, ct), ct).ConfigureAwait(false);
            var away = AwayOf(folder);
            try
            {
                Directory.Move(folder, away);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var held = await Task.Run(() => EngineFolder.Held(folder), CancellationToken.None).ConfigureAwait(false);
                step.Failed(detail: LogText.List(held.Count > 0 ? held : [folder, ex.Message]), result: "another program uses a file of it");
                return (IsHeld, true);
            }

            // From here on there is no way back, so nothing stops it either.
            var kept = await FinishAsync(folder, away).ConfigureAwait(false);
            if (kept.Count > 0)
            {
                step.Failed(detail: LogText.List(kept), result: $"{LogText.Count(kept.Count, "file", "files")} stayed");
                return ($"The engine is uninstalled, but Windows kept a part of its folder. You can delete it yourself: {away}", false);
            }

            step.Done(SizeText.Of(bytes), folder);
            return (null, false);
        }
        catch (OperationCanceledException)
        {
            step.Stopped();
            throw;
        }
    }

    /// <summary>What a removal left behind that was cut off, when Studio was ended in the middle of it.</summary>
    public static IReadOnlyList<string> CutOff(string folder)
    {
        var name = Path.GetFileName(folder);
        return Path.GetDirectoryName(folder) is { } parent && Directory.Exists(parent)
            ? [.. Directory.EnumerateDirectories(parent, $"{name}.deleting-*").Where(d => AwayEnd().IsMatch(d)
                && (EngineNote.Read(d) is not null || !EngineFolder.HoldsSomething(d)))]
            : [];
    }

    /// <summary>Goes on with <see cref="CutOff"/>.</summary>
    public async Task FinishAsync(string folder, IReadOnlyList<string> cutOff)
    {
        foreach (var away in cutOff)
        {
            var step = _log.Step("Finishing the uninstallation of the engine", away, clock);
            var kept = await FinishAsync(folder, away).ConfigureAwait(false);
            if (kept.Count == 0) step.Done(detail: away);
            else step.Stopped($"{LogText.Count(kept.Count, "file", "files")} stayed", LogText.List(kept), LogLevel.Warning);
        }
    }

    // The note goes last: as long as it is there, the next start knows whose folder this is.
    private async Task<IReadOnlyList<string>> FinishAsync(string folder, string away)
    {
        await sdk.ForgetSafeDirectoryAsync(EngineFolder.Comfy(folder), CancellationToken.None).ConfigureAwait(false);
        try
        {
            // One that stayed in the list would fill the folder again.
            await model.ForgetAsync(folder, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warning("The engine's downloads could not be taken out of the list.", folder, ex);
        }

        return await Task.Run(() => EngineFolder.Delete(away, EngineNote.FileName)).ConfigureAwait(false);
    }

    private static string AwayOf(string folder)
    {
        for (var number = 1; ; number++)
        {
            var away = $"{folder}.deleting-{number.ToString(CultureInfo.InvariantCulture)}";
            if (!Path.Exists(away)) return away;
        }
    }

    [GeneratedRegex(@"\.deleting-[0-9]+$")]
    private static partial Regex AwayEnd();
}
