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

        TrainingTemplate.FactsOf(Config()).Should().BeEquivalentTo(new { Model = "flux", Steps = 2000, Trigger = "oldie", Prompts = new[] { "oldie in a cafe", "a coldie oldie, [trigger]" } });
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

    private static JsonNode Filled(Action<JsonObject> change, TrainingChoice? choice = null) => TrainingTemplate.Fill(Config(change), choice ?? Choice)["config"]!["process"]![0]!;

    private static JsonObject Mine(JsonNode process) => process["datasets"]!.AsArray().Single(d => d!["is_reg"]?.GetValue<bool>() != true)!.AsObject();

    // Review round 1. AI-Toolkit names the folder of a training after this one, so the new one would write into the old one's.
    [Fact]
    public void ANameOfItsOwn_IsNotTakenAlong() => Filled(p => p["name"] = "old").AsObject().ContainsKey("name").Should().BeFalse();

    // It would replace the old model in the user's repository, and put the test pictures there.
    [Fact]
    public void AnUploadToHuggingFace_IsOff_AndSaid()
    {
        static void Upload(JsonObject p) => p["save"] = JsonNode.Parse("""{ "save_every": 250, "push_to_hub": true, "hf_repo_id": "me/old", "hf_private": false }""");

        Filled(Upload)["save"]!.ToJsonString().Should().Be("""{"save_every":250,"push_to_hub":false}""");
        TrainingTemplate.FactsOf(Config(Upload)).Uploads.Should().BeTrue();
        TrainingTemplate.FactsOf(Config()).Uploads.Should().BeFalse();
    }

    // What AI-Toolkit prefers to the folder, the captions and the word that Studio sets.
    [Fact]
    public void WhatBelongsToTheOldPictures_IsNotTakenAlong()
    {
        var process = Filled(p =>
        {
            p["train"]!["start_step"] = 4000;
            var mine = p["datasets"]![1]!;
            (mine["dataset_path"], mine["trigger_word"], mine["caption_type"], mine["random_triggers_max"]) = (@"D:\old\pics", "oldie", "json", 2);
            mine["random_triggers"] = new JsonArray("a", "b");
        });

        Mine(process).Select(k => k.Key).Should().BeEquivalentTo("folder_path", "mask_path", "caption_ext", "default_caption", "is_reg", "num_repeats");
        process["train"]!.ToJsonString().Should().Be("""{"steps":3000,"lr":0.0001}""");
    }

    [Fact]
    public void ATriggerWord_MayStandWithThePictures()
    {
        static void Word(JsonObject p) { p["trigger_word"] = null; p["datasets"]![1]!["trigger_word"] = " oldie "; }

        TrainingTemplate.FactsOf(Config(Word)).Trigger.Should().Be("oldie");
        Mine(Filled(Word))["default_caption"]!.GetValue<string>().Should().Be("a photo of mychar");
    }

    // "a photo of oldie" for a set that has no such word.
    [Theory]
    [InlineData("", "a photo of Oldie", null)]
    [InlineData("", "a drawing", "a drawing")]
    [InlineData("mychar", "a photo of Oldie", "a photo of mychar")]
    public void TheCaptionForPicturesWithoutOne(string trigger, string there, string? expected)
    {
        var config = Config(p => p["datasets"]![1]!["default_caption"] = there);

        TrainingTemplate.DefaultCaption(config, trigger).Should().Be(expected);
        Mine(TrainingTemplate.Fill(config, Choice with { Trigger = trigger })["config"]!["process"]![0]!)["default_caption"]?.GetValue<string>().Should().Be(expected);
    }

    // Off in the template: its prompts are not used there, and the user's would not be either.
    [Fact]
    public void TestPictures_AreMade_ExactlyWhenThereArePrompts()
    {
        static void Off(JsonObject p) => p["train"]!["disable_sampling"] = true;

        TrainingTemplate.FactsOf(Config(Off)).Prompts.Should().BeEmpty();
        Filled(Off)["train"]!["disable_sampling"]!.GetValue<bool>().Should().BeFalse();
    }

    [Fact]
    public void AJobWithoutSettingsForTestPictures_MakesNone()
    {
        static void Without(JsonObject p) => p.Remove("sample");

        TrainingTemplate.FactsOf(Config(Without)).HasSampling.Should().BeFalse();
        var process = Filled(Without);
        process.AsObject().ContainsKey("sample").Should().BeFalse("how a picture is made with this model stands in no other place");
        process["train"]!["disable_sampling"]!.GetValue<bool>().Should().BeTrue();
    }

    [Fact]
    public void WhatTheUserHasToKnow_IsAmongTheFacts()
    {
        var plain = TrainingTemplate.FactsOf(Config());
        (plain.Folders, plain.IsForVideos, plain.StartsFromALora, plain.HasSampling).Should().Be((2, false, false, true));

        var other = TrainingTemplate.FactsOf(Config(p =>
        {
            p["datasets"]!.AsArray().RemoveAt(2);
            p["datasets"]![1]!["num_frames"] = 41;
            p["network"]!["pretrained_lora_path"] = @"D:\a.safetensors";
        }));
        (other.Folders, other.IsForVideos, other.StartsFromALora).Should().Be((1, true, true));
    }

    // Taking the second of three away leaves the third what it had.
    [Fact]
    public void APrompt_KeepsItsOwnSettings_WhereverItStands()
    {
        static void Three(JsonObject p) => p["sample"]!["samples"] = JsonNode.Parse("""[ { "prompt": "oldie one", "width": 1 }, { "prompt": "oldie\ntwo", "width": 2 }, { "prompt": "three", "width": 3 } ]""");

        string[] Of(params string[] prompts) => [.. Filled(Three, Choice with { Prompts = prompts })["sample"]!["samples"]!.AsArray().Select(s => $"{s!["prompt"]} {s["width"]}")];

        Of("mychar one", "three").Should().Equal("mychar one 1", "three 3");
        Of("three", "mychar two").Should().Equal("three 3", "mychar two 2");
        Of("mychar one", "something else", "three", "a fourth").Should().Equal("mychar one 1", "something else 2", "three 3", "a fourth ");
    }

    // Half a character: a prompt that was cut in the middle of an emoji.
    [Fact]
    public void ATextThatIsNone_IsNoError()
    {
        var config = JsonNode.Parse(Job.Replace("oldie in a cafe", "a \\ud83d"))!.AsObject();

        TrainingTemplate.WhyNot(config).Should().BeNull();
        TrainingTemplate.FactsOf(config).Prompts.Should().Equal("a coldie oldie, [trigger]");
        TrainingTemplate.Fill(config, Choice).Should().NotBeNull();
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
        { """{ "model": {}, "train": { "steps": 5 }, "datasets": [ { "folder_path": "a" } ] }""", "no training" },
        { """{ "type": "concept_slider", "network": {}, "slider": {}, "model": {}, "train": { "steps": 5 }, "datasets": [ { "folder_path": "a" } ] }""", "no training" },
        { """{ "model": {}, "train": { "steps": 5 } }""", "no training" },
        { """{ "model": {}, "train": { "steps": 5 }, "datasets": [ { "folder_path": "a", "is_reg": true } ] }""", "no training" },
        { """{ "model": {}, "train": {}, "datasets": [ { "folder_path": "a" } ] }""", "no training" },
        { """{ "model": {}, "train": { "steps": 5 }, "datasets": [ { "folder_path": "a", "mask_path": "m" } ], "network": {} }""", "other pictures" },
        { """{ "model": {}, "train": { "steps": 5 }, "datasets": [ { "folder_path": "a", "control_path_2": "m" } ], "network": {} }""", "other pictures" },
        { """{ "model": {}, "train": { "steps": 5 }, "datasets": [ { "folder_path": "a", "control_path": ["m"] } ], "network": {} }""", "other pictures" },
        { """{ "model": {}, "train": { "steps": 5 }, "datasets": [ { "folder_path": "a" }, { "folder_path": "b", "inpaint_path": "m" } ], "network": {} }""", "other pictures" },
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
