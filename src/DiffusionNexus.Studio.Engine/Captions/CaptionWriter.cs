using System.Collections.Concurrent;
using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Running;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Engine.Captions;

/// <inheritdoc cref="ICaptionWriter" />
internal sealed class CaptionWriter : ICaptionWriter, IDisposable
{
    internal const string LoadingText = "The model is loaded first.";
    internal const string TypedText = "You changed its caption meanwhile.";
    internal const string TypingText = "You were writing in its box.";
    internal const string TwinText = "It shares its caption with another picture.";
    internal const string LeftText = "You did not want another one.";
    internal const string UnreadableText = "The picture cannot be read.";
    internal const string PictureGoneText = "The picture is not there any more.";
    internal const string CaptionUnreadableText = "Its caption cannot be read.";
    internal const string NoCaptionText = "The engine wrote no caption for it.";
    internal const string NoAnswerText = "The engine gave no answer for 5 minutes.";
    internal const string ThreeText = "Three pictures in a row did not work, so it is not the pictures. The Console says why.";
    internal const string EndedTwiceText = "The engine ended by itself twice. The Console says why.";
    internal const string EndedText = "The engine ended by itself. The Console says why.";
    internal const string VersionGoneText = "This version of the dataset is not there any more.";
    internal const string ModelGoneText = "The caption model is not there any more. The Engine page can fetch it again.";
    internal const string OwnModelGoneText = "The caption model is not there any more. Choose one on the Engine page.";
    internal const string ChangingText = "Another model is being tried out for the engine. Write the captions when that is over.";
    internal const string BusyText = "Studio is writing captions now. Try it when it is done.";
    internal const string RemovingText = "The engine is being removed.";
    internal const string BrokeOffText = "Something went wrong. The Console says what.";

    // The longer side of the copy: at most 1,600 tokens of the engine's room.
    private const int LongSide = 1280;

    private const int MostInARow = 3;

    private static readonly TimeSpan MostToLetGo = TimeSpan.FromSeconds(10), MostToBeSeen = TimeSpan.FromSeconds(2), BetweenLooks = TimeSpan.FromSeconds(0.1);

    private readonly IEngine _engine;
    private readonly IEngineProcess _process;
    private readonly IGraphicsMemory _memory;
    private readonly DatasetEditor _editor;
    private readonly IEnginePictures _pictures;
    private readonly string _inputFolder;
    private readonly TimeProvider _clock;
    private readonly ILogger _log;

    // Guards the start of a run and of a try, and their ends.
    private readonly Lock _gate = new();
    private readonly Dictionary<string, int> _typing = new(StringComparer.OrdinalIgnoreCase);

    // Models that turned out to think only here, not in their test caption.
    private readonly ConcurrentDictionary<string, bool> _hidingThoughts = new(StringComparer.OrdinalIgnoreCase);
    private Run? _run;
    private (CancellationTokenSource Stop, Task Done)? _trying;
    private CaptionRun? _current;
    private int _ids, _copies;
    private volatile bool _anyway;
    private volatile Task _leaving = Task.CompletedTask;

    // By the version's folder, the oldest first. Of the texts no "Fix all" asked for only the last one of each file.
    private readonly Dictionary<string, IReadOnlyList<WrittenText>> _written = new(StringComparer.OrdinalIgnoreCase);

    // Of the last run (no folder), or what "Fix all" wrote in a folder.
    private (string? Folder, Task<TakenBack> Done)? _takingBack;

    // The engine's process that has the model in the card's memory.
    private int? _loadedIn;

    public CaptionWriter(
        IEngine engine, IEngineProcess process, IGraphicsMemory memory, DatasetEditor editor, IEnginePictures pictures, string inputFolder, TimeProvider clock,
        ILogger<CaptionWriter>? logger = null) =>
        (_engine, _process, _memory, _editor, _pictures, _inputFolder, _clock, _log) =
            (engine, process, memory, editor, pictures, inputFolder, clock, logger ?? NullLogger<CaptionWriter>.Instance);

    public CaptionRun? Current => Volatile.Read(ref _current);

    public event Action? Changed;

    public bool IsRunning
    {
        get
        {
            lock (_gate) return _run is not null;
        }
    }

    // ---------- before a run ----------

