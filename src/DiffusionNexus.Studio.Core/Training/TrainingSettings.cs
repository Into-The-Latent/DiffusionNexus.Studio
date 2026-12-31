using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Training;

/// <summary>A setting that is not the same in all trainings.</summary>
/// <param name="Values">One for each training, ready for the screen. Null: that one does not have it, or nobody knows its settings.</param>
public sealed record SettingRow(string Name, IReadOnlyList<string?> Values);

/// <summary>What was different between trainings (#159). Studio has names for the settings a person changes; every other one is shown under AI-Toolkit's own.</summary>
public static class TrainingSettings
{
    private const string FileName = ".job_config.json";

    // In the order of the rows. All else comes after them.
    private static readonly (string Path, string Name)[] Known =
    [
        ("train.steps", "Steps"),
        ("train.lr", "Learning rate"),
        ("network.type", "Kind of LoRA"),
        ("network.linear", "Rank"),
        ("network.linear_alpha", "Alpha"),
        ("network.conv", "Rank of the convolutions"),
        ("network.conv_alpha", "Alpha of the convolutions"),
        ("trigger_word", "Trigger word"),
        ("model.arch", "Kind of model"),
        ("model.name_or_path", "Model"),
        ("network.pretrained_lora_path", "Goes on from the LoRA"),
        ("datasets.resolution", "Picture sizes"),
        ("datasets.num_repeats", "Repeats"),
        ("datasets.caption_dropout_rate", "Captions left out"),
        ("datasets.default_caption", "Caption of pictures without one"),
        ("train.batch_size", "Batch size"),
        ("train.gradient_accumulation", "Gradient accumulation"),
        ("train.optimizer", "Optimizer"),
        ("train.optimizer_params.weight_decay", "Weight decay"),
        ("train.timestep_type", "Timestep type"),
        ("train.content_or_style", "Content or style"),
        ("train.loss_type", "Loss"),
        ("train.ema_config.use_ema", "EMA"),
        ("model.quantize", "Model made smaller"),
        ("model.qtype", "Model's precision"),
        ("save.save_every", "Saves every"),
        ("sample.sample_every", "Test pictures every")
    ];

    // Always another one, only for AI-Toolkit itself, or shown by the test pictures.
    private static readonly HashSet<string> Silent = new(StringComparer.Ordinal)
    {
        "type", "name", "training_folder", "sqlite_db_path", "device", "performance_log_every", "logging", "datasets.folder_path", "datasets.dataset_path", "sample.samples", "sample.prompts"
    };

    /// <summary>
    /// What the training ran with: AI-Toolkit writes it into the training's folder each time it starts one, and a job may have been changed or deleted since. Null: it was never started, or the file
    /// cannot be used.
    /// </summary>
    public static JsonObject? Read(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        try
        {
            // One with the same key twice would be found unusable only later, where nobody expects it.
            return AtomicFile.Parse(Path.Combine(folder, FileName), text => JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false })) as JsonObject;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Its settings can be read at all. Half a character in the name of one breaks them (a text that was cut in the middle of one), and nobody hears of that before they are asked for.</summary>
    public static bool IsUsable(JsonObject config) => ValuesOrNone(config) is not null;

    /// <param name="configs">Null: nobody knows it. It is not compared.</param>
    /// <param name="hidePaths">SFW mode: say that it is a path or a text, and not which.</param>
    public static IReadOnlyList<SettingRow> Compare(IReadOnlyList<JsonObject?> configs, bool hidePaths = false)
    {
        ArgumentNullException.ThrowIfNull(configs);
        var all = configs.Select(c => c is null ? null : ValuesOrNone(c)).ToList();
        return
        [
            .. all.OfType<Dictionary<Setting, string>>().SelectMany(v => v.Keys).Distinct()
                .Where(s => all.OfType<Dictionary<Setting, string>>().Select(v => v.GetValueOrDefault(s)).Distinct(StringComparer.Ordinal).Count() > 1)
                .OrderBy(s => Array.FindIndex(Known, k => k.Path == s.Path) is >= 0 and var at ? at : int.MaxValue).ThenBy(s => s.Path, StringComparer.Ordinal).ThenBy(s => s.Entry)
                .Select(s => new SettingRow(NameOf(s), Shown(s, [.. all.Select(v => v?.GetValueOrDefault(s))], hidePaths)))
        ];
    }

    /// <param name="Entry">Of several entries of pictures which one, from 0.</param>
    private readonly record struct Setting(string Path, int Entry);

    private static string NameOf(Setting setting)
    {
        var name = Array.Find(Known, k => k.Path == setting.Path).Name ?? setting.Path;
        return setting.Entry == 0 ? name : $"{name} ({setting.Entry + 1})";
    }

