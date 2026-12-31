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
/// <param name="IsForBoth">It lists its folder once for the pictures and once for the videos.</param>
/// <param name="StartsFromALora">It goes on from another LoRA, and so does its copy.</param>
/// <param name="MergesALora">Its model has another LoRA in it, and so has its copy's.</param>
/// <param name="Uploads">It puts what it has made on Hugging Face. Its copy does not.</param>
/// <param name="Reports">It sends its settings and its test pictures to Weights and Biases. Its copy does not.</param>
/// <param name="HasStartPictures">Its test pictures are made from other pictures, and so are its copy's.</param>
/// <param name="ProtectedClass">What the model must not forget about while it learns ("woman"): needs a trigger word. Null: nothing.</param>
public sealed record TemplateFacts(
    string Model, int Steps, string Trigger, IReadOnlyList<string> Prompts, bool HasSampling = true, int Folders = 1, bool IsForVideos = false, bool IsForBoth = false, bool StartsFromALora = false,
    bool MergesALora = false, bool Uploads = false, bool Reports = false, bool HasStartPictures = false, string? ProtectedClass = null);

/// <summary>What is different in the copy.</summary>
/// <param name="Output">AI-Toolkit's folder for all jobs, as it is today.</param>
/// <param name="Trigger">Empty: none.</param>
/// <param name="ProtectedClass">Only for a template that has one. Null: the template's.</param>
public sealed record TrainingChoice(string Name, string Pictures, string Output, string Trigger, int Steps, IReadOnlyList<string> Prompts, string? ProtectedClass = null);

