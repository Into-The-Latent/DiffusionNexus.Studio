using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Training;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Training;

/// <summary>A job of AI-Toolkit as the template of a training (#147).</summary>
public sealed class TrainingTemplateTests
{
    internal const string Job = """
        {
          "job": "extension",
          "config": {
            "name": "old_job",
            "process": [
              {
                "type": "diffusion_trainer",
                "training_folder": "D:\\old\\output",
                "trigger_word": "oldie",
                "network": { "type": "lora", "linear": 16 },
                "datasets": [
                  { "folder_path": "D:\\reg", "is_reg": true, "caption_ext": "txt" },
                  { "folder_path": "D:\\old\\a", "mask_path": null, "caption_ext": "json", "default_caption": "a photo of Oldie", "is_reg": false, "num_repeats": 3 },
                  { "folder_path": "D:\\old\\b", "caption_ext": "txt" }
                ],
                "train": { "steps": 2000, "lr": 0.0001 },
                "model": { "arch": "flux", "name_or_path": "somebody/flux" },
                "sample": { "sample_every": 250, "samples": [ { "prompt": "oldie in a cafe", "width": 512 }, { "prompt": "a coldie oldie, [trigger]" } ] },
                "a_key_of_tomorrow": [1, 2]
              }
            ]
          },
          "meta": { "name": "[name]", "version": "1.0" }
        }
        """;

    private static readonly TrainingChoice Choice = new("My set_V3", @"C:\tk\datasets\My set_V3", @"C:\tk\output", "mychar", 3000, ["mychar in a cafe", "mychar at the sea", "a third"]);

    private static JsonObject Config(Action<JsonObject>? change = null)
    {
        var config = JsonNode.Parse(Job)!.AsObject();
        change?.Invoke(config["config"]!["process"]![0]!.AsObject());
        return config;
    }

    [Fact]
    public void WhatATemplateSays()
    {
        TrainingTemplate.WhyNot(Config()).Should().BeNull();

        TrainingTemplate.FactsOf(Config()).Should().BeEquivalentTo(new TemplateFacts("flux", 2000, "oldie", ["oldie in a cafe", "a coldie oldie, [trigger]"]));
    }

    [Fact]
    public void TheCopy_HasWhatWasChosen_AndKeepsTheRest()
    {
        var before = Config();
        var text = before.ToJsonString();

        var filled = TrainingTemplate.Fill(before, Choice);

        before.ToJsonString().Should().Be(text, "the template is somebody's job");
        filled["config"]!["name"]!.GetValue<string>().Should().Be("My set_V3");
        var process = filled["config"]!["process"]![0]!;
        process["training_folder"]!.GetValue<string>().Should().Be(@"C:\tk\output");
        process["trigger_word"]!.GetValue<string>().Should().Be("mychar");
        process["train"]!.ToJsonString().Should().Be("""{"steps":3000,"lr":0.0001}""");
        process["a_key_of_tomorrow"]!.ToJsonString().Should().Be("[1,2]");
        process["network"]!.ToJsonString().Should().Be("""{"type":"lora","linear":16}""");
        filled["meta"]!.ToJsonString().Should().Be("""{"name":"[name]","version":"1.0"}""");

        var sets = process["datasets"]!.AsArray();
        sets.Select(d => d!["folder_path"]!.GetValue<string>()).Should().Equal(@"D:\reg", @"C:\tk\datasets\My set_V3");
        (sets[1]!["caption_ext"]!.GetValue<string>(), sets[1]!["num_repeats"]!.GetValue<int>(), sets[1]!["default_caption"]!.GetValue<string>()).Should().Be(("txt", 3, "a photo of mychar"));

        var samples = process["sample"]!["samples"]!.AsArray();
        samples.Select(s => s!["prompt"]!.GetValue<string>()).Should().Equal(Choice.Prompts);
        samples[0]!["width"]!.GetValue<int>().Should().Be(512);
        process["sample"]!["sample_every"]!.GetValue<int>().Should().Be(250);
    }

    // Before "samples" there were "prompts", and AI-Toolkit still reads them.
    [Fact]
    public void AnOldJob_HasItsPromptsInAnotherPlace()
    {
        var config = Config(p => p["sample"] = JsonNode.Parse("""{ "prompts": ["oldie", "two"], "seed": 1 }"""));

        TrainingTemplate.FactsOf(config).Prompts.Should().Equal("oldie", "two");
        TrainingTemplate.Fill(config, Choice)["config"]!["process"]![0]!["sample"]!.ToJsonString().Should().Be("""{"prompts":["mychar in a cafe","mychar at the sea","a third"],"seed":1}""");
    }

