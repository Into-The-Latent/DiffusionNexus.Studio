namespace DiffusionNexus.Studio.Downloads.Recipes;

/// <summary>What came of reading a file's generation data.</summary>
public enum GenerationReadState
{
    /// <summary>At least one value was read.</summary>
    Read,

    /// <summary>A PNG or JPEG without anything the readers know.</summary>
    NoData,

    /// <summary>The file could not be opened or read, or what is in it could not be; the reason is in <see cref="GenerationRead.Error"/>.</summary>
    NotReadable,

    /// <summary>A kind of file no reader is for: a WebP, a video, anything that is no PNG or JPEG.</summary>
    KindNotRead,
}

/// <summary>How a picture was made, as its file says.</summary>
/// <param name="Data">The values; one the file does not carry is null.</param>
/// <param name="Denoise">Beside the data, not in it: <see cref="ImageRecipeData"/> is saved in <c>recipe.json</c>, whose layout both apps share.</param>
/// <param name="State">What came of the reading.</param>
/// <param name="Error">
/// The reason of a <see cref="GenerationReadState.NotReadable"/>, else null. A file whose graph is broken but whose settings
/// text was read is <see cref="GenerationReadState.Read"/>; its <see cref="ImageRecipeData.ReadError"/> still tells.
/// </param>
public sealed record GenerationRead(ImageRecipeData Data, double? Denoise, GenerationReadState State, string? Error);

/// <summary>
/// The one public door into the readers of a picture file's generation data (#78); the readers stay internal. Reads the
/// file on every call and keeps nothing.
/// </summary>
public static class GenerationDataReader
{
    /// <summary>Never throws for a file: whatever a reader throws becomes <see cref="GenerationReadState.NotReadable"/>.</summary>
    public static GenerationRead Read(string path)
    {
        var format = RecipeFileFormat.Unknown;
        try
        {
            var file = RecipeFileReader.Read(path);
            format = file.Format;
            var data = ImageRecipeReader.FromTextsCore(file, out var denoise);
            var state = StateOf(data, denoise);
            return new GenerationRead(data, denoise, state, state == GenerationReadState.NotReadable ? data.ReadError : null);
        }
        catch (Exception ex)
        {
            return new GenerationRead(ImageRecipeData.Empty(format, ex.Message), null, GenerationReadState.NotReadable, ex.Message);
        }
    }

    private static GenerationReadState StateOf(ImageRecipeData data, double? denoise)
    {
        if (HasValue(data) || denoise is not null) return GenerationReadState.Read;
        if (data.ReadError is not null) return GenerationReadState.NotReadable;
        return data.Format is RecipeFileFormat.Png or RecipeFileFormat.Jpeg
            ? GenerationReadState.NoData
            : GenerationReadState.KindNotRead;
    }

    private static bool HasValue(ImageRecipeData data) =>
        new[] { data.Prompt, data.NegativePrompt, data.Checkpoint, data.Vae, data.Sampler, data.Scheduler }.Any(text => !string.IsNullOrWhiteSpace(text))
        || data.Steps is not null || data.Cfg is not null || data.Guidance is not null || data.Seed is not null
        || data.Loras.Count > 0;
}
