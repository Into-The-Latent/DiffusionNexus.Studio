using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Running;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services.Training;

/// <inheritdoc cref="ITrainings"/>
public sealed class Trainings(IAiToolkit toolkit, DatasetExport export, IEngine engine, ICaptionWriter writer, TimeProvider clock, ILogger<Trainings>? logger = null) : ITrainings
{
    private const string NotThereAnyMore = "It is not in AI-Toolkit any more.";

    private readonly ILogger _log = logger ?? NullLogger<Trainings>.Instance;
    private readonly FirstOfARow _silent = new();
    private int _starting;

    public event Action<string, StartedTraining>? Started;

    public string? WhyNotNow =>
        writer.IsRunning ? "Studio's engine is writing captions right now, and a training needs the graphics card for itself. Wait for it, or stop it."
        : engine.Current.Stage == EngineStage.Installing ? "Studio's engine is being installed right now, and that needs the graphics card at its end. Wait for it, or stop it."
        : null;

    public async Task<TrainingOffer> OfferAsync(CancellationToken ct = default)
    {
        try
        {
            var offer = await AskAsync(ct);
            _silent.Worked();
            return offer;
        }
        catch (ToolkitException ex)
        {
            Silent(ex);
            throw;
        }
    }

    // A page asks every few seconds, and for whoever does not train AI-Toolkit is off all day: once is enough, and no warning.
    private void Silent(ToolkitException ex)
    {
        if (_silent.Failed()) _log.Info("AI-Toolkit does not answer", ex.InnerException is null ? ex.Message : $"{ex.Message} {ex.InnerException.Message}");
    }

    private async Task<TrainingOffer> AskAsync(CancellationToken ct)
    {
        var jobs = await toolkit.JobsAsync(ct);
        var folders = await toolkit.FoldersAsync(ct);
        HashSet<string> on = [];
        foreach (var card in jobs.Select(j => j.Card).Distinct())
        {
            if (await toolkit.IsQueueOnAsync(card, ct)) on.Add(card);
        }

        return new TrainingOffer(jobs, folders, await Task.Run(() => TrainingFolders.Taken(jobs, folders), ct), on);
    }

    public async Task<TrainingOutcome> StartAsync(TrainingOrder order, IProgress<FileProgress>? progress, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(order);

        // Two at once would each find the name free.
        if (Interlocked.Exchange(ref _starting, 1) != 0) return new TrainingOutcome(null, "Studio is starting another training right now.");

        var step = _log.Step("Starting a training in AI-Toolkit", order.Name, clock);
        try
        {
            var made = await MakeAsync(order, progress, ct);
            var problem = await BeginAsync(order, made);
            Started?.Invoke(order.VersionFolder, made.Training);
            if (problem is null) step.Done(DatasetText.Pictures(order.Pictures.Count), order.Name);
            else step.Failed(detail: $"{order.Name}: {problem}", result: "the job is in AI-Toolkit");
            return new TrainingOutcome(made.Training, problem);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            step.Stopped(detail: order.Name);
            throw;
        }
        catch (Exception ex) when (ex is NotStartedException or ToolkitException or DatasetFileException)
        {
            step.Failed(ex.InnerException, $"{order.Name}: {ex.Message}");
            return new TrainingOutcome(null, ex.Message);
        }
        catch (Exception ex)
        {
            // Settings of a job may hold anything. The window has to outlive it.
            step.Failed(ex, order.Name);
            return new TrainingOutcome(null, "The training could not be started. The Console says why.");
        }
        finally
        {
            Volatile.Write(ref _starting, 0);
        }
    }

    public async Task<TrainingLook> LookAsync(IReadOnlyList<StartedTraining> trainings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(trainings);

        var jobs = new Dictionary<string, ToolkitJob?>();
        try
        {
            foreach (var training in trainings) jobs[training.Id] = await toolkit.JobAsync(training.Id, ct);
            _silent.Worked();
            return new TrainingLook(jobs, null);
        }
        catch (ToolkitException ex)
        {
            // The next one would take just as long to say the same.
            Silent(ex);
            return new TrainingLook(jobs, ex.Message);
        }
    }

    public async Task<string?> StopAsync(string id, CancellationToken ct = default)
    {
        try
        {
            switch ((await toolkit.JobAsync(id, ct))?.Status)
            {
                case null: return NotThereAnyMore;
                case ToolkitStatus.Queued: await toolkit.TakeOutOfQueueAsync(id, ct); break;
                case ToolkitStatus.Running: await toolkit.StopAsync(id, ct); break;
                default: return null;
            }

            _log.Info("AI-Toolkit was asked to stop a training", id);
            return null;
        }
        catch (ToolkitException ex)
        {
            _log.Warning("AI-Toolkit could not be asked to stop a training", $"{id}: {ex.Message}", ex.InnerException);
            return ex.Message;
        }
    }

