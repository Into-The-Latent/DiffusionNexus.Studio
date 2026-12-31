using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Training;

/// <summary>What the dialog shows of a job that is to be the template.</summary>
/// <param name="Model">AI-Toolkit's word for the kind of model ("flux"); empty: it does not say.</param>
/// <param name="Trigger">Empty: it has none.</param>
/// <param name="Prompts">None when it makes no test pictures.</param>
/// <param name="HasSampling">Whether it says how a test picture is made. Without that none can be.</param>
/// <param name="Folders">How many it learns from. A new one learns from its pictures alone.</param>
/// <param name="IsForVideos">AI-Toolkit takes videos only then, and else pictures only.</param>
/// <param name="StartsFromALora">It goes on from another LoRA, and so does its copy.</param>
/// <param name="Uploads">It puts what it has made on Hugging Face. Its copy does not.</param>
public sealed record TemplateFacts(
    string Model, int Steps, string Trigger, IReadOnlyList<string> Prompts, bool HasSampling = true, int Folders = 1, bool IsForVideos = false, bool StartsFromALora = false, bool Uploads = false);

/// <summary>What is different in the copy.</summary>
/// <param name="Output">AI-Toolkit's folder for all jobs, as it is today.</param>
/// <param name="Trigger">Empty: none.</param>
public sealed record TrainingChoice(string Name, string Pictures, string Output, string Trigger, int Steps, IReadOnlyList<string> Prompts);

/// <summary>
/// One of the user's jobs in AI-Toolkit as the template of a new one (#147). Studio knows a handful of its settings and copies the rest as it is, also what it has never heard of:
/// so it works with every model AI-Toolkit can train. What it knows to belong to the old training alone (its folder, its pictures, its place on Hugging Face) is taken out.
/// </summary>
public static class TrainingTemplate
{
    private const string FolderPath = "folder_path";
    private const string TriggerWord = "trigger_word";

    /// <summary>Null when the job can be a template; else the reason as a sentence.</summary>
    public static string? WhyNot(JsonObject? config)
    {
        if (config is null) return "Its settings cannot be read.";

        // Without a network it trains the whole model; a slider learns from two prompts and not from pictures.
        if (ProcessOf(config) is not { } process || process["model"] is not JsonObject || process["network"] is not JsonObject || process["slider"] is JsonObject || StepsOf(process) is null || Own(process) is not { Count: > 0 } sets)
            return "It is no training of a LoRA that Studio knows.";

        return sets.Any(d => d.Any(IsAnotherPath)) ? "It has masks or control pictures, and they belong to other pictures." : null;
    }

    /// <summary>Only for one that can be a template.</summary>
    public static TemplateFacts FactsOf(JsonObject config)
    {
        var process = Process(config);
        var own = Own(process)!;
        var sample = process["sample"] as JsonObject;
        var prompts = IsTrue(process["train"]!["disable_sampling"]) ? []
            : sample?["samples"] is JsonArray samples ? samples.Select(PromptOf)
            : (sample?["prompts"] as JsonArray ?? []).Select(Text);
        return new TemplateFacts(
            Text(process["model"]!["arch"]) ?? "",
            StepsOf(process)!.Value,
            (Text(own[0][TriggerWord]) ?? Text(process[TriggerWord]))?.Trim() ?? "",
            [.. prompts.OfType<string>()],
            sample is not null,
            own.Count,
            own[0]["num_frames"] is JsonValue frames && frames.TryGetValue<int>(out var many) && many > 1,
            Text(process["network"]!["pretrained_lora_path"]) is { Length: > 0 },
            IsTrue((process["save"] as JsonObject)?["push_to_hub"]));
    }

    /// <summary>What a picture without a caption gets in the copy; null: nothing. One with the old word in it says nothing true when there is no new one. Only for one that can be a template.</summary>
    public static string? DefaultCaption(JsonObject config, string trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        if (Text(Own(Process(config))![0]["default_caption"]) is not { Length: > 0 } caption) return null;

        var old = FactsOf(config).Trigger;
        return trigger.Length > 0 ? WithTrigger([caption], old, trigger)[0] : WithTrigger([caption], old, "\n")[0] == caption ? caption : null;
    }

    /// <summary>The folders it learns from, of any job: none when it names none.</summary>
    public static IReadOnlyList<string> PicturesOf(JsonObject? config) => [.. ((config is null ? null : ProcessOf(config)) is { } process ? Own(process) ?? [] : []).SelectMany(d => new[] { Text(d[FolderPath]), Text(d["dataset_path"]) }).OfType<string>()];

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

