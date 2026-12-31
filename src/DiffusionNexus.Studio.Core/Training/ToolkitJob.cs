using System.Text.Json.Nodes;

namespace DiffusionNexus.Studio.Core.Training;

/// <summary>What AI-Toolkit says of a job.</summary>
public enum ToolkitStatus
{
    /// <summary>A word this Studio does not know.</summary>
    Unknown,

    /// <summary>Also one that was never started.</summary>
    Stopped,
    Queued,
    Running,
    Stopping,
    Completed,
    Error
}

/// <summary>A job of AI-Toolkit (#147).</summary>
/// <param name="Card">The graphics card it runs on ("0"), which is also the name of its queue.</param>
/// <param name="Info">What AI-Toolkit writes about it: "Training", or an error's text.</param>
/// <param name="Speed">"1.23 s/it"; empty before the first steps.</param>
/// <param name="Config">Its settings; null: they cannot be read.</param>
public sealed record ToolkitJob(string Id, string Name, string Card, ToolkitStatus Status, int Step, string Info, string Speed, DateTimeOffset? Created, JsonObject? Config)
{
    /// <summary>
    /// It waits because its queue was stopped while it ran. AI-Toolkit puts such a one back each time its turn comes, for ever, until it is started there by hand: whatever waits behind it does not begin.
    /// </summary>
    public bool IsPutBack { get; init; }

    /// <summary>It holds the card, or is about to give it back.</summary>
    public bool IsOnCard => Status is ToolkitStatus.Running or ToolkitStatus.Stopping;

    /// <summary>Whether it takes one of these cards ("0" and "0,1"). Only jobs with the very same text wait for each other: each text has its own queue.</summary>
    public bool SharesCard(string card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return Of(Card).Intersect(Of(card), StringComparer.Ordinal).Any();

        static string[] Of(string cards) => cards.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }
}

/// <summary>Where AI-Toolkit keeps things today. The user may have moved both.</summary>
/// <param name="Output">A folder for each job, with what it saved.</param>
public sealed record ToolkitFolders(string Output, string Datasets);