    // Up to the job in AI-Toolkit. Whatever ends it before that leaves nothing behind.
    private async Task<(StartedTraining Training, string Card)> MakeAsync(TrainingOrder order, IProgress<FileProgress>? progress, CancellationToken ct)
    {
        if (WhyNotNow is { } reason) throw new NotStartedException(reason);

        // Once more: minutes may lie between the dialog's look and the click.
        var offer = await OfferAsync(ct);
        var template = offer.Jobs.FirstOrDefault(j => j.Id == order.TemplateId) ?? throw new NotStartedException("The job to train like is not in AI-Toolkit any more. Choose another one.");
        if ((TrainingTemplate.WhyNot(template.Config) ?? TrainingTemplate.WhyNotName(order.Name, offer.Taken) ?? TrainingTemplate.WhyNotWith(template.Config!, order.Trigger, order.Prompts, order.ProtectedClass)) is { } problem) throw new NotStartedException(problem);

        var pictures = await export.ToNewToolkitFolderAsync(order.Pictures, offer.Folders.Datasets, order.Name, progress, ct, order.IsNsfw);
        var mayBeInUse = false;
        try
        {
            ct.ThrowIfCancellationRequested();
            var config = TrainingTemplate.Fill(template.Config!, new TrainingChoice(order.Name, pictures, offer.Folders.Output, order.Trigger, order.Steps, order.Prompts, order.ProtectedClass));

            // From here on it is not known what a cancel would leave.
            mayBeInUse = true;
            string? id;
            try
            {
                id = await toolkit.CreateAsync(order.Name, template.Card, config, CancellationToken.None);
            }
            catch (ToolkitException ex) when (ex.Problem is ToolkitProblem.NotThere or ToolkitProblem.Refused)
            {
                // Only the answer may be lost.
                id = await FindAsync(order.Name, pictures, ex);
                if (id is null)
                {
                    mayBeInUse = false;
                    throw;
                }
            }
            catch (ToolkitException)
            {
                mayBeInUse = false;
                throw;
            }

            return (new StartedTraining(id, order.Name, clock.GetUtcNow().UtcDateTime, template.Name, Path.Combine(offer.Folders.Output, order.Name)), template.Card);
        }
        finally
        {
            if (!mayBeInUse && await Task.Run(() => TrainingFolders.TakeAway(pictures), CancellationToken.None) is { } left)
                _log.Warning("The pictures of a training that was not started are still in AI-Toolkit's folder", pictures, left);
        }
    }

    // Null: there is no such job.
    private async Task<string?> FindAsync(string name, string pictures, ToolkitException why)
    {
        try
        {
            return (await toolkit.JobsAsync(CancellationToken.None)).FirstOrDefault(j => j.Name == name && LearnsFrom(j, pictures))?.Id;
        }
        catch (ToolkitException)
        {
            throw new NotStartedException($"{why.Message} Studio cannot tell whether AI-Toolkit has the training \"{name}\" by now. Look there; its pictures are in {pictures}.", why);
        }

        static bool LearnsFrom(ToolkitJob job, string folder) => job.Config is { } config && TrainingTemplate.WhyNot(config) is null && TrainingTemplate.PicturesOf(config).Contains(folder);
    }

    // From here on the training is the user's, in AI-Toolkit: nothing is taken back.
    private async Task<string?> BeginAsync(TrainingOrder order, (StartedTraining Training, string Card) made)
    {
        string? unnoted = null;
        try
        {
            await Task.Run(() => TrainingFile.Add(order.VersionFolder, made.Training));
        }
        catch (DatasetFileException ex)
        {
            _log.Warning("A training could not be noted in its dataset", $"{order.Name}: {ex.Message}", ex.InnerException);
            unnoted = $"{ex.Message} So Studio will not show \"{order.Name}\" here; AI-Toolkit does.";
        }

        var problem = WhyNotNow;
        if (problem is null)
        {
            try
            {
                // Both would want the whole card.
                if (engine.Current.Power != EnginePower.Off) await engine.TurnOffAsync();
                await toolkit.EnqueueAsync(made.Training.Id, CancellationToken.None);
                await toolkit.TurnQueueOnAsync(made.Card, CancellationToken.None);
            }
            catch (ToolkitException ex)
            {
                problem = ex.Message;
            }
        }

        if (problem is not null) problem = $"The training \"{order.Name}\" is in AI-Toolkit, but Studio could not start it. {problem} You can start it there.";
        return problem is null ? unnoted : unnoted is null ? problem : $"{problem} {unnoted}";
    }

    private sealed class NotStartedException(string message, Exception? inner = null) : Exception(message, inner);
}
