namespace DiffusionNexus.Studio.Engine;

/// <summary>Something of the engine does not work, and the message is the sentence for the page.</summary>
/// <param name="detail">For the log: what a program or a server said.</param>
public sealed class EngineProblemException(string sentence, string? detail = null) : Exception(sentence)
{
    public string? Detail { get; } = detail;

    /// <summary>Whoever threw it has written the log's error already, or it is none: the user paused a download. One failure is one error.</summary>
    public bool IsInLog { get; init; }
}
