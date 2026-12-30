using System.Globalization;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Running;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Engine.Installing;

/// <summary>
/// The seven steps from an empty folder to an engine that has written a caption (#117). Which one is under way stands in the folder's note before it begins,
/// so whatever ends Studio, the next start knows where it was.
/// </summary>
internal sealed class EngineInstaller(
    IEngineSdk sdk, IEngineProcess process, ICaptionModel model, EngineCheck check, IGraphicsMemory memory, EngineHistory history, string inputFolder, TimeProvider clock,
    ILogger<EngineInstaller>? logger = null)
{
    internal const string StoppedText = "The installation was stopped.";
    internal const string NotRemovedText = "What the last try left could not be removed. Another program may use it; the Console says which file.";
    internal const string NoCaptionText = "The engine is there, but its test caption did not work. The Console says why.";

    internal const string NotWrittenText = "The engine is there, but Studio could not write into its folder. The Console says why.";

    private const string TestInstruction = "Describe this picture in one sentence.";

    /// <summary>What each step is called, on the page and in the log.</summary>
    internal static readonly IReadOnlyList<string> StepNames =
    [
        "Checking this PC", "Fetching ComfyUI", "Setting up Python", "Installing PyTorch", "Installing the parts that write captions", "Getting the caption model",
        "Trying the engine out"
    ];

    private readonly ILogger _log = logger ?? NullLogger<EngineInstaller>.Instance;

    /// <summary>Runs from where <paramref name="plan"/> says to the end, a failure or a stop. Never throws.</summary>
    /// <param name="folder">There already, with <paramref name="note"/> in it.</param>
    /// <param name="report">Every change of how far it is.</param>
    /// <param name="isAppEnding">Asked after a stop: then the note keeps saying that a step is under way.</param>
    /// <returns>The note as it is now.</returns>
    public async Task<EngineNote> RunAsync(
        string folder, EngineNote note, RetryPlan plan, Action<InstallState> report, Func<bool> isAppEnding, CancellationToken ct)
    {
        var run = new Run(folder, note, report, clock, _log);
        var since = clock.GetLocalNow();

        // The engine was complete, and what it misses is its model. A test caption alone downloads nothing.
        var isModelOnly = plan.FromStep == 6 && note.Catalog is not null;
        LogStep? all = null;
        try
        {
            var entry = await sdk.EntryAsync(ct).ConfigureAwait(false);
            all = Begin(entry);
            if (entry is null) throw new EngineProblemException(EngineCheck.NoEntry);

            var files = plan.FromStep == 7 && run.Note.ModelFiles is { } known && File.Exists(known.Model) && File.Exists(known.Projector) ? known : null;
            if (plan.FromStep <= 2) await InstallPartsAsync(run, entry, plan, ct).ConfigureAwait(false);
            else process.Use(await StartOfAsync(folder, ct).ConfigureAwait(false));

            if (files is null) files = await GetModelAsync(run, entry, ct).ConfigureAwait(false);
            await TryOutAsync(run, files, ct).ConfigureAwait(false);

            var bytes = await Task.Run(() => EngineFolder.Measure(folder, ct), ct).ConfigureAwait(false);
            run.Write(run.Note with
            {
                End = NoteEnd.Done, Reason = null, FailedTests = 0, Bytes = bytes, ComfyVersion = EngineFolder.ComfyVersion(folder), Catalog = entry.Catalog,
            });
            all.Done(SizeText.Of(bytes), folder);
            run.Record?.Done();
            return run.Note;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            run.Log?.Stopped();
            all ??= Begin(null);
            if (isAppEnding())
            {
                // No end in the history: it would say that the user stopped it. It finds out by itself that Studio is gone.
                all.Stopped($"Studio is closing, {run.Where}", folder);
                return run.Note;
            }

            await process.StopAsync(StopReason.ByUser).ConfigureAwait(false);
            TryWrite(run, run.Note with { End = NoteEnd.Stopped, Reason = StoppedText });
            all.Stopped(run.Where, folder);
            run.Record?.Stopped(StoppedText);
            return run.Note;
        }
        catch (Exception ex)
        {
            var problem = ex as EngineProblemException;
            all ??= Begin(null);
            run.Log?.Stopped("it did not work");
            await process.StopAsync(StopReason.NotGood).ConfigureAwait(false);
            TryWrite(run, run.Note with
            {
                End = NoteEnd.Failed,
                Reason = run.Full is { } full ? SentenceOf(full) : problem?.Message ?? (run.IsTried ? NotWrittenText : SentenceOf(run.Note.Step)),

                // On a full card it says nothing about the parts, and new ones would not help.
                FailedTests = run.Note.FailedTests + (run.IsTrying && run.Full is null ? 1 : 0),
            });

            var why = string.Join('\n', new[] { problem?.Message, problem?.Detail }.OfType<string>());
            if (problem is { IsInLog: true }) all.Stopped(run.Where, why, LogLevel.Warning);
            else all.Failed(problem is null ? ex : null, why.Length > 0 ? why : folder, run.Where);
            run.Record?.Failed(run.Begun, run.Note.Reason!);
            return run.Note;
        }

        // Only now: before the catalog was read nobody could say what is being installed.
        LogStep Begin(EngineEntry? entry)
        {
            run.Record = history.Begin(entry, folder, isModelOnly, since);
            return run.Out.Step("Installing the engine", LogText.List([folder, entry?.Catalog ?? "no catalog"]), clock, LogLevel.Information);
        }
    }

    /// <summary>The user asked for an installation, and not even its folder could be made ready.</summary>
    public void CouldNotBegin(string folder, string problem, Exception? exception)
    {
        var record = history.Begin(null, folder, isModelOnly: false, clock.GetLocalNow());
        record.With(_log).Error("The installation of the engine could not begin.", exception, folder);
        record.Failed(null, problem);
    }

    private static void TryWrite(Run run, EngineNote note)
    {
        try
        {
            run.Write(note);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The drive is gone, or full. The page still says how it ended, and the note says which step it was.
            run.Out.Warning("The engine's note could not be written.", run.Folder, ex);
        }
    }

    private static string SentenceOf(int step) => step switch
    {
        1 => "This PC could not be checked. The Console says why.",
        2 => "ComfyUI could not be fetched. The Console says why.",
        3 => "Python could not be set up. The Console says why.",
        4 => "PyTorch could not be installed. The Console says why.",
        5 => "The parts that write captions could not be installed. The Console says why.",
        6 => "The caption model could not be fetched. The Console says why.",
        _ => NoCaptionText,
    };

    private static string SentenceOf(CardIsFull full) =>
        $"The test caption did not work, and the graphics card is nearly full: {SizeText.Of(full.Memory.FreeBytes)} are free, about {SizeText.Of(full.NeededBytes)} are needed. "
        + "Close what you do not need and try it again.";

    private async Task InstallPartsAsync(Run run, EngineEntry entry, RetryPlan plan, CancellationToken ct)
    {
        if (plan.RemoveEnvironmentAndNodes)
        {
            // It says step 2 and what is gone before anything is removed: also a removal that is interrupted is then done again.
            run.Write(run.Note with { Step = 2, End = NoteEnd.Running, Reason = null, FailedTests = 0, HasComfy = run.Note.HasComfy && !plan.RemoveComfy, Catalog = null });
            process.Use(null);
            await process.StopAsync(StopReason.Uninstall).ConfigureAwait(false);
            await Task.Run(() => RemoveParts(run.Folder, entry, plan.RemoveComfy, ct), ct).ConfigureAwait(false);
        }

        run.Begin(1);
        var offer = await check.OfferForAsync(run.Folder, ct).ConfigureAwait(false);
        if (offer.Problem is { } problem) throw new EngineProblemException(problem);

        var card = offer.Card.Card!;
        run.End(
            $"the graphics card has {card.Gigabytes} GB{(offer.FreeBytes is { } free ? $", {SizeText.Of(free)} of the disk are free" : null)}",
            LogText.List([$"{card.Name}, driver {card.Driver}", run.Folder]));

        run.Begin(2);
        await InstallWithSdkAsync(run, entry, ct).ConfigureAwait(false);

        // The proof that comes before 9 GB are fetched: the engine starts and knows what Studio will ask of it.
        process.Use(await StartOfAsync(run.Folder, ct).ConfigureAwait(false));
        var client = await process.NeedAsync(ct).ConfigureAwait(false);
        var missing = new List<string>();
        foreach (var node in CaptionJob.Nodes)
        {
            if (!await client.KnowsNodeAsync(node, ct).ConfigureAwait(false)) missing.Add(node);
        }

        if (missing.Count > 0)
            throw new EngineProblemException(SentenceOf(5), string.Join('\n', missing.Select(m => $"The engine does not know {m}.").Append(process.LastLines)));

        run.End(detail: LogText.List([.. entry.Configuration.GitRepositories.Select(r => r.Url), entry.WheelUrl ?? "no llama.cpp package"]));
    }

    private async Task InstallWithSdkAsync(Run run, EngineEntry entry, CancellationToken ct)
    {
        var rows = new List<InstallReportEntry>();
        InstallationResult result;
        string? last;
        using (var output = new EngineOutput(_log, "The installer", clock))
        {
            result = await sdk.InstallAsync(entry, run.Folder, progress => run.Follow(progress.CurrentStep, entry), row =>
            {
                lock (rows) rows.Add(row);

                // The model comes through Studio's own queue: the SDK calls that "Excluded by user selection".
                if (row is not { Category: InstallReportCategory.Model or InstallReportCategory.Workflow, Outcome: InstallReportOutcome.Skipped }) run.Record?.Report(row);
            }, (level, line) =>
            {
                output.Add(line);
                run.Record?.Add(level, line);
            }, ct).ConfigureAwait(false);
            last = output.Last;
        }

        ct.ThrowIfCancellationRequested();
        foreach (var row in rows)
        {
            if (SdkSteps.WarningOf(row) is { } warning) run.Out.Warning(warning, row.Comment);
        }

        if (!result.IsSuccess) throw new EngineProblemException(SentenceOf(run.Note.Step), string.Join('\n', result.Message, last));

        run.GoTo(5, entry);
        if (rows.Where(SdkSteps.IsFatal).ToList() is { Count: > 0 } fatal)
            throw new EngineProblemException(SentenceOf(5), string.Join('\n', fatal.Select(f => $"{f.PlannedOperation} {f.Comment}").Append(last)));
    }

    private static void RemoveParts(string folder, EngineEntry entry, bool withComfy, CancellationToken ct)
    {
        string[] parts = withComfy
            ? [EngineFolder.Comfy(folder)]
            : [EngineFolder.PythonFolder(folder), .. EngineFolder.NodePacksOf(entry).Select(name => Path.Combine(EngineFolder.NodePacks(folder), name))];
        foreach (var part in parts.Where(Directory.Exists))
        {
            ct.ThrowIfCancellationRequested();
            if (EngineFolder.Delete(part) is { Count: > 0 } kept) throw new EngineProblemException(NotRemovedText, LogText.List(kept));
        }
    }

    private async Task<EngineStart> StartOfAsync(string folder, CancellationToken ct)
    {
        var (card, count) = await check.CardAsync(ct).ConfigureAwait(false);
        return card is { Fits: true, Card: { } it }
            ? new EngineStart(EngineFolder.Python(folder), EngineFolder.Comfy(folder), inputFolder, it.Index, count)
            : throw new EngineProblemException(card.Problem!);
    }

    private async Task<ModelFiles> GetModelAsync(Run run, EngineEntry entry, CancellationToken ct)
    {
        run.Begin(6);
        var (card, _) = await check.CardAsync(ct).ConfigureAwait(false);
        var answer = await model.LookAsync(entry, card.Card?.MemoryBytes ?? 0, run.Folder, ct).ConfigureAwait(false);
        if (answer.Problem is { } problem) throw new EngineProblemException(problem);

        var wasThere = answer.There is not null;
        run.Loaded(answer.BytesOfAll - answer.BytesToFetch, answer.BytesOfAll);
        var files = await model.FetchAsync(answer, run.Loaded, ct).ConfigureAwait(false);
        run.Write(run.Note with { Model = files.Model, Projector = files.Projector, ModelName = answer.Name });
        run.End(wasThere ? "it is on this PC already" : SizeText.Of(answer.BytesOfAll), LogText.List([files.Model, files.Projector]));
        return files;
    }

    private async Task TryOutAsync(Run run, ModelFiles files, CancellationToken ct)
    {
        run.Begin(7);
        using var work = process.Work();
        var client = await process.NeedAsync(ct).ConfigureAwait(false);

        // It is tried all the same: a card that is always this full would never get an engine. Asked only now: an engine that does not start has other reasons.
        if (check.LastCard?.Card is { } card && await memory.TooFullAsync(card, files, run.Out, ct).ConfigureAwait(false) is { } full) run.IsFull(full);

        var seed = (uint)Random.Shared.NextInt64(1L << 32);
        var answer = CaptionJob.Judge(await ComfyJobs.RunAsync(client, CaptionJob.Describe(CaptionJob.TestPicture, TestInstruction, seed, files), clock, ct).ConfigureAwait(false));

        // "…" is a text as well, and no caption.
        if (answer.Text is not { } text || !text.Any(char.IsLetter))
            throw new EngineProblemException(NoCaptionText, string.Join('\n', new[] { answer.Error ?? answer.Text, process.LastLines }.OfType<string>()));

        // The card's memory back. After a failure the engine is stopped, and with a model that hangs this would wait for five minutes more.
        await UnloadAsync(run, client, ct).ConfigureAwait(false);
        run.End($"a test caption of {LogText.Count(CaptionText.Words(text), "word", "words")}", text);
    }

    private async Task UnloadAsync(Run run, IComfyClient client, CancellationToken ct)
    {
        try
        {
            await ComfyJobs.RunAsync(client, CaptionJob.Unload(), clock, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            run.Out.Debug("The caption model could not be unloaded.", ex.Message);
        }
    }

    /// <summary>One installation: its step, for the note, the page and the log alike.</summary>
    private sealed class Run(string folder, EngineNote note, Action<InstallState> report, TimeProvider clock, ILogger log)
    {
        private readonly ILogger _log = log;
        private readonly TimeSpan?[] _took = new TimeSpan?[InstallState.Steps];
        private DateTimeOffset _since = clock.GetUtcNow();
        private long _began = clock.GetTimestamp();
        private int _step;
        private EngineRecord? _record;

        public string Folder { get; } = folder;

        public EngineNote Note { get; private set; } = note;

        public LogStep? Log { get; private set; }

        /// <summary>This try in the install history, once it is known what is being installed.</summary>
        public EngineRecord? Record
        {
            get => _record;
            set => (_record, Out) = (value, value?.With(_log) ?? _log);
        }

        /// <summary>Studio's log and the history's in one: whatever is told of this installation goes in here.</summary>
        public ILogger Out { get; private set; } = log;

        public string Where => $"at step {Note.Step.ToString(CultureInfo.InvariantCulture)} of {InstallState.Steps}";

        public void Write(EngineNote next)
        {
            Note = next;
            next.Write(Folder);
        }

        /// <summary>The card has too little room for the test caption that is under way.</summary>
        public CardIsFull? Full { get; private set; }

        public void IsFull(CardIsFull full)
        {
            Full = full;
            Report(0, 0);
        }

        /// <summary>The last step is under way in this run; the note may name a step of an earlier one.</summary>
        public bool IsTrying => _step == InstallState.Steps && Log is not null;

        /// <summary>The test caption was right.</summary>
        public bool IsTried => _step == InstallState.Steps && Log is null;

        /// <summary>The step this try is at; null: it has begun none. The note may name one of an earlier try.</summary>
        public int? Begun => _step == 0 ? null : _step;

        public void Begin(int step)
        {
            _step = step;
            Write(Note with { Step = step, End = NoteEnd.Running, Reason = null });
            (_since, _began) = (clock.GetUtcNow(), clock.GetTimestamp());
            Log = Out.Step(StepNames[step - 1], clock: clock, startLevel: LogLevel.Information);
            Report(0, 0);
        }

        public void End(string? result = null, string? detail = null)
        {
            _took[Note.Step - 1] = clock.GetElapsedTime(_began);
            Log?.Done(result, detail);

            // The others are the SDK's, which reports them itself.
            if (Note.Step is 1 or 6 or 7) Record?.Report(Note.Step, InstallReportOutcome.Success, result);
            (Log, Full) = (null, null);
        }

        /// <summary>Of the caption model.</summary>
        public void Loaded(long done, long all) => Report(done, all);

        /// <summary>The SDK begins one of its steps. Always forwards: it may do a thing of an earlier step later.</summary>
        public void Follow(InstallationStep step, EngineEntry entry)
        {
            // Whatever comes after the clone: ComfyUI's folder is complete.
            if (!Note.HasComfy && step is not (InstallationStep.GitSetup or InstallationStep.PythonCheck or InstallationStep.CloneMainRepository))
                Write(Note with { HasComfy = true });
            GoTo(SdkSteps.Of(step), entry);
        }

        public void GoTo(int step, EngineEntry entry)
        {
            while (Note.Step < step)
            {
                var (result, detail) = Told(Note.Step, entry);
                End(result, detail);
                Begin(Note.Step + 1);
            }
        }

        private (string? Result, string? Detail) Told(int step, EngineEntry entry) => step switch
        {
            2 => (null, LogText.List([entry.Configuration.Repository.RepositoryUrl, EngineFolder.Comfy(Folder)])),
            3 => ($"Python {entry.Configuration.Python.PythonVersion}", EngineFolder.PythonFolder(Folder)),
            4 => (null, $"torch {entry.Configuration.Torch.TorchVersion}, CUDA {entry.Configuration.Torch.CudaVersion}"),
            _ => (null, null),
        };

        private void Report(long done, long all) => report(new InstallState(Note.Step, [.. _took], _since, done, all, IsStopping: false) { CardIsFull = Full is not null });
    }
}
