using System.Globalization;
using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>What is asked of the engine, and what is made of its answer before it is a caption (#117).</summary>
public static partial class CaptionText
{
    /// <summary>How long an instruction may be: more does not fit into the engine's room beside the picture and the answer.</summary>
    public const int MostInstruction = 4000;

    /// <summary>The instruction as it is sent, with the most words the user wants.</summary>
    public static string Instruction(string instruction, int? mostWords)
    {
        ArgumentNullException.ThrowIfNull(instruction);

        var text = instruction.Trim();
        if (mostWords is not { } most) return text;

        // The model reads it as a sentence of its own only behind the end of the one before.
        if (text.Length > 0 && !char.IsPunctuation(text[^1])) text += ".";
        return string.Create(CultureInfo.InvariantCulture, $"{text} Use at most {most} {(most == 1 ? "word" : "words")}.").TrimStart();
    }

    /// <summary>
    /// The caption: on one line, without the words to leave out, the trigger word first. Empty when there are no words in the answer.
    /// </summary>
    /// <param name="leaveOut">Words or phrases, separated by commas. Whole words only, in any case.</param>
    public static string Finish(string answer, string trigger, string leaveOut)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(trigger);
        ArgumentNullException.ThrowIfNull(leaveOut);

        var text = Blanks().Replace(answer, " ").Trim();
        var kept = leaveOut.Split([',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Aggregate(text, (t, word) => WholeWord(word).Replace(t, ""));

        // The commas and blanks around a word that went. A text nothing was taken from keeps its own.
        if (kept != text) text = Leftovers(kept);
        if (text.Length == 0) return "";

        trigger = trigger.Trim();
        if (trigger.Length == 0) return text;

        // The model may have said it by itself.
        var rest = StartsWithWord(trigger).Replace(text, "", 1);
        return rest.Length == 0 ? trigger : $"{trigger}, {rest}";
    }

    /// <summary>
    /// The trigger word of a version: the one word with a comma that every caption begins with. Empty when there is none, and when there is only
    /// one caption: its first word may be nothing but its first tag. Nor is it a plain word every caption of a character may well begin with.
    /// </summary>
    public static string CommonFirstWord(IEnumerable<string> captions)
    {
        ArgumentNullException.ThrowIfNull(captions);

        string? word = null;
        var count = 0;
        foreach (var caption in captions.Where(c => !string.IsNullOrWhiteSpace(c)))
        {
            var first = FirstWordOf(caption);
            if (first.Length == 0 || (word is not null && first != word)) return "";
            word = first;
            count++;
        }

        return count > 1 && !CaptionAsk.PlainWords.Contains(word!, StringComparer.OrdinalIgnoreCase) ? word! : "";
    }

    /// <summary>The word a caption begins with, when a comma follows; else empty.</summary>
    private static string FirstWordOf(string caption) => FirstWord().Match(caption).Groups[1].Value;

    public static int Words(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
    }

    // Not \b: it finds no end behind a word like "(computer)".
    private static Regex WholeWord(string word) =>
        new($@"(?<!\w){Regex.Escape(word)}(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static Regex StartsWithWord(string word) =>
        new($@"^{Regex.Escape(word)}(?!\w)[\s,:]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Leftovers(string text)
    {
        text = Blanks().Replace(text, " ");
        text = BlankBeforeMark().Replace(text, "$1");
        text = CommasInARow().Replace(text, ",");
        return text.Trim(' ', ',');
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blanks();

    [GeneratedRegex(@" +([,.;:!?])")]
    private static partial Regex BlankBeforeMark();

    [GeneratedRegex(@",(\s*,)+")]
    private static partial Regex CommasInARow();

    [GeneratedRegex(@"^\s*([^\s,]+)\s*,")]
    private static partial Regex FirstWord();
}
