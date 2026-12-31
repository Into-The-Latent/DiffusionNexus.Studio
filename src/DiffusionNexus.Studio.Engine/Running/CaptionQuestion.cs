using System.Text.Json;

namespace DiffusionNexus.Studio.Engine.Running;

/// <summary>What the model thinks of a caption.</summary>
/// <param name="Wrong">Words of the caption that are not true of the picture, as the model wrote them.</param>
internal sealed record CaptionOpinion(bool Fits, IReadOnlyList<string> Wrong);

/// <summary>Asks a vision model whether a caption belongs to its picture. The question is an ordinary description job (<see cref="CaptionJob.Describe"/>) with this as its instruction.</summary>
internal static class CaptionQuestion
{
    /// <param name="trigger">The word that stands for what the LoRA learns; empty: there is none.</param>
    public static string Of(string caption, string trigger)
    {
        var name = trigger.Length > 0 ? $"\n- \"{trigger}\" is only a name. It is never wrong." : "";
        // The line ends of this file are whatever Git wrote.
        return $$"""
            Somebody wrote the text below as the caption of this picture. It may be the caption of another picture, or name something that is not there.

            Caption:
            {{caption}}

            Compare it with the picture, word by word: who or what is shown, what they do, clothes, colours, place, view.
            - What the caption leaves out is no fault, and neither is its style or a judgement of taste.{{name}}

            Answer with this JSON object and nothing else:
            {"fits": true, "wrong": []}
            "fits" is false when the caption is about another picture. "wrong" lists the words of the caption that are clearly not true of this picture, exactly as they stand there.
            """.ReplaceLineEndings("\n");
    }

    /// <returns>Null: it is no answer that can be read.</returns>
    public static CaptionOpinion? Read(string? answer, string caption)
    {
        // Models put a sentence or a code block around it.
        var (begin, end) = (answer?.IndexOf('{') ?? -1, answer?.LastIndexOf('}') ?? -1);
        if (begin < 0 || end < begin) return null;

        try
        {
            using var json = JsonDocument.Parse(answer.AsMemory(begin, end - begin + 1));
            bool? fits = null;
            List<string> wrong = [];
            foreach (var part in json.RootElement.EnumerateObject())
            {
                if (part.Name.Equals("fits", StringComparison.OrdinalIgnoreCase)) fits = Truth(part.Value);
                else if (part.Name.Equals("wrong", StringComparison.OrdinalIgnoreCase)) wrong.AddRange(Texts(part.Value));
            }

            // A word that nobody wrote was made up.
            return fits is { } it
                ? new CaptionOpinion(it, [.. wrong.Where(w => w.Length > 0 && caption.Contains(w, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase)])
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool? Truth(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String when bool.TryParse(value.GetString(), out var it) => it,
        _ => null,
    };

    private static IEnumerable<string> Texts(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => [value.GetString()!.Trim()],
        JsonValueKind.Array => value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!.Trim()),
        _ => [],
    };
}
