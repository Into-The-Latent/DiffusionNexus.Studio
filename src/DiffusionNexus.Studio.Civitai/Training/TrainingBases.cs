namespace DiffusionNexus.Studio.Civitai.Training;

/// <summary>What captions a base model learns best from.</summary>
public enum LabelKind
{
    Tags,
    Sentences
}

/// <summary>A base model Civitai trains a LoRA for, with the numbers Civitai's own website begins with (#182).</summary>
/// <param name="Id">Studio's own name for it.</param>
/// <param name="Ecosystem">Civitai's name of the family.</param>
/// <param name="Variant">Which one of a family that has several; null: there is only one.</param>
/// <param name="Model">The checkpoint it is trained on. Every SD and SDXL model has one: without it Civitai trains on plain SDXL.</param>
/// <param name="Saved">How many LoRAs are saved on the way (Civitai calls them epochs).</param>
/// <param name="TextEncoderRate">0: its text encoder is not trained.</param>
/// <param name="MostBatch">How many pictures go into one step at most.</param>
public sealed record TrainingBase(
    string Id, string Name, string Family, LabelKind Labels,
    string Ecosystem, string? Variant, string? Model,
    int Saved, double LearningRate, double TextEncoderRate, int Dim, int Alpha, int Batch, int MostBatch, double NoiseOffset, string Scheduler, string Optimizer);

/// <summary>
/// The base models of "Train at Civitai", in the order of the list. The numbers are those of Civitai's own trainer (`PARAM_DEFAULTS` of its
/// public source, 2027-01-02). A new one is a row here and nothing else.
/// </summary>
public static class TrainingBases
{
    public const int UsualSteps = 2000;

    private const string Sdxl = "SDXL family", Newer = "Newer models";

    public static IReadOnlyList<TrainingBase> All { get; } =
    [
        OfSdxl("illustrious", "Illustrious", "795765@889818"),
        OfSdxl("pony", "Pony", "257749@290640"),
        OfSdxl("sdxl", "SDXL 1.0", "101055@128078"),
        OfSdxl("noobai", "NoobAI", "833294@1116447"),
        Old("sd15", "SD 1.5", "sd1", "127227@139180"),
        new("z-image-turbo", "Z-Image Turbo", Newer, LabelKind.Sentences, "zimageturbo", null, null, 10, 1e-4, 0, 32, 32, 2, 2, 0, "constant", "adamw8bit"),
        new("klein-4b", "FLUX.2 Klein 4b", Newer, LabelKind.Sentences, "flux2klein", "4b", null, 10, 1e-4, 0, 32, 32, 2, 2, 0, "constant", "adamw8bit"),
        new("klein-9b", "FLUX.2 Klein 9b", Newer, LabelKind.Sentences, "flux2klein", "9b", null, 10, 1e-4, 0, 32, 32, 1, 1, 0, "constant", "adamw8bit"),
        new("flux1-dev", "FLUX.1 dev", Newer, LabelKind.Sentences, "flux1", "dev", null, 5, 5e-4, 0, 32, 16, 1, 1, 0.1, "cosine", "adamw8bit"),
    ];

    public static TrainingBase? Of(string? id) => All.FirstOrDefault(b => b.Id == id);

    private static TrainingBase OfSdxl(string id, string name, string checkpoint) => Old(id, name, "sdxl", checkpoint);

    private static TrainingBase Old(string id, string name, string ecosystem, string checkpoint) =>
        new(id, name, Sdxl, LabelKind.Tags, ecosystem, null, $"urn:air:{ecosystem}:checkpoint:civitai:{checkpoint}", 10, 5e-4, 5e-5, 32, 32, 4, 4, 0.1, "cosine", "adafactor");
}
