namespace DiffusionNexus.Studio.Core.Installations.Updating;

/// <summary>One call of git, Python, pip or uv.</summary>
/// <param name="Program">A full path, or a name Windows is to find.</param>
/// <param name="Variables">What is different from Studio's own variables; null: not there.</param>
public sealed record ToolCall(string Program, string Folder, IReadOnlyDictionary<string, string?> Variables, IReadOnlyList<string> Arguments);

/// <summary>How a call ended, and what it wrote.</summary>
public sealed record ToolAnswer(int Code, string Output, string Error)
{
    /// <summary>There is no such program on this PC.</summary>
    public static ToolAnswer Missing { get; } = new(-1, "", "") { IsMissing = true };

    public bool IsMissing { get; private init; }

    public bool IsGood => Code == 0 && !IsMissing;

    public string All => $"{Output}\n{Error}";
}

/// <summary>What an update works with. The seam the tests replace.</summary>
public interface IUpdateTools
{
    /// <summary>A short question that changes nothing. Nobody sees it. It ends when it is cancelled.</summary>
    Task<ToolAnswer> AskAsync(ToolCall call, CancellationToken cancellationToken);

    /// <summary>A step that changes something: what it writes is shown, and it goes on to its end also when Studio is closed.</summary>
    /// <param name="cancellationToken">Ends it in the middle.</param>
    Task<ToolAnswer> RunAsync(ToolCall call, CancellationToken cancellationToken);

    /// <summary>What begins now, in fixed words: they are shown in every content mode.</summary>
    void Step(string words);

    /// <summary>For the console alone. It may name anything.</summary>
    void Tell(string text);
}

/// <summary>An update that is there.</summary>
/// <param name="Summary">How much is new.</param>
/// <param name="Question">It is no step forward: what the user has to agree to, in exactly these words.</param>
/// <param name="BackTo">The older release it would go to.</param>
public sealed record UpdateFinding(string Summary, string? Question = null, string? BackTo = null);

/// <summary>Why there is no answer, or why an update did not come to its end, as a sentence for the page. It names no path; the console has the rest.</summary>
public sealed class UpdateProblemException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>What the tool said itself, for the log's detail.</summary>
    public string? Words { get; init; }
}
