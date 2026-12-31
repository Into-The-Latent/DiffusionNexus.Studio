using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.HuggingFace;
using DiffusionNexus.Studio.Engine.Installing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Engine.Catalog;

/// <summary>The two files the engine writes captions with: the model, and the part of it that sees.</summary>
public sealed record ModelFiles(string Model, string Projector)
{
    /// <summary>How the engine talks to it: one of <see cref="ModelKind"/>.</summary>
    public string Handler { get; init; } = ModelKind.Qwen3;

    /// <summary>It thinks although it is told not to, and does not say where that begins: an answer without the end of its thoughts is nothing but thoughts.</summary>
    public bool Thinks { get; init; }

    /// <summary>For the page: the model's file name without its ending.</summary>
    public string Name => Path.GetFileNameWithoutExtension(Model);
}

/// <summary>What there is of the caption model on this PC, and what would have to be fetched.</summary>
/// <param name="Model">Where the model is; null: it has to be fetched.</param>
/// <param name="BytesOfAll">Of both files, there or not.</param>
/// <param name="Name">The model's file name without its ending.</param>
/// <param name="Problem">Why nothing can be fetched, in a sentence; null: nothing is in the way.</param>
internal sealed record ModelAnswer(
    string? Model, string? Projector, DownloadRequest? FetchModel, DownloadRequest? FetchProjector, long BytesOfAll, string Name, string? Problem)
{
    public ModelFiles? There => Model is not null && Projector is not null ? new ModelFiles(Model, Projector) : null;

    public IReadOnlyList<DownloadRequest> ToFetch => [.. new[] { FetchModel, FetchProjector }.OfType<DownloadRequest>()];

    public long BytesToFetch => ToFetch.Sum(r => r.SizeBytes ?? 0);
}

/// <summary>Finds the caption model, or has it fetched. An interface so the installation's tests need neither files nor a queue.</summary>
internal interface ICaptionModel
{
    /// <summary>Looks in the engine's folder and in the user's model folders. Asks Hugging Face for sizes, and fetches nothing.</summary>
    Task<ModelAnswer> LookAsync(EngineEntry entry, long cardBytes, string engineFolder, CancellationToken ct);

    /// <summary>
    /// Hands what is missing to the download queue and waits for it. Throws <see cref="EngineProblemException"/> when it does not arrive. When
    /// <paramref name="ct"/> ends the wait, what is still being fetched is paused.
    /// </summary>
    /// <param name="progress">Bytes that are there, and all of them.</param>
    Task<ModelFiles> FetchAsync(ModelAnswer answer, Action<long, long> progress, CancellationToken ct);

    /// <summary>The files that are in an engine's folder because the queue has fetched them, as far as its list still knows.</summary>
    Task<IReadOnlyList<string>> ArrivedAsync(string engineFolder, CancellationToken ct);

    /// <summary>Pauses every download into an engine's folder and waits until none has its file open. What has arrived is kept.</summary>
    Task PauseAsync(string engineFolder, CancellationToken ct);

    /// <summary>Takes every download into an engine's folder out of the list, with what has arrived of it.</summary>
    Task ForgetAsync(string engineFolder, CancellationToken ct);
}

/// <inheritdoc />
internal sealed class CaptionModel(IDownloads downloads, IHuggingFaceOffers offers, IStudioSettingsStore settings, ILogger<CaptionModel>? logger = null) : ICaptionModel
{
    internal const string Cancelled = "The download of the caption model was cancelled.";
    internal const string Paused = "The download of the caption model is paused.";
    internal const string AllPaused = "All downloads are paused. Continue them, then try again.";
    internal const string Failed = "The caption model could not be downloaded. The Downloads panel says why.";

    private const string Title = "Qwen3-VL 8B caption model", Mine = "engine:";

    private readonly ILogger _log = logger ?? NullLogger<CaptionModel>.Instance;

