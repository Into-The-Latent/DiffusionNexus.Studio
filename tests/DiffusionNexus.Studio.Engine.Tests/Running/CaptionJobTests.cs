using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Running;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Running;

public sealed class CaptionJobTests
{
    private static readonly ModelFiles Model = new(@"D:\Künstliche Bilder\Modelle\Qwen3-VL.Q8_0.gguf", @"D:\Künstliche Bilder\Modelle\Qwen3-VL.mmproj-f16.gguf");

    private static JsonNode Inputs(JsonObject workflow, string type) => workflow.Single(n => (string?)n.Value!["class_type"] == type).Value!["inputs"]!;

    [Fact]
    public void One_picture_is_loaded_described_and_its_text_shown()
    {
        var workflow = CaptionJob.Describe("studio-7.png", "Describe it.\nUse {no} \"quotes\".", 123456789, Model);

        Inputs(workflow, "LoadImage")["image"]!.GetValue<string>().Should().Be("studio-7.png");
        var write = Inputs(workflow, "SimpleQwenVLggufV2");
        write["user_prompt"]!.GetValue<string>().Should().Be("Describe it.\nUse {no} \"quotes\".");
        write["seed"]!.GetValue<uint>().Should().Be(123456789);
        write["mode"]!.GetValue<string>().Should().Be("keep_vram");
        write["model_preset"]!.GetValue<string>().Should().Be("None");
        write["system_preset"]!.GetValue<string>().Should().Be("None");
        write["unload_all_models"]!.GetValue<bool>().Should().BeFalse();
        NodeAt(workflow, write["image"]!).Should().Be("LoadImage");
        NodeAt(workflow, Inputs(workflow, "PreviewAny")["source"]!).Should().Be("SimpleQwenVLggufV2");
    }

    [Fact]
    public void The_model_is_given_by_its_two_files_and_fits_a_card_with_8_GB()
    {
        var text = Inputs(CaptionJob.Describe("a.png", "x", 1, Model), "SimpleQwenVLggufV2")["config_override"]!.GetValue<string>();

        JsonNode.DeepEquals(JsonNode.Parse(text), new JsonObject
        {
            ["model_path"] = Model.Model, ["mmproj_path"] = Model.Projector, ["chat_handler"] = "qwen3", ["n_ctx"] = 4096, ["max_tokens"] = 1024,
            ["image_max_tokens"] = 1600, ["temperature"] = 0.3, ["repeat_penalty"] = 1.1, ["streaming_mode"] = true,
        }).Should().BeTrue(text);
    }

    // Thoughts cost minutes, and must not get into a caption.
    [Theory]
    [InlineData("qwen35", null), InlineData("qwen4", "off"), InlineData("generic", null)]
    public void Another_model_is_talked_to_in_its_own_way_and_does_not_think(string handler, string? effort)
    {
        var text = Inputs(CaptionJob.Describe("a.png", "x", 1, Model with { Handler = handler }), "SimpleQwenVLggufV2")["config_override"]!.GetValue<string>();

        var config = JsonNode.Parse(text)!;
        ((string?)config["chat_handler"], (bool?)config["enable_thinking"], (string?)config["reasoning_effort"]).Should().Be((handler, false, effort));
        ((int?)config["max_tokens"]).Should().Be(1024);
    }

    [Theory]
    [InlineData("<think>It is a house.</think>\n\nA red house.", "A red house.", null)]
    [InlineData("<think>\n\n</think>\n\nA red house.", "A red house.", null)]
    [InlineData("It is a house.\n</think>\nA red house.", "A red house.", null)]
    [InlineData("<think>It is a house, or", null, "It only thought, and wrote no text.")]
    [InlineData("<think>It is a house.</think>", null, "It wrote no text.")]
    [InlineData("<|channel>thought\nIt is a house.<channel|>A red house.", "A red house.", null)]
    [InlineData("<|channel>thought\n<channel|><|channel>thought\nA house.<channel|>\nA red house.", "A red house.", null)]
    [InlineData("<|channel>thought\nIt is a house, or", null, "It only thought, and wrote no text.")]
    [InlineData("A sign that says <think> in red.", "A sign that says <think> in red.", null)]
    public void What_a_model_thinks_is_no_caption(string answer, string? text, string? error)
    {
        var judged = CaptionJob.Judge(new ComfyAnswer(answer, null));
        (judged.Text, judged.Error).Should().Be((text, error));
    }