    private static IReadOnlyList<string?> Shown(Setting setting, IReadOnlyList<string?> values, bool hidePaths)
    {
        // The trigger word is the user's own for this very version; the others may come from the job of an NSFW one, which was the template.
        if (setting.Path == "trigger_word") return values;

        var isText = setting.Path is "sample.neg" or "datasets.default_caption";
        if (isText && !hidePaths) return values;

        Func<string, bool> isPath = isText ? _ => true : hidePaths ? MayNameAFile : IsPath;
        var (thing, place) = isText ? ("text", "") : ("file", " on this PC");
        var paths = values.OfType<string>().Where(isPath).Distinct(StringComparer.Ordinal).ToList();
        if (paths.Count == 0) return values;

        var isTold = paths.Select(LastPart).Distinct(StringComparer.OrdinalIgnoreCase).Count() == paths.Count;
        return [.. values.Select(v => v is null || !isPath(v) ? v : hidePaths ? (paths.Count == 1 ? $"A {thing}{place}" : $"{char.ToUpperInvariant(thing[0])}{thing[1..]} {paths.IndexOf(v) + 1}{place}") : isTold ? LastPart(v) : v)];
    }

    private static bool IsPath(string value) => Path.IsPathFullyQualified(value);

    // Also one below AI-Toolkit's own folder, and one with something before it ("uint3|D:/…"). A model on Hugging Face ("maker/name") is none.
    private static bool MayNameAFile(string value) => value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        ? ModelFiles.Contains(Path.GetExtension(value.Split('?', '#')[0]))
        : IsPath(value) || value.Contains('\\') || value.Contains(":/", StringComparison.Ordinal) || value.StartsWith('.') || value.Split('/').Length > 2 || ModelFiles.Contains(Path.GetExtension(value));

    private static readonly HashSet<string> ModelFiles = new(StringComparer.OrdinalIgnoreCase) { ".safetensors", ".sft", ".gguf", ".ckpt", ".pt", ".pth", ".bin" };

    private static string LastPart(string path) => Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } last ? last : path;

    private static Dictionary<Setting, string>? ValuesOrNone(JsonObject config)
    {
        try
        {
            return ValuesOf(config);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static Dictionary<Setting, string> ValuesOf(JsonObject config)
    {
        var values = new Dictionary<Setting, string>();
        if (((config["config"] as JsonObject)?["process"] as JsonArray)?.FirstOrDefault() is JsonObject process) Collect(process, "", 0);

        // The names from before, which AI-Toolkit still takes: "rank" wins over "linear", and "linear_alpha" over "alpha".
        if (values.Remove(new Setting("network.rank", 0), out var rank)) values[new Setting("network.linear", 0)] = rank;
        if (values.Remove(new Setting("network.alpha", 0), out var alpha)) values.TryAdd(new Setting("network.linear_alpha", 0), alpha);
        return values;

        void Collect(JsonNode? node, string path, int entry)
        {
            if (Silent.Contains(path)) return;

            switch (node)
            {
                case JsonObject group:
                    foreach (var (key, value) in group) Collect(value, path.Length == 0 ? key : $"{path}.{key}", entry);
                    break;
                case JsonArray several when several.Any(s => s is JsonObject or JsonArray):
                    for (var i = 0; i < several.Count; i++) Collect(several[i], path == "datasets" ? path : $"{path}.{i + 1}", path == "datasets" ? i : entry);
                    break;
                case JsonArray several:
                    Put(string.Join(", ", (path == "datasets.resolution" ? several.OrderBy(SizeOf) : several.AsEnumerable()).Select(s => TextOf(s, path)).OfType<string>()));
                    break;
                default:
                    Put(TextOf(node, path));
                    break;
            }

            // Empty is the same as not there, for AI-Toolkit too.
            void Put(string? text)
            {
                if (!string.IsNullOrWhiteSpace(text)) values[new Setting(path, entry)] = text;
            }
        }
    }

    private static string? TextOf(JsonNode? node, string path)
    {
        if (node is not JsonValue value) return null;

        return value.GetValueKind() switch
        {
            JsonValueKind.True => "On",
            JsonValueKind.False => "Off",
            JsonValueKind.String => WordsOf(value) is var words && path.StartsWith("train.", StringComparison.Ordinal) && double.TryParse(words, NumberStyles.Float, CultureInfo.InvariantCulture, out var written) && double.IsFinite(written)
                ? NumberOf(written, path) : IsPath(words) ? words.Replace('/', '\\') : words,
            JsonValueKind.Number when value.TryGetValue<double>(out var number) => NumberOf(number, path),
            _ => value.ToJsonString()
        };
    }

    private static double SizeOf(JsonNode? node) => node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<double>(out var number) ? number : double.MaxValue;

    private static string WordsOf(JsonValue value)
    {
        try
        {
            return value.GetValue<string>().Trim();
        }
        catch (InvalidOperationException)
        {
            return "A text that cannot be read";
        }
    }

    // 1E-05 is what .NET would write, and nobody reads that.
    private static string NumberOf(double number, string path)
    {
        var text = number.ToString(path == "train.steps" ? "#,0.############" : "0.############", CultureInfo.InvariantCulture);
        return double.Parse(text, CultureInfo.InvariantCulture) == number ? text : number.ToString("R", CultureInfo.InvariantCulture);
    }
}
