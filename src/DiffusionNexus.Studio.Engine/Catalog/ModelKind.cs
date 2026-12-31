namespace DiffusionNexus.Studio.Engine.Catalog;

/// <summary>How the engine talks to a model (#144): the node pack has a way for each family, and a general one.</summary>
/// <param name="Handler">The node pack's name for it.</param>
/// <param name="Name">For the page.</param>
public sealed record ModelKind(string Handler, string Name)
{
    public const string Qwen3 = "qwen3", Qwen35 = "qwen35", Qwen4 = "qwen4", Generic = "generic";

    /// <summary>In the order the page offers them.</summary>
    public static IReadOnlyList<ModelKind> All { get; } = [new(Qwen3, "Qwen3-VL"), new(Qwen35, "Qwen3.5"), new(Qwen4, "Qwen4"), new(Generic, "Let the file say")];

    /// <summary>A handler of a later Studio has its own name.</summary>
    public static string NameOf(string handler) => All.FirstOrDefault(k => k.Handler == handler)?.Name ?? handler;

    /// <summary>
    /// The way for what a model file says it is: the file's own word, because anybody can change its name. The general way reads from the file how to talk to it.
    /// </summary>
    internal static string Of(string? architecture) => string.Concat((architecture ?? "").Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant() switch
    {
        var a when a.StartsWith("QWEN3VL", StringComparison.Ordinal) => Qwen3,
        var a when a.StartsWith("QWEN35", StringComparison.Ordinal) => Qwen35,
        var a when a.StartsWith("QWEN4", StringComparison.Ordinal) => Qwen4,
        _ => Generic
    };
}
