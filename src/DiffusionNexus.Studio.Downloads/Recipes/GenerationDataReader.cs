using System.Text.Json;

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

    /// <summary>The time was over before there was an answer. It comes late, when the read ends.</summary>
    TookTooLong,
}

/// <summary>How a picture was made, as its file says.</summary>
/// <param name="Data">The values; one the file does not carry is null.</param>
/// <param name="Denoise">Beside the data, not in it: <see cref="ImageRecipeData"/> is saved in <c>recipe.json</c>, whose layout both apps share.</param>
/// <param name="State">What came of the reading.</param>
/// <param name="Error">
/// The reason of a <see cref="GenerationReadState.NotReadable"/> or a <see cref="GenerationReadState.TookTooLong"/>, else null; it never names a folder. A file whose graph is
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
    // Safety limits (review rounds 1 and 2 of #78): the ported readers walk a text again and again, so one of a megabyte kept a thread busy
    // for minutes. Far above any real text or workflow; what is over them is not given to the readers. They keep the shapes that are known
    // short, and there will be others: the time limit is what holds for every shape.
    internal const int MaxSettingsLength = 64_000;
    internal const int MaxGraphLength = 1_000_000;
    internal const int MaxGraphNodes = 1_000;

    /// <summary>The nodes that take pictures, times all nodes and links: from each of the first the tracer may walk the whole graph.</summary>
    internal const long MaxGraphWalk = 2_000_000;

    /// <summary>The LoRAs of the graph, times the length of the settings text: for each of them the text's list of hashes is gone through.</summary>
    internal const long MaxHashWalk = 50_000_000;

    /// <summary>Of one node, its own and its inputs' together. A real one has a few dozen.</summary>
    internal const int MaxNodeProperties = 512;

    /// <summary>The id of a node, also where a link names it.</summary>
    internal const int MaxIdLength = 64;

    /// <summary>How many reads that took too long may go on at a time.</summary>
    private static readonly TimedReads Timed = new(4);

    private const string LeftOutText = "A text in the file is too large to be read, or is no text.";
    private const string TooLargeText = "The generation data in the file is too large to be read.";
    private const string UnknownJsonText = "The settings text in the file is JSON of a kind that is not known.";

    /// <summary>
    /// <see cref="Read(string)"/> for whoever has something else to do: after <paramref name="limit"/> the answer is
    /// <see cref="GenerationReadState.TookTooLong"/>, whatever is in the file and also when its drive does not answer. While four such reads
    /// are still running none is started, and the answer is <see cref="GenerationReadState.NotReadable"/>. The caller's thread waits.
    /// </summary>
    /// <param name="late">
    /// Gets what a read that took too long gave after all, once, when it ends; on a thread of its own, and maybe before the caller has done
    /// anything with <see cref="GenerationReadState.TookTooLong"/>. A drive that never answers never calls it.
    /// </param>
    public static GenerationRead Read(string path, TimeSpan limit, Action<GenerationRead> late) => Timed.Run(() => Read(path), limit, late);

    /// <summary>
    /// Never throws for a file: whatever a reader throws becomes <see cref="GenerationReadState.NotReadable"/>. Takes as long as it takes.
    /// </summary>
    public static GenerationRead Read(string path)
    {
        try
        {
            return FromTexts(RecipeFileReader.Read(path));
        }
        catch (Exception ex)
        {
            var reason = WithoutFolder(ex.Message, path);
            return new GenerationRead(ImageRecipeData.Empty(RecipeFileFormat.Unknown, reason), null, GenerationReadState.NotReadable, reason, IsFileFault: true);
        }
    }

    internal static GenerationRead FromTexts(RecipeFileText file)
    {
        var (kept, left) = LeaveOut(file);
        var data = ImageRecipeReader.FromTexts(kept, out var denoise);
        data = data with { ReadError = data.ReadError ?? left };

        // What else the file holds counts all the same: only a file that gives nothing could not be read.
        var state = HasPrompt(data) || HasSetting(data, denoise) ? GenerationReadState.Read
            : data.ReadError is not null ? GenerationReadState.NotReadable
            : data.Format is RecipeFileFormat.Png or RecipeFileFormat.Jpeg ? GenerationReadState.NoData
            : GenerationReadState.KindNotRead;
        return new GenerationRead(data, denoise, state, state == GenerationReadState.NotReadable ? data.ReadError : null);
    }

    /// <summary>Takes out what the readers must not get: a text that would keep them busy, and one that is no settings text.</summary>
    /// <returns><c>Left</c>: why something was left out that is generation data; null when there was none.</returns>
    private static (RecipeFileText Kept, string? Left) LeaveOut(RecipeFileText file)
    {
        var texts = file.Texts.ToDictionary(t => t.Key, t => t.Value);
        var left = file.IsLeftOut ? LeftOutText : null;

        if (texts.TryGetValue("parameters", out var settings))
        {
            if (settings.Length > MaxSettingsLength)
            {
                left = TooLargeText;
                texts.Remove("parameters");
            }
            else if (IsJsonObject(settings, out var isSwarmUi))
            {
                // Another program's own format: the readers would take the whole of it for a prompt, and find a LoRA in the middle. In a
                // settings chunk it is generation data that Studio cannot read; in an EXIF comment phones write JSON of their own.
                if (!file.ParametersFromExif || isSwarmUi) left = UnknownJsonText;
                texts.Remove("parameters");
            }
            else if (file.ParametersFromExif && !HasSettingAlone(settings))
            {
                // Phones and cameras, and users, write their own words into the EXIF comment ("Screenshot"). Judged by the comment alone:
                // a workflow beside it says nothing about it.
                texts.Remove("parameters");
            }
        }

        if (texts.TryGetValue("prompt", out var graph) && IsTooLarge(graph, texts.GetValueOrDefault("parameters")?.Length ?? 0))
        {
            left = TooLargeText;
            texts.Remove("prompt");
        }

        return (file with { Texts = texts }, left);

        bool HasSettingAlone(string text)
        {
            var alone = ImageRecipeReader.FromTexts(new RecipeFileText(file.Format, new Dictionary<string, string> { ["parameters"] = text }), out var denoise);
            return HasSetting(alone, denoise);
        }
    }

    // What some program leaves around its JSON: a zero at the end, a byte order mark in front (as a PNG's tEXt chunk, which is Latin-1,
    // reads the three bytes of it), and white space.
    private static readonly char[] AroundJson = ['\0', '\uFEFF', '\u00EF', '\u00BB', '\u00BF', ' ', '\t', '\r', '\n'];

    /// <summary>Not strict: JSON that is not quite right is no prompt either.</summary>
    private static bool IsJsonObject(string text, out bool isSwarmUi)
    {
        isSwarmUi = false;
        var trimmed = text.AsMemory().Trim(AroundJson);
        if (!trimmed.Span.StartsWith("{")) return false;

        try
        {
            using var json = JsonDocument.Parse(trimmed, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            isSwarmUi = json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("sui_image_params", out _);
            return json.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            // "{red|blue} fox": a prompt.
            return false;
        }
        catch (InvalidOperationException)
        {
            // A name in it that is half a character.
            return true;
        }
    }

    private static bool IsTooLarge(string graph, int settingsLength)
    {
        if (graph.Length > MaxGraphLength) return true;

        try
        {
            using var json = JsonDocument.Parse(graph);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return false;

            long nodes = 0, links = 0, takePictures = 0, loras = 0;
            foreach (var node in json.RootElement.EnumerateObject())
            {
                if (++nodes > MaxGraphNodes || node.Name.Length > MaxIdLength) return true;
                if (node.Value.ValueKind != JsonValueKind.Object) continue;

                var properties = 0;
                foreach (var _ in node.Value.EnumerateObject())
                {
                    if (++properties > MaxNodeProperties) return true;
                }

                if (!node.Value.TryGetProperty("inputs", out var inputs) || inputs.ValueKind != JsonValueKind.Object) continue;

                foreach (var input in inputs.EnumerateObject())
                {
                    if (++properties > MaxNodeProperties) return true;
                    if (input.Value.ValueKind == JsonValueKind.Array)
                    {
                        links++;

                        // As it stands in the file, a text with its two quotation marks.
                        if (input.Value.GetArrayLength() == 2 && input.Value[0].GetRawText().Length > MaxIdLength + 2) return true;
                        if (input.NameEquals("images")) takePictures++;
                    }
                    else if (input.Value.ValueKind == JsonValueKind.Object || input.NameEquals("lora_name"))
                    {
                        loras++;
                    }
                }
            }

            return takePictures * (nodes + links) > MaxGraphWalk || loras * settingsLength > MaxHashWalk;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // The reader says what is wrong with it, also with a name that is half a character.
            return false;
        }
    }

    // Blank is nothing.
    private static bool HasPrompt(ImageRecipeData data) => IsText(data.Prompt) || IsText(data.NegativePrompt);

    private static bool HasSetting(ImageRecipeData data, double? denoise) =>
        IsText(data.Checkpoint) || IsText(data.Vae) || IsText(data.Sampler) || IsText(data.Scheduler)
        || data.Steps is not null || IsNumber(data.Cfg) || IsNumber(data.Guidance) || data.Seed is not null
        || IsNumber(denoise) || data.Loras.Count > 0;

    private static bool IsText(string? text) => !string.IsNullOrWhiteSpace(text);

    private static bool IsNumber(double? value) => value is { } number && double.IsFinite(number);

    /// <summary>The system names a file by its full path: here by its name alone.</summary>
    private static string WithoutFolder(string message, string path) =>
        string.IsNullOrEmpty(path) || path.Contains('\0') || Path.GetFileName(path) is not { Length: > 0 } name
            ? message
            : message.Replace(Path.GetFullPath(path), name, StringComparison.OrdinalIgnoreCase);
}