    [Fact]
    public void Letting_the_model_go_is_a_job_that_leads_to_an_output()
    {
        var workflow = CaptionJob.Unload();

        Inputs(workflow, "LoadImage")["image"]!.GetValue<string>().Should().Be(CaptionJob.TestPicture);
        Inputs(workflow, "SimpleQwenUnload")["target"]!.GetValue<string>().Should().Be("all");
        NodeAt(workflow, Inputs(workflow, "SimpleQwenUnload")["input"]!).Should().Be("LoadImage");
        NodeAt(workflow, Inputs(workflow, "PreviewAny")["source"]!).Should().Be("SimpleQwenUnload");
    }

    [Fact]
    public void Every_node_of_both_jobs_is_one_the_installation_asks_for()
    {
        CaptionJob.Describe("a.png", "x", 1, Model).Concat(CaptionJob.Unload()).Select(n => (string?)n.Value!["class_type"]).Distinct()
            .Should().BeEquivalentTo(CaptionJob.Nodes);
    }

    [Theory]
    [InlineData("A red house.", null)]
    [InlineData("  A red house.\n", null)]
    [InlineData("A sign that reads \"❌ closed\".", null)]
    [InlineData("❌ Inference failed: Failed to load model from file", "Inference failed: Failed to load model from file")]
    [InlineData("[ERROR] mmproj not found\nTraceback", "[ERROR] mmproj not found\nTraceback")]
    [InlineData("SimpleQwen [ERROR] x", "SimpleQwen [ERROR] x")]
    [InlineData("", "It wrote no text.")]
    [InlineData(" \n ", "It wrote no text.")]
    [InlineData(null, "It wrote no text.")]
    public void What_the_node_reports_as_a_text_is_no_caption(string? text, string? error)
    {
        var judged = CaptionJob.Judge(new ComfyAnswer(text, null));

        judged.Error.Should().Be(error);
        judged.Text.Should().Be(error is null ? text!.Trim() : null);
    }

    [Fact]
    public void An_error_stays_one()
    {
        CaptionJob.Judge(new ComfyAnswer(null, "LoadImage: broken")).Error.Should().Be("LoadImage: broken");
    }

    // Where the thoughts begin stands in the question then, and that is so for every picture: the next answer without their end was cut off. One that shows both needs no such rule.
    [Theory]
    [InlineData("<think>\n\n</think>\n\nA house.", false)]
    [InlineData("<|channel>thought\n<channel|>A house.", false)]
    [InlineData("<|channel>thought\nA house?<channel|>A house.", false)]
    [InlineData("<think>A house?</think>A house.", false)]
    [InlineData("A house.", false)]
    [InlineData("</think>A house.", true)]
    [InlineData("A house?</think>A house.", true)]
    [InlineData("A house?<channel|>A house.", true)]
    [InlineData("A house?◁/think▷A house.", true)]
    [InlineData("A house?[/THINK]A house.", true)]
    public void Only_thoughts_without_a_beginning_need_an_end_the_next_time(string answer, bool isHidden)
    {
        var judged = CaptionJob.Judge(new ComfyAnswer(answer, null));

        (judged.Text, judged.HidesThoughts).Should().Be(("A house.", isHidden));
    }

    [Theory]
    [InlineData("<think>A house"), InlineData("<|channel>thought\nA house"), InlineData("◁think▷A house"), InlineData("[THINK]A house")]
    public void A_thought_without_an_end_is_no_caption(string answer) =>
        CaptionJob.Judge(new ComfyAnswer(answer, null)).Error.Should().Be("It only thought, and wrote no text.");

    // Where they begin stood in the question, and the longest answer cut off their end: such a text looks like a caption.
    [Theory]
    [InlineData("Okay, the user wants a caption. There is a house, and", null)]
    [InlineData("There is a house.</think>\n\nA house.", "A house.")]
    public void Of_a_model_that_is_known_to_think_only_what_comes_after_its_thoughts_counts(string answer, string? text)
    {
        var judged = CaptionJob.Judge(new ComfyAnswer(answer, null), thinks: true);

        judged.Text.Should().Be(text);
        judged.Error.Should().Be(text is null ? "It only thought, and wrote no text." : null);
    }

    private static string? NodeAt(JsonObject workflow, JsonNode link) => (string?)workflow[link[0]!.GetValue<string>()]!["class_type"];
}