        var (old, caption) = (FactsOf(template).Trigger, DefaultCaption(template, choice.Trigger));
        var config = template.DeepClone().AsObject();
        config["config"]!["name"] = choice.Name;
        var process = Process(config);
        process["training_folder"] = choice.Output;
        process[TriggerWord] = choice.Trigger.Length > 0 ? choice.Trigger : null;

        // It would be the folder's name in place of the job's: the new training would write into the old one's.
        process.Remove("name");
        if (process["save"] is JsonObject save && save.ContainsKey("push_to_hub"))
        {
            save["push_to_hub"] = false;
            save.Remove("hf_repo_id");
            save.Remove("hf_private");
        }

        var train = process["train"]!.AsObject();
        train["steps"] = choice.Steps;
        train.Remove("start_step");

        var datasets = process["datasets"]!.AsArray();
        var mine = Own(process)![0];
        foreach (var other in Own(process)!.Skip(1)) datasets.Remove(other);
        mine[FolderPath] = choice.Pictures;
        mine["caption_ext"] = "txt";
        if (caption is null) mine.Remove("default_caption");
        else mine["default_caption"] = caption;

        // AI-Toolkit prefers each of these to what was set above.
        foreach (var key in new[] { "dataset_path", TriggerWord, "caption_type", "random_triggers", "random_triggers_max" }) mine.Remove(key);

        var sample = process["sample"] as JsonObject;
        if (sample is not null) Prompt(sample, choice.Prompts, old, choice.Trigger);
        var makesNone = sample is null || choice.Prompts.Count == 0;
        if (makesNone || train.ContainsKey("disable_sampling")) train["disable_sampling"] = makesNone;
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

    // Each keeps what belongs to it, such as its size, wherever it stands now. One that was written anew has that of the one it stands for.
    private static void Prompt(JsonObject sample, IReadOnlyList<string> prompts, string old, string now)
    {
        if (sample["samples"] is not JsonArray samples)
        {
            sample[sample.ContainsKey("prompts") ? "prompts" : "samples"] =
                sample.ContainsKey("prompts") ? new JsonArray([.. prompts.Select(p => (JsonNode)p)]) : new JsonArray([.. prompts.Select(p => new JsonObject { ["prompt"] = p })]);
            return;
        }

        var left = samples.Select(s => s as JsonObject).ToList();
        var taken = new JsonObject?[prompts.Count];
        for (var i = 0; i < prompts.Count; i++)
        {
            var at = left.FindIndex(s => PromptOf(s) is { } was && AsLine(WithTrigger([was], old, now)[0]) == prompts[i]);
            if (at >= 0) (taken[i], left[at]) = (left[at], null);
        }

        for (var i = 0; i < prompts.Count && i < left.Count; i++)
        {
            if (taken[i] is null) (taken[i], left[i]) = (left[i], null);
        }

        samples.Clear();
        for (var i = 0; i < prompts.Count; i++)
        {
            var made = taken[i] ?? [];
            made["prompt"] = prompts[i];
            samples.Add(made);
        }
    }

    /// <summary>A prompt as the dialog shows it: one line.</summary>
    public static string AsLine(string prompt) => prompt.ReplaceLineEndings(" ").Trim();

    private static string? PromptOf(JsonNode? sample) => Text((sample as JsonObject)?["prompt"]);

    private static JsonObject Process(JsonObject config) => ProcessOf(config) ?? throw new ArgumentException("That job cannot be a template.", nameof(config));

    private static JsonObject? ProcessOf(JsonObject config) => (config["config"] as JsonObject)?["process"] is JsonArray { Count: 1 } all ? all[0] as JsonObject : null;

    private static int? StepsOf(JsonObject process) => (process["train"] as JsonObject)?["steps"] is JsonValue value && value.TryGetValue<int>(out var steps) && steps > 0 ? steps : null;

    // The datasets of what is learned, without the regularization ones.
    private static List<JsonObject>? Own(JsonObject process) =>
        (process["datasets"] as JsonArray)?.OfType<JsonObject>().Where(d => !IsTrue(d["is_reg"])).ToList();

    // Masks, control pictures, pictures to paint into, …: each version of AI-Toolkit has more of them.
    private static bool IsAnotherPath(KeyValuePair<string, JsonNode?> setting) =>
        setting.Key.Contains("_path", StringComparison.Ordinal) && setting.Key is not (FolderPath or "dataset_path")
        && setting.Value is not null && Text(setting.Value) is not "" && setting.Value is not JsonArray { Count: 0 };

    private static bool IsTrue(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var isTrue) && isTrue;

    // Half a character, as a prompt that was cut in the middle of an emoji has, is no text for .NET.
    private static string? Text(JsonNode? node)
    {
        try
        {
            return node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