    public async Task<CardIsFull?> TooFullAsync(CancellationToken ct = default)
    {
        // Studio's own model may just be on its way out of the memory: the dialog that tried it out has closed a moment ago.
        if (!_anyway && _leaving is { IsCompleted: false } leaving)
        {
            using var enough = CancellationTokenSource.CreateLinkedTokenSource(ct);
            await Task.WhenAny(leaving, Task.Delay(MostToLetGo, _clock, enough.Token)).ConfigureAwait(false);
            await enough.CancelAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }

        var state = _engine.Current;
        if (_anyway || IsLoaded || state.Installed is not { } installed || state.Card?.Card is not { } card) return null;

        return await _memory.TooFullAsync(card, installed.Model, _log, ct).ConfigureAwait(false);
    }

    public void WriteAnyway() => _anyway = true;

    private bool IsLoaded => _loadedIn is { } id && _process.ProcessId == id;

    public IDisposable Typing(string mediaPath)
    {
        var file = DatasetFiles.CaptionPath(mediaPath);
        lock (_gate) _typing[file] = _typing.GetValueOrDefault(file) + 1;
        return new Cursor(() =>
        {
            lock (_gate)
            {
                if (--_typing[file] == 0) _typing.Remove(file);
            }
        });
    }

    private bool IsTyping(string captionFile)
    {
        lock (_gate) return _typing.ContainsKey(captionFile);
    }

    // ---------- a run ----------

    public bool Start(CaptionOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.Targets.Count == 0) return false;

        Run run;
        Task tried;
        IDisposable work;
        lock (_gate)
        {
            if (_run is not null) return false;

            // From now on, not only when the run begins: an engine that has work is not removed, nor stopped for having none.
            work = _process.Work();
            _run = run = new Run(++_ids, order, _clock);
            Volatile.Write(ref _current, run.Snapshot());

            // The dialog's last try may still be going on. Its answer is of no use any more.
            tried = _trying?.Done ?? Task.CompletedTask;
            _ = _trying?.Stop.CancelAsync();
        }

