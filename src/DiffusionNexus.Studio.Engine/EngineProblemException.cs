namespace DiffusionNexus.Studio.Engine;

/// <summary>Why the engine could not do what was asked, in a sentence for the page. It names nothing of the user's.</summary>
/// <param name="detail">What the program printed or answered, for the log.</param>
public sealed class EngineProblemException(string sentence, string? detail = null) : Exception(sentence)
{
    public string? Detail { get; } = detail;
}
