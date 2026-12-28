using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Engine.Catalog;

namespace DiffusionNexus.Studio.Engine.Running;

/// <summary>What the engine is asked to do, as ComfyUI wants it (its API form), and how its answer is read.</summary>
internal static class CaptionJob
{
    /// <summary>The picture of the test caption. It always lies in the engine's input folder.</summary>
    public const string TestPicture = "studio-test.png";

    /// <summary>The nodes Studio uses. The installation asks the engine for each.</summary>
    public static readonly string[] Nodes = ["LoadImage", "SimpleQwenVLggufV2", "PreviewAny", "SimpleQwenUnload"];

    private static readonly Lazy<string> Workflow = new(() =>
    {
        using var reader = new StreamReader(Resource("caption.json"));
        return reader.ReadToEnd();
    });

    /// <summary>Describes one picture. The model stays loaded for the next one (<see cref="Unload"/>).</summary>
    /// <param name="picture">The name of a file in the engine's input folder.</param>
    /// <param name="seed">Another one per job, or ComfyUI answers from its cache.</param>
    public static JsonObject Describe(string picture, string instruction, uint seed, ModelFiles model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var workflow = JsonNode.Parse(Workflow.Value)!.AsObject();
        workflow["1"]!["inputs"]!["image"] = picture;
        var write = workflow["2"]!["inputs"]!;
        write["user_prompt"] = instruction;
        write["seed"] = seed;
        write["config_override"] = new JsonObject
        {
            ["model_path"] = model.Model,
            ["mmproj_path"] = model.Projector,
            ["chat_handler"] = "qwen3",
            // The picture, the instruction and the answer together. Twice as much would not fit on a card with 8 GB.
            ["n_ctx"] = 4096,
            ["max_tokens"] = 1024,
            ["image_max_tokens"] = 1600,
            ["temperature"] = 0.3,
            ["repeat_penalty"] = 1.1,
            // Only then can it be interrupted while it writes.
            ["streaming_mode"] = true,
        }.ToJsonString();
        return workflow;
    }

    /// <summary>Takes the model out of the card's memory. The node wants something at its input and an output behind it.</summary>
    public static JsonObject Unload() => new()
    {
        ["1"] = Node("LoadImage", new() { ["image"] = TestPicture }),
        ["2"] = Node("SimpleQwenUnload", new() { ["target"] = "all", ["input"] = new JsonArray("1", 0) }),
        ["3"] = Node("PreviewAny", new() { ["source"] = new JsonArray("2", 0) }),
    };

    /// <summary>
    /// A description's answer: the node reports its own failures as the text ("❌ Inference failed: …", "[ERROR] …"), and none of them may become a caption.
    /// </summary>
    public static ComfyAnswer Judge(ComfyAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        if (answer.Error is not null) return answer;

        var text = answer.Text?.Trim() ?? "";
        if (text.Length == 0) return new ComfyAnswer(null, "It wrote no text.");
        if (text.StartsWith('❌')) return new ComfyAnswer(null, text.TrimStart('❌', ' '));
        return text.Split('\n')[0].Contains("[ERROR]", StringComparison.Ordinal) ? new ComfyAnswer(null, text) : new ComfyAnswer(text, null);
    }

    internal static Stream Resource(string name) =>
        typeof(CaptionJob).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"{name} is not in this build.");

    private static JsonObject Node(string type, JsonObject inputs) => new() { ["class_type"] = type, ["inputs"] = inputs };
}
