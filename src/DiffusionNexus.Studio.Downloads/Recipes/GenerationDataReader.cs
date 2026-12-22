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
/// The reason of a <see cref="GenerationReadState.NotReadable"/>, else null; it never names a folder. A file whose graph is
/// broken but whose settings text was read is <see cref="GenerationReadState.Read"/>; its
/// <see cref="ImageRecipeData.ReadError"/> still tells.
/// </param>
/// <param name="IsFileFault">
/// Of a <see cref="GenerationReadState.NotReadable"/>. True: the file itself could not be opened or read, and
/// <paramref name="Error"/> is the system's reason. False: the readers failed on what is in it, and it is their whole sentence.
/// </param>
public sealed record GenerationRead(ImageRecipeData Data, double? Denoise, GenerationReadState State, string? Error, bool IsFileFault = false);

/// <summary>
/// The one public door into the readers of a picture file's generation data (#78); the readers stay internal. Reads the
/// file on every call and keeps nothing.
/// </summary>
public static class GenerationDataReader
{
    /// <summary>Never throws for a file: whatever a reader throws becomes <see cref="GenerationReadState.NotReadable"/>.</summary>
    public static GenerationRead Read(string path)
    {
        try
        {
            var file = RecipeFileReader.Read(path);
            var data = ImageRecipeReader.FromTexts(file, out var denoise);
            if (!HasSetting(data, denoise) && HasPrompt(data) && IsFromExif(file, path))
            {
                data = data with { Source = RecipeDataSource.None, SourceNote = null, Prompt = null, NegativePrompt = null };
            }

            var state = StateOf(data, denoise);
            return new GenerationRead(data, denoise, state, state == GenerationReadState.NotReadable ? data.ReadError : null);
        }
        catch (Exception ex)
        {
            var reason = WithoutFolder(ex.Message, path);
            return new GenerationRead(ImageRecipeData.Empty(RecipeFileFormat.Unknown, reason), null, GenerationReadState.NotReadable, reason, IsFileFault: true);
        }
    }

    private static GenerationReadState StateOf(ImageRecipeData data, double? denoise)
    {
        if (HasPrompt(data) || HasSetting(data, denoise)) return GenerationReadState.Read;
        if (data.ReadError is not null) return GenerationReadState.NotReadable;
        return data.Format is RecipeFileFormat.Png or RecipeFileFormat.Jpeg
            ? GenerationReadState.NoData
            : GenerationReadState.KindNotRead;
    }

    // Blank is nothing.
    private static bool HasPrompt(ImageRecipeData data) => IsText(data.Prompt) || IsText(data.NegativePrompt);

    private static bool HasSetting(ImageRecipeData data, double? denoise) =>
        IsText(data.Checkpoint) || IsText(data.Vae) || IsText(data.Sampler) || IsText(data.Scheduler)
        || data.Steps is not null || data.Cfg is not null || data.Guidance is not null || data.Seed is not null
        || denoise is not null || data.Loras.Count > 0;

    private static bool IsText(string? text) => !string.IsNullOrWhiteSpace(text);

    /// <summary>
    /// Whether the settings text is an EXIF comment. The readers take every comment as such a text, and phones and cameras write
    /// their own there ("Screenshot"): one that gives a prompt and not one setting is no generation data. A PNG has it in its
    /// <c>eXIf</c> chunk, which counts only without a <c>parameters</c> chunk; so its chunks are read once more, for such a file alone.
    /// </summary>
    private static bool IsFromExif(RecipeFileText file, string path) =>
        file.Texts.ContainsKey("parameters")
        && (file.Format == RecipeFileFormat.Jpeg || !PngChunkReader.ReadTextChunks(path).ContainsKey("parameters"));

    /// <summary>The system names a file by its full path: here by its name alone.</summary>
    private static string WithoutFolder(string message, string path) =>
        string.IsNullOrEmpty(path) || path.Contains('\0') || Path.GetFileName(path) is not { Length: > 0 } name
            ? message
            : message.Replace(Path.GetFullPath(path), name, StringComparison.OrdinalIgnoreCase);
}
