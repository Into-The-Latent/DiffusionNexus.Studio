using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Training;

/// <summary>What the dialog shows of a job that is to be the template.</summary>
/// <param name="Model">AI-Toolkit's word for the kind of model ("flux"); empty: it does not say.</param>
/// <param name="Trigger">Empty: it has none.</param>
public sealed record TemplateFacts(string Model, int Steps, string Trigger, IReadOnlyList<string> Prompts);

/// <summary>What is different in the copy.</summary>
/// <param name="Output">AI-Toolkit's folder for all jobs, as it is today.</param>
/// <param name="Trigger">Empty: none.</param>
public sealed record TrainingChoice(string Name, string Pictures, string Output, string Trigger, int Steps, IReadOnlyList<string> Prompts);

/// <summary>
/// One of the user's jobs in AI-Toolkit as the template of a new one (#147). Studio knows a handful of its settings and copies the rest as it is, also what it has never heard of:
/// so it works with every model AI-Toolkit can train.
/// </summary>
public static class TrainingTemplate
{
    private const string FolderPath = "folder_path";

    /// <summary>Null when the job can be a template; else the reason as a sentence.</summary>
    public static string? WhyNot(JsonObject? config)
    {
        if (config is null) return "Its settings cannot be read.";
        if (ProcessOf(config) is not { } process || process["model"] is not JsonObject || StepsOf(process) is null || Own(process) is not { Count: > 0 } sets)
            return "It is no training of a LoRA that Studio knows.";

        return sets.Any(d => d.Any(IsAnotherPath)) ? "It has masks or control pictures, and they belong to other pictures." : null;
    }

    /// <summary>Only for one that can be a template.</summary>
    public static TemplateFacts FactsOf(JsonObject config)
    {
        var process = Process(config);
        var sample = process["sample"] as JsonObject;
        var prompts = sample?["samples"] is JsonArray samples ? samples.Select(s => Text((s as JsonObject)?["prompt"])) : (sample?["prompts"] as JsonArray ?? []).Select(Text);
        return new TemplateFacts(Text((process["model"] as JsonObject)?["arch"]) ?? "", StepsOf(process)!.Value, Text(process["trigger_word"])?.Trim() ?? "", [.. prompts.OfType<string>()]);
    }

    /// <summary>The folders it learns from. Only for one that can be a template.</summary>
    public static IReadOnlyList<string> PicturesOf(JsonObject config) => [.. Own(Process(config))!.Select(d => Text(d[FolderPath])).OfType<string>()];

    /// <summary>The new word where the old one stands. Nothing happens when there is no old or no new one.</summary>
    public static IReadOnlyList<string> WithTrigger(IReadOnlyList<string> texts, string old, string now)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(old);
        return old.Length == 0 || string.IsNullOrEmpty(now)
            ? texts
            : [.. texts.Select(t => Regex.Replace(t, $@"(?<!\w){Regex.Escape(old)}(?!\w)", _ => now, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))];
    }

    /// <summary>A copy of the template with what was chosen. Only for one that can be a template, which stays as it is.</summary>
    public static JsonObject Fill(JsonObject template, TrainingChoice choice)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(choice);

        var old = FactsOf(template).Trigger;
        var config = template.DeepClone().AsObject();
        config["config"]!["name"] = choice.Name;
        var process = Process(config);
        process["training_folder"] = choice.Output;
        process["trigger_word"] = choice.Trigger.Length > 0 ? choice.Trigger : null;
        var train = process["train"]!.AsObject();
        train["steps"] = choice.Steps;

        var datasets = process["datasets"]!.AsArray();
        var mine = Own(process)![0];
        foreach (var other in Own(process)!.Skip(1)) datasets.Remove(other);
        mine[FolderPath] = choice.Pictures;
        mine["caption_ext"] = "txt";
        if (Text(mine["default_caption"]) is { Length: > 0 } caption) mine["default_caption"] = WithTrigger([caption], old, choice.Trigger)[0];

        if (process["sample"] is JsonObject sample) Prompt(sample, choice.Prompts);
        if (choice.Prompts.Count == 0) train["disable_sampling"] = true;
        return config;
    }

    /// <summary>Null when a training can have this name.</summary>
    /// <param name="taken">The names of all jobs, and of all folders in AI-Toolkit's two folders: it goes on from what lies in one of that name.</param>
    public static string? WhyNotName(string name, IEnumerable<string> taken) =>
        DatasetNames.WhyNot(name, []) ?? (name.IndexOfAny(['[', ']']) >= 0 ? "A name cannot contain [ or ]: AI-Toolkit would not find its own files."
            : taken.Contains(name, StringComparer.OrdinalIgnoreCase) ? "AI-Toolkit has something with this name already, and would go on from it. Choose another one." : null);

    public static string FreeName(string dataset, int version, IReadOnlyCollection<string> taken)
    {
        var name = DatasetExport.FolderName(dataset, version).Replace('[', '(').Replace(']', ')');
        var free = name;
        for (var n = 2; taken.Contains(free, StringComparer.OrdinalIgnoreCase); n++) free = $"{name}_{n}";
        return free;
    }

    // Each keeps what belongs to its place, such as its size.
    private static void Prompt(JsonObject sample, IReadOnlyList<string> prompts)
    {
        if (sample["samples"] is not JsonArray samples)
        {
            sample[sample.ContainsKey("prompts") ? "prompts" : "samples"] =
                sample.ContainsKey("prompts") ? new JsonArray([.. prompts.Select(p => (JsonNode)p)]) : new JsonArray([.. prompts.Select(p => new JsonObject { ["prompt"] = p })]);
            return;
        }

        while (samples.Count > prompts.Count) samples.RemoveAt(samples.Count - 1);
        for (var i = 0; i < prompts.Count; i++)
        {
            if (i < samples.Count && samples[i] is JsonObject there) there["prompt"] = prompts[i];
            else if (i < samples.Count) samples[i] = new JsonObject { ["prompt"] = prompts[i] };
            else samples.Add(new JsonObject { ["prompt"] = prompts[i] });
        }
    }

    private static JsonObject Process(JsonObject config) => ProcessOf(config) ?? throw new ArgumentException("That job cannot be a template.", nameof(config));

    private static JsonObject? ProcessOf(JsonObject config) => (config["config"] as JsonObject)?["process"] is JsonArray { Count: 1 } all ? all[0] as JsonObject : null;

    private static int? StepsOf(JsonObject process) => (process["train"] as JsonObject)?["steps"] is JsonValue value && value.TryGetValue<int>(out var steps) && steps > 0 ? steps : null;

    // The datasets of what is learned, without the regularization ones.
    private static List<JsonObject>? Own(JsonObject process) =>
        (process["datasets"] as JsonArray)?.OfType<JsonObject>().Where(d => !(d["is_reg"] is JsonValue reg && reg.TryGetValue<bool>(out var isReg) && isReg)).ToList();

    // Masks, control pictures, pictures to paint into, …: each version of AI-Toolkit has more of them.
    private static bool IsAnotherPath(KeyValuePair<string, JsonNode?> setting) =>
        setting.Key.Contains("_path", StringComparison.Ordinal) && setting.Key is not (FolderPath or "dataset_path")
        && setting.Value is not null && Text(setting.Value) is not "" && setting.Value is not JsonArray { Count: 0 };

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