    public async Task<ModelAnswer> LookAsync(EngineEntry entry, long cardBytes, string engineFolder, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var gigabytes = (int)Math.Round(cardBytes / (double)(1L << 30));
        var sizes = entry.Sizes.Where(s => s.CardGigabytes <= gigabytes).OrderByDescending(s => s.CardGigabytes).ToList();
        if (sizes.Count == 0) return new ModelAnswer(null, null, null, null, 0, "", "The caption model does not fit on this graphics card.");

        var target = EngineFolder.Models(engineFolder);
        var folders = ((await settings.LoadAsync(ct).ConfigureAwait(false)).Settings.Imported.BaseModelFolders ?? []).Where(f => f.Enabled).Select(f => f.Path);
        var names = sizes.SelectMany(s => new[] { FileName(s.Model), FileName(s.Projector) }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var places = await Task.Run(() => Places(names, target, folders, ct), ct).ConfigureAwait(false);

        var asked = new Dictionary<Uri, HuggingFaceAnswer>();
        async Task<HuggingFaceAnswer> AskAsync(Uri link) =>
            asked.TryGetValue(link, out var known) ? known : asked[link] = await offers.FindAsync(link.ToString(), ct).ConfigureAwait(false);

        // The largest that is there comes before fetching any: 9 GB are worth more than the last bit of detail.
        foreach (var size in sizes)
        {
            if (await FindAsync(size.Model, null).ConfigureAwait(false) is not { } model) continue;

            // This size's own projector, else one of another size: both go with every size of the model.
            var folder = Path.GetDirectoryName(model.Path)!;
            (string Path, long Bytes)? projector = null;
            foreach (var link in sizes.Select(s => s.Projector).Prepend(size.Projector).Distinct())
                projector ??= await FindAsync(link, folder).ConfigureAwait(false);
            return await AnswerAsync(size, model, projector).ConfigureAwait(false);
        }

        return await AnswerAsync(sizes[0], null, await FindAsync(sizes[0].Projector, null).ConfigureAwait(false)).ConfigureAwait(false);

        // A file counts when its size is the one Hugging Face names. When it cannot be asked, its name is enough.
        async Task<(string Path, long Bytes)?> FindAsync(Uri link, string? firstIn)
        {
            foreach (var place in places.GetValueOrDefault(FileName(link), []).OrderByDescending(p => Path.GetDirectoryName(p.Path) == firstIn))
            {
                if ((await AskAsync(link).ConfigureAwait(false)).Offer?.SizeBytes is not { } right || right == place.Bytes) return place;
            }

            return null;
        }

        async Task<ModelAnswer> AnswerAsync(ModelSize size, (string Path, long Bytes)? model, (string Path, long Bytes)? projector)
        {
            var fetchModel = model is null ? await AskAsync(size.Model).ConfigureAwait(false) : null;
            var fetchProjector = projector is null ? await AskAsync(size.Projector).ConfigureAwait(false) : null;
            var problem = new[] { fetchModel, fetchProjector }.FirstOrDefault(a => a is not null && a.Offer is null);
            return new ModelAnswer(model?.Path, projector?.Path,
                problem is null && fetchModel is not null ? Request(fetchModel.Offer!, Title, target) : null,
                problem is null && fetchProjector is not null ? Request(fetchProjector.Offer!, $"{Title}, the part that sees", target) : null,
                (model?.Bytes ?? fetchModel?.Offer?.SizeBytes ?? 0) + (projector?.Bytes ?? fetchProjector?.Offer?.SizeBytes ?? 0),
                Path.GetFileNameWithoutExtension(model?.Path ?? FileName(size.Model)),
                problem is null ? null : $"The caption model cannot be fetched now. {problem.Text}");
        }
    }

    private static string FileName(Uri link) => Uri.UnescapeDataString(link.Segments[^1]);

    private DownloadRequest Request(HuggingFaceOffer offer, string title, string target) => new()
    {
        // The queue has one job for a key, and that one keeps its folder: the same file as a model of the user's, or for an engine elsewhere, is another one.
        Key = $"{Mine}{target}:{offers.KeyOf(offer.File)}",
        Title = title,
        Detail = $"{offer.File.Repository} · Hugging Face",
        Kind = DownloadKind.StudioTool,
        Url = $"{offer.File.ResolveUrl}?download=true",
        Auth = DownloadAuth.HuggingFace,
        FileName = offer.File.FileName,
        TargetDirectory = target,
        SizeBytes = offer.SizeBytes,
        Sha256 = offer.Sha256,
        AskedBy = "Engine",
    };

    /// <summary>Every file with one of the names, by its name. In the engine's own folder also one the queue gave a suffix, because the name was taken.</summary>
    private Dictionary<string, List<(string Path, long Bytes)>> Places(HashSet<string> names, string target, IEnumerable<string> folders, CancellationToken ct)
    {
        var found = new Dictionary<string, List<(string Path, long Bytes)>>(StringComparer.OrdinalIgnoreCase);
        var all = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        Look(target, new EnumerationOptions(), file => names.FirstOrDefault(n => IsNameOrSuffixed(file, n)));
        foreach (var folder in folders) Look(folder, all, file => names.Contains(file) ? file : null);
        return found;

        void Look(string folder, EnumerationOptions options, Func<string, string?> nameOf)
        {
            try
            {
                if (!Directory.Exists(folder)) return;

                foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.gguf", options))
                {
                    ct.ThrowIfCancellationRequested();
                    if (nameOf(file.Name) is not { } name) continue;

                    if (!found.TryGetValue(name, out var places)) found[name] = places = [];
                    places.Add((file.FullName, file.Length));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A drive that is off, or a file that went meanwhile. What lies elsewhere is still found.
                _log.Warning("A model folder could not be looked through for the caption model.", folder, ex);
            }
        }
    }

    // "model_2.gguf" is the queue's; "model_mine.gguf" is not.
    internal static bool IsNameOrSuffixed(string file, string name)
    {
        if (file.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;

        var (start, end) = ($"{Path.GetFileNameWithoutExtension(name)}_", Path.GetExtension(name));
        return file.Length > start.Length + end.Length && file.StartsWith(start, StringComparison.OrdinalIgnoreCase)
            && file.EndsWith(end, StringComparison.OrdinalIgnoreCase) && file.AsSpan(start.Length..^end.Length).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    /// <summary>What the two files are called in every size the entry has.</summary>
    internal static IEnumerable<string> FileNames(EngineEntry entry) => entry.Sizes.SelectMany(s => new[] { FileName(s.Model), FileName(s.Projector) }).Distinct();

    /// <summary>Whether a file is what the queue has of a download that is not finished.</summary>
    internal static bool IsPart(string file, IEnumerable<string> names) => WithoutPart(file) is { } whole && names.Any(name => IsNameOrSuffixed(whole, name));

    /// <summary>What a part is a part of; null: it is none.</summary>
    internal static string? WithoutPart(string file)
    {
        var end = new[] { ".part", ".part.json" }.FirstOrDefault(e => file.EndsWith(e, StringComparison.OrdinalIgnoreCase));
        return end is null ? null : file[..^end.Length];
    }

    public async Task<IReadOnlyList<string>> ArrivedAsync(string engineFolder, CancellationToken ct) =>
        [.. (await IntoAsync(engineFolder, ct).ConfigureAwait(false)).Where(j => j.State == DownloadState.Done).Select(j => j.FinalPath).OfType<string>()];

    public async Task PauseAsync(string engineFolder, CancellationToken ct)
    {
        var jobs = (await IntoAsync(engineFolder, ct).ConfigureAwait(false)).Where(j => j.State != DownloadState.Done).ToList();
        foreach (var job in jobs) downloads.Pause(job.Id);

        // The list says "paused" at once; the transfer saves what it has and closes its part last. Half a minute at most: then Windows refuses the removal.
        var parts = jobs.Select(j => j.FinalPath).OfType<string>().Select(path => $"{path}.part").ToList();
        for (var look = 0; look < 300 && parts.Any(EngineFolder.IsHeld); look++) await Task.Delay(100, ct).ConfigureAwait(false);
    }

    public async Task ForgetAsync(string engineFolder, CancellationToken ct)
    {
        foreach (var job in await IntoAsync(engineFolder, ct).ConfigureAwait(false)) await downloads.RemoveAsync(job.Id, ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<DownloadJob>> IntoAsync(string engineFolder, CancellationToken ct)
    {
        // The list of downloads knows what went on after a restart.
        await downloads.StartAsync(ct).ConfigureAwait(false);
        var target = EngineFolder.Models(engineFolder);
        return [.. downloads.Current.Jobs.Where(j =>
            j.Request.Key.StartsWith(Mine, StringComparison.Ordinal) && j.Request.TargetDirectory.Equals(target, StringComparison.OrdinalIgnoreCase))];
    }

    public async Task<ModelFiles> FetchAsync(ModelAnswer answer, Action<long, long> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(progress);
        if (answer.There is { } there) return there;
        if (answer.Problem is { } problem) throw new EngineProblemException(problem);

        var requests = answer.ToFetch;
        var step = _log.Step("Fetching the caption model", LogText.List(requests.Select(r => $"{r.Url} -> {r.TargetDirectory}")), startLevel: LogLevel.Information);

        // Not disposed: an event that is on its way may still come, and it holds nothing that has to be released.
        var news = new SemaphoreSlim(0);
        void Wake()
        {
            // Two at once are one too many at most, and cost a look.
            if (news.CurrentCount == 0) news.Release();
        }

        downloads.Changed += Wake;
        downloads.Progressed += Wake;
        Guid[] ids = [];
        try
        {
            // The list of downloads knows what went on after a restart.
            await downloads.StartAsync(ct).ConfigureAwait(false);
            ids = [.. (await downloads.AddAsync(requests, ct).ConfigureAwait(false)).Select(j => j.Id)];

            // It has just been asked for again, so one that was paused goes on. The queue leaves alone what waits, runs or is done.
            foreach (var id in ids) downloads.Resume(id);

            var paths = new string?[ids.Length];
            while (!Look(ids, requests, paths, answer.BytesOfAll - answer.BytesToFetch, answer.BytesOfAll, progress)) await news.WaitAsync(ct).ConfigureAwait(false);
            step.Done();
            return new ModelFiles(answer.Model ?? paths[0]!, answer.Projector ?? paths[^1]!);
        }
        catch (Exception ex)
        {
            // Nobody waits for them any more, however this ended.
            PauseTheRest(ids);
            if (ex is EngineProblemException or OperationCanceledException) step.Stopped(detail: ex is EngineProblemException ? ex.Message : null);
            else step.Failed(ex);
            throw;
        }
        finally
        {
            downloads.Changed -= Wake;
            downloads.Progressed -= Wake;
        }
    }

    /// <returns>True when all have arrived; <paramref name="paths"/> then says where.</returns>
    private bool Look(Guid[] ids, IReadOnlyList<DownloadRequest> requests, string?[] paths, long before, long all, Action<long, long> progress)
    {
        var now = downloads.Current;
        var there = before;
        for (var i = 0; i < ids.Length; i++)
        {
            var job = now.Jobs.FirstOrDefault(j => j.Id == ids[i]);
            if (job is null)
            {
                // Out of the list: "Clear list" after it had arrived, or it was cancelled. Its file knows.
                paths[i] ??= Arrived(requests[i]) ?? throw new EngineProblemException(Cancelled) { IsInLog = true };
                there += requests[i].SizeBytes ?? 0;
                continue;
            }

            switch (job.State)
            {
                // The queue has written the error of one that failed. The others are no errors: the user did it.
                case DownloadState.Failed: throw new EngineProblemException(Failed, job.Message) { IsInLog = true };
                case DownloadState.Paused: throw new EngineProblemException(now.AllPaused ? AllPaused : Paused) { IsInLog = true };
                case DownloadState.Queued when now.AllPaused: throw new EngineProblemException(AllPaused) { IsInLog = true };
                case DownloadState.Done:
                    paths[i] = job.FinalPath;
                    there += requests[i].SizeBytes ?? job.BytesDone;
                    break;
                default:
                    there += Math.Min(job.BytesDone, requests[i].SizeBytes ?? long.MaxValue);
                    break;
            }
        }

        progress(there, all);
        return paths.All(p => p is not null);
    }

    private string? Arrived(DownloadRequest request) =>
        Places([request.FileName], request.TargetDirectory, [], CancellationToken.None).GetValueOrDefault(request.FileName, [])
            .Where(p => request.SizeBytes is not { } right || right == p.Bytes).Select(p => p.Path).FirstOrDefault();

    private void PauseTheRest(Guid[] ids)
    {
        foreach (var id in ids)
        {
            try
            {
                downloads.Pause(id);
            }
            catch (Exception ex)
            {
                // Why it ended is what has to be told, not this.
                _log.Warning("A download of the caption model could not be paused.", exception: ex);
            }
        }
    }
}
