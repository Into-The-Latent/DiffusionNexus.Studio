using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Tests.Support;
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

    // As AI-Toolkit counts them: also below the folder, and only what it reads.
    [Fact]
    public void ThePicturesOfTheJob_AreCounted_WhereThatCanBeTold()
    {
        var folder = Directory.CreateTempSubdirectory("studio-template-").FullName;
        try
        {
            foreach (var name in new[] { "a.png", "a.txt", "b.JPG", "c.webp", "d.bmp", @"more\e.jpeg", @"_controls\a.png" })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, name))!);
                File.WriteAllText(Path.Combine(folder, name), "x");
            }

            var empty = Directory.CreateDirectory(Path.Combine(folder, "none")).FullName;
            int? Count(params string[] sets) => TrainingTemplate.CountPictures(Config(p => p["datasets"] = new JsonArray([.. sets.Select(JsonNode? (s) => JsonNode.Parse(s))])));
            string Set(string path, string more = "") => $$"""{ "folder_path": {{JsonValue.Create(path).ToJsonString()}}{{more}} }""";

            Count(Set(folder)).Should().Be(4);
            Count(Set(folder), Set(folder.ToUpperInvariant() + "\\"), Set(empty, ", \"is_reg\": true")).Should().Be(4, "one folder may be listed for each size");
            Count(Set(folder), Set(Path.Combine(folder, "more"))).Should().BeNull("two folders may be repeated differently");
            Count(Set(folder, ", \"num_frames\": 41")).Should().BeNull("those are videos");
            Count(Set(empty)).Should().BeNull();
            Count(Set(Path.Combine(folder, "gone"))).Should().BeNull();
            foreach (var (batch, count) in new (int, int?)[] { (1, 4), (3, 4), (4, null) })
                TrainingTemplate.CountPictures(Config(p =>
                {
                    p["datasets"] = new JsonArray(JsonNode.Parse(Set(folder)));
                    p["train"]!["batch_size"] = batch;
                })).Should().Be(count, "a batch holds pictures of one shape and is not filled up: with large ones the steps say little of how often each is seen");
            Count(Set("datasets/mine")).Should().BeNull("it is below AI-Toolkit, wherever that is");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // "Null" would say that the job has no pictures, and nobody would ever know why there is no proposal.
    [Theory]
    [InlineData("")]
    [InlineData("more")]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void AFolderThatMayNotBeRead_IsAnError(string which)
    {
        var folder = Directory.CreateTempSubdirectory("studio-template-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "a.png"), "x");
            Directory.CreateDirectory(Path.Combine(folder, "more"));
            using var denied = DeniedFolder.Create(Path.Combine(folder, which));
            if (denied is null) return; // This user may read everything.

            var count = () => TrainingTemplate.CountPictures(Config(p => p["datasets"] = new JsonArray(new JsonObject { ["folder_path"] = folder })));

            count.Should().Throw<UnauthorizedAccessException>();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData(3000, 40, 12, 900)]
    [InlineData(3000, 12, 40, 10000)]
    [InlineData(3000, 40, 7, 500)]
    [InlineData(3000, 40, 40, null)]
    [InlineData(3000, 40, 33, null)]
    [InlineData(3000, 40, 32, null)]
    [InlineData(3000, 40, 31, 2300)]
    [InlineData(3000, 40, 6, null)]
    [InlineData(3000, 20, 300, null)]
    [InlineData(3000, 30, 101, null)]
    [InlineData(30000, 100, 50, 15000)]
    [InlineData(3000, 40, 0, null)]
    [InlineData(3000, 0, 12, null)]
    public void TheStepsThatFit_ShowEachPictureAsOften(int steps, int there, int here, int? fitting) => TrainingTemplate.StepsFor(steps, there, here).Should().Be(fitting);

    [Theory]
    [InlineData(3000, 40, 40, true)]
    [InlineData(3000, 40, 32, true)]
    [InlineData(3000, 40, 48, true)]
    [InlineData(3000, 40, 31, false)]
    [InlineData(3000, 40, 49, false)]
    [InlineData(3000, 40, 5, false)]
    [InlineData(3000, 40, 134, false)]
    [InlineData(300, 40, 5, false)]
    [InlineData(3000, 40, 0, false)]
    [InlineData(3000, 0, 5, false)]
    public void WhetherTheJobsStepsAreAboutRight(int steps, int there, int here, bool are) => TrainingTemplate.IsAboutRight(steps, there, here).Should().Be(are);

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

    // Review round 2.
    [Fact]
    public void MoreOfWhatTheUserHasToKnow()
    {
        var plain = TrainingTemplate.FactsOf(Config());
        (plain.ProtectedClass, plain.HasStartPictures, plain.Reports, plain.MergesALora, plain.IsForBoth).Should().Be((null, false, false, false, false));

        var other = TrainingTemplate.FactsOf(Config(p =>
        {
            (p["train"]!["diff_output_preservation"], p["train"]!["diff_output_preservation_class"]) = (true, "woman");
            p["sample"]!["samples"]![1]!["ctrl_img_2"] = @"D:\her.png";
            p["logging"] = new JsonObject { ["use_wandb"] = true };
            p["model"]!["lora_path"] = @"D:\a.safetensors";
            p["datasets"]![2]!["folder_path"] = @"d:\OLD/a\";
            p["datasets"]![2]!["num_frames"] = 41;
        }));
        (other.ProtectedClass, other.HasStartPictures, other.Reports, other.MergesALora, other.IsForBoth, other.IsForVideos, other.Folders).Should().Be(("woman", true, true, true, true, false, 1));
    }

    // Its pictures and prompts would go to a cloud, under the old training's name.
    [Fact]
    public void AReportToWeightsAndBiases_IsOff() =>
        Filled(p => p["logging"] = JsonNode.Parse("""{ "log_every": 1, "use_wandb": true, "run_name": "old" }"""))["logging"]!.ToJsonString().Should().Be("""{"log_every":1,"use_wandb":false}""");

    // AI-Toolkit makes them before the training, with the old word in them.
    [Fact]
    public void ThePromptsOfTheFirstPictures_AreNotTakenAlong() =>
        Filled(p => p["first_sample"] = p["sample"]!.DeepClone()).AsObject().ContainsKey("first_sample").Should().BeFalse();

    // Once for each size, or once for the pictures and once for the videos.
    [Fact]
    public void AFolderThatIsListedTwice_StaysSo()
    {
        var process = Filled(p =>
        {
            var again = p["datasets"]![1]!.DeepClone();
            (again["resolution"], again["folder_path"], again["trigger_word"], again["default_caption"]) = (1024, "d:/OLD/a/", "x", "oldie");
            p["datasets"]!.AsArray().Add(again);
        });

        var mine = process["datasets"]!.AsArray().Where(d => d!["is_reg"]?.GetValue<bool>() != true).ToList();
        mine.Select(d => ((string?)d!["folder_path"], (int?)d["resolution"], (string?)d["default_caption"], (string?)d["caption_ext"], d["trigger_word"])).Should().Equal(
            (Choice.Pictures, null, "a photo of mychar", "txt", null), (Choice.Pictures, 1024, "mychar", "txt", null));
    }

    [Theory]
    [InlineData("woman", "man", "man")]
    [InlineData("woman", null, "woman")]
    public void WhatIsProtected_CanBeSomethingElse(string there, string? chosen, string expected) =>
        ((string?)Filled(p => (p["train"]!["diff_output_preservation"], p["train"]!["diff_output_preservation_class"]) = (true, there), Choice with { ProtectedClass = chosen })["train"]!["diff_output_preservation_class"]).Should().Be(expected);

    // AI-Toolkit stops at each of these when the training begins.
    [Theory]
    [InlineData("", "a", false, null)]
    [InlineData("", "a", true, "trigger word")]
    [InlineData("sks", "a", true, null)]
    [InlineData("sks", "costs ${5}", false, "${")]
    [InlineData("${a}", "a", false, "${")]
    [InlineData("sks", "$ {a} $", false, null)]
    public void WhatAiToolkitStopsAt_IsSaidBefore(string trigger, string prompt, bool isProtected, string? says)
    {
        var why = TrainingTemplate.WhyNotWith(Config(p => p["train"]!["diff_output_preservation"] = isProtected), trigger, ["x", prompt]);

        if (says is null) why.Should().BeNull();
        else why.Should().Contain(says);
    }

    [Theory]
    [InlineData("oldie in a cafe", "Oldie", true)]
    [InlineData("a coldie", "oldie", false)]
    [InlineData("a", "", false)]
    public void AWord_IsFoundAsAWord(string text, string word, bool isThere) => TrainingTemplate.Holds(text, word).Should().Be(isThere);

    // Another tab of the same job, or a job of two trainings, is none; whose pictures they are is known all the same.
    [Fact]
    public void ThePictures_AreThoseOfAllItsProcesses()
    {
        var two = Config();
        var second = two["config"]!["process"]![0]!.DeepClone();
        second["datasets"] = JsonNode.Parse("""[ { "folder_path": "E:\\two" } ]""");
        two["config"]!["process"]!.AsArray().Add(second);

        TrainingTemplate.PicturesOf(two).Should().BeEquivalentTo(@"D:\reg", @"D:\old\a", @"D:\old\b", @"E:\two");
    }

    // Taking the second of three away leaves the third what it had.
    [Fact]
    public void APrompt_KeepsItsOwnSettings_WhereverItStands()
    {
        static void Three(JsonObject p) => p["sample"]!["samples"] = JsonNode.Parse("""[ { "prompt": "oldie one", "width": 1 }, { "prompt": "oldie\ntwo", "width": 2 }, { "prompt": "three", "width": 3 } ]""");

        string[] Of(params string[] prompts) => [.. Filled(Three, Choice with { Prompts = prompts })["sample"]!["samples"]!.AsArray().Select(s => $"{s!["prompt"]} {s["width"]}")];

        Of("mychar one", "three").Should().Equal("mychar one 1", "three 3");
        Of("three", "mychar two").Should().Equal("three 3", "mychar two 2");
        Of("mychar one", "something else", "three", "a fourth").Should().Equal("mychar one 1", "something else 2", "three 3", "a fourth 3");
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
    [InlineData("Müller", null)]
    [InlineData("花の絵", "“花”")]
    [InlineData("a 🤖", "“🤖”")]
    [InlineData("Łucja", "“Ł”")]
    [InlineData("a${b}", "${")]
    public void AName(string name, string? problem)
    {
        var why = TrainingTemplate.WhyNotName(name, ["taken"], 1252);
        if (problem is null) why.Should().BeNull();
        else why.Should().Contain(problem);
    }

    [Theory]
    [InlineData("My set", "My set_V3")]
    [InlineData("Used", "Used_V3_3")]
    [InlineData("a[1]", "a(1)_V3")]
    [InlineData("Müller", "Müller_V3")]
    [InlineData("Łucja", "Lucja_V3")]
    [InlineData("花の絵", "V3")]
    [InlineData("robot 🤖 one", "robot _ one_V3")]
    [InlineData("a ${b}", "a $(b)_V3")]
    public void TheProposedName_IsFree(string dataset, string name) => TrainingTemplate.FreeName(dataset, 3, ["used_v3", "Used_V3_2"], 1252).Should().Be(name);

    // A PC that is set to UTF-8 writes every letter.
    [Fact]
    public void WhereAllLettersCanBeWritten_EveryNameIsGood()
    {
        TrainingTemplate.WhyNotName("花の絵", [], 65001).Should().BeNull();
        TrainingTemplate.FreeName("花の絵", 3, [], 65001).Should().Be("花の絵_V3");
    }

    // Review round 3. Windows' nearest letter of a wide one is the plain one, which no file name can have.
    [Theory]
    [InlineData("Zelda\uFF1A Link", "Zelda_ Link_V3")]
    [InlineData("a\uFF0Ab\uFF5Cc\uFF1Cd\uFF02e", "a_b_c_d_e_V3")]
    public void TheProposedName_IsOneThatCanBeUsed(string dataset, string name)
    {
        TrainingTemplate.FreeName(dataset, 3, [], 1252).Should().Be(name);
        TrainingTemplate.WhyNotName(name, [], 1252).Should().BeNull();
    }

    // Its rule is used on the whole file: without a bracket it takes the next one it finds.
    [Theory]
    [InlineData("costs ${5", "sks", null)]
    [InlineData("x", "s${ks", null)]
    [InlineData("x", "sks", "a ${b} man")]
    public void WhatAiToolkitStopsAt_IsFoundWithoutItsBracket_AndInTheProtectedClass(string prompt, string trigger, string? protectedClass) =>
        TrainingTemplate.WhyNotWith(Config(p => (p["train"]!["diff_output_preservation"], p["train"]!["diff_output_preservation_class"]) = (true, "woman")), trigger, [prompt], protectedClass).Should().Contain("${");

    [Fact]
    public void ANameWithHalfAVariable_IsRefused() => TrainingTemplate.WhyNotName("a${b", [], 1252).Should().Contain("${");

    [Fact]
    public void ThePicturesItComparesWith_CountToo() =>
        TrainingTemplate.PicturesOf(Config(p => p["datasets"]!.AsArray().Add(new JsonObject { ["folder_path"] = @"D:\reg", ["is_reg"] = true }))).Should().Contain(@"D:\reg");

    // Each has to be its own: one node has one place in a file.
    [Fact]
    public void SeveralFurtherPrompts_AllGetTheSettingsOfTheLastOne()
    {
        var template = Config(p => p["sample"]!["samples"] = new JsonArray(new JsonObject { ["prompt"] = "one", ["width"] = 640 }));

        var samples = TrainingTemplate.Fill(template, Choice with { Prompts = ["a", "b", "c"] })["config"]!["process"]![0]!["sample"]!["samples"]!.AsArray();

        samples.Select(s => ((string?)s!["prompt"], (int?)s["width"])).Should().Equal(("a", 640), ("b", 640), ("c", 640));
    }
}
