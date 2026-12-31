using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Training;

namespace DiffusionNexus.Studio.Electron.Services.Training;

/// <summary>What AI-Toolkit has right now, for the dialog that starts a training.</summary>
/// <param name="Jobs">The newest first; also those that cannot be a template.</param>
/// <param name="Taken">Names no new training may have: AI-Toolkit would go on from what is there.</param>
/// <param name="CardsOn">The cards whose queue is on.</param>
public sealed record TrainingOffer(IReadOnlyList<ToolkitJob> Jobs, ToolkitFolders Folders, IReadOnlyCollection<string> Taken, IReadOnlySet<string> CardsOn)
{
    /// <summary>What holds this card: the new one waits for it.</summary>
    public ToolkitJob? On(string card) => Jobs.FirstOrDefault(j => j.Card == card && j.IsOnCard);

    /// <summary>What holds this card from another queue: the new one does not wait for it.</summary>
    public ToolkitJob? Beside(string card) => Jobs.FirstOrDefault(j => j.Card != card && j.IsOnCard && j.SharesCard(card));

    /// <summary>What waits for this card though its queue is off. It begins before the new one, because turning the queue on is the only way to start that.</summary>
    public int StartsToo(string card) => CardsOn.Contains(card) ? 0 : Jobs.Count(j => j.Card == card && j.Status == ToolkitStatus.Queued);

    /// <summary>Whether something waits for this card that AI-Toolkit never gets past.</summary>
    public bool IsBlocked(string card) => Jobs.Any(j => j.Card == card && j.IsPutBack);
}

/// <param name="VersionFolder">Where it is noted.</param>
/// <param name="TemplateId">The job it is made from.</param>
/// <param name="ProtectedClass">Only for a template that has one. Null: the template's.</param>
/// <param name="IsNsfw">The version is, and so is every copy of it.</param>
public sealed record TrainingOrder(string VersionFolder, IReadOnlyList<DatasetItem> Pictures, string TemplateId, string Name, string Trigger, int Steps, IReadOnlyList<string> Prompts,
    string? ProtectedClass = null, bool IsNsfw = false);

/// <param name="Training">Null: nothing was started, and nothing is left of it.</param>
/// <param name="Problem">What went wrong, as a sentence. With a training: that one is in AI-Toolkit, and this did not work after it.</param>
public sealed record TrainingOutcome(StartedTraining? Training, string? Problem);

/// <param name="Jobs">By id; null: it is not in AI-Toolkit any more. One that is not in here is not known.</param>
/// <param name="Problem">Why the rest is not known, as a sentence.</param>
public sealed record TrainingLook(IReadOnlyDictionary<string, ToolkitJob?> Jobs, string? Problem);

/// <summary>
/// The trainings Studio starts in the user's AI-Toolkit (#147): one door for the pages. A training is AI-Toolkit's from its start on: it goes on when Studio is closed, and Studio never deletes
/// a job, a folder of one, or what it saved.
/// </summary>
public interface ITrainings
{
    /// <summary>Why no training can be started right now, as a sentence. Null: one can.</summary>
    string? WhyNotNow { get; }

    /// <summary>One is in AI-Toolkit now, with the version's folder. Raised on any thread.</summary>
    event Action<string, StartedTraining>? Started;

    /// <summary>Asks AI-Toolkit. Throws <see cref="ToolkitException"/>.</summary>
    Task<TrainingOffer> OfferAsync(CancellationToken ct = default);

    /// <summary>
    /// Copies the pictures, makes the job and starts it. Throws nothing but the caller's cancel, which counts until AI-Toolkit has the job: then nothing is left.
    /// </summary>
    Task<TrainingOutcome> StartAsync(TrainingOrder order, IProgress<FileProgress>? progress, CancellationToken ct = default);

    /// <summary>How these are. Throws nothing but the caller's cancel.</summary>
    Task<TrainingLook> LookAsync(IReadOnlyList<StartedTraining> trainings, CancellationToken ct = default);

    /// <summary>Stops one that runs, or takes one that waits out of the queue. What it saved stays, and AI-Toolkit can go on with it.</summary>
    /// <returns>Why it did not work, as a sentence; null: it is asked to.</returns>
    Task<string?> StopAsync(string id, CancellationToken ct = default);
}
