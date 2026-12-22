using System.Globalization;
using System.Text.Json;

namespace DiffusionNexus.Studio.Downloads.Recipes;

/// <summary>
/// Turns an original Civitai file's texts into the recipe view's generation data (#628):
/// <list type="number">
/// <item>prompt and settings from the ComfyUI graph trace when it succeeds, otherwise from the
/// A1111/Forge parameters text — the shared tracer only knows the core samplers, so a graph built on
/// a custom sampler (the example's ClownsharKSampler) falls back to the text the same file carries;</item>
/// <item>LoRA weights from every loader node in the graph (<see cref="ComfyLoraScan"/>), else from the
/// text's <c>&lt;lora:name:weight&gt;</c> tags; the graph wins when both have them;</item>
/// <item>each LoRA's hash from the text's <c>Lora hashes</c> (or <c>Hashes</c>) entry of the same name.</item>
/// </list>
/// </summary>
internal static class ImageRecipeReader
{
    private const string NotePrefix = "Read from the original image file";

    public static ImageRecipeData Read(string filePath)
    {
        try
        {
            return FromTexts(RecipeFileReader.Read(filePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ImageRecipeData.Empty(RecipeFileFormat.Unknown, $"The original image file could not be read ({ex.Message}).");
        }
    }

    /// <summary>
    /// Never throws: a third-party writer's odd JSON (or a graph the shared tracer chokes on) costs the
    /// generation data, never the recipe — and the file stays cached, so a throw here would fail that
    /// image on every later paste.
    /// </summary>
    public static ImageRecipeData FromTexts(RecipeFileText file) => FromTexts(file, out _);

    /// <summary>
    /// <paramref name="denoise"/> is handed out beside the data (#78): <see cref="ImageRecipeData"/> is saved in
    /// <c>recipe.json</c>, whose layout both apps share, so it gets no field for it. It follows the source rule of the
    /// other settings.
    /// </summary>
    internal static ImageRecipeData FromTexts(RecipeFileText file, out double? denoise)
    {
        try
        {
            return FromTextsCore(file, out denoise);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            denoise = null;
            return ImageRecipeData.Empty(file.Format, $"The generation data in the file could not be read ({ex.Message}).");
        }
    }

    private static ImageRecipeData FromTextsCore(RecipeFileText file, out double? denoise)
    {
        denoise = null;
        string? readError = null;
        Dictionary<string, JsonElement>? graph = null;
        if (file.Texts.TryGetValue("prompt", out var graphJson) && !string.IsNullOrWhiteSpace(graphJson))
        {
            try
            {
                graph = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(graphJson);
            }
            catch (JsonException ex)
            {
                readError = $"The ComfyUI workflow in the file could not be read ({ex.Message}).";
            }
        }

        file.Texts.TryGetValue("parameters", out var parameters);
        if (string.IsNullOrWhiteSpace(parameters)) parameters = null;

        var facts = graph is null ? new ComfyGraphFacts([], null, null) : ComfyLoraScan.Scan(graph);
        var trace = graph is null ? null : ComfyUiPromptTracer.Trace(graph, null, 0, 0);
        var text = parameters is null ? null : A1111Parameters.ParseA1111Parameters(parameters, null, 0, 0);
        IReadOnlyDictionary<string, string> settings = parameters is null
            ? new Dictionary<string, string>()
            : A1111Parameters.ReadA1111Settings(parameters);
        settings.TryGetValue("VAE", out var textVae);

        var civitai = CivitaiResources(settings);
        var graphLoras = facts.Loras.Count > 0;
        var hashes = new LoraHashes(settings);
        var loras = graphLoras ? facts.Loras.Select(l => l with { Hash = hashes.Of(l.Name) }).ToList()
            : civitai.Loras.Count > 0 ? civitai.Loras
            : TagLoras(parameters).Select(l => l with { Hash = hashes.Of(l.Name) }).ToList();

        file.Texts.TryGetValue("Software", out var savedBy);
        var data = new ImageRecipeData
        {
            Format = file.Format, Loras = loras, ReadError = readError,
            SavedBy = string.IsNullOrWhiteSpace(savedBy) ? null : savedBy.Trim(),
            NegativeZeroedOut = facts.NegativeZeroedOut,
        };

        if (trace is { HasData: true })
        {
            // The traced sampler's own answer comes first: a text it found is real, a zero-out it reached is none (#670).
            var zeroed = trace.NegativePrompt is null && (trace.NegativeZeroedOut || facts.NegativeZeroedOut);
            denoise = trace.Denoise ?? text?.Denoise;
            return data with
            {
                Source = RecipeDataSource.ComfyUiWorkflow,
                SourceNote = $"{NotePrefix} (ComfyUI workflow embedded)",
                // The graph wins; what its trace could not resolve comes from the text the same file carries.
                Prompt = trace.PositivePrompt ?? text?.PositivePrompt,
                NegativePrompt = zeroed ? null : trace.NegativePrompt ?? text?.NegativePrompt,
                NegativeZeroedOut = zeroed,
                // The tracer gives the Distiller's bare stem; the file as the graph wrote it reads better.
                Checkpoint = facts.Checkpoint ?? trace.Checkpoint ?? text?.Checkpoint ?? civitai.Checkpoint,
                Vae = facts.Vae ?? textVae,
                Sampler = trace.SamplerName ?? text?.SamplerName,
                Scheduler = trace.Scheduler ?? text?.Scheduler,
                Steps = trace.Steps ?? text?.Steps,
                Cfg = trace.Cfg ?? text?.Cfg,
                Guidance = trace.Guidance ?? text?.Guidance,
                Seed = trace.Seed ?? text?.Seed,
            };
        }

        if (text is not null && (text.HasData || settings.Count > 0))
        {
            denoise = text.Denoise;
            return data with
            {
                Source = RecipeDataSource.SettingsText,
                SourceNote = graphLoras
                    ? $"{NotePrefix} (settings text; LoRA weights from the ComfyUI workflow)"
                    : $"{NotePrefix} (settings text)",
                Prompt = text.PositivePrompt,
                // A save node that walks through ConditioningZeroOut writes the positive text here (#670).
                NegativePrompt = facts.NegativeZeroedOut ? null : text.NegativePrompt,
                Checkpoint = text.Checkpoint ?? civitai.Checkpoint ?? facts.Checkpoint,
                Vae = textVae ?? facts.Vae,
                Sampler = text.SamplerName,
                Scheduler = text.Scheduler,
                Steps = text.Steps,
                Cfg = text.Cfg,
                Guidance = text.Guidance,
                Seed = text.Seed,
            };
        }

        if (graphLoras || facts.Checkpoint is not null)
        {
            return data with
            {
                Source = RecipeDataSource.ComfyUiWorkflow,
                SourceNote = $"{NotePrefix} (ComfyUI workflow embedded)",
                Checkpoint = facts.Checkpoint,
                Vae = facts.Vae,
            };
        }

        return data;
    }

    /// <summary>
    /// The text's LoRA tags, read here rather than from <c>ImageGenerationData.Loras</c>: that list
    /// gives a tag whose weight does not parse a strength of 1, and the recipe must say "unknown".
    /// </summary>
    private static IEnumerable<RecipeLoraUse> TagLoras(string? parameters)
    {
        if (parameters is null) yield break;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Text.RegularExpressions.Match match in A1111Parameters.LoraTagRegex().Matches(parameters))
        {
            var name = match.Groups[1].Value.Trim();
            if (name.Length == 0 || !seen.Add(name)) continue;
            var first = match.Groups[2].Value.Split(':')[0].Trim();
            double? weight = double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out var w) ? w : null;
            yield return new RecipeLoraUse(name, null, weight, null);
        }
    }

