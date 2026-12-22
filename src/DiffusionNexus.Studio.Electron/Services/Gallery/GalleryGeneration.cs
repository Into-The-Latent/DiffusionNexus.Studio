using System.Globalization;
using DiffusionNexus.Studio.Downloads.Recipes;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

/// <summary>What the viewer's panel says about how a gallery file was made (#78).</summary>
internal static class GalleryGeneration
{
    internal const string NoDataNote = "No generation data in this file";
    internal const string KindNotReadNote = "Studio cannot read generation data from this kind of file.";
    internal const string NotUnderstoodNote = "The generation data in this file could not be read.";

    // One for all: a record compares a list by reference.
    private static readonly IReadOnlyList<GenerationLora> NoLoras = [];

    /// <param name="size">The picture's own size; null when it is not known. The size a settings text names is never asked for.</param>
    public static GenerationInfo InfoOf(GenerationRead read, (int Width, int Height)? size)
    {
        ArgumentNullException.ThrowIfNull(read);

        var note = read.State switch
        {
            GenerationReadState.NoData => NoDataNote,
            GenerationReadState.KindNotRead => KindNotReadNote,
            GenerationReadState.NotReadable or GenerationReadState.TookTooLong when read.IsFileFault => $"The file could not be read: {read.Error}",
            // The readers' own sentence holds the parser's words ("LineNumber: 0 | BytePositionInLine: 46"): nothing for the screen.
            GenerationReadState.NotReadable or GenerationReadState.TookTooLong => NotUnderstoodNote,
            _ => null
        };
        if (note is not null) return new GenerationInfo("", null, null, NoLoras, null, null, null, Note: note);

        var data = read.Data;
        return new GenerationInfo(
            data.Prompt ?? "", data.NegativeZeroedOut ? null : data.NegativePrompt, data.Checkpoint,
            LorasOf(data),
            data.Seed, size?.Width, size?.Height, data.Sampler, data.Scheduler, data.Steps, data.Cfg, data.Guidance, read.Denoise);
    }

    // "None" is the empty row of a loader node ("Power Lora Loader (rgthree)"), switched on or not.
    private static IReadOnlyList<GenerationLora> LorasOf(ImageRecipeData data)
    {
        GenerationLora[] loras = [.. data.Loras.Select(LoraOf).Where(l => !string.IsNullOrWhiteSpace(l.Name) && !l.Name.Trim().Equals("None", StringComparison.OrdinalIgnoreCase))];
        return loras.Length == 0 ? NoLoras : loras;
    }

    private static GenerationLora LoraOf(RecipeLoraUse lora) =>
        new(!string.IsNullOrWhiteSpace(lora.Name) ? lora.Name : Path.GetFileNameWithoutExtension(lora.FileName) ?? "", WeightsOf(lora));

    /// <summary>"0.80"; "0.80, 0.50" for a LoRA that is loaded twice; null when no weight was read.</summary>
    private static string? WeightsOf(RecipeLoraUse lora)
    {
        IReadOnlyList<double?> weights = lora.AllWeights is { Count: > 0 } all ? all : [lora.Weight];
        return weights.All(w => !GenerationInfo.IsNumber(w)) ? null
            : string.Join(", ", weights.Select(w => GenerationInfo.IsNumber(w) ? w!.Value.ToString("0.00", CultureInfo.InvariantCulture) : "unknown"));
    }
}