    [Fact]
    public void WithoutPrompts_NoTestPicturesAreMade()
    {
        var process = TrainingTemplate.Fill(Config(), Choice with { Prompts = [], Trigger = "" })["config"]!["process"]![0]!;

        process["sample"]!["samples"]!.AsArray().Should().BeEmpty();
        process["train"]!["disable_sampling"]!.GetValue<bool>().Should().BeTrue();
        process["trigger_word"].Should().BeNull();
        process.AsObject().ContainsKey("trigger_word").Should().BeTrue();
    }

    [Theory]
    [InlineData("oldie", "mychar", "mychar in a cafe", "a coldie mychar, [trigger]")]
    [InlineData("OLDIE", "a$1b", "a$1b in a cafe", "a coldie a$1b, [trigger]")]
    [InlineData("", "mychar", "oldie in a cafe", "a coldie oldie, [trigger]")]
    [InlineData("oldie", "", "oldie in a cafe", "a coldie oldie, [trigger]")]
    public void ThePrompts_GetTheNewWord(string old, string now, params string[] expected) =>
        TrainingTemplate.WithTrigger(["oldie in a cafe", "a coldie oldie, [trigger]"], old, now).Should().Equal(expected);

    public static TheoryData<string, string> NoTemplates => new()
    {
        { """{ "type": "x" }""", "no training" },
        { """{ "model": {}, "train": { "steps": 5 } }""", "no training" },
        { """{ "model": {}, "train": { "steps": 5 }, "datasets": [ { "folder_path": "a", "is_reg": true } ] }""", "no training" },
        { """{ "model": {}, "train": {}, "datasets": [ { "folder_path": "a" } ] }""", "no training" },
        { """{ "model": {}, "train": { "steps": 5 }, "datasets": [ { "folder_path": "a", "mask_path": "m" } ] }""", "other pictures" },
        { """{ "model": {}, "train": { "steps": 5 }, "datasets": [ { "folder_path": "a", "control_path_2": "m" } ] }""", "other pictures" },
        { """{ "model": {}, "train": { "steps": 5 }, "datasets": [ { "folder_path": "a", "control_path": ["m"] } ] }""", "other pictures" },
        { """{ "model": {}, "train": { "steps": 5 }, "datasets": [ { "folder_path": "a" }, { "folder_path": "b", "inpaint_path": "m" } ] }""", "other pictures" },
    };

    [Theory]
    [MemberData(nameof(NoTemplates))]
    public void SomeJobs_AreNoTemplate(string process, string because) =>
        TrainingTemplate.WhyNot(JsonNode.Parse($$"""{ "config": { "name": "a", "process": [ {{process}} ] } }""")!.AsObject()).Should().Contain(because);

    [Fact]
    public void NeitherAreTheseTexts()
    {
        TrainingTemplate.WhyNot(null).Should().NotBeNull();
        foreach (var text in new[] { "{}", """{"config":5}""", """{"config":{"process":{}}}""", """{"config":{"process":[]}}""", """{"config":{"process":[1]}}""", """{"config":{"process":[{"model":{},"train":[],"datasets":{}}]}}""" })
            TrainingTemplate.WhyNot(JsonNode.Parse(text)!.AsObject()).Should().NotBeNull(text);

        // Two processes: which one is it?
        var two = Config();
        two["config"]!["process"]!.AsArray().Add(two["config"]!["process"]![0]!.DeepClone());
        TrainingTemplate.WhyNot(two).Should().NotBeNull();
    }

    [Theory]
    [InlineData("My set_V3", null)]
    [InlineData("a", "2 characters")]
    [InlineData("a/b", "cannot contain")]
    [InlineData("my [set]", "[ or ]")]
    [InlineData("TAKEN", "already")]
    public void AName(string name, string? problem)
    {
        var why = TrainingTemplate.WhyNotName(name, ["taken"]);
        if (problem is null) why.Should().BeNull();
        else why.Should().Contain(problem);
    }

    [Theory]
    [InlineData("My set", "My set_V3")]
    [InlineData("Used", "Used_V3_3")]
    [InlineData("a[1]", "a(1)_V3")]
    public void TheProposedName_IsFree(string dataset, string name) => TrainingTemplate.FreeName(dataset, 3, ["used_v3", "Used_V3_2"]).Should().Be(name);
}
