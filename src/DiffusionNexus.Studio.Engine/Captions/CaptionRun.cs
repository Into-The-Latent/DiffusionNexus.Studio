using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Engine.Captions;

/// <summary>How the captions are to be.</summary>
/// <param name="Instruction">What the engine is told, <see cref="CaptionText.MostInstruction"/> characters at most.</param>
/// <param name="Trigger">The word every caption begins with; empty: none.</param>
/// <param name="LeaveOut">Words that must not be in it, separated by commas.</param>
public sealed record CaptionWish(string Instruction, string Trigger, int? MostWords, string LeaveOut);

/// <summary>One picture that gets a caption.</summary>
/// <param name="Text">What its file held when the user pressed the button. Only then, and only as long as it still does, is it replaced.</param>
public sealed record CaptionTarget(DatasetMedia Media, string Text);

/// <param name="Targets">Pictures, in the order they are written. Of two that share a caption file only one.</param>
public sealed record CaptionOrder(string Dataset, DatasetVersion Version, IReadOnlyList<CaptionTarget> Targets, CaptionWish Wish)
{
    /// <summary>The check of the dataset asked for it ("Fix all", #220): there is where its end is told, also to somebody who was away meanwhile.</summary>
    public bool IsFix { get; init; }
}

public enum CaptionStep
{
    Waiting,
    Writing,
    Written,

    /// <summary>The user has written something there: it stays.</summary>
    Skipped,
    Failed
}

/// <summary>A picture of a run.</summary>
/// <param name="Text">What was written, and saved.</param>
/// <param name="Why">Why it was skipped, did not work or takes longer than the others, in a sentence.</param>
public sealed record CaptionEntry(CaptionTarget Target, CaptionStep Step, string? Text, string? Why, bool IsTakenBack);

public enum CaptionRunEnd
{
    /// <summary>It is still going on.</summary>
    None,
    Done,
    Stopped,
    Failed
}

/// <summary>A run as the pages show it. Never changed, always replaced.</summary>
/// <param name="Took">Until now, or until its end.</param>
/// <param name="Left">About how long it will still take; null: nobody can say yet.</param>
/// <param name="Problem">Why it ended before its end, in a sentence.</param>
public sealed record CaptionRun(
    int Id, CaptionOrder Order, IReadOnlyList<CaptionEntry> Entries, CaptionRunEnd End, bool IsStopping, TimeSpan Took, TimeSpan? Left, string? Problem);

/// <summary>A caption a run has written and saved, and what was there before (<see cref="CaptionTarget.Text"/>).</summary>
/// <param name="IsFix">"Fix all" of the check asked for it (#220).</param>
public sealed record WrittenText(CaptionTarget Target, string Text, bool IsFix);

/// <summary>What became of taking captions back.</summary>
/// <param name="Kept">Changed since: they stay as they are.</param>
/// <param name="Failed">Could not be written, because another program uses them, say. They can be taken back later.</param>
public sealed record TakenBack(int Back, int Kept, int Failed);

/// <summary>The card has less memory free than the captions need.</summary>
public sealed record CardIsFull(long NeededBytes, CardMemory Memory)
{
    /// <summary>All the memory the card has, when the model needs more than that: closing programs does not help then. Null: it would fit.</summary>
    public long? TooSmallCardBytes { get; init; }
}

/// <summary>A caption could not be tried. The message is the sentence for the dialog; the log has the rest.</summary>
public sealed class CaptionException(string message) : Exception(message);