/// <summary>
/// One of the user's jobs in AI-Toolkit as the template of a new one (#147). Studio knows a handful of its settings and copies the rest as it is, also what it has never heard of:
/// so it works with every model AI-Toolkit can train. What it knows to belong to the old training alone (its folder, its pictures, its place on Hugging Face) is taken out.
/// </summary>
public static class TrainingTemplate
{
    private const string FolderPath = "folder_path";
    private const string TriggerWord = "trigger_word";
    private const string Protects = "diff_output_preservation";
    private const string ProtectsWhat = "diff_output_preservation_class";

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
        var (own, mine) = (Own(process)!, Mine(process));
        var sample = process["sample"] as JsonObject;
        var videos = mine.Count(IsForVideos);
        var prompts = IsTrue(process["train"]!["disable_sampling"]) ? []
            : sample?["samples"] is JsonArray samples ? samples.Select(PromptOf)
            : (sample?["prompts"] as JsonArray ?? []).Select(Text);
        return new TemplateFacts(
            Text(process["model"]!["arch"]) ?? "",
            StepsOf(process)!.Value,
            (Text(own[0][TriggerWord]) ?? Text(process[TriggerWord]))?.Trim() ?? "",
            [.. prompts.OfType<string>()],
            sample is not null,
            own.Select(FolderOf).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            videos == mine.Count,
            videos > 0 && videos < mine.Count,
            Text(process["network"]!["pretrained_lora_path"]) is { Length: > 0 },
            Text(process["model"]!["lora_path"]) is { Length: > 0 },
            IsTrue((process["save"] as JsonObject)?["push_to_hub"]),
            IsTrue((process["logging"] as JsonObject)?["use_wandb"]),
            (sample?["samples"] as JsonArray ?? []).OfType<JsonObject>().Any(s => s.Any(k => k.Key.StartsWith("ctrl_img", StringComparison.Ordinal) && Text(k.Value) is { Length: > 0 })),
            IsTrue(process["train"]![Protects]) ? Text(process["train"]![ProtectsWhat]) ?? "" : null);
    }

    /// <summary>
    /// How many pictures the job learned from, counted in its folder as AI-Toolkit does. Null: it cannot be told, because the folder is gone, holds none any more, or is one of several, or the job is for videos.
    /// Null also for a batch size from 4 on: a batch holds pictures of one shape and is not filled up, so in a small set the steps say little of how often each is seen.
    /// Only for one that can be a template. Throws what Windows says of a folder that is there and cannot be read.
    /// </summary>
    public static int? CountPictures(JsonObject config, CancellationToken ct = default) =>
        Process(config)["train"]!["batch_size"] is JsonValue size && size.TryGetValue<int>(out var batch) && batch >= 4 ? null : CountAllPictures(config, ct);

    /// <summary>The same, whatever the batch size is.</summary>
    public static int? CountAllPictures(JsonObject config, CancellationToken ct = default)
    {
        var process = Process(config);
        if (Own(process)!.Select(FolderOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is not [var folder] || Mine(process).Exists(IsForVideos) || !Path.IsPathFullyQualified(folder)) return null;

        try
        {
            var count = 0;
            foreach (var file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                ct.ThrowIfCancellationRequested();
                if (!Readable.Contains(Path.GetExtension(file)) || Path.GetFileName(Path.GetDirectoryName(file)) == "_controls") continue;

                // Nobody trains on so many: it is a folder of something else.
                if (++count > 50_000) return null;
            }

            return count > 0 ? count : null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    // AI-Toolkit's image_extensions.
    private static readonly HashSet<string> Readable = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    /// <summary>The steps that show each of these pictures as often as the job showed its own, in fifties; null: about as many as the job has, or the rule ends there. A model learns nothing in 50 steps, however few pictures there are, and does not need 45,000 because there are many.</summary>
    /// <param name="there">See <see cref="CountPictures"/>.</param>
    public static int? StepsFor(int steps, int there, int here)
    {
        if (there <= 0 || here <= 0) return null;

        var fitting = (long)Math.Round((double)steps * here / there / 50) * 50;
        return fitting >= 500 && (fitting < steps || fitting <= 10_000) && Math.Abs(fitting - steps) * 5 > steps ? (int)fitting : null;
    }

    /// <summary>The job shows its own pictures about as often as these with the steps it has: not a fifth more or less.</summary>
    public static bool IsAboutRight(int steps, int there, int here) => there > 0 && here > 0 && Math.Abs((double)steps * here / there - steps) * 5 <= steps;

    /// <summary>What a picture without a caption gets in the copy; null: nothing. One with the old word in it says nothing true when there is no new one. Only for one that can be a template.</summary>
    public static string? DefaultCaption(JsonObject config, string trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        return DefaultCaption(Own(Process(config))![0], FactsOf(config).Trigger, trigger);
    }

    private static string? DefaultCaption(JsonObject pictures, string old, string trigger) =>
        Text(pictures["default_caption"]) is not { Length: > 0 } caption ? null : trigger.Length > 0 ? WithTrigger([caption], old, trigger)[0] : Holds(caption, old) ? null : caption;

    /// <summary>All its folders of pictures, also those it only compares with, of any job, also one of several processes: none when it names none.</summary>
    public static IReadOnlyList<string> PicturesOf(JsonObject? config) =>
        [.. ((config?["config"] as JsonObject)?["process"] as JsonArray ?? []).OfType<JsonObject>().SelectMany(p => (p["datasets"] as JsonArray ?? []).OfType<JsonObject>()).SelectMany(d => new[] { Text(d[FolderPath]), Text(d["dataset_path"]) }).OfType<string>()];

    /// <summary>Why the copy would end as soon as it begins, as a sentence; null: nothing is known that would. Only for one that can be a template.</summary>
    public static string? WhyNotWith(JsonObject config, string trigger, IReadOnlyList<string> prompts, string? protectedClass = null)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        ArgumentNullException.ThrowIfNull(prompts);
        return IsTrue(Process(config)["train"]![Protects]) && trigger.Length == 0 ? "The job protects what the model knows already, and AI-Toolkit does that only with a trigger word. Give it one."
            : HasVariable(trigger) ? $"The trigger word {VariableText}"
            : HasVariable(protectedClass ?? "") ? $"What the trigger word is one of {VariableText}"
            : prompts.Any(HasVariable) ? $"A test prompt {VariableText}" : null;
    }

    /// <summary>Whether the word stands in it, in letters of any size.</summary>
    public static bool Holds(string text, string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        return word.Length > 0 && Regex.IsMatch(text, Alone(word), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static string Alone(string word) => $@"(?<!\w){Regex.Escape(word)}(?!\w)";

    // It takes ${a} for the name of a setting of Windows', and ends when there is none. It looks through the whole file at once: without its bracket the name goes on to the next one there.
    private const string VariableText = "cannot contain ${: AI-Toolkit would look for a setting of that name and stop.";

    private static bool HasVariable(string text) => text.Contains("${", StringComparison.Ordinal);

    /// <summary>The new word where the old one stands. Nothing happens when there is no old or no new one.</summary>
    public static IReadOnlyList<string> WithTrigger(IReadOnlyList<string> texts, string old, string now)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(old);
        return old.Length == 0 || string.IsNullOrEmpty(now)
            ? texts
            : [.. texts.Select(t => Regex.Replace(t, Alone(old), _ => now, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))];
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
        process[TriggerWord] = choice.Trigger.Length > 0 ? choice.Trigger : null;

        // It would be the folder's name in place of the job's: the new training would write into the old one's.
        process.Remove("name");
        if (process["save"] is JsonObject save && save.ContainsKey("push_to_hub"))
        {
            save["push_to_hub"] = false;
            save.Remove("hf_repo_id");
            save.Remove("hf_private");
        }

        if (process["logging"] is JsonObject logging && logging.ContainsKey("use_wandb"))
        {
            logging["use_wandb"] = false;
            logging.Remove("run_name");
        }

        // Test pictures of their own for the time before the training, with prompts nobody would see here.
        process.Remove("first_sample");

        var train = process["train"]!.AsObject();
        train["steps"] = choice.Steps;
        train.Remove("start_step");
        if (choice.ProtectedClass is { } protects && IsTrue(train[Protects])) train[ProtectsWhat] = protects;

        var datasets = process["datasets"]!.AsArray();
        var mine = Mine(process);
        foreach (var other in Own(process)!.Except(mine)) datasets.Remove(other);
        foreach (var pictures in mine)
        {
            pictures[FolderPath] = choice.Pictures;
            pictures["caption_ext"] = "txt";
            if (DefaultCaption(pictures, old, choice.Trigger) is { } caption) pictures["default_caption"] = caption;
            else pictures.Remove("default_caption");

            // AI-Toolkit prefers each of these to what was set above.
            foreach (var key in new[] { "dataset_path", TriggerWord, "caption_type", "random_triggers", "random_triggers_max" }) pictures.Remove(key);
        }

        var sample = process["sample"] as JsonObject;
        if (sample is not null) Prompt(sample, choice.Prompts, old, choice.Trigger);
        var makesNone = sample is null || choice.Prompts.Count == 0;
        if (makesNone || train.ContainsKey("disable_sampling")) train["disable_sampling"] = makesNone;
        return config;
    }

    /// <summary>Null when a training can have this name.</summary>
    /// <param name="taken">The names of all jobs, and of all folders in AI-Toolkit's two folders: it goes on from what lies in one of that name.</param>
    /// <param name="codePage">Of the PC AI-Toolkit runs on; null: this one.</param>
    public static string? WhyNotName(string name, IEnumerable<string> taken, int? codePage = null) =>
        DatasetNames.WhyNot(name, []) ?? (name.IndexOfAny(['[', ']']) >= 0 ? "A name cannot contain [ or ]: AI-Toolkit would not find its own files."
            : HasVariable(name) ? $"A name {VariableText}"
            : LogLetters.FirstUnknown(name, codePage) is { } letter ? $"AI-Toolkit cannot write “{letter}” into its log on this PC, and would stop. Choose a name without it."
            : taken.Contains(name, StringComparer.OrdinalIgnoreCase) ? "AI-Toolkit has something with this name already, and would go on from it. Choose another one." : null);

    /// <inheritdoc cref="WhyNotName"/>
    public static string FreeName(string dataset, int version, IReadOnlyCollection<string> taken, int? codePage = null)
    {
        var name = LogLetters.Plain(DatasetExport.FolderName(dataset, version), codePage).Replace('[', '(').Replace(']', ')').Replace('{', '(').Replace('}', ')');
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

        // What a further one needs too: its size, or the picture it starts from, without which AI-Toolkit stops.
        var last = samples.OfType<JsonObject>().LastOrDefault();
        last = last?.DeepClone().AsObject();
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
            var made = taken[i] ?? last?.DeepClone().AsObject() ?? [];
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

    // Of these the ones with the first one's folder: a folder may be listed for each size, or for pictures and for videos.
    private static List<JsonObject> Mine(JsonObject process) => Own(process) is { Count: > 0 } own ? [.. own.Where(d => FolderOf(d).Equals(FolderOf(own[0]), StringComparison.OrdinalIgnoreCase))] : [];

    private static string FolderOf(JsonObject pictures) => (Text(pictures["dataset_path"]) ?? Text(pictures[FolderPath]) ?? "").Replace('/', '\\').TrimEnd('\\');

    private static bool IsForVideos(JsonObject pictures) => pictures["num_frames"] is JsonValue frames && frames.TryGetValue<int>(out var many) && many > 1;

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
