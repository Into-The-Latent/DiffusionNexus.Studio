using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

public enum TriggerChoice
{
    Name,
    Word,
    None
}

/// <param name="For">What speaks for it, in one sentence.</param>
internal sealed record TriggerOption(TriggerChoice Choice, string Name, string For, string Against);

/// <summary>
/// What Studio says about trigger words, the same in every place that asks for one (#201). <b>It says only what is known:</b> that everyday words and long random strings are bad was tested, on older
/// models. Which way is better on newer ones is not known, and no sentence may say that it is.
/// </summary>
internal static class TriggerWords
{
    public const string Tip = "The word you write in a prompt to call up what the LoRA has learned. It can be a name, an invented word, or none.";

    public const string WhatIsKnown =
        "What is proven, and what is not: that everyday words are bad was tested, on older models. Whether a name or an invented word is better on newer ones nobody seems to have compared. You can: train both, then “Compare”.";

    public static (string Text, bool IsDoubt) Link(string? word) => TriggerAdvice.Of(word) switch
    {
        TriggerDoubt.KnownWord => ("An everyday word", true),
        TriggerDoubt.Random => ("A random string", true),
        _ => ("Do I need one?", false)
    };

    /// <param name="kind">What the LoRA learns, for the example. Null: a character.</param>
    public static string Advice(TriggerChoice choice, string? word, LoraKind? kind = null)
    {
        var text = (word ?? "").Trim();
        if (choice == TriggerChoice.None) return "The LoRA works as soon as it is loaded.";
        if (text.Length == 0) return $"For example “{Example(kind, choice == TriggerChoice.Name)}”.";
        return TriggerAdvice.Of(text) switch
        {
            TriggerDoubt.KnownWord => $"“{text}” is a word the model knows already. Everything it draws as that could change. Add something to it.",
            TriggerDoubt.Random => "A random string is torn into pieces by the model and works no better than an everyday word.",
            _ => "Studio knows nothing against it."
        };
    }

    private static string Example(LoraKind? kind, bool isName) => kind switch
    {
        LoraKind.Style => isName ? "Varo ink style" : "varoink",
        LoraKind.Concept => isName ? "Varo lantern" : "varolantern",
        _ => isName ? "Lena Varo" : "lenavaro"
    };

    /// <param name="kind">What the LoRA learns. Null: nobody has said it, and then it is what most learn, a character.</param>
    public static IReadOnlyList<TriggerOption> Options(LoraKind? kind) =>
    [
        new(TriggerChoice.Name, "A name",
            "Easy to remember, and it reads well in a sentence. Newer models read sentences.",
            kind switch
            {
                LoraKind.Style => "Words the model knows bring their own look along.",
                LoraKind.Concept => "When the model knows the thing by that name, what it means changes.",
                _ => "The model may know somebody of that name. First and last name together are safer."
            }),
        new(TriggerChoice.Word, "An invented word", "The model knows nothing of it yet. Most guides suggest it, also for newer models.", "Easy to forget. Long random strings work no better."),
        new(TriggerChoice.None, "None",
            kind == LoraKind.Style ? "Good for a style: it is there as soon as the LoRA is loaded." : "The LoRA always works, without a word.",
            kind switch
            {
                LoraKind.Style => "You cannot switch it off in the prompt.",
                LoraKind.Concept => "It may turn up in pictures that do not ask for it.",
                _ => "Not advised for a character: everybody in the picture may look like them."
            })
    ];

    /// <summary>Null: what was said of the captions does not say what the LoRA learns.</summary>
    public static LoraKind? KindOf(CaptionSubject subject) => subject switch
    {
        CaptionSubject.Character => LoraKind.Character,
        CaptionSubject.Style => LoraKind.Style,
        CaptionSubject.Concept => LoraKind.Concept,
        _ => null
    };

    public static TriggerChoice ChoiceOf(string? word, LoraKind? kind) => (word ?? "").Trim() switch
    {
        "" => kind == LoraKind.Style ? TriggerChoice.None : TriggerChoice.Name,


        // Of a word the model knows nobody can say that it knows nothing of it.
        var text => text.Contains(' ', StringComparison.Ordinal) || char.IsUpper(text[0]) || TriggerAdvice.Of(text) == TriggerDoubt.KnownWord ? TriggerChoice.Name : TriggerChoice.Word
    };
}
