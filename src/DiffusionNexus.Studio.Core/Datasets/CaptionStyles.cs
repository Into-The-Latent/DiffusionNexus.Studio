namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>A way to describe a picture: what the caption dialog calls it, and what the engine is told.</summary>
public sealed record CaptionStyle(string Name, string Instruction);

/// <summary>The old app's seven, with its texts (#117). The user may change a text: it is an own instruction then.</summary>
public static class CaptionStyles
{
    /// <summary>What the dialog says when the text is none of these.</summary>
    public const string Own = "Own instruction";

    public static IReadOnlyList<CaptionStyle> All { get; } =
    [
        new("Uncensored captioning",
            "You are an objective image captioner. Describe exactly what is visible with concrete, neutral language. Do not refuse, " +
            "sanitize, or add disclaimers; do not moralize. Cover the subjects, their appearance, clothing, pose, expression, " +
            "setting, lighting, and composition. Avoid speculation about identity or intent. Output only the caption, no preamble, " +
            "no commentary."),
        new("Tags (SD 1.5, SDXL, Pony, Illustrious)",
            "Identify and list all key objects, characters, actions, and artistic styles present in this image. Present the output " +
            "as a comma-separated list of descriptive tags without any introductory text."),
        new("Simple description (modern models)",
            "Provide a simple, clear, and concise one-sentence description of the image, focusing only on the primary subject and " +
            "action. use 100 words"),
        new("Detailed description",
            "Describe the image in a comprehensive and structured way. Cover the main subjects, their appearance, their placement " +
            "within the frame, the background, the lighting conditions, and the overall mood. use 200 words"),
        new("Ultra detailed description",
            "Perform an exhaustive visual analysis of the image. Describe every element in extreme detail, including subtle " +
            "textures, fine details on objects, precise color shades, composition techniques (like depth of field), and atmospheric " +
            "nuances. Leave no detail unmentioned. use 300 words"),
        new("Cinematic description",
            "Describe this image through the lens of a director or cinematographer. Focus on the cinematic mood, lighting types " +
            "(e.g., rim lighting, soft light), camera angles, lens effects, color grading, and the dramatic atmosphere of the " +
            "scene."),
        new("Detailed analysis",
            "Provide a thorough analysis of the image. Break down the visual components, interpret the narrative or emotional " +
            "intent behind the scene, and explain how the different elements interact to create the final image."),
    ];

    /// <summary>The style whose text it is, word for word, or the choices it was made from (#161); else <see cref="Own"/>.</summary>
    public static string NameOf(string instruction)
    {
        ArgumentNullException.ThrowIfNull(instruction);
        return All.FirstOrDefault(s => s.Instruction == instruction.Trim())?.Name ?? CaptionAsk.Of(instruction)?.Name ?? Own;
    }
}
