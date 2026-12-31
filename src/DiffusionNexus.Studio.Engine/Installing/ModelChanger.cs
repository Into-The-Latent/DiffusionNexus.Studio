using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Files;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Running;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Engine.Installing;

/// <summary>
/// Gives the engine another model (#144). The note, which says what the engine's model is, is written last: only when the new one has written a caption. So whatever ends
/// a change, a failure, the user or the end of Studio, the engine has the model it had.
/// </summary>
internal sealed class ModelChanger(
    IEngineSdk sdk, IEngineProcess process, ICaptionModel model, EngineCheck check, IGraphicsMemory memory, string inputFolder, TimeProvider clock, ILogger<ModelChanger>? logger = null)
{
    internal const string StoppedText = "Stopped. The engine keeps the model it had.";
    internal const string NoCaptionText = "The engine could not write a test caption with this model. Nothing was changed; the Console says why.";
    internal const string TooNewText = "The engine is too old for this kind of model. A newer Studio may bring an engine that knows it. Nothing was changed; the Console says why.";
    internal const string NotFetchedText = "The model could not be fetched. Nothing was changed; the Console says why.";
    internal const string NotWrittenText = "The model works, but Studio could not write into the engine's folder. Nothing was changed; the Console says why.";
    internal const string NotAskedText = "Studio could not find out about its own model. The Console says why.";

    private readonly ILogger _log = logger ?? NullLogger<ModelChanger>.Instance;
    private readonly TestCaption _test = new(process, check, memory, clock);

    /// <summary>What Studio's own model would mean for this PC.</summary>
    /// <param name="note">Of the engine that is there.</param>
    public async Task<ModelOffer> OfferAsync(string folder, EngineNote note, CancellationToken ct)
    {
        try
        {
            var answer = await LookAsync(folder, ct).ConfigureAwait(false);
            return new ModelOffer(answer.Name, answer.BytesToFetch, answer.There is { } there ? Path.GetDirectoryName(there.Model) : null, answer.Problem)
            {
                IsInUse = !note.IsOwnModel && answer.There is { } it && it == note.ModelFiles
            };
        }
        catch (EngineProblemException ex)
        {
            return new ModelOffer("", 0, null, ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warning("The engine's own model could not be looked for.", folder, ex);
            return new ModelOffer("", 0, null, NotAskedText);
        }
    }

    private async Task<ModelAnswer> LookAsync(string folder, CancellationToken ct)
    {
        if (await sdk.EntryAsync(ct).ConfigureAwait(false) is not { } entry) throw new EngineProblemException(EngineCheck.NoEntry);

        var (card, _) = await check.CardAsync(ct).ConfigureAwait(false);
        if (card.Card is not { } it) throw new EngineProblemException(card.Problem!);
        return await model.LookAsync(entry, it.MemoryBytes, folder, ct).ConfigureAwait(false);
    }

    /// <summary>Looks at two files of the user's.</summary>
    public async Task<OwnModel> LookAsync(string first, string second, CancellationToken ct)
    {
        var look = await Task.Run(() => OwnModel.Look(first, second, _log), ct).ConfigureAwait(false);
        return look with { IsLargerThanTheCard = check.LastCard?.Card is { } card && look.Bytes + CardRoom.BesideTheModel > card.MemoryBytes };
    }

    /// <summary>Runs to its end, whatever that is. Never throws.</summary>
    /// <param name="own">Null: Studio's.</param>
    /// <param name="report">Every change of how far it is.</param>
    /// <returns>The note as it is now, and how it ended.</returns>
    public async Task<(EngineNote Note, ModelChange End)> RunAsync(string folder, EngineNote note, ModelFiles? own, Action<ModelChange> report, CancellationToken ct)
    {
        var step = _log.Step("Changing the engine's model", own is null ? "to Studio's own" : LogText.List([own.Model, own.Projector, own.Handler]), clock, LogLevel.Information);
        var now = new ModelChange(own?.Name ?? "", IsFetching: own is null, 0, 0);
        var (isTrying, isTried) = (false, false);
        CardIsFull? full = null;
        try
        {
            // Whoever began before keeps the model it began with. Whoever comes after this sees that a change is under way.
            if (process.HasWork) throw new EngineProblemException(EngineHost.AtWorkText);

            var files = own ?? await FetchAsync().ConfigureAwait(false);
            if (own is not null && await Task.Run(() => OwnModel.Look(own.Model, own.Projector, _log), ct).ConfigureAwait(false) is { Problem: { } unusable })
                throw new EngineProblemException(unusable);

            Report(now with { IsFetching = false });
            process.Use(await check.StartAsync(folder, inputFolder, ct).ConfigureAwait(false));
            isTrying = true;
            var caption = await _test.WriteAsync(files, NoCaptionText, found => full = found, _log, ct).ConfigureAwait(false);
            (isTrying, isTried) = (false, true);

            var fetched = FetchedBefore(folder, note);
            var next = note with
            {
                Model = files.Model, Projector = files.Projector, ModelName = now.Name, Handler = own?.Handler, IsOwnModel = own is not null, Fetched = fetched,
                UsersFiles = own is null ? note.UsersFiles : await Task.Run(() => UsersFiles(folder, note, own, fetched), ct).ConfigureAwait(false),
                Bytes = own is null ? await Task.Run(() => EngineFolder.Measure(folder, ct), ct).ConfigureAwait(false) : note.Bytes
            };
            ct.ThrowIfCancellationRequested();
            next.Write(folder);
            step.Done($"a test caption of {LogText.Count(CaptionText.Words(caption), "word", "words")}", LogText.List([files.Model, files.Projector, caption]));
            return (next, now with { IsOver = true, Caption = caption });
        }
        catch (Exception ex)
        {
            // Turned off by the user in the middle of the test: that is no failure of the model.
            var isStopped = ct.IsCancellationRequested || (isTrying && process.StoppedFor is StopReason.ByUser or StopReason.AppEnd);

            // Half a model stays in the card's memory otherwise, or a job that nobody waits for any more.
            if (isTrying) await process.StopAsync(isStopped ? StopReason.ByUser : StopReason.NotGood).ConfigureAwait(false);
            if (isStopped)
            {
                step.Stopped();
                return (note, now with { IsOver = true, Problem = StoppedText });
            }

            var problem = ex as EngineProblemException;
            var why = string.Join('\n', new[] { problem?.Message, problem?.Detail }.OfType<string>());
            if (problem is { IsInLog: true }) step.Stopped("it did not work", why, LogLevel.Warning);
            else step.Failed(problem is null ? ex : null, why.Length > 0 ? why : folder);
            return (note, now with
            {
                IsOver = true,
                Problem = IsTooNew(why) ? TooNewText : full is not null ? EngineInstaller.SentenceOf(full) : problem?.Message ?? (isTried ? NotWrittenText : isTrying ? NoCaptionText : NotFetchedText)
            });
        }

        void Report(ModelChange next)
        {
            now = next;
            report(next);
        }

        async Task<ModelFiles> FetchAsync()
        {
            var answer = await LookAsync(folder, ct).ConfigureAwait(false);
            if (answer.Problem is { } problem) throw new EngineProblemException(problem);

            Report(new ModelChange(answer.Name, IsFetching: true, answer.BytesOfAll - answer.BytesToFetch, answer.BytesOfAll));
            return await model.FetchAsync(answer, (done, all) => Report(now with { BytesDone = done, BytesOfAll = all }), ct).ConfigureAwait(false);
        }
    }

    // llama.cpp's own words, for a model and for the part that sees. The node pack only says that it could not be loaded.
    private static bool IsTooNew(string why) =>
        why.Contains("unknown model architecture", StringComparison.OrdinalIgnoreCase) || why.Contains("unknown projector type", StringComparison.OrdinalIgnoreCase);

    // By name, of the files Studio has put into the engine's folder. Which of them are in use is asked when it matters.
    private static IReadOnlyList<string>? FetchedBefore(string folder, EngineNote note)
    {
        var models = EngineFolder.Models(folder);
        var before = note is { IsOwnModel: false, ModelFiles: { } files } ? new[] { files.Model, files.Projector } : [];
        List<string> names =
        [
            .. (note.Fetched ?? []).Concat(before.Where(f => string.Equals(Path.GetDirectoryName(f), models, StringComparison.OrdinalIgnoreCase)).Select(f => Path.GetFileName(f)))
                .Except(note.UsersFiles ?? [], StringComparer.OrdinalIgnoreCase)
        ];
        return names.Count > 0 ? names : null;
    }

    // Of the files the user chose, those that lie where Studio fetches to, by whatever path he came to them, and that Studio did not put there.
    private static IReadOnlyList<string>? UsersFiles(string folder, EngineNote note, ModelFiles own, IReadOnlyList<string>? fetched)
    {
        var chosen = new[] { FileIdentity.Of(own.Model), FileIdentity.Of(own.Projector) };
        var models = new DirectoryInfo(EngineFolder.Models(folder));
        var here = models.Exists ? models.EnumerateFiles().Where(f => FileIdentity.Of(f.FullName) is { } id && chosen.Contains(id)).Select(f => f.Name) : [];
        List<string> names = [.. (note.UsersFiles ?? []).Concat(here.Except(fetched ?? [], StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase)];
        return names.Count > 0 ? names : null;
    }
}