    /// <summary>
    /// Civitai's own generator writes no LoRA tags; its settings carry <c>Civitai resources: [{"type":"lora",
    /// "weight":0.9,"modelVersionId":…,"modelName":…}, {"type":"checkpoint",…}]</c> — weights keyed by version id
    /// (image 147042061, 2026-10-27). A value that is not that JSON gives nothing.
    /// </summary>
    private static (List<RecipeLoraUse> Loras, string? Checkpoint) CivitaiResources(IReadOnlyDictionary<string, string> settings)
    {
        var loras = new List<RecipeLoraUse>();
        string? checkpoint = null;
        if (!settings.TryGetValue("Civitai resources", out var json)) return (loras, null);
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return (loras, null);
            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) continue;
                var type = Text(entry, "type");
                var name = Text(entry, "modelName");
                int? versionId = entry.TryGetProperty("modelVersionId", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var v) ? v : null;
                if (string.Equals(type, "checkpoint", StringComparison.OrdinalIgnoreCase) && name is not null)
                {
                    checkpoint ??= Text(entry, "modelVersionName") is { } version ? $"{name} ({version})" : name;
                }
                else if (type is not null
                         && (type.Contains("lora", StringComparison.OrdinalIgnoreCase)
                             || type.Equals("locon", StringComparison.OrdinalIgnoreCase)
                             || type.Equals("dora", StringComparison.OrdinalIgnoreCase)))
                {
                    double? weight = entry.TryGetProperty("weight", out var w) && w.ValueKind == JsonValueKind.Number ? w.GetDouble() : null;
                    loras.Add(new RecipeLoraUse(name ?? $"Version {versionId}", null, weight, null, versionId));
                }
            }
        }
        catch (JsonException)
        {
            loras.Clear();
            checkpoint = null;
        }
        return (loras, checkpoint);

        static string? Text(JsonElement obj, string name) =>
            obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>
    /// <c>Lora hashes: "name: hash, name: hash"</c> first, then the <c>Hashes</c> JSON's <c>lora:name</c>. Each list is gone through once,
    /// at the first name that needs it (#78: once for each LoRA took seconds and gigabytes). The first entry of a name counts.
    /// </summary>
    private sealed class LoraHashes(IReadOnlyDictionary<string, string> settings)
    {
        private readonly Lazy<Dictionary<string, string>> _list = new(() => ReadList(settings));
        private readonly Lazy<(Dictionary<string, JsonElement> Hashes, Exception? Broken)> _json = new(() => ReadJson(settings));

        public string? Of(string name)
        {
            if (_list.Value.TryGetValue(name, out var hash)) return hash;
            if (_json.Value.Hashes.TryGetValue(name, out var value)) return value.GetString();

            // A name in the list that is no text: whoever goes past it cannot go on.
            return _json.Value.Broken is { } broken ? throw broken : null;
        }

        private static Dictionary<string, string> ReadList(IReadOnlyDictionary<string, string> settings)
        {
            var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!settings.TryGetValue("Lora hashes", out var list)) return hashes;

            foreach (var pair in list.Split(','))
            {
                var colon = pair.LastIndexOf(':');
                if (colon <= 0) continue;
                var hash = pair[(colon + 1)..].Trim();
                if (hash.Length > 0) hashes.TryAdd(pair[..colon].Trim(), hash);
            }

            return hashes;
        }

        private static (Dictionary<string, JsonElement> Hashes, Exception? Broken) ReadJson(IReadOnlyDictionary<string, string> settings)
        {
            const string prefix = "lora:";
            var hashes = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            if (!settings.TryGetValue("Hashes", out var json)) return (hashes, null);

            try
            {
                var root = JsonSerializer.Deserialize<JsonElement>(json);
                if (root.ValueKind != JsonValueKind.Object) return (hashes, null);
                foreach (var property in root.EnumerateObject())
                {
                    var key = property.Name;
                    if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String)
                    {
                        hashes.TryAdd(key[prefix.Length..], property.Value);
                    }
                }
            }
            catch (JsonException)
            {
                // A Hashes value that is not JSON gives no hash; the name match still applies.
            }
            catch (InvalidOperationException ex)
            {
                return (hashes, ex);
            }

            return (hashes, null);
        }
    }
}