        Changed?.Invoke();
        _ = Task.Run(async () =>
        {
            await tried.ConfigureAwait(false);
            await RunAsync(run, work).ConfigureAwait(false);
        });
        return true;
    }

    public void Stop()
    {
        Run? run;
        lock (_gate) run = _run;
        if (run is null) return;

        run.IsStopping = true;
        Publish(run);
        _ = run.Stop.CancelAsync();
    }

    public void Leave(IEnumerable<string> mediaPaths)
    {
        ArgumentNullException.ThrowIfNull(mediaPaths);
        Run? run;
        lock (_gate) run = _run;
        if (run?.Leave(mediaPaths.Select(DatasetFiles.CaptionPath).ToHashSet(StringComparer.OrdinalIgnoreCase)) == true) Publish(run);
    }

    public void Dismiss()
    {
        lock (_gate)
        {
            if (_run is not null) return;
            Volatile.Write(ref _current, null);
        }

        Changed?.Invoke();
    }

    private void Publish(Run run)
    {
        lock (_gate)
        {
            // It has ended meanwhile, and its end is what the pages show, or not even that any more.
            if (_run != run) return;
            Volatile.Write(ref _current, run.Snapshot());
        }

        Changed?.Invoke();
    }

    private async Task RunAsync(Run run, IDisposable work)
    {
        var order = run.Order;
        var step = _log.Step($"Writing {LogText.Count(order.Targets.Count, "caption", "captions")}", About(order), _clock, LogLevel.Information);
        var (end, problem) = (CaptionRunEnd.Done, (string?)null);
        using (work)
        {
            try
            {
                await WriteAllAsync(run).ConfigureAwait(false);
                TellWithout(run);
                step.Done(run.Counts, run.Names(CaptionStep.Skipped));
            }
            catch (OperationCanceledException)
            {
                end = CaptionRunEnd.Stopped;
                TellWithout(run);
                step.Stopped(run.Counts, run.Names(CaptionStep.Skipped));
            }
            catch (EngineProblemException ex)
            {
                (end, problem) = (CaptionRunEnd.Failed, ex.Message);
                if (ex.IsInLog) step.Stopped("the engine did not start", ex.Message, LogLevel.Warning);
                else step.Failed(detail: string.Join('\n', new[] { ex.Message, ex.Detail }.OfType<string>()));
            }
            catch (RunEndedException ex)
            {
                (end, problem) = (CaptionRunEnd.Failed, ex.Message);
                step.Failed(detail: string.Join('\n', new[] { ex.Detail, run.Names(CaptionStep.Failed) }.OfType<string>()), result: ex.InShort);
            }
            catch (Exception ex)
            {
                (end, problem) = (CaptionRunEnd.Failed, BrokeOffText);
                step.Failed(ex);
            }

            run.TakeTime();
            await UnloadAsync().ConfigureAwait(false);
        }

        run.Finish(end, problem);
        lock (_gate)
        {
            _run = null;
            Volatile.Write(ref _current, run.Snapshot());
        }

        Changed?.Invoke();
    }

    private static string? About(CaptionOrder order) => LogText.List([
        $"{order.Dataset}, version {order.Version.Number}",
        CaptionStyles.NameOf(order.Wish.Instruction),
        CaptionText.Instruction(order.Wish.Instruction, order.Wish.MostWords),
        $"Trigger word: {(order.Wish.Trigger.Length > 0 ? order.Wish.Trigger : "none")}",
        $"Left out: {(order.Wish.LeaveOut.Length > 0 ? order.Wish.LeaveOut : "nothing")}"]);

    private void TellWithout(Run run)
    {
        var without = run.CountOf(CaptionStep.Failed);
        if (without > 0) _log.Warning($"{LogText.Count(without, "picture", "pictures")} got no caption", run.Names(CaptionStep.Failed));
    }

    private async Task WriteAllAsync(Run run)
    {
        var (order, ct) = (run.Order, run.Stop.Token);
        var model = await ReadyAsync(ct).ConfigureAwait(false);
        var queue = new Queue<int>(Enumerable.Range(0, order.Targets.Count));
        var putOff = new HashSet<int>();
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var (inARow, wasOn) = (0, false);
        while (queue.TryDequeue(out var i))
        {
            ct.ThrowIfCancellationRequested();
            if (run.IsLeft(i)) continue;

            var (media, expected) = order.Targets[i];
            var file = DatasetFiles.CaptionPath(media.Path);
            if (IsTyping(file))
            {
                if (putOff.Add(i)) queue.Enqueue(i);
                else End(CaptionStep.Skipped, TypingText);
                continue;
            }

            if (!files.Add(file))
            {
                End(CaptionStep.Skipped, TwinText);
                continue;
            }

            if (!Directory.Exists(order.Version.Folder) || (order.Version.IsDatasetRoot && DatasetReader.HasVersionFolders(order.Version.Folder)))
                throw new RunEndedException(VersionGoneText, "its folder is gone");

            if (!File.Exists(media.Path))
            {
                End(CaptionStep.Failed, PictureGoneText);
                continue;
            }

            try
            {
                if (DatasetCaptions.Read(media.Path) != expected)
                {
                    End(CaptionStep.Skipped, TypedText);
                    continue;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                End(CaptionStep.Failed, CaptionUnreadableText, ex.Message);
                continue;
            }

            run.Set(i, CaptionStep.Writing, why: IsLoaded ? null : LoadingText);
            Publish(run);
            var answer = await AskAsync(media).ConfigureAwait(false);
            if (answer.Text is not { } text)
            {
                End(CaptionStep.Failed, answer.Why!, answer.Detail);
                if (answer.IsEnginesFault && ++inARow == MostInARow) throw new RunEndedException(ThreeText, $"{MostInARow} pictures in a row did not work", answer.Detail);
                continue;
            }

            inARow = 0;
            await SaveAsync(i, media, text, expected, answer.Took).ConfigureAwait(false);

            void End(CaptionStep how, string why, string? detail = null)
            {
                run.Set(i, how, why: why, detail: detail);
                Publish(run);
            }
        }

        // One that ended by itself is started again, once in a run, and gets the same picture.
        async Task<Described> AskAsync(DatasetMedia media)
        {
            while (true)
            {
                if (wasOn && IsStoppedByOthers) throw new OperationCanceledException();

                var client = await _process.NeedAsync(ct).ConfigureAwait(false);
                wasOn = true;
                try
                {
                    return await DescribeAsync(client, media, order.Wish, model, ct).ConfigureAwait(false);
                }
                catch (EngineEndedException)
                {
                    if (run.HasEndedOnce) throw new RunEndedException(EndedTwiceText, "the engine ended by itself twice", _process.LastLines);
                    run.HasEndedOnce = true;
                }
            }
        }

        async Task SaveAsync(int i, DatasetMedia media, string text, string expected, TimeSpan took)
        {
            try
            {
                if (run.IsLeft(i))
                {
                    run.Set(i, CaptionStep.Skipped, why: LeftText);
                }
                else if (await _editor.SaveCaptionIfStillAsync(media, text, expected, CancellationToken.None).ConfigureAwait(false))
                {
                    run.Wrote(i, text, took);
                    Remember(order.Version.Folder, new WrittenText(order.Targets[i], text, order.IsFix));
                    _log.Debug(
                        $"Caption {i + 1} of {order.Targets.Count}: done in {DurationText.Of(took)} ({LogText.Count(CaptionText.Words(text), "word", "words")})",
                        $"{media.Name}\n{text}");
                }
                else
                {
                    run.Set(i, CaptionStep.Skipped, why: TypedText);
                }
            }
            catch (DatasetFileException ex)
            {
                run.Set(i, CaptionStep.Failed, why: ex.Message);
            }

            Publish(run);
        }
    }

    /// <summary>
    /// The model of an engine that can begin. Throws <see cref="RunEndedException"/> when something is missing. Then the engine is looked at once more first:
    /// the drive may be back or the card's driver awake, and if not, every page knows it from now on.
    /// </summary>
    private async Task<ModelFiles> ReadyAsync(CancellationToken ct)
    {
        // A look would wait until the removal is over, and during a change of the model it says nothing.
        if (_engine.Current is { IsRemoving: false, IsChangingModel: false } && Missing() is not null) await _engine.LookAgainAsync(ct).ConfigureAwait(false);
        if (Missing() is { } missing) throw missing;
        return _engine.Current.Installed!.Model;

        RunEndedException? Missing() => _engine.Current switch
        {
            { IsRemoving: true } => new RunEndedException(RemovingText, "the engine is being removed"),
            { IsChangingModel: true } => new RunEndedException(ChangingText, "another model is being tried out"),
            { Installed: null, Problem: var why } => new RunEndedException(why ?? EngineProcess.NotInstalled, "the engine is not there"),
            { Installed.Folder: var folder } when !Directory.Exists(folder) => new RunEndedException(EngineProcess.FolderGone, "the engine is not there"),
            { Installed: { Model: var model, IsOwnModel: var isOwn } } when !File.Exists(model.Model) || !File.Exists(model.Projector) =>
                new RunEndedException(isOwn ? OwnModelGoneText : ModelGoneText, "the caption model is gone"),
            { Card: { Card: null, Problem: { } why } } => new RunEndedException(why, "the graphics card does not answer"),
            _ => null,
        };
    }

    /// <summary>The user stopped it on its page, or Studio is closing: it must not be started again.</summary>
    private bool IsStoppedByOthers => _process.Power != EnginePower.On && _process.StoppedFor is StopReason.ByUser or StopReason.AppEnd or StopReason.Uninstall;

    // ---------- one picture ----------

    /// <param name="Text">Ready to be saved; null: there is none, and <paramref name="Why"/> says it.</param>
    /// <param name="Detail">For the log only: the engine's own words.</param>
    private sealed record Described(string? Text, string? Why, string? Detail, bool IsEnginesFault, TimeSpan Took)
    {
        public static Described Picture(string why, string? detail = null) => new(null, why, detail, false, default);

        public static Described Engine(string why, string? detail) => new(null, why, detail, true, default);
    }

    /// <summary>Throws <see cref="EngineEndedException"/> when the engine is gone, and a cancel when somebody stopped it or <paramref name="ct"/> says so.</summary>
    private async Task<Described> DescribeAsync(IComfyClient client, DatasetMedia media, CaptionWish wish, ModelFiles model, CancellationToken ct)
    {
        var since = _clock.GetTimestamp();
        var name = $"studio-{Interlocked.Increment(ref _copies)}.png";
        var copy = Path.Combine(_inputFolder, name);
        try
        {
            if (await CopyAsync(media, copy, ct).ConfigureAwait(false) is { } unreadable) return unreadable;

            _loadedIn = _process.ProcessId;
            var instruction = CaptionText.Instruction(wish.Instruction, wish.MostWords);
            var job = CaptionJob.Describe(name, instruction, (uint)Random.Shared.NextInt64(1L << 32), model);

            // Without the token: a job whose number nobody knows could not be interrupted.
            var id = await client.QueueAsync(job, CancellationToken.None).ConfigureAwait(false);
            ComfyAnswer answer;
            try
            {
                answer = CaptionJob.Judge(await ComfyJobs.WaitAsync(client, id, _clock, ct).ConfigureAwait(false), model.Thinks || _hidingThoughts.ContainsKey(model.Model));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                await InterruptAsync(client, id).ConfigureAwait(false);
                throw;
            }

            if (answer.HidesThoughts) _hidingThoughts[model.Model] = true;

            // "…" is a text as well, and no caption.
            if (answer.Text is not { } raw || !raw.Any(char.IsLetterOrDigit)) return Described.Engine(NoCaptionText, answer.Error ?? answer.Text);

            var text = CaptionText.Finish(raw, wish.Trigger, wish.LeaveOut);
            return text.Length > 0 ? new Described(text, null, null, false, _clock.GetElapsedTime(since)) : Described.Engine(NoCaptionText, raw);
        }
        catch (TimeoutException)
        {
            await _process.StopAsync(StopReason.Hung).ConfigureAwait(false);
            return Described.Engine(NoAnswerText, _process.LastLines);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or ComfyException or System.Text.Json.JsonException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            if (!await IsGoneAsync().ConfigureAwait(false)) return Described.Engine(NoCaptionText, ex.Message);
            throw IsStoppedByOthers ? new OperationCanceledException() : new EngineEndedException();
        }
        finally
        {
            TryDelete(copy);
        }
    }

    private async Task<Described?> CopyAsync(DatasetMedia media, string copy, CancellationToken ct)
    {
        try
        {
            return await _pictures.CopyAsync(media, copy, LongSide, ct).ConfigureAwait(false) ? null : Described.Picture(UnreadableText);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Described.Picture(UnreadableText, ex.Message);
        }
    }

    // Its end is noticed a moment after the first request that fails.
    private async Task<bool> IsGoneAsync()
    {
        var since = _clock.GetTimestamp();
        while (_process.Power == EnginePower.On)
        {
            if (_clock.GetElapsedTime(since) >= MostToBeSeen) return false;
            await Task.Delay(BetweenLooks, _clock).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Ends a job. The node listens only while it writes, not while it loads the model: when it has not let go in ten seconds, the engine is ended.</summary>
    private async Task InterruptAsync(IComfyClient client, string id)
    {
        using var enough = new CancellationTokenSource();
        var letGo = LetGoAsync(enough.Token);
        var isFree = await Task.WhenAny(letGo, Task.Delay(MostToLetGo, _clock, enough.Token)).ConfigureAwait(false) == letGo && await letGo.ConfigureAwait(false);
        await enough.CancelAsync().ConfigureAwait(false);
        if (!isFree) await _process.StopAsync(StopReason.Hung).ConfigureAwait(false);

        async Task<bool> LetGoAsync(CancellationToken until)
        {
            try
            {
                await client.InterruptAsync(id, until).ConfigureAwait(false);
                await ComfyJobs.WaitAsync(client, id, _clock, until).ConfigureAwait(false);
                return true;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or TimeoutException or System.Text.Json.JsonException)
            {
                return false;
            }
        }
    }

    private async Task UnloadAsync()
    {
        if (!IsLoaded) return;

        _loadedIn = null;
        try
        {
            var before = await FreeAsync().ConfigureAwait(false);

            // Stopped meanwhile: its memory is free, and it must not be started for this.
            if (_process.Running is not { } client) return;
            await ComfyJobs.RunAsync(client, CaptionJob.Unload(), _clock, CancellationToken.None).ConfigureAwait(false);
            var back = await FreeAsync().ConfigureAwait(false) - before;
            _log.Info($"The graphics card has its memory back{(back > 0 ? $" ({SizeText.Of(back)})" : null)}");
        }
        catch (Exception ex)
        {
            // It is stopped after ten minutes without work anyway, and then the memory is free.
            _log.Warning("The caption model could not be taken out of the graphics card's memory; the engine is stopped.", exception: ex);
            await _process.StopAsync(StopReason.Hung).ConfigureAwait(false);
        }

        async Task<long?> FreeAsync() =>
            _engine.Current.Card?.Card is { } card ? (await _memory.LookAsync(card, CancellationToken.None).ConfigureAwait(false))?.FreeBytes : null;
    }

    private void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next start of the engine empties the folder.
            _log.Debug("The copy of a picture could not be deleted.", ex.Message);
        }
    }

    // ---------- a try ----------

    public async Task<string> TryAsync(DatasetMedia media, CaptionWish wish, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(wish);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_run is not null || _trying is not null) throw new CaptionException(BusyText);
            _trying = (stop, done.Task);
        }

        var step = _log.Step("Trying a caption on one picture", media.Name, _clock);
        try
        {
            using var work = _process.Work();
            var model = await ReadyAsync(stop.Token).ConfigureAwait(false);
            var client = await _process.NeedAsync(stop.Token).ConfigureAwait(false);
            var answer = await DescribeAsync(client, media, wish, model, stop.Token).ConfigureAwait(false);
            if (answer.Text is not { } text)
            {
                step.Failed(detail: string.Join('\n', new[] { media.Name, answer.Why, answer.Detail }.OfType<string>()));
                throw new CaptionException(answer.Why!);
            }

            step.Done(LogText.Count(CaptionText.Words(text), "word", "words"), $"{media.Name}\n{text}");
            return text;
        }
        catch (EngineProblemException ex)
        {
            if (ex.IsInLog) step.Stopped("the engine did not start", ex.Message, LogLevel.Warning);
            else step.Failed(detail: string.Join('\n', new[] { media.Name, ex.Message, ex.Detail }.OfType<string>()));
            throw new CaptionException(ex.Message);
        }
        catch (RunEndedException ex)
        {
            step.Failed(detail: ex.Message, result: ex.InShort);
            throw new CaptionException(ex.Message);
        }
        catch (EngineEndedException)
        {
            step.Failed(detail: _process.LastLines, result: "the engine ended by itself");
            throw new CaptionException(EndedText);
        }
        catch (CaptionException ex)
        {
            step.Failed(detail: ex.Message);
            throw;
        }
        catch (OperationCanceledException)
        {
            step.Stopped();
            throw;
        }
        finally
        {
            lock (_gate) _trying = null;
            done.SetResult();
        }
    }

    public void DoneTrying()
    {
        Task tried;
        lock (_gate)
        {
            if (_run is not null) return;
            tried = _trying?.Done ?? Task.CompletedTask;
            _ = _trying?.Stop.CancelAsync();
        }

        _leaving = Task.Run(async () =>
        {
            using var work = _process.Work();
            await tried.ConfigureAwait(false);
            if (!IsRunning) await UnloadAsync().ConfigureAwait(false);
        });
    }

    // ---------- after a run ----------

    public IReadOnlyList<WrittenText> WrittenIn(string folder)
    {
        lock (_gate) return _written.GetValueOrDefault(folder) ?? [];
    }

    private void Remember(string folder, WrittenText text)
    {
        var file = FileOf(text);
        lock (_gate) _written[folder] = [.. (_written.GetValueOrDefault(folder) ?? []).Where(w => w.IsFix || !IsSameFile(FileOf(w), file)), text];
    }

    private static string FileOf(WrittenText text) => DatasetFiles.CaptionPath(text.Target.Media.Path);

    private static bool IsSameFile(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public Task<TakenBack> TakeBackAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_run is not null || _current is not { } run) return Task.FromResult(new TakenBack(0, 0, 0));

            return PutBackOnce(null, () => PutBackAsync(
                run.Order.Version.Folder,
                [.. run.Entries.Where(e => e is { Step: CaptionStep.Written, IsTakenBack: false, Text: not null }).Select(e => new WrittenText(e.Target, e.Text!, run.Order.IsFix))], ct));
        }
    }

    public Task<TakenBack> TakeFixesBackAsync(string folder, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_run is not null) return Task.FromResult(new TakenBack(0, 0, 0));

            // The newest first: one that was written twice goes back step by step.
            return PutBackOnce(folder, () => PutBackAsync(folder, [.. WrittenIn(folder).Where(w => w.IsFix).Reverse()], ct));
        }
    }

    // Asked for twice, by two clicks or in two windows: one answer for both.
    private Task<TakenBack> PutBackOnce(string? folder, Func<Task<TakenBack>> putBack)
    {
        var before = Task.CompletedTask;
        if (_takingBack is { Done.IsCompleted: false } going)
        {
            if (string.Equals(going.Folder, folder, StringComparison.OrdinalIgnoreCase)) return going.Done;
            before = going.Done;
        }

        var done = Task.Run(async () =>
        {
            await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            return await putBack().ConfigureAwait(false);
        });
        _takingBack = (folder, done);
        return done;
    }

    private async Task<TakenBack> PutBackAsync(string folder, IReadOnlyList<WrittenText> texts, CancellationToken ct)
    {
        // True: it is back. False: changed since. Null: it could not be written.
        var ended = new List<(WrittenText Text, bool? IsBack)>();
        var why = new List<string>();
        foreach (var text in texts)
        {
            try
            {
                ended.Add((text, await _editor.SaveCaptionIfStillAsync(text.Target.Media, text.Target.Text, text.Text, ct).ConfigureAwait(false)));
            }
            catch (DatasetFileException ex)
            {
                ended.Add((text, null));
                why.Add($"{text.Target.Media.Name}: {ex.Message}");
            }
        }

        var files = ended.GroupBy(e => FileOf(e.Text), StringComparer.OrdinalIgnoreCase).ToList();
        var failed = files.Where(f => f.Any(e => e.IsBack is null)).ToList();
        List<string> back = [.. files.Except(failed).Where(f => f.Any(e => e.IsBack == true)).Select(f => f.First().Text.Target.Media.Name)];
        var changed = files.Count - failed.Count - back.Count;
        if (failed.Count > 0) _log.Warning($"{LogText.Count(failed.Count, "caption", "captions")} could not be taken back", LogText.List(why));
        _log.Info(
            $"{LogText.Count(back.Count, "caption", "captions")} taken back"
            + (changed == 0 ? null : changed == 1 ? ", 1 changed since and left as it is" : $", {changed} changed since and left as they are"),
            LogText.List(back));

        // Only what could not be written is tried again. What was changed since is the user's from now on, and it stays known that it followed a text of the engine's.
        var gone = ended.Where(e => e.IsBack == true).Select(e => e.Text).ToHashSet();
        var changedSince = ended.Where(e => e.IsBack == false && !failed.Any(f => f.Contains(e))).Select(e => e.Text).ToHashSet();
        var isBack = gone.Select(t => (t.Target, t.Text)).ToHashSet();
        lock (_gate)
        {
            if (_written.TryGetValue(folder, out var all) && ended.Count > 0) _written[folder] = [.. all.Where(w => !gone.Contains(w)).Select(w => changedSince.Contains(w) ? w with { IsFix = false } : w)];
            if (_run is null && _current is { } run && IsSameFile(run.Order.Version.Folder, folder))
                Volatile.Write(ref _current, run with { Entries = [.. run.Entries.Select(e => e is { Step: CaptionStep.Written, Text: { } text } && isBack.Contains((e.Target, text)) ? e with { IsTakenBack = true } : e)] });
        }

        Changed?.Invoke();
        return new TakenBack(back.Count, changed, failed.Count);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _ = _run?.Stop.CancelAsync();
            _ = _trying?.Stop.CancelAsync();
        }
    }

    /// <summary>It is gone, and nobody asked for it.</summary>
    private sealed class EngineEndedException : Exception;

    /// <summary>A run that cannot go on. The message is the sentence for the page.</summary>
    /// <param name="inShort">For the message of the log: fixed words and numbers.</param>
    private sealed class RunEndedException(string sentence, string inShort, string? detail = null) : Exception(sentence)
    {
        public string InShort { get; } = inShort;

        public string? Detail { get; } = detail;
    }

    private sealed class Cursor(Action gone) : IDisposable
    {
        private int _isOver;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _isOver, 1) == 0) gone();
        }
    }

    /// <summary>A run while it goes on. One task changes it; any thread may ask for its picture.</summary>
    private sealed class Run(int id, CaptionOrder order, TimeProvider clock)
    {
        private readonly Lock _gate = new();
        private readonly CaptionEntry[] _entries = [.. order.Targets.Select(t => new CaptionEntry(t, CaptionStep.Waiting, null, null, IsTakenBack: false))];
        private readonly string?[] _details = new string?[order.Targets.Count];
        private readonly long _began = clock.GetTimestamp();
        private readonly List<TimeSpan> _times = [];
        private readonly HashSet<int> _left = [];
        private TimeSpan? _took;
        private CaptionRunEnd _end;
        private string? _problem;

        public CaptionOrder Order { get; } = order;

        public CancellationTokenSource Stop { get; } = new();

        public bool IsStopping { get; set; }

        /// <summary>The engine, by itself.</summary>
        public bool HasEndedOnce { get; set; }

        public void Set(int i, CaptionStep step, string? why = null, string? detail = null)
        {
            lock (_gate)
            {
                _entries[i] = _entries[i] with { Step = step, Why = why };
                _details[i] = detail;
            }
        }

        /// <summary>Those the user wants left. Of the one that is being written the text is not saved.</summary>
        /// <returns>Whether one of them is among those that wait.</returns>
        public bool Leave(IReadOnlySet<string> captionFiles)
        {
            var isNew = false;
            lock (_gate)
            {
                for (var i = 0; i < _entries.Length; i++)
                {
                    if (_entries[i].Step is not (CaptionStep.Waiting or CaptionStep.Writing) || !captionFiles.Contains(DatasetFiles.CaptionPath(_entries[i].Target.Media.Path)) || !_left.Add(i)) continue;
                    if (_entries[i].Step != CaptionStep.Waiting) continue;

                    (_entries[i], isNew) = (_entries[i] with { Step = CaptionStep.Skipped, Why = LeftText }, true);
                }
            }

            return isNew;
        }

        public bool IsLeft(int i)
        {
            lock (_gate) return _left.Contains(i);
        }

        public void Wrote(int i, string text, TimeSpan took)
        {
            lock (_gate)
            {
                _entries[i] = _entries[i] with { Step = CaptionStep.Written, Text = text, Why = null };
                _times.Add(took);
            }
        }

        public void TakeTime() => _took = clock.GetElapsedTime(_began);

        public void Finish(CaptionRunEnd end, string? problem)
        {
            lock (_gate)
            {
                (_end, _problem) = (end, problem);
                for (var i = 0; i < _entries.Length; i++)
                {
                    if (_entries[i].Step == CaptionStep.Writing) _entries[i] = _entries[i] with { Step = CaptionStep.Waiting, Why = null };
                }
            }
        }

        public int CountOf(CaptionStep step)
        {
            lock (_gate) return _entries.Count(e => e.Step == step);
        }

        /// <summary>The pictures with that end, each with its reason.</summary>
        public string? Names(CaptionStep step)
        {
            lock (_gate)
            {
                return LogText.List(_entries.Select((e, i) => (Entry: e, Detail: _details[i])).Where(e => e.Entry.Step == step)
                    .Select(e => $"{e.Entry.Target.Media.Name}: {e.Entry.Why}{(e.Detail is null ? null : $" {e.Detail}")}"));
            }
        }

        public string Counts
        {
            get
            {
                lock (_gate)
                {
                    var typed = _entries.Count(e => e is { Step: CaptionStep.Skipped, Why: not (TwinText or LeftText) });
                    var twins = _entries.Count(e => e is { Step: CaptionStep.Skipped, Why: TwinText });
                    var failed = _entries.Count(e => e.Step == CaptionStep.Failed);
                    List<string> parts = [$"{_entries.Count(e => e.Step == CaptionStep.Written)} written"];
                    if (failed > 0) parts.Add($"{failed} without a text");
                    if (typed > 0) parts.Add($"{typed} skipped because the user typed one");
                    var left = _entries.Count(e => e is { Step: CaptionStep.Skipped, Why: LeftText });
                    if (left > 0) parts.Add($"{left} left as the user wanted");
                    if (twins > 0) parts.Add($"{twins} with the caption of another picture");
                    return string.Join(", ", parts);
                }
            }
        }

        public CaptionRun Snapshot()
        {
            lock (_gate)
            {
                // The first one loads the model, so it says nothing about the others.
                var left = _entries.Count(e => e.Step is CaptionStep.Waiting or CaptionStep.Writing);
                TimeSpan? time = _times.Count < 2 ? null : _times.Skip(1).Aggregate(TimeSpan.Zero, (a, b) => a + b) / (_times.Count - 1) * left;
                return new CaptionRun(id, Order, [.. _entries], _end, IsStopping && _end == CaptionRunEnd.None, _took ?? clock.GetElapsedTime(_began), time, _problem);
            }
        }
    }
}
